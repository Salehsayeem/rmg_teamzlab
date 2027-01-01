using Rmg.BuildingBlocks.Common;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Modules.Identity.Infrastructure;

// EF persistence for IAM — resolved instance is the scoped TenantScopedDbContext, so the AppUser
// query filter pins reads to the caller's tenant on top of the explicit tenantId predicates below.
public sealed class UserRepository(DbContext db) : IUserRepository
{
    public Task<List<AppUser>> ListAsync(Guid tenantId, CancellationToken ct) =>
        db.Set<AppUser>().AsNoTracking().Where(u => u.TenantId == tenantId).OrderBy(u => u.Email).ToListAsync(ct);

    public Task<AppUser?> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<AppUser>().AsNoTracking().SingleOrDefaultAsync(u => u.TenantId == tenantId && u.Id == id, ct);

    // Tracked load for the mutation path: the xmin token (app_user is concurrency-guarded) is only
    // known to a tracked entity.
    public Task<AppUser?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<AppUser>().SingleOrDefaultAsync(u => u.TenantId == tenantId && u.Id == id, ct);

    public Task<bool> EmailExistsAsync(Guid tenantId, string email, CancellationToken ct) =>
        db.Set<AppUser>().AnyAsync(u => u.TenantId == tenantId && u.Email == email, ct);

    // One SaveChanges: the user row and its same-tenant role links commit atomically (R-1).
    public async Task AddAsync(AppUser user, IReadOnlyList<Guid> roleIds, CancellationToken ct)
    {
        db.Add(user);
        db.AddRange(roleIds.Select(roleId => new UserRole { TenantId = user.TenantId, UserId = user.Id, RoleId = roleId }));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            // Race backstop: concurrent create won the unique (tenant_id, email) index.
            throw new BusinessRuleProblem("EMAIL_TAKEN", $"Email '{user.Email}' is already in use.");
        }
    }

    public async Task<Dictionary<Guid, string[]>> RoleCodesByUserAsync(Guid tenantId, IReadOnlyList<Guid> userIds, CancellationToken ct)
    {
        var rows = await db.Set<UserRole>().Where(ur => ur.TenantId == tenantId && userIds.Contains(ur.UserId))
            .Join(db.Set<Role>().Where(r => r.TenantId == tenantId), ur => ur.RoleId, r => r.Id,
                (ur, r) => new { ur.UserId, r.Code })
            .ToListAsync(ct);
        return rows.GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Code).Distinct().OrderBy(c => c).ToArray());
    }

    public async Task ReplaceRolesAsync(Guid tenantId, Guid userId, IReadOnlyList<Guid> roleIds, CancellationToken ct)
    {
        var current = await db.Set<UserRole>().Where(ur => ur.TenantId == tenantId && ur.UserId == userId).ToListAsync(ct);
        var target = roleIds.ToHashSet();
        db.RemoveRange(current.Where(ur => !target.Contains(ur.RoleId)));
        db.AddRange(target.Except(current.Select(ur => ur.RoleId))
            .Select(roleId => new UserRole { TenantId = tenantId, UserId = userId, RoleId = roleId }));
        await db.SaveChangesAsync(ct);
    }

    // Saves a status mutation loaded through FindTrackedAsync — the tracked row carries the xmin
    // the guarded UPDATE matches on (a detached entity has none and can never match).
    public async Task UpdateAsync(AppUser user, CancellationToken ct)
    {
        db.Update(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // xmin token backstop: a concurrent write to the same user row won the race.
            throw new RevisionConflictProblem("USER_REVISION_CONFLICT");
        }
    }
}
