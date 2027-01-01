using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.IntegrationTests.Common;
using Rmg.Modules.Identity.Domain;

namespace Rmg.IntegrationTests.Modules.Iam;

// app_user is xmin-guarded, so every write to the row can lose a race — not only the status
// toggle (UserStatusConcurrencyTests). The verification commands must answer with the house 409
// USER_REVISION_CONFLICT, never the raw concurrency exception (a 500), and leave nothing behind.
public class UserRowConcurrencyTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"race-{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}@acme.test";

    private static async Task<string> AccessTokenOfAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"login/signup failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    // Invite → accept: an UNVERIFIED user holding a live verification token, plus their session.
    private async Task<(string LoginToken, Guid UserId, string RawVerifyToken)> UnverifiedUserAsync()
    {
        var admin = await AccessTokenOfAsync(await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = $"Row Race Tenant {Guid.NewGuid():N}", email = TimestampedEmail(), password = "Admin#12345" }));
        var email = TimestampedEmail();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var invite = await Client.PostAsJsonAsync("/api/v1/iam/invites", new { email, roleCodes = new[] { "Merchandiser" } });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
        var rawInvite = (await JsonDocument.ParseAsync(await invite.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("acceptUrl").GetString()!.Split("/invite/")[1];

        Client.DefaultRequestHeaders.Authorization = null;
        var accepted = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = rawInvite, displayName = "Race Invitee", password = "Invitee#12345" });
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var data = (await JsonDocument.ParseAsync(await accepted.Content.ReadAsStreamAsync())).RootElement.GetProperty("data");
        var login = await AccessTokenOfAsync(await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email, password = "Invitee#12345" }));
        return (login, data.GetProperty("userId").GetGuid(), data.GetProperty("verifyUrl").GetString()!.Split("token=")[1]);
    }

    private async Task<string> StoredTokenHashAsync(Guid userId) =>
        await Db.Set<AppUser>().AsNoTracking().Where(u => u.Id == userId).Select(u => u.VerificationTokenHash).SingleAsync();

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Resend_LostRace_409_UserRevisionConflict()
    {
        var (loginToken, userId, _) = await UnverifiedUserAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", loginToken);
        var hashBefore = await StoredTokenHashAsync(userId);

        HttpResponseMessage resend;
        await using (var held = await HeldRowLock.TakeAsync(ConnectionString, "app_user", userId))
        {
            var request = Client.PostAsJsonAsync("/api/v1/iam/verify/resend", new { });
            await held.WaitUntilQueuedAsync(writers: 1);
            await held.CommitAsync(); // another write of the row lands after the resend read it
            resend = await request;
        }

        Assert.True(resend.StatusCode == HttpStatusCode.Conflict,
            $"lost resend → {(int)resend.StatusCode}: {await resend.Content.ReadAsStringAsync()}");
        Assert.Equal("USER_REVISION_CONFLICT", (await ProblemAsync(resend)).GetProperty("code").GetString());
        // The loser's replacement token was never written.
        Assert.Equal(hashBefore, await StoredTokenHashAsync(userId));
    }

    [Fact]
    public async Task Verify_LostRace_409_UserRevisionConflict_NoVerifiedEvent()
    {
        var (_, userId, rawVerify) = await UnverifiedUserAsync();
        Client.DefaultRequestHeaders.Authorization = null;

        HttpResponseMessage verify;
        await using (var held = await HeldRowLock.TakeAsync(ConnectionString, "app_user", userId))
        {
            var request = Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = rawVerify });
            await held.WaitUntilQueuedAsync(writers: 1);
            await held.CommitAsync(); // another write of the row lands after the verify read it
            verify = await request;
        }

        Assert.True(verify.StatusCode == HttpStatusCode.Conflict,
            $"lost verify → {(int)verify.StatusCode}: {await verify.Content.ReadAsStringAsync()}");
        Assert.Equal("USER_REVISION_CONFLICT", (await ProblemAsync(verify)).GetProperty("code").GetString());
        // The loser's staged audit + outbox rows went down with its write.
        Assert.Equal(0, await Db.Set<AuditEvent>().CountAsync(a => a.Command == "iam.user.verified"));
        Assert.Equal(0, await Db.Set<OutboxMessage>().CountAsync(o => o.EventType == "iam.user.verified.v1"));

        // Its token is untouched — the retry wins.
        var retry = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = rawVerify });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(1, await Db.Set<AuditEvent>().CountAsync(a => a.Command == "iam.user.verified"));
    }
}
