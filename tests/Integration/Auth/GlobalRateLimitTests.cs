using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Rmg.Database;

namespace Rmg.IntegrationTests.Auth;

// Wave 3 item 3: the global rate-limit bucket replaces the per-endpoint "login" policy —
// every endpoint is limited, partitioned by principal (anonymous → per-IP fixed window,
// authenticated → per-user token bucket). The anonymous login path is pinned by
// AuthTests.Login_RateLimited_TenPerMinutePerIp; this class pins the authenticated partition
// (limits shrunk via config so the bucket trips in three requests, not three hundred).
public class GlobalRateLimitTests : IntegrationTestBase
{
    private static string AdminPassword =>
        Environment.GetEnvironmentVariable("Seed__AdminPassword") ?? Seeder.DefaultAdminPassword;

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder b)
    {
        b.UseSetting("RateLimiting:AuthenticatedTokenLimit", "3");
        b.UseSetting("RateLimiting:AuthenticatedTokensPerMinute", "3");
    }

    [Fact]
    public async Task AuthenticatedRequests_TripTokenBucket_AtConfiguredLimit()
    {
        await Seeder.SeedAsync(Db);
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "admin@tzl.demo", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data")
            .GetProperty("accessToken").GetString();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        // Bucket of 3: three requests drain it; the fourth is refused before the endpoint runs.
        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync("/api/v1/iam/roles")).StatusCode);

        var rejected = await Client.GetAsync("/api/v1/iam/roles");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RATE_LIMITED", problem.GetProperty("code").GetString());
    }
}
