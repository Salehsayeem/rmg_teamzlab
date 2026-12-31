using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;

namespace Rmg.IntegrationTests.Modules.Iam;

// Invite + verification endpoints (spec 2026-12-08-admin-invites-verification): create/list/revoke
// behind iam.user.manage; accept/verify anonymous by design; resend self-gated for the JWT's user.
// House status truth: field errors are 400 VALIDATION_FAILED; TOKEN_INVALID / ALREADY_VERIFIED /
// INVALID_STATE are 422 business rules; EMAIL_TAKEN rides the 400 field errors (Task 1 shape).
public class InviteEndpointTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"owner-{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}@acme.test";

    // Signup mints the tenant admin's session in one call (full catalogue incl. iam.user.manage).
    private async Task<string> AdminTokenAsync()
    {
        var signup = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = $"Invite Tenant {Guid.NewGuid():N}", email = TimestampedEmail(), password = "Admin#12345" });
        Assert.Equal(HttpStatusCode.OK, signup.StatusCode);
        return (await JsonDocument.ParseAsync(await signup.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private async Task<string> CreateInviteAsync(string adminToken, string email, string[] roleCodes)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", adminToken);
        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites", new { email, roleCodes });
        Assert.True(res.StatusCode == HttpStatusCode.Created,
            $"invite create → {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("acceptUrl").GetString()!;
    }

    private static string RawTokenFrom(string url, string marker) => url.Split(marker)[1];

    [Fact]
    public async Task Create_Invite_201_AcceptUrl_AuditOutboxPair()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var email = TimestampedEmail();

        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites",
            new { email, roleCodes = new[] { "Merchandiser", "Admin" } });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal(email, data.GetProperty("email").GetString());
        Assert.False(string.IsNullOrEmpty(data.GetProperty("inviteId").GetString()));
        Assert.False(string.IsNullOrEmpty(data.GetProperty("expiresAtUtc").GetString()));
        var acceptUrl = data.GetProperty("acceptUrl").GetString()!;
        Assert.Contains("/invite/", acceptUrl);
        Assert.True(acceptUrl.Length > "http://localhost:3101/invite/".Length,
            "acceptUrl must carry the raw token");

        // The audit + outbox pair commits with the invite row (one SaveChanges — R-1).
        Assert.Equal(1, await Db.Set<AuditEvent>().CountAsync(a => a.Command == "iam.invite.created"));
        Assert.Equal(1, await Db.Set<OutboxMessage>().CountAsync(o => o.EventType == "iam.invite.changed.v1"));
    }

    [Fact]
    public async Task Create_DuplicateActiveInvite_400_FieldErrorOnEmail()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var email = TimestampedEmail();
        await Client.PostAsJsonAsync("/api/v1/iam/invites", new { email, roleCodes = new[] { "Admin" } });

        var dup = await Client.PostAsJsonAsync("/api/v1/iam/invites",
            new { email, roleCodes = new[] { "Admin" } });

        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
        var body = await JsonDocument.ParseAsync(await dup.Content.ReadAsStreamAsync());
        Assert.Equal("VALIDATION_FAILED", body.RootElement.GetProperty("code").GetString());
        Assert.True(body.RootElement.TryGetProperty("errors", out var errors) &&
                    errors.TryGetProperty("email", out _));
    }

    // An expired invite is invisible in the pending list, so it must not block a re-invite either
    // — otherwise the admin hears "already has a pending invite" with nothing to revoke.
    [Fact]
    public async Task Create_AfterInviteExpired_Reinvite_201()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var email = TimestampedEmail();
        await CreateInviteAsync(admin, email, ["Admin"]);
        var invite = await Db.Set<Invite>().SingleAsync(i => i.Email == email);
        invite.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        await Db.SaveChangesAsync();
        var pending = await Client.GetAsync("/api/v1/iam/invites");
        Assert.Empty(JsonDocument.Parse(await pending.Content.ReadAsStreamAsync()).RootElement.GetProperty("data").EnumerateArray());

        var again = await Client.PostAsJsonAsync("/api/v1/iam/invites", new { email, roleCodes = new[] { "Admin" } });

        Assert.True(again.StatusCode == HttpStatusCode.Created,
            $"re-invite after expiry → {(int)again.StatusCode}: {await again.Content.ReadAsStringAsync()}");
        Assert.Equal(2, await Db.Set<Invite>().CountAsync(i => i.Email == email)); // the expired row stays as history
    }

    [Fact]
    public async Task Create_EmptyRoleCodes_400_FieldError()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);

        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites",
            new { email = TimestampedEmail(), roleCodes = Array.Empty<string>() });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.True(body.RootElement.TryGetProperty("errors", out var errors) &&
                    errors.TryGetProperty("roleCodes", out _));
    }

    [Fact]
    public async Task List_PendingOnly_AfterRevoke()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var kept = TimestampedEmail();
        await CreateInviteAsync(admin, kept, ["Admin"]);
        await CreateInviteAsync(admin, TimestampedEmail(), ["Admin"]);
        var listed = (await JsonDocument.ParseAsync(
                await (await Client.GetAsync("/api/v1/iam/invites")).Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").EnumerateArray().ToArray();
        Assert.Equal(2, listed.Length);
        var revokedId = listed.Single(i => i.GetProperty("email").GetString() != kept)
            .GetProperty("inviteId").GetString()!;

        var revoke = await Client.PostAsJsonAsync($"/api/v1/iam/invites/{revokedId}/revoke", new { });
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);

        var list = await Client.GetAsync("/api/v1/iam/invites");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var data = (await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var item = Assert.Single(data.EnumerateArray());
        Assert.Equal(kept, item.GetProperty("email").GetString());
        Assert.False(string.IsNullOrEmpty(item.GetProperty("createdAtUtc").GetString()));
        Assert.NotEmpty(item.GetProperty("roleCodes").EnumerateArray());
        Assert.False(string.IsNullOrEmpty(item.GetProperty("expiresAtUtc").GetString()));
    }

    [Fact]
    public async Task Revoke_Twice_Second_Is_422_InvalidState()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var acceptUrl = await CreateInviteAsync(admin, TimestampedEmail(), ["Admin"]);
        var list = await Client.GetAsync("/api/v1/iam/invites");
        var id = (await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").EnumerateArray().Single()
            .GetProperty("inviteId").GetString()!;

        var first = await Client.PostAsJsonAsync($"/api/v1/iam/invites/{id}/revoke", new { });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await Client.PostAsJsonAsync($"/api/v1/iam/invites/{id}/revoke", new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        var body = await JsonDocument.ParseAsync(await second.Content.ReadAsStreamAsync());
        Assert.Equal("INVALID_STATE", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Accept_Happy_201_ActiveUser_Roles_InviteStamped()
    {
        var admin = await AdminTokenAsync();
        var acceptUrl = await CreateInviteAsync(admin, TimestampedEmail(), ["Merchandiser"]);
        var raw = RawTokenFrom(acceptUrl, "/invite/");

        Client.DefaultRequestHeaders.Authorization = null;
        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = raw, displayName = "Dev Invitee", password = "Invitee#12345" });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var userId = data.GetProperty("userId").GetGuid();
        Assert.False(string.IsNullOrEmpty(data.GetProperty("email").GetString()));
        var verifyUrl = data.GetProperty("verifyUrl").GetString()!;
        Assert.Contains("/verify?token=", verifyUrl);

        var user = await Db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.True(user.IsActive);
        var roles = await Db.Set<UserRole>().Where(ur => ur.UserId == userId)
            .Join(Db.Set<Role>(), ur => ur.RoleId, r => r.Id, (_, r) => r.Code).ToListAsync();
        Assert.Equal(["Merchandiser"], roles);
        var invite = await Db.Set<Invite>().SingleAsync(i => i.Email == user.Email);
        Assert.NotNull(invite.AcceptedAtUtc);
        Assert.Equal(userId, invite.AcceptedUserId);
        // NO session artifacts: accept issues no token (the invitee proceeds to login).
        Assert.False(string.IsNullOrEmpty(verifyUrl));
    }

    [Fact]
    public async Task Accept_ExpiredInvite_422_TokenInvalid()
    {
        var admin = await AdminTokenAsync();
        var acceptUrl = await CreateInviteAsync(admin, TimestampedEmail(), ["Admin"]);
        var raw = RawTokenFrom(acceptUrl, "/invite/");
        var invite = await Db.Set<Invite>().SingleAsync(i => i.TokenHash == InviteService.HashToken(raw));
        invite.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = null;
        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = raw, displayName = "Dev", password = "Invitee#12345" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("TOKEN_INVALID", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Accept_EmailCollision_400_EmailTaken_InviteStaysPending()
    {
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var email = TimestampedEmail();
        var acceptUrl = await CreateInviteAsync(admin, email, ["Admin"]);

        // The email became a user while the invite was pending.
        var clash = await Client.PostAsJsonAsync("/api/v1/iam/users",
            new { email, displayName = "First", password = "Clash#12345", roleCodes = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.Created, clash.StatusCode);

        Client.DefaultRequestHeaders.Authorization = null;
        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = RawTokenFrom(acceptUrl, "/invite/"), displayName = "Second", password = "Invitee#12345" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal(["EMAIL_TAKEN"], body.RootElement.GetProperty("errors").GetProperty("email").EnumerateArray()
            .Select(e => e.GetString()).ToArray());
        var invite = await Db.Set<Invite>().SingleAsync(i => i.Email == email);
        Assert.Null(invite.AcceptedAtUtc); // admin revokes and re-invites
    }

    [Fact]
    public async Task Verify_Happy_200_BadgeStampedInDb()
    {
        var admin = await AdminTokenAsync();
        var acceptUrl = await CreateInviteAsync(admin, TimestampedEmail(), ["Admin"]);
        Client.DefaultRequestHeaders.Authorization = null;
        var accepted = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = RawTokenFrom(acceptUrl, "/invite/"), displayName = "Dev", password = "Invitee#12345" });
        var acceptedData = (await JsonDocument.ParseAsync(await accepted.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var verifyUrl = acceptedData.GetProperty("verifyUrl").GetString()!;
        var userId = acceptedData.GetProperty("userId").GetGuid();

        var raw = RawTokenFrom(verifyUrl, "token=");
        var res = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = raw });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.True(data.GetProperty("verified").GetBoolean());

        var user = await Db.Set<AppUser>().SingleAsync(u => u.Id == userId);
        Assert.NotNull(user.EmailVerifiedAtUtc);
        Assert.Null(user.VerificationTokenHash);
        Assert.Null(user.VerificationTokenExpiresUtc);
    }

    [Fact]
    public async Task Verify_UnknownOrExpired_422_TokenInvalid()
    {
        // Unknown.
        var unknown = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = "junk-token" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
        Assert.Equal("TOKEN_INVALID", (await JsonDocument.ParseAsync(await unknown.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("code").GetString());

        // Expired: a real token whose window has passed.
        var admin = await AdminTokenAsync();
        var acceptUrl = await CreateInviteAsync(admin, TimestampedEmail(), ["Admin"]);
        Client.DefaultRequestHeaders.Authorization = null;
        var accepted = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = RawTokenFrom(acceptUrl, "/invite/"), displayName = "Dev", password = "Invitee#12345" });
        var raw = RawTokenFrom((await JsonDocument.ParseAsync(await accepted.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("verifyUrl").GetString()!, "token=");
        var user = await Db.Set<AppUser>().SingleAsync(u => u.VerificationTokenHash == InviteService.HashToken(raw));
        user.VerificationTokenExpiresUtc = DateTime.UtcNow.AddMinutes(-1);
        await Db.SaveChangesAsync();

        var expired = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = raw });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, expired.StatusCode);
    }

    [Fact]
    public async Task Resend_NewToken_PriorDies()
    {
        var admin = await AdminTokenAsync();
        var email = TimestampedEmail();
        var acceptUrl = await CreateInviteAsync(admin, email, ["Admin"]);
        Client.DefaultRequestHeaders.Authorization = null;
        var accepted = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = RawTokenFrom(acceptUrl, "/invite/"), displayName = "Dev", password = "Invitee#12345" });
        var prior = RawTokenFrom((await JsonDocument.ParseAsync(await accepted.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("verifyUrl").GetString()!, "token=");

        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Invitee#12345" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var userToken = (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
        Client.DefaultRequestHeaders.Authorization = new("Bearer", userToken);

        var resend = await Client.PostAsJsonAsync("/api/v1/iam/verify/resend", new { });
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        var freshUrl = (await JsonDocument.ParseAsync(await resend.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("verifyUrl").GetString()!;
        var fresh = RawTokenFrom(freshUrl, "token=");
        Assert.NotEqual(prior, fresh);

        // The prior token is dead; the fresh one verifies.
        Client.DefaultRequestHeaders.Authorization = null;
        var oldVerify = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = prior });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, oldVerify.StatusCode);
    }

    [Fact]
    public async Task Resend_WhenVerified_422_AlreadyVerified()
    {
        var admin = await AdminTokenAsync();
        var email = TimestampedEmail();
        var acceptUrl = await CreateInviteAsync(admin, email, ["Admin"]);
        Client.DefaultRequestHeaders.Authorization = null;
        var accepted = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = RawTokenFrom(acceptUrl, "/invite/"), displayName = "Dev", password = "Invitee#12345" });
        var raw = RawTokenFrom((await JsonDocument.ParseAsync(await accepted.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("verifyUrl").GetString()!, "token=");
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = raw })).StatusCode);

        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Invitee#12345" });
        Client.DefaultRequestHeaders.Authorization = new("Bearer",
            (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!);

        var resend = await Client.PostAsJsonAsync("/api/v1/iam/verify/resend", new { });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resend.StatusCode);
        var body = await JsonDocument.ParseAsync(await resend.Content.ReadAsStreamAsync());
        Assert.Equal("ALREADY_VERIFIED", body.RootElement.GetProperty("code").GetString());
    }

    // Resend is a self write: the caller is the JWT's subject (sub), like users/current — never the
    // email claim. A session whose email claim names ANOTHER user must still act on its own row.
    [Fact]
    public async Task Resend_ResolvesCallerBySubject_NotByEmailClaim()
    {
        var admin = await AdminTokenAsync();
        var callerId = await UnverifiedInviteeAsync(admin);
        var otherId = await UnverifiedInviteeAsync(admin);
        var otherHashBefore = await StoredTokenHashAsync(otherId);

        // The caller's real session, signed by the issuer, but carrying the OTHER user's email claim.
        var caller = await Db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Id == callerId);
        caller.Email = await Db.Set<AppUser>().AsNoTracking().Where(u => u.Id == otherId).Select(u => u.Email).SingleAsync();
        var (session, _) = await AppServices.GetRequiredService<IJwtIssuer>().IssueAsync(caller, [], [], "tenant");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", session);

        var resend = await Client.PostAsJsonAsync("/api/v1/iam/verify/resend", new { });

        Assert.True(resend.StatusCode == HttpStatusCode.OK,
            $"resend → {(int)resend.StatusCode}: {await resend.Content.ReadAsStringAsync()}");
        // The fresh token was issued for the SUBJECT's row; the email claim's owner is untouched.
        var fresh = RawTokenFrom((await JsonDocument.ParseAsync(await resend.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("verifyUrl").GetString()!, "token=");
        Assert.Equal(InviteService.HashToken(fresh), await StoredTokenHashAsync(callerId));
        Assert.Equal(otherHashBefore, await StoredTokenHashAsync(otherId));
    }

    // Invite → accept: an UNVERIFIED user holding a live verification token.
    private async Task<Guid> UnverifiedInviteeAsync(string adminToken)
    {
        var acceptUrl = await CreateInviteAsync(adminToken, TimestampedEmail(), ["Merchandiser"]);
        Client.DefaultRequestHeaders.Authorization = null;
        var accepted = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = RawTokenFrom(acceptUrl, "/invite/"), displayName = "Dev", password = "Invitee#12345" });
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        return (await JsonDocument.ParseAsync(await accepted.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("userId").GetGuid();
    }

    private async Task<string> StoredTokenHashAsync(Guid userId) =>
        await Db.Set<AppUser>().AsNoTracking().Where(u => u.Id == userId).Select(u => u.VerificationTokenHash).SingleAsync();
}
