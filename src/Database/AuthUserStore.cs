using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Auth;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Database;

// Login queries for LoginService — the DbContext lives in this project.
public sealed class AuthUserStore(RmgDbContext db) : IAuthUserStore
{
    public Task<AppUser?> FindActiveByEmailAsync(string email, CancellationToken ct) =>
        db.Set<AppUser>().AsNoTracking().FirstOrDefaultAsync(u => u.Email == email && u.IsActive, ct);

    public async Task<IReadOnlyList<string>> GetPermissionCodesAsync(Guid userId, CancellationToken ct) =>
        await db.Set<UserRole>().Where(ur => ur.UserId == userId)
            .Join(db.Set<RolePermission>(), ur => ur.RoleId, rp => rp.RoleId, (_, rp) => rp.PermissionCode)
            .Distinct()
            .ToListAsync(ct);

    public async Task<IReadOnlyList<string>> GetRoleCodesAsync(Guid userId, CancellationToken ct) =>
        await db.Set<UserRole>().Where(ur => ur.UserId == userId)
            .Join(db.Set<Role>(), ur => ur.RoleId, r => r.Id, (_, r) => r.Code)
            .Distinct()
            .ToListAsync(ct);

    public Task<string> GetTenantNameAsync(Guid tenantId, CancellationToken ct) =>
        db.Set<Rmg.Modules.Organization.Domain.Tenant>()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Name)
            .FirstAsync(ct);
}
