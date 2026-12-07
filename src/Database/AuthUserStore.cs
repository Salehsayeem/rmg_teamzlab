using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Auth;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Database;

// Login queries for LoginService — the DbContext lives in this project.
public sealed class AuthUserStore(RmgDbContext db) : IAuthUserStore
{
    public async Task<IReadOnlyList<AppUser>> FindAllActiveByEmailAsync(string email, CancellationToken ct) =>
        await db.Set<AppUser>().AsNoTracking().Where(u => u.Email == email && u.IsActive).ToListAsync(ct);

    public async Task<IReadOnlyList<(Guid Id, string Name)>> GetTenantNamesAsync(IReadOnlyList<Guid> tenantIds, CancellationToken ct) =>
        await db.Set<Rmg.Modules.Organization.Domain.Tenant>()
            .Where(t => tenantIds.Contains(t.Id))
            .Select(t => new ValueTuple<Guid, string>(t.Id, t.Name))
            .ToListAsync(ct);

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
