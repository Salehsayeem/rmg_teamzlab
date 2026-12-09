using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests;

// Public signup endpoint (plan 2026-12-01-onboarding-provisioning, Task 3): one POST provisions
// tenant + pilot role catalogue + admin user and returns a session token. Anonymous BY DESIGN —
// TenantResolutionMiddleware passes unauthenticated requests through and the endpoint overrides
// OrgController's class-level [Authorize]. Email uniqueness stays per-tenant: the same email may
// sign up for several workspaces (composite (tenant_id, email) unique index).
public class ProvisioningEndpointTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"owner-{DateTime.UtcNow.Ticks}@acme.test";

    [Fact]
    public async Task Signup_Provisions_Tenant_Roles_Admin_And_Returns_Token()
    {
        var email = TimestampedEmail();
        var res = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = "Acme Corp", email, password = "Admin#12345" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        var token = body.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
        Assert.False(string.IsNullOrEmpty(token));

        var tenant = await Db.Set<Tenant>().IgnoreQueryFilters().SingleAsync(t => t.Name == "Acme Corp");
        Assert.Equal("acme-corp", tenant.Code);
        Assert.Equal(3, await Db.Set<Role>().IgnoreQueryFilters().CountAsync(r => r.TenantId == tenant.Id));
        var admin = await Db.Set<AppUser>().IgnoreQueryFilters().SingleAsync(u => u.Email == email);
        var perms = await Db.Set<UserRole>().IgnoreQueryFilters().Where(ur => ur.UserId == admin.Id)
            .Join(Db.Set<RolePermission>(), ur => ur.RoleId, rp => rp.RoleId, (_, rp) => rp.PermissionCode)
            .Distinct()
            .ToListAsync();
        Assert.Equal(39, perms.Count);
    }

    [Fact]
    public async Task Signup_Same_Name_Twice_Gets_Distinct_Codes()
    {
        var first = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = "Dup Test", email = TimestampedEmail(), password = "Admin#12345" });
        var second = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = "Dup Test", email = TimestampedEmail(), password = "Admin#12345" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var codes = await Db.Set<Tenant>().IgnoreQueryFilters().Where(t => t.Name == "Dup Test")
            .Select(t => t.Code).ToListAsync();
        Assert.Equal(2, codes.Count);
        Assert.Equal(codes.Distinct().Count(), codes.Count);
    }

    [Fact]
    public async Task Signup_Short_Password_Returns_Field_Error()
    {
        var res = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName = "Acme Corp", email = TimestampedEmail(), password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("VALIDATION_FAILED", body.RootElement.GetProperty("code").GetString());
        Assert.True(body.RootElement.TryGetProperty("errors", out var errors) &&
                    errors.TryGetProperty("password", out _));
    }
}
