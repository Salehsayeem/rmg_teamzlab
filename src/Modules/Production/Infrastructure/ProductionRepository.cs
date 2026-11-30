using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Production.Application;
using Rmg.Modules.Production.Domain;

namespace Rmg.Modules.Production.Infrastructure;

// Reads ride the ambient scoped DbContext (forwarded TenantScopedDbContext, whose query filter pins
// production rows to the request tenant) plus an explicit tenant predicate on every query — defence in
// depth. Writers stage change sets only; the service interleaves audit + outbox and commits once.
public sealed class ProductionRepository(DbContext db) : IProductionRepository
{
    // Keyset page over the tenant-unique code: (tenant_id, code) > cursor, ordered by code.
    public Task<ProductionOrder[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct) =>
        db.Set<ProductionOrder>().AsNoTracking()
            .Where(r => r.TenantId == tenantId && (afterCode == null || string.Compare(r.Code, afterCode) > 0))
            .OrderBy(r => r.Code)
            .Take(take)
            .ToArrayAsync(ct);

    public Task<ProductionOrder?> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<ProductionOrder>().AsNoTracking()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);

    // Tracked variant for the release write (the state guard mutates the row).
    public Task<ProductionOrder?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<ProductionOrder>()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);

    public Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct) =>
        db.Set<ProductionOrder>().AnyAsync(r => r.TenantId == tenantId && r.Code == code, ct);

    // Change-set only — the service adds audit + outbox rows afterwards and commits with SaveAsync.
    public Task AddAsync(ProductionOrder order, CancellationToken ct)
    {
        db.Add(order);
        return Task.CompletedTask;
    }

    // Race backstop: duplicate (tenant_id, code) on a concurrent create — house problem, never a 500.
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new BusinessRuleProblem("ENG_ORDER_CODE_TAKEN", "This production order code is already in use.");
        }
    }

    // Ruling W2-b: pdm rows belong to another module — parameterized raw reads (no EF navigation).
    public Task<EngStyleVersionRef?> StyleVersionStatusAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct) =>
        db.Database.SqlQuery<EngStyleVersionRef>($"""
            SELECT status AS "Status"
            FROM style_version
            WHERE tenant_id = {tenantId} AND id = {styleVersionId}
            """).SingleOrDefaultAsync(ct);

    // Maker-checker policy flag: tenant belongs to another module — a parameterized raw read.
    public Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT require_maker_checker AS \"Value\" FROM tenant WHERE id = {tenantId}")
            .SingleAsync(ct);
}
