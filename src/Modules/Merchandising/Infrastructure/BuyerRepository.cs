using Rmg.BuildingBlocks.Common;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Rmg.Modules.Merchandising.Application;
using Rmg.Modules.Merchandising.Domain;

namespace Rmg.Modules.Merchandising.Infrastructure;

// Reads ride the ambient scoped DbContext (forwarded TenantScopedDbContext). Buyer/BuyerContact carry
// no global query filter, so the explicit tenant predicate on every query is the scoping — it fails
// closed too, because TenantResolutionMiddleware guarantees tid on authenticated requests.
public sealed class BuyerRepository(DbContext db) : IBuyerRepository
{
    // Keyset page over the tenant-unique code: (tenant_id, code) > cursor, ordered by code.
    public Task<Buyer[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct) =>
        db.Set<Buyer>().AsNoTracking()
            .Where(b => b.TenantId == tenantId && (afterCode == null || string.Compare(b.Code, afterCode) > 0))
            .OrderBy(b => b.Code)
            .Take(take)
            .ToArrayAsync(ct);

    public Task<Buyer?> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<Buyer>().AsNoTracking()
            .SingleOrDefaultAsync(b => b.TenantId == tenantId && b.Id == id, ct);

    // Tracked load for mutation paths (update): changes ride the change set into the next SaveAsync.
    public Task<Buyer?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<Buyer>().SingleOrDefaultAsync(b => b.TenantId == tenantId && b.Id == id, ct);

    public Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct) =>
        db.Set<Buyer>().AnyAsync(b => b.TenantId == tenantId && b.Code == code, ct);

    public async Task<Dictionary<Guid, BuyerContact[]>> ContactsForAsync(Guid tenantId, IReadOnlyList<Guid> buyerIds, CancellationToken ct) =>
        (await db.Set<BuyerContact>().AsNoTracking()
            .Where(c => c.TenantId == tenantId && buyerIds.Contains(c.BuyerId))
            .OrderBy(c => c.Name).ToArrayAsync(ct))
        .GroupBy(c => c.BuyerId)
        .ToDictionary(g => g.Key, g => g.ToArray());

    // Change-set only — the service adds audit + outbox rows afterwards and commits with SaveAsync.
    public Task AddAsync(Buyer buyer, IReadOnlyList<BuyerContact> contacts, CancellationToken ct)
    {
        db.Add(buyer);
        db.AddRange(contacts);
        return Task.CompletedTask;
    }

    public async Task ReplaceContactsAsync(Guid tenantId, Guid buyerId, IReadOnlyList<BuyerContact> contacts, CancellationToken ct)
    {
        var existing = await db.Set<BuyerContact>()
            .Where(c => c.TenantId == tenantId && c.BuyerId == buyerId)
            .ToArrayAsync(ct);
        db.RemoveRange(existing);
        db.AddRange(contacts);
    }

    // Race backstop: the service's pre-check passed but a concurrent commit won the unique
    // (tenant_id, code) index — surface the house duplicate problem, never a 500.
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // xmin token backstop: a concurrent write slipped past the revision pre-check.
            throw new RevisionConflictProblem("BUYER_REVISION_CONFLICT");
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new BusinessRuleProblem("BUYER_CODE_TAKEN", "This buyer code is already in use.");
        }
    }
}
