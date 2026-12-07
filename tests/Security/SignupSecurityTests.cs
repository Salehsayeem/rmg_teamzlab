using System.Net;
using System.Text.Json;
using Rmg.IntegrationTests;

namespace Rmg.SecurityTests;

// Signup anonymity (plan 2026-12-01-onboarding-provisioning, Task 3 step 5): the endpoint is
// anonymous BY DESIGN — TenantResolutionMiddleware passes unauthenticated requests through and
// [AllowAnonymous] overrides OrgController's class-level [Authorize] (the /auth/login precedent).
public class SignupSecurityTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"owner-{DateTime.UtcNow.Ticks}@acme.test";

    // NOT 401 is the contract: an unauthenticated POST must reach the endpoint and provision (200).
    [Fact]
    public async Task Signup_WithoutAuth_Provisions_And_Returns_Token()
    {
        var res = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = "Sec Probe Corp", email = TimestampedEmail(), password = "Admin#12345" });

        Assert.NotEqual(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("data").GetProperty("accessToken").GetString()));
    }

    // Garbage body is a shape failure, not an auth failure: [AllowAnonymous] lets it reach model
    // binding, which answers 400 — any 4xx works, a 401 would mean the anonymity broke.
    [Fact]
    public async Task Signup_EmptyBody_Returns_4xx_Not_401()
    {
        var res = await Client.PostAsync("/api/v1/org/tenants/signup",
            new StringContent("", System.Text.Encoding.UTF8, "application/json"));

        Assert.True((int)res.StatusCode is >= 400 and < 500, $"expected 4xx, got {(int)res.StatusCode}");
        Assert.NotEqual(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
