using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rmg.IntegrationTests;

namespace Rmg.SecurityTests;

// Invite accept + email verification are anonymous BY DESIGN (spec 2026-12-08, signup precedent):
// TenantResolutionMiddleware passes unauthenticated requests through and [AllowAnonymous] overrides
// IamController's class-level [Authorize]. NOT-401 is the anonymity contract; unknown tokens answer
// the uniform 422 TOKEN_INVALID (no oracle). The gated invite list stays 401 without a token.
public class InviteSecurityTests : IntegrationTestBase
{
    // An unknown token must reach the endpoint and draw the business rule — a 401 would mean the
    // anonymity broke; a 404 would mean the route is missing.
    [Fact]
    public async Task Accept_UnknownToken_WithoutAuth_Answers_TokenInvalid()
    {
        var res = await Client.PostAsJsonAsync("/api/v1/iam/invites/accept",
            new { token = "not-a-real-token", displayName = "Dev", password = "Invitee#12345" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("TOKEN_INVALID", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Verify_UnknownToken_WithoutAuth_Answers_TokenInvalid()
    {
        var res = await Client.PostAsJsonAsync("/api/v1/iam/verify", new { token = "not-a-real-token" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("TOKEN_INVALID", body.RootElement.GetProperty("code").GetString());
    }

    // Garbage bodies are shape failures, not auth failures: any 4xx works, a 401 would mean the
    // anonymity broke (SignupSecurityTests precedent).
    [Theory]
    [InlineData("/api/v1/iam/invites/accept")]
    [InlineData("/api/v1/iam/verify")]
    public async Task Junk_Body_Returns_4xx_Not_401(string path)
    {
        var res = await Client.PostAsync(path,
            new StringContent("", System.Text.Encoding.UTF8, "application/json"));

        Assert.True((int)res.StatusCode is >= 400 and < 500, $"expected 4xx, got {(int)res.StatusCode}");
        Assert.NotEqual(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task InviteList_WithoutAuth_Is_401()
    {
        var res = await Client.GetAsync("/api/v1/iam/invites");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("UNAUTHENTICATED", body.RootElement.GetProperty("code").GetString());
    }
}
