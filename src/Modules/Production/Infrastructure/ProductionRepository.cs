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

    // Race backstops on the unique indexes. Duplicate (tenant_id, code) on a concurrent create is the
    // code-taken house problem. The snapshot's own index is a different race: two releases of one
    // order both read Draft and both stage lines 1..n — the loser's insert trips it, which is the
    // same "someone else released it first" collision the xmin token reports, so it answers the
    // same 409. Never a 500 either way.
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
                                           {
                                               SqlState: "23505",
                                               ConstraintName: ProductionBomSnapshotConfiguration.UniqueIndex,
                                           })
        {
            throw new RmgProblemException("ENG_ORDER_REVISION_CONFLICT", "Conflict.", 409,
                Detail: "The production order was modified by someone else — reload and retry.");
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

    // Ruling W2-b again: a style version's Released BOM lives in pdm. One BOM per version, so this is
    // one BOM's lines in the BOM's own line order (BomRepository.LinesForAsync: created_at_utc — the
    // id only breaks equal-timestamp ties, deterministically). Material code/name come resolved
    // along: the LEFT JOIN keeps a line whose material went missing on the list instead of silently
    // dropping a material the floor needs (the id stands in for the missing names).
    public Task<EngReleasedBomLine[]> ReleasedBomLinesAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct) =>
        db.Database.SqlQuery<EngReleasedBomLine>($"""
            SELECT b.id AS "BomId", l.material_id AS "MaterialId",
                   COALESCE(m.code, l.material_id::text) AS "MaterialCode",
                   COALESCE(m.name, l.material_id::text) AS "MaterialName",
                   l.uom_code AS "UomCode", l.qty_per_unit AS "QtyPerUnit", l.waste_pct AS "WastePct"
            FROM bom b
            JOIN bom_line l ON l.tenant_id = b.tenant_id AND l.bom_id = b.id
            LEFT JOIN material m ON m.tenant_id = l.tenant_id AND m.id = l.material_id
            WHERE b.tenant_id = {tenantId} AND b.style_version_id = {styleVersionId} AND b.status = 'Released'
            ORDER BY l.created_at_utc, l.id
            """).ToArrayAsync(ct);

    // Change-set only — the service commits the captured rows with the release in one SaveAsync.
    public Task AddBomSnapshotAsync(ProductionBomSnapshot[] rows, CancellationToken ct)
    {
        db.AddRange(rows);
        return Task.CompletedTask;
    }

    // An order's captured lines by line number, material resolved. A raw query has no ambient tenant
    // filter behind it, so the explicit predicate carries the scoping alone (both tables pinned).
    public Task<EngBomSnapshotLine[]> BomSnapshotLinesAsync(Guid tenantId, Guid productionOrderId, CancellationToken ct) =>
        db.Database.SqlQuery<EngBomSnapshotLine>($"""
            SELECT s.line_no AS "LineNo", s.material_id AS "MaterialId",
                   COALESCE(m.code, s.material_id::text) AS "MaterialCode",
                   COALESCE(m.name, s.material_id::text) AS "MaterialName",
                   s.uom_code AS "UomCode", s.qty_per_unit AS "QtyPerUnit", s.waste_pct AS "WastePct",
                   s.required_qty AS "RequiredQty"
            FROM production_bom_snapshot s
            LEFT JOIN material m ON m.tenant_id = s.tenant_id AND m.id = s.material_id
            WHERE s.tenant_id = {tenantId} AND s.production_order_id = {productionOrderId}
            ORDER BY s.line_no
            """).ToArrayAsync(ct);

    // Maker-checker policy flag: tenant belongs to another module — a parameterized raw read.
    public Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT require_maker_checker AS \"Value\" FROM tenant WHERE id = {tenantId}")
            .SingleAsync(ct);
}
