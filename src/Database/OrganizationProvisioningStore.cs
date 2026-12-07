using Microsoft.EntityFrameworkCore;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Application;
using Rmg.Modules.Organization.Domain;

namespace Rmg.Database;

// Signup provisioning writes — the DbContext lives in this project (IAuthUserStore seam pattern).
// One SaveChanges: tenant + role catalogue rows + admin + role link land together or not at all.
public sealed class OrganizationProvisioningStore(RmgDbContext db) : IOrganizationProvisioningStore
{
    public Task<bool> TenantSlugExistsAsync(string slug, CancellationToken ct = default) =>
        db.Set<Tenant>().AnyAsync(t => t.Code == slug, ct);

    public async Task AddProvisionedTenantAsync(Tenant tenant, IReadOnlyList<Role> roles, IReadOnlyList<RolePermission> grants, AppUser admin, UserRole adminLink, CancellationToken ct = default)
    {
        db.AddRange(tenant);
        db.AddRange(roles);
        db.AddRange(grants);
        db.AddRange(admin, adminLink);
        await db.SaveChangesAsync(ct);
    }
}
