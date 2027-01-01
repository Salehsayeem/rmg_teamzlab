using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.IntegrationTests.Common;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;

namespace Rmg.IntegrationTests.Modules.Iam;

// The invite row under a race, with HeldRowLock forcing each interleaving. Two accepts of one link
// both pass the guards and race for the (tenant_id, email) index of their new user; an accept and a
// revoke race for the invite itself. Every loser answers the 422 it would have gotten had it
// arrived second (never a 500) and leaves nothing behind.
public class InviteConcurrencyTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"race-{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}@acme.test";

    // A live invite: the admin's session, the invitee's email, the raw link token, the row id.
    private async Task<(string Admin, string Email, string RawToken, Guid InviteId)> InviteAsync()
    {
        var signup = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = $"Invite Race Tenant {Guid.NewGuid():N}", email = TimestampedEmail(), password = "Admin#12345" });
        Assert.Equal(HttpStatusCode.OK, signup.StatusCode);
        var admin = (await JsonDocument.ParseAsync(await signup.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
        var email = TimestampedEmail();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var invite = await Client.PostAsJsonAsync("/api/v1/iam/invites", new { email, roleCodes = new[] { "Merchandiser" } });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
        var data = (await JsonDocument.ParseAsync(await invite.Content.ReadAsStreamAsync())).RootElement.GetProperty("data");
        return (admin, email, data.GetProperty("acceptUrl").GetString()!.Split("/invite/")[1],
            data.GetProperty("inviteId").GetGuid());
    }

    private Task<HttpResponseMessage> AcceptAsync(string rawToken) =>
        Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = rawToken, displayName = "Race Invitee", password = "Invitee#12345" });

    private Task<HttpResponseMessage> RevokeAsync(Guid inviteId) =>
        Client.PostAsJsonAsync($"/api/v1/iam/invites/{inviteId}/revoke", new { });

    // Another admin's revoke, written straight to the row by the lock holder before it commits.
    private static string RevokeSql(Guid inviteId) =>
        $"UPDATE invite SET revoked_at_utc = now(), updated_at_utc = now(), updated_by = 'race' WHERE id = '{inviteId}'";

    private static async Task<string> CodeAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString()!;

    [Fact]
    public async Task ConcurrentAccepts_OneWins_Loser_422_TokenInvalid_OneUser()
    {
        var (_, email, rawToken, inviteId) = await InviteAsync();
        Client.DefaultRequestHeaders.Authorization = null; // accept is anonymous

        HttpResponseMessage first, second;
        await using (var held = await HeldRowLock.TakeAsync(ConnectionString, "invite", inviteId))
        {
            var a = AcceptAsync(rawToken);
            var b = AcceptAsync(rawToken);
            await held.WaitUntilQueuedAsync(writers: 2); // both are past the guards, writes queued
            await held.ReleaseAsync(); // now they race for real

            first = await a;
            second = await b;
        }

        var responses = new[] { first, second };
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        var statuses = responses.Select(r => r.StatusCode).ToArray();
        Assert.True(statuses.Count(s => s == HttpStatusCode.Created) == 1
                    && statuses.Count(s => s == HttpStatusCode.UnprocessableEntity) == 1,
            $"expected one 201 and one 422, got {(int)statuses[0]} + {(int)statuses[1]}: {bodies[0]} | {bodies[1]}");
        var winner = statuses[0] == HttpStatusCode.Created ? 0 : 1;
        Assert.Equal("TOKEN_INVALID", JsonDocument.Parse(bodies[1 - winner]).RootElement.GetProperty("code").GetString());

        // Exactly one user — the winner's — and the invite points at it.
        var userId = JsonDocument.Parse(bodies[winner]).RootElement.GetProperty("data").GetProperty("userId").GetGuid();
        var user = Assert.Single(await Db.Set<AppUser>().AsNoTracking().Where(u => u.Email == email).ToListAsync());
        Assert.Equal(userId, user.Id);
        var invite = await Db.Set<Invite>().AsNoTracking().SingleAsync(i => i.Id == inviteId);
        Assert.Equal(userId, invite.AcceptedUserId);

        // One accept audit + one accept event: the loser's staged rows went down with its save.
        Assert.Equal(1, await Db.Set<AuditEvent>().CountAsync(e => e.Command == "iam.invite.accepted"));
        var events = await Db.Set<OutboxMessage>()
            .Where(o => o.AggregateId == inviteId && o.EventType == InviteService.InviteChangedEvent)
            .Select(o => o.Payload).ToListAsync();
        Assert.Equal(1, events.Count(p => p.Contains("\"accepted\""))); // create + accept, no third
    }

    [Fact]
    public async Task Accept_LostToARevoke_422_TokenInvalid_NoUserCreated()
    {
        var (_, email, rawToken, inviteId) = await InviteAsync();
        Client.DefaultRequestHeaders.Authorization = null;

        HttpResponseMessage accept;
        await using (var held = await HeldRowLock.TakeAsync(ConnectionString, "invite", inviteId))
        {
            var request = AcceptAsync(rawToken);
            await held.WaitUntilQueuedAsync(writers: 1);
            await held.CommitAsync(RevokeSql(inviteId)); // the revoke lands after the accept read the invite
            accept = await request;
        }

        Assert.True(accept.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"accept that lost to a revoke → {(int)accept.StatusCode}: {await accept.Content.ReadAsStringAsync()}");
        Assert.Equal("TOKEN_INVALID", await CodeAsync(accept));

        // The user the accept staged went down with it: a revoked invite creates nobody.
        Assert.Equal(0, await Db.Set<AppUser>().CountAsync(u => u.Email == email));
        var invite = await Db.Set<Invite>().AsNoTracking().SingleAsync(i => i.Id == inviteId);
        Assert.NotNull(invite.RevokedAtUtc);
        Assert.Null(invite.AcceptedAtUtc);
        Assert.Equal(0, await Db.Set<AuditEvent>().CountAsync(e => e.Command == "iam.invite.accepted"));
    }

    // The EMAIL_TAKEN guard passed — then a user with the invite's email appeared before the
    // accept's own insert. The loser of the (tenant_id, email) index answers the uniform
    // TOKEN_INVALID (never a 500), and its invite stamp goes down with the failed save.
    [Fact]
    public async Task Accept_LostToAUserWithTheSameEmail_422_TokenInvalid()
    {
        var (_, email, rawToken, inviteId) = await InviteAsync();
        var tenantId = await Db.Set<Invite>().AsNoTracking().Where(i => i.Id == inviteId).Select(i => i.TenantId).SingleAsync();
        Client.DefaultRequestHeaders.Authorization = null;

        HttpResponseMessage accept;
        await using (var held = await HeldRowLock.HoldAsync(ConnectionString,
                   $"INSERT INTO app_user (id, tenant_id, email, password_hash, display_name, is_active, created_at_utc, created_by) " +
                   $"VALUES ('{Guid.NewGuid()}', '{tenantId}', '{email}', 'x', 'Rival', true, now(), 'race')"))
        {
            var request = AcceptAsync(rawToken);
            await held.WaitUntilQueuedAsync(writers: 1); // the accept's user insert waits on the uncommitted rival
            await held.CommitAsync(); // the rival lands first
            accept = await request;
        }

        Assert.True(accept.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"accept that lost the email index → {(int)accept.StatusCode}: {await accept.Content.ReadAsStringAsync()}");
        Assert.Equal("TOKEN_INVALID", await CodeAsync(accept));

        // Nothing of the accept survived: one user (the rival), the invite still un-stamped.
        Assert.Equal(1, await Db.Set<AppUser>().CountAsync(u => u.Email == email));
        var invite = await Db.Set<Invite>().AsNoTracking().SingleAsync(i => i.Id == inviteId);
        Assert.Null(invite.AcceptedAtUtc);
        Assert.Null(invite.RevokedAtUtc);
        Assert.Equal(0, await Db.Set<AuditEvent>().CountAsync(e => e.Command == "iam.invite.accepted"));
    }

    [Fact]
    public async Task Revoke_LostToAnotherRevoke_422_InvalidState()
    {
        var (admin, _, _, inviteId) = await InviteAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);

        HttpResponseMessage revoke;
        await using (var held = await HeldRowLock.TakeAsync(ConnectionString, "invite", inviteId))
        {
            var request = RevokeAsync(inviteId);
            await held.WaitUntilQueuedAsync(writers: 1);
            await held.CommitAsync(RevokeSql(inviteId)); // another admin's revoke lands first
            revoke = await request;
        }

        Assert.True(revoke.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"revoke that lost the race → {(int)revoke.StatusCode}: {await revoke.Content.ReadAsStringAsync()}");
        Assert.Equal("INVALID_STATE", await CodeAsync(revoke));
        Assert.Equal(0, await Db.Set<AuditEvent>().CountAsync(e => e.Command == "iam.invite.revoked")); // the loser's did not survive
    }
}
