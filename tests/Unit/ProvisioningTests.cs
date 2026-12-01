using Microsoft.AspNetCore.Identity;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Application;
using Rmg.Modules.Organization.Domain;

namespace Rmg.UnitTests;

// ProvisioningService: signup-time tenant creation — validation, slug generation,
// and the single atomic store call that carries tenant + roles + admin.
public class ProvisioningTests
{
    private class FakeStore : IOrganizationProvisioningStore
    {
        public HashSet<string> ExistingSlugs = [];
        public int AddCalls;
        public (Tenant Tenant, IReadOnlyList<Role> Roles, IReadOnlyList<RolePermission> Grants, AppUser Admin, UserRole AdminLink)? Last;

        public Task<bool> TenantSlugExistsAsync(string slug, CancellationToken ct = default) =>
            Task.FromResult(ExistingSlugs.Contains(slug));

        public Task AddProvisionedTenantAsync(Tenant tenant, IReadOnlyList<Role> roles, IReadOnlyList<RolePermission> grants, AppUser admin, UserRole adminLink, CancellationToken ct = default)
        {
            AddCalls++;
            Last = (tenant, roles, grants, admin, adminLink);
            return Task.CompletedTask;
        }
    }

    private static SignupRequest Valid() => new("Acme Corp", "owner@acme.test", "Admin#12345");

    [Theory]
    [InlineData("Acme Corp", "acme-corp")]
    [InlineData("ব্লু মল", "workspace")]
    [InlineData("  Trim  ", "trim")]
    public void Slugify_Handles_Latin_Bangla_And_Padding(string name, string expected)
    {
        Assert.Equal(expected, ProvisioningService.Slugify(name));
    }

    [Fact]
    public async Task Slugify_Appends_Suffix_On_Collision()
    {
        var store = new FakeStore { ExistingSlugs = ["acme-corp", "acme-corp-2"] };
        var svc = new ProvisioningService(store);
        var account = await svc.ProvisionAsync(Valid());
        Assert.Equal("acme-corp-3", account.Tenant.Code);
    }

    [Fact]
    public async Task Validation_Collects_All_Field_Errors_At_Once()
    {
        var svc = new ProvisioningService(new FakeStore());
        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.ProvisionAsync(new SignupRequest("", "not-an-email", "short")));
        Assert.NotNull(ex.Errors);
        Assert.Equal(["email", "password", "tenantName"], ex.Errors!.Keys.OrderBy(k => k).ToArray());
    }

    [Fact]
    public async Task HappyPath_Issues_One_Atomic_Store_Call()
    {
        var store = new FakeStore();
        var svc = new ProvisioningService(store);
        var account = await svc.ProvisionAsync(Valid());

        Assert.Equal(1, store.AddCalls);
        var (tenant, roles, grants, admin, link) = store.Last!.Value;
        Assert.Equal("acme-corp", tenant.Code);
        Assert.Equal("Acme Corp", tenant.Name);
        Assert.Equal("en", tenant.DefaultLocale);
        Assert.False(tenant.RequireMakerChecker);
        Assert.Equal(["Admin", "Approver", "Merchandiser"], roles.Select(r => r.Code).OrderBy(c => c).ToArray());
        Assert.Equal(PermissionCatalogue.GrantSets.Sum(g => g.Value.Length), grants.Count);
        var hasher = new PasswordHasher<AppUser>();
        Assert.NotEqual(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(admin, admin.PasswordHash, "Admin#12345"));
        Assert.Equal("owner", admin.DisplayName);
        Assert.Equal(link.UserId, admin.Id);
        Assert.Equal(["Admin"], account.AdminRoleCodes);
        Assert.Equal(PermissionCatalogue.AllCodes, account.AllPermissionCodes);
    }
}
