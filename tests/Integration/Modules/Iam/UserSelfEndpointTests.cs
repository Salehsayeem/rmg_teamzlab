using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Rmg.IntegrationTests.Modules.Iam;

// GET /iam/users/current (5R-b rider): self-read for the JWT's caller — any authenticated user, NO
// permission gate (class-level [Authorize] only, same posture as verify/resend). Identity comes from
// the tenant context claims, never from a request parameter, so the response is always the caller's
// own row; the summary shape is {id, email, displayName, emailVerified, roles[]}.
public class UserSelfEndpointTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"self-{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}@acme.test";

    private async Task<string> AdminTokenAsync(string email)
    {
        var signup = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = $"Self Tenant {Guid.NewGuid():N}", email, password = "Admin#12345" });
        Assert.Equal(HttpStatusCode.OK, signup.StatusCode);
        return (await JsonDocument.ParseAsync(await signup.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    // Invite → accept → login: a non-admin user whose role (Merchandiser) carries no iam.* perms.
    private async Task<string> InviteeTokenAsync(string adminToken, string email)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", adminToken);
        var invite = await Client.PostAsJsonAsync("/api/v1/iam/invites", new { email, roleCodes = new[] { "Merchandiser" } });
        Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
        var raw = (await JsonDocument.ParseAsync(await invite.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("acceptUrl").GetString()!
            .Split("/invite/")[1];

        Client.DefaultRequestHeaders.Authorization = null;
        var accept = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = raw, displayName = "Self Invitee", password = "Invitee#12345" });
        Assert.Equal(HttpStatusCode.Created, accept.StatusCode);

        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Invitee#12345" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task Self_Admin_200_OwnRow_EmailVerifiedFalse()
    {
        var email = TimestampedEmail();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", await AdminTokenAsync(email));

        var res = await Client.GetAsync("/api/v1/iam/users/current");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal(email, data.GetProperty("email").GetString());
        Assert.False(data.GetProperty("id").GetString() is null or "");
        Assert.False(data.GetProperty("displayName").GetString() is null or "");
        Assert.False(data.GetProperty("emailVerified").GetBoolean()); // before any verification
        Assert.NotEmpty(data.GetProperty("roles").EnumerateArray());  // the signup owner admin role
    }

    [Fact]
    public async Task Self_MerchandiserWithoutPerm_200_NoPermGate()
    {
        var admin = await AdminTokenAsync(TimestampedEmail());
        var inviteeEmail = TimestampedEmail();
        var invitee = await InviteeTokenAsync(admin, inviteeEmail);
        Client.DefaultRequestHeaders.Authorization = new("Bearer", invitee);

        var res = await Client.GetAsync("/api/v1/iam/users/current");

        // Merchandiser carries no iam.* permission — 200 proves the endpoint is not perm-gated.
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal(inviteeEmail, data.GetProperty("email").GetString()); // the INVITEE's row, not the admin's
        Assert.False(data.GetProperty("emailVerified").GetBoolean());
        Assert.Equal(["Merchandiser"], data.GetProperty("roles").EnumerateArray()
            .Select(r => r.GetString()).ToArray());
    }

    [Fact]
    public async Task Self_Unauthenticated_401()
    {
        Client.DefaultRequestHeaders.Authorization = null;

        var res = await Client.GetAsync("/api/v1/iam/users/current");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
