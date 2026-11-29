using System.Text;
using System.Text.Json;
using Rmg.BuildingBlocks.Auth;
using Rmg.Modules.Identity.Domain;

namespace Rmg.UnitTests;

// The account page reads identity (email/roles/tenant) straight from the JWT
// payload (unverified decode — the API re-checks authorization per request),
// so the issuer must embed those claims alongside name/perm.
public class JwtIssuerTests
{
    private static JsonElement PayloadOf(string token)
    {
        var segment = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        var padded = segment.PadRight(segment.Length + (4 - segment.Length % 4) % 4, '=');
        return JsonSerializer.Deserialize<JsonElement>(Encoding.UTF8.GetString(Convert.FromBase64String(padded)));
    }

    [Fact]
    public async Task Payload_Carries_Email_Roles_And_Tenant_Claims()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "u@tzl.demo",
            DisplayName = "U",
            IsActive = true,
        };

        var (token, _) = await new JwtIssuer("dev-only-secret-key-change-me-32chars-min!")
            .IssueAsync(user, ["pdm.material.read"], ["Admin"], "TeamzLab Demo Ltd.");

        var payload = PayloadOf(token);
        Assert.Equal("u@tzl.demo", payload.GetProperty("email").GetString());
        Assert.Equal("Admin", payload.GetProperty("roles").EnumerateArray().Single().GetString());
        Assert.Equal("TeamzLab Demo Ltd.", payload.GetProperty("tenant").GetString());
    }

    [Fact]
    public async Task Existing_Claims_Are_Untouched()
    {
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Email = "u@tzl.demo",
            DisplayName = "U",
            IsActive = true,
        };

        var (token, _) = await new JwtIssuer("dev-only-secret-key-change-me-32chars-min!")
            .IssueAsync(user, ["pdm.material.read"], ["Admin"], "TeamzLab Demo Ltd.");

        var payload = PayloadOf(token);
        Assert.Equal(user.Id.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal(user.TenantId.ToString(), payload.GetProperty("tid").GetString());
        Assert.Equal("U", payload.GetProperty("name").GetString());
        Assert.Equal("pdm.material.read", payload.GetProperty("perm").EnumerateArray().Single().GetString());
    }
}
