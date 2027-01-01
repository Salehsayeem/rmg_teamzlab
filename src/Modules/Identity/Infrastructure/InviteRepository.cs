using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Modules.Identity.Infrastructure;

// EF persistence for the invite seam (IamConfig composition root) — the same scoped context instance
// as UserRepository, so accept's user + role links + invite stamp commit in ONE SaveAsync. The two
// AppUser lookups marked below serve the ANONYMOUS accept/verify flows, where the ambient tenant is
// derived FROM the token's row (never the caller's headers), so they bypass the tenant query filter
// and pin through their explicit predicates — the AuthUserStore "login sees every tenant" precedent.
public sealed class InviteRepository(DbContext db) : IInviteRepository
{
    // Mirrors the pending list (PendingForAsync + the service's expiry filter): an accepted,
    // revoked OR expired invite is inactive. Expiry counts because the pending list drops expired
    // rows — an expired invite must not block a re-invite the admin can neither see nor revoke.
    public Task<bool> ActiveInviteExistsAsync(Guid tenantId, string email, CancellationToken ct) =>
        db.Set<Invite>().AnyAsync(i =>
            i.TenantId == tenantId && i.Email == email && i.ExpiresAtUtc > DateTime.UtcNow &&
            i.AcceptedAtUtc == null && i.RevokedAtUtc == null, ct);

    public Task<bool> EmailIsUserAsync(Guid tenantId, string email, CancellationToken ct) =>
        db.Set<AppUser>().AnyAsync(u => u.TenantId == tenantId && u.Email == email, ct);

    public async Task<IReadOnlyList<Role>> RolesForCodesAsync(Guid tenantId, IReadOnlyList<string> codes, CancellationToken ct) =>
        await db.Set<Role>().Where(r => r.TenantId == tenantId && codes.Contains(r.Code)).ToListAsync(ct);

    public Task<Invite?> FindByTokenHashAsync(string tokenHash, CancellationToken ct) =>
        db.Set<Invite>().SingleOrDefaultAsync(i => i.TokenHash == tokenHash, ct);

    public Task<Invite?> FindByIdAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<Invite>().SingleOrDefaultAsync(i => i.TenantId == tenantId && i.Id == id, ct);

    public async Task<IReadOnlyList<Invite>> PendingForAsync(Guid tenantId, CancellationToken ct) =>
        await db.Set<Invite>()
            .Where(i => i.TenantId == tenantId && i.AcceptedAtUtc == null && i.RevokedAtUtc == null)
            .OrderBy(i => i.CreatedAtUtc).ToListAsync(ct); // expiry is the service's pending filter

    public Task AddAsync(Invite invite, CancellationToken ct)
    {
        db.Add(invite);
        return Task.CompletedTask;
    }

    // Anonymous-flow lookups: the tenant comes from these very rows, so the ambient-tenant filter
    // (fail-closed without an authenticated caller) must not apply — the explicit predicate pins it.
    public Task<AppUser?> FindUserByEmailAsync(Guid tenantId, string email, CancellationToken ct) =>
        db.Set<AppUser>().IgnoreQueryFilters().SingleOrDefaultAsync(u => u.TenantId == tenantId && u.Email == email, ct);

    // Self-read for the resend command: the JWT's subject, pinned to the caller's tenant. Tracked —
    // the command saves the token columns on this very instance.
    public Task<AppUser?> FindUserByIdAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
        db.Set<AppUser>().IgnoreQueryFilters().SingleOrDefaultAsync(u => u.TenantId == tenantId && u.Id == userId, ct);

    public Task AddUserAsync(AppUser user, IReadOnlyList<(Role Role, UserRole Link)> membership, CancellationToken ct)
    {
        db.Add(user);
        db.AddRange(membership.Select(m => m.Link));
        return Task.CompletedTask;
    }

    public Task<AppUser?> FindUserByTokenHashAsync(string tokenHash, CancellationToken ct) =>
        db.Set<AppUser>().IgnoreQueryFilters().SingleOrDefaultAsync(u => u.VerificationTokenHash == tokenHash, ct);

    // Race backstop: two accepts of one invite both pass the guards, and the loser's user insert
    // hits the (tenant_id, email) index (UserRepository precedent) — the uniform TOKEN_INVALID,
    // never a 500. That index is the only 23505 a real race reaches through this save (the
    // invite's own key is a random 256-bit token hash).
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new BusinessRuleProblem("TOKEN_INVALID", "This invite link is invalid or has expired.");
        }
    }
}
