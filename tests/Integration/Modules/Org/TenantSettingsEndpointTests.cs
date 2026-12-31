using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests.Modules.Org;

// Tenant settings update (spec 2026-12-08-admin-invites-verification): PUT /api/v1/org/tenants/current
// behind the wave's only new catalogue code org.settings.manage (Admin-only via AllCodes — the
// merchandiser-graded user fails the gate). House truth: field errors are 400 VALIDATION_FAILED.
public class TenantSettingsEndpointTests : IntegrationTestBase
{
    private static string TimestampedEmail() => $"owner-{DateTime.UtcNow.Ticks}-{Guid.NewGuid():N}@acme.test";

    // Signup mints the tenant admin's session in one call (full catalogue incl. org.settings.manage).
    private async Task<(string Token, Guid TenantId, Guid AdminUserId)> SignupAdminAsync(string tenantName)
    {
        var email = TimestampedEmail();
        var signup = await Client.PostAsJsonAsync("/api/v1/org/tenants/signup",
            new { tenantName, email, password = "Admin#12345" });
        Assert.Equal(HttpStatusCode.OK, signup.StatusCode);
        var token = (await JsonDocument.ParseAsync(await signup.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
        var tenant = await Db.Set<Tenant>().SingleAsync(t => t.Name == tenantName);
        var admin = await Db.Set<AppUser>().SingleAsync(u => u.Email == email);
        return (token, tenant.Id, admin.Id);
    }

    [Fact]
    public async Task Put_Happy_200_FieldsChanged_Touch_AuditOutbox_CodeImmutable()
    {
        var tenantName = $"Settings Tenant {Guid.NewGuid():N}";
        var (token, tenantId, adminId) = await SignupAdminAsync(tenantName);
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var before = await Db.Set<Tenant>().SingleAsync(t => t.Id == tenantId);

        var res = await Client.PutAsJsonAsync("/api/v1/org/tenants/current",
            new { name = "Acme Textiles Ltd.", defaultLocale = "bn", requireMakerChecker = true });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Acme Textiles Ltd.", data.GetProperty("name").GetString());
        Assert.Equal("bn", data.GetProperty("defaultLocale").GetString());
        Assert.True(data.GetProperty("requireMakerChecker").GetBoolean());
        Assert.Equal(before.Code, data.GetProperty("code").GetString()); // code is identity, not updatable

        // Touch evidence on the row: revision bump + updated stamps with the actor.
        var tenant = await Db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == tenantId); // fresh row: a tracked re-query identity-resolves onto `before` and mutates it
        Assert.Equal(before.Revision + 1, tenant.Revision); // Touch = exactly one bump over signup's row
        Assert.NotNull(tenant.UpdatedAtUtc);
        Assert.Equal(adminId.ToString(), tenant.UpdatedBy);

        // The audit + outbox pair commits with the tenant row (one SaveChanges — R-1).
        var auditRow = await Db.Set<AuditEvent>().SingleAsync(a => a.Command == "org.tenant.settings.updated");
        Assert.Equal(tenantId.ToString(), auditRow.EntityId);
        Assert.Contains("before", auditRow.ChangedFields);
        Assert.Contains("Acme Textiles Ltd.", auditRow.ChangedFields);
        var outboxRow = await Db.Set<OutboxMessage>().SingleAsync(o => o.EventType == "org.tenant.settings.changed.v1");
        Assert.Equal(tenantId, outboxRow.AggregateId);
        Assert.Equal(tenantId, outboxRow.TenantId);
        Assert.Contains("Acme Textiles Ltd.", outboxRow.Payload);
    }

    [Fact]
    public async Task Put_JunkLocale_400_FieldError_RowUnchanged()
    {
        var (token, tenantId, _) = await SignupAdminAsync($"Settings Tenant {Guid.NewGuid():N}");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var before = await Db.Set<Tenant>().SingleAsync(t => t.Id == tenantId);

        var res = await Client.PutAsJsonAsync("/api/v1/org/tenants/current",
            new { name = "Acme Textiles Ltd.", defaultLocale = "fr", requireMakerChecker = false });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("VALIDATION_FAILED", body.RootElement.GetProperty("code").GetString());
        Assert.True(body.RootElement.TryGetProperty("errors", out var errors) &&
                    errors.TryGetProperty("defaultLocale", out _));
        var tenant = await Db.Set<Tenant>().SingleAsync(t => t.Id == tenantId);
        Assert.Equal(before.Revision, tenant.Revision); // nothing staged
        Assert.Equal(before.Name, tenant.Name);
        Assert.Null(tenant.UpdatedAtUtc);
    }

    // requireMakerChecker omitted is NOT "false": an omitted field silently turning maker-checker off
    // would disable a control the tenant never chose to relax. It is a field error, and nothing is staged.
    [Fact]
    public async Task Put_OmittedRequireMakerChecker_400_FieldError_RowUnchanged()
    {
        var (token, tenantId, _) = await SignupAdminAsync($"Settings Tenant {Guid.NewGuid():N}");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        await Client.PutAsJsonAsync("/api/v1/org/tenants/current",
            new { name = "Acme Textiles Ltd.", defaultLocale = "bn", requireMakerChecker = true }); // the control is ON
        var before = await Db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == tenantId);
        Assert.True(before.RequireMakerChecker);

        var res = await Client.PutAsJsonAsync("/api/v1/org/tenants/current",
            new { name = "Renamed Without The Flag", defaultLocale = "en" }); // field omitted

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync());
        Assert.Equal("VALIDATION_FAILED", body.RootElement.GetProperty("code").GetString());
        Assert.True(body.RootElement.TryGetProperty("errors", out var errors) &&
                    errors.TryGetProperty("requireMakerChecker", out _));
        var after = await Db.Set<Tenant>().AsNoTracking().SingleAsync(t => t.Id == tenantId); // fresh rows: a tracked re-query identity-resolves onto `before`
        Assert.True(after.RequireMakerChecker); // still ON
        Assert.Equal(before.Name, after.Name);
        Assert.Equal(before.Revision, after.Revision);
    }

    [Fact]
    public async Task Put_Merchandiser_Graded_User_403_PermissionDenied()
    {
        // The pilot seed's merchandiser holds the Merchandiser grant set — org.settings.manage is
        // Admin-only, so it is not in the set.
        await Seeder.SeedAsync(Db);
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "merchandiser@tzl.demo", password = GuardTestSeed.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Client.DefaultRequestHeaders.Authorization = new("Bearer",
            (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString());

        var res = await Client.PutAsJsonAsync("/api/v1/org/tenants/current",
            new { name = "Hijack", defaultLocale = "en", requireMakerChecker = false });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("PERMISSION_DENIED", (await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("code").GetString());
    }
}
