using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests;

// Plan 2026-12-01-onboarding-provisioning Task 4: the same email may exist in several tenants
// (composite (tenant_id, email) unique index). Login must verify the password across ALL candidates
// BEFORE tenant names are revealed, and ambiguity is a 200 data envelope — never an error path.
public class LoginDisambiguationTests : IntegrationTestBase
{
    private const string Email = "admin@tzl.demo"; // seeded into TZL; a second user with this email lands in TNB

    private static string Password =>
        Environment.GetEnvironmentVariable("Seed__AdminPassword") ?? Seeder.DefaultAdminPassword;

    private async Task SeedTwoTenantsAsync()
    {
        await Seeder.SeedAsync(Db); // TZL + admin@tzl.demo with the full catalogue

        var now = DateTime.UtcNow;
        var tenantB = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Tenant B Ltd.",
            Code = "TNB",
            DefaultLocale = "en",
            RequireMakerChecker = false,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = "test",
        };
        var roleB = new Role { Id = Guid.NewGuid(), TenantId = tenantB.Id, Code = "Admin", Revision = 1, CreatedAtUtc = now, CreatedBy = "test" };
        var adminB = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantB.Id,
            Email = Email,
            DisplayName = "Admin B",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = "test",
        };
        adminB.PasswordHash = new PasswordHasher<AppUser>().HashPassword(adminB, Password);
        Db.AddRange(tenantB, roleB, adminB, new UserRole { TenantId = tenantB.Id, UserId = adminB.Id, RoleId = roleB.Id });
        await Db.SaveChangesAsync();
    }

    [Fact]
    public async Task Ambiguous_Email_Correct_Password_Lists_Verified_Tenants()
    {
        await SeedTwoTenantsAsync();

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync())).RootElement.GetProperty("data");
        Assert.Equal("ambiguous", data.GetProperty("status").GetString());
        Assert.False(data.TryGetProperty("accessToken", out _), "an ambiguity answer must not carry a token");
        var options = data.GetProperty("tenantOptions").EnumerateArray().ToList();
        Assert.Equal(2, options.Count);
        Assert.Contains(options, o => o.GetProperty("tenantName").GetString() == "Tenant B Ltd.");
        Assert.Equal(2, options.Select(o => o.GetProperty("tenantId").GetString()).Distinct().Count());
    }

    [Fact]
    public async Task Ambiguous_Email_WrongPassword_401_Without_Tenant_Leak()
    {
        await SeedTwoTenantsAsync();

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email = Email, password = "not-the-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Equal("INVALID_CREDENTIALS", JsonDocument.Parse(raw).RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain("tenantOptions", raw);
        Assert.DoesNotContain("Tenant B", raw);
    }

    [Fact]
    public async Task Ambiguous_Email_With_TenantId_Logs_Into_That_Tenant()
    {
        await SeedTwoTenantsAsync();
        var tenantBId = await Db.Set<Tenant>().Where(t => t.Code == "TNB").Select(t => t.Id).SingleAsync();

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = Email, password = Password, tenantId = tenantBId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginEnvelope>();
        Assert.False(string.IsNullOrWhiteSpace(body!.Data.AccessToken));
        Client.DefaultRequestHeaders.Authorization = new("Bearer", body.Data.AccessToken);

        var probe = await Client.GetAsync("/authz/probe/tenant");
        Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
        var json = await JsonDocument.ParseAsync(await probe.Content.ReadAsStreamAsync());
        Assert.Equal(tenantBId.ToString(), json.RootElement.GetProperty("data").GetProperty("tenantId").GetString());
    }

    private sealed record LoginEnvelope(LoginData Data);
    private sealed record LoginData(string AccessToken, int ExpiresInSeconds, LoginUserInfo User);
    private sealed record LoginUserInfo(Guid Id, string DisplayName);
}
