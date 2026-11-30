using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Costing.Application;
using Rmg.Modules.Costing.Domain;

namespace Rmg.Modules.Costing.Infrastructure;

// Reads ride the ambient scoped DbContext (forwarded TenantScopedDbContext, whose query filter pins
// costing rows to the request tenant) plus an explicit tenant predicate on every query — defence in
// depth that fails closed either way. Writers stage change sets only (BuyerRepository discipline);
// the service interleaves audit + outbox and commits with one SaveAsync.
public sealed class CostingRepository(DbContext db) : ICostingRepository
{
    // Keyset page over the tenant-unique code: (tenant_id, code) > cursor, ordered by code.
    public Task<CostSheet[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct) =>
        db.Set<CostSheet>().AsNoTracking()
            .Where(s => s.TenantId == tenantId && (afterCode == null || string.Compare(s.Code, afterCode) > 0))
            .OrderBy(s => s.Code)
            .Take(take)
            .ToArrayAsync(ct);

    public Task<CostSheet?> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<CostSheet>().AsNoTracking()
            .SingleOrDefaultAsync(s => s.TenantId == tenantId && s.Id == id, ct);

    // Tracked variant for the submit/approve writes (state guards mutate the row).
    public Task<CostSheet?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<CostSheet>()
            .SingleOrDefaultAsync(s => s.TenantId == tenantId && s.Id == id, ct);

    public Task<CostSheetLine[]> LinesForAsync(Guid tenantId, IReadOnlyList<Guid> sheetIds, CancellationToken ct) =>
        db.Set<CostSheetLine>().AsNoTracking()
            .Where(l => l.TenantId == tenantId && sheetIds.Contains(l.CostSheetId))
            .OrderBy(l => l.LineNo)
            .ToArrayAsync(ct);

    public Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct) =>
        db.Set<CostSheet>().AnyAsync(s => s.TenantId == tenantId && s.Code == code, ct);

    // Change-set only — the service adds audit + outbox rows afterwards and commits with SaveAsync.
    public Task AddAsync(CostSheet sheet, CostSheetLine[] lines, CancellationToken ct)
    {
        db.Add(sheet);
        db.AddRange(lines);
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
            throw new BusinessRuleProblem("COSTING_CODE_TAKEN", "This costing sheet code is already in use.");
        }
    }

    // Ruling W2-b: the create validations cross into pdm (version status, released BOM, material,
    // UOM) — those rows belong to other modules, so they are parameterized raw reads (no EF
    // navigation, no cross-module reference). The composite predicate pins the tenant.
    public Task<CostStyleVersionRef?> StyleVersionStatusAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct) =>
        db.Database.SqlQuery<CostStyleVersionRef>($"""
            SELECT status AS "Status"
            FROM style_version
            WHERE tenant_id = {tenantId} AND id = {styleVersionId}
            """).SingleOrDefaultAsync(ct);

    public Task<bool> ReleasedBomExistsAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT COUNT(*) > 0 AS "Value"
            FROM bom
            WHERE tenant_id = {tenantId} AND style_version_id = {styleVersionId} AND status = 'Released'
            """).SingleAsync(ct);

    public Task<bool> MaterialExistsAsync(Guid tenantId, Guid materialId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT COUNT(*) > 0 AS "Value"
            FROM material
            WHERE tenant_id = {tenantId} AND id = {materialId}
            """).SingleAsync(ct);

    public Task<bool> UomExistsAsync(string uomCode, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"""
            SELECT COUNT(*) > 0 AS "Value"
            FROM uom
            WHERE code = {uomCode}
            """).SingleAsync(ct);

    // Maker-checker policy flag: tenant belongs to another module — a parameterized raw read of the
    // one column (OrderRepository copy).
    public Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT require_maker_checker AS \"Value\" FROM tenant WHERE id = {tenantId}")
            .SingleAsync(ct);
}
