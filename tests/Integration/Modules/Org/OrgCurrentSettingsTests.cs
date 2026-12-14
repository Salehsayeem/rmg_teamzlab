using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;

namespace Rmg.IntegrationTests.Modules.Org;

// T6 riders (spec 2026-12-08-admin-invites-verification + ledger rulings 5R-a / Task-2 signup gap):
// GET /api/v1/org/tenants/current — org.settings.manage prefill read (a settings editor that
// force-writes all three fields without reading them can silently reset maker-checker); signup
// LoginResult gains the one-time verifyUrl the web banner renders.
public class OrgCurrentSettingsTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"owner-{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}@acme.test";

    private async Task<string> SignupAdminAsync(string tenantName)
    {
        var email = TimestampedEmail();
        var signup = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName, email, password = "Admin#12345" });
        Assert.Equal(HttpStatusCode.OK, signup.StatusCode);
        return (await JsonDocument.ParseAsync(await signup.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    [Fact]
    public async Task Get_Happy_200_MirrorsStoredSettings()
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer",
            await SignupAdminAsync($"Current Tenant {Guid.NewGuid():N}"));

        // Fresh tenant: en, maker-checker off (signup defaults) — the read must show THEM, not guesses.
        var res = await Client.GetAsync("/api/v1/org/tenants/current");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.False(data.GetProperty("code").GetString() is null or "");
        Assert.False(data.GetProperty("name").GetString() is null or "");
        Assert.Equal("en", data.GetProperty("defaultLocale").GetString());
        Assert.False(data.GetProperty("requireMakerChecker").GetBoolean());
    }

    [Fact]
    public async Task Get_AfterPut_200_ReturnsSavedValues()
    {
        var token = await SignupAdminAsync($"Current Tenant {Guid.NewGuid():N}");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        await Client.PutAsJsonAsync("/api/v1/org/tenants/current",
            new { name = "Renamed Ltd.", defaultLocale = "bn", requireMakerChecker = true });

        var res = await Client.GetAsync("/api/v1/org/tenants/current");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Renamed Ltd.", data.GetProperty("name").GetString());
        Assert.Equal("bn", data.GetProperty("defaultLocale").GetString());
        Assert.True(data.GetProperty("requireMakerChecker").GetBoolean());
    }

    [Fact]
    public async Task Get_Merchandiser_403_PermissionDenied()
    {
        await Seeder.SeedAsync(Db);
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "merchandiser@tzl.demo", password = GuardTestSeed.Password });
        Client.DefaultRequestHeaders.Authorization = new("Bearer",
            (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString());

        var res = await Client.GetAsync("/api/v1/org/tenants/current");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Get_Unauthenticated_401()
    {
        var res = await Client.GetAsync("/api/v1/org/tenants/current");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Signup_ResponseCarriesOneTimeVerifyUrl_ThatVerifies()
    {
        var email = TimestampedEmail();
        var signup = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = $"Verify Tenant {Guid.NewGuid():N}", email, password = "Admin#12345" });

        Assert.Equal(HttpStatusCode.OK, signup.StatusCode);
        var data = (await JsonDocument.ParseAsync(await signup.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var verifyUrl = data.GetProperty("verifyUrl").GetString();
        Assert.Contains("/verify?token=", verifyUrl);

        // The link is real: confirming it stamps the fresh admin's badge exactly once.
        var token = verifyUrl!.Split("token=")[1];
        var admin = await Db.Set<AppUser>().SingleAsync(u => u.Email == email);
        Assert.NotNull(admin.VerificationTokenHash); // signup issued the token server-side too
        var verify = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token });
        Assert.Equal(HttpStatusCode.OK, verify.StatusCode);
        Assert.True((await JsonDocument.ParseAsync(await verify.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("verified").GetBoolean());
        var verified = await Db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Email == email); // fresh row: the tracked instance predates the verify commit
        Assert.NotNull(verified.EmailVerifiedAtUtc);
        Assert.Null(verified.VerificationTokenHash);
    }
}
