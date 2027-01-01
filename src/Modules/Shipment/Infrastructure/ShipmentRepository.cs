using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Shipment.Application;
using Rmg.Modules.Shipment.Domain;
// NOTE: the module segment and the aggregate share the name "Shipment" — inside the file-scoped
// Rmg.Modules.Shipment.* namespaces a bare Shipment binds to the child namespace, so the entity is
// always spelled Rmg.Modules.Shipment.Domain.Shipment here.

namespace Rmg.Modules.Shipment.Infrastructure;

// Reads ride the ambient scoped DbContext (forwarded TenantScopedDbContext, whose query filter pins
// shipment rows to the request tenant) plus an explicit tenant predicate on every query — defence in
// depth. Writers stage change sets only; the service interleaves audit + outbox and commits once.
public sealed class ShipmentRepository(DbContext db) : IShipmentRepository
{
    // Keyset page over the tenant-unique code: (tenant_id, code) > cursor, ordered by code.
    public Task<Rmg.Modules.Shipment.Domain.Shipment[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct) =>
        db.Set<Rmg.Modules.Shipment.Domain.Shipment>().AsNoTracking()
            .Where(r => r.TenantId == tenantId && (afterCode == null || string.Compare(r.Code, afterCode) > 0))
            .OrderBy(r => r.Code)
            .Take(take)
            .ToArrayAsync(ct);

    public Task<Rmg.Modules.Shipment.Domain.Shipment?> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<Rmg.Modules.Shipment.Domain.Shipment>().AsNoTracking()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);

    // Tracked variant for the dispatch/deliver writes (the state guard mutates the row).
    public Task<Rmg.Modules.Shipment.Domain.Shipment?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<Rmg.Modules.Shipment.Domain.Shipment>()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);

    public Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct) =>
        db.Set<Rmg.Modules.Shipment.Domain.Shipment>().AnyAsync(r => r.TenantId == tenantId && r.Code == code, ct);

    // Change-set only — the service adds audit + outbox rows afterwards and commits with SaveAsync.
    public Task AddAsync(Rmg.Modules.Shipment.Domain.Shipment shipment, CancellationToken ct)
    {
        db.Add(shipment);
        return Task.CompletedTask;
    }

    public Task<ShipmentLine[]> LinesForAsync(Guid tenantId, Guid shipmentId, CancellationToken ct) =>
        db.Set<ShipmentLine>().AsNoTracking()
            .Where(l => l.TenantId == tenantId && l.ShipmentId == shipmentId)
            .OrderBy(l => l.LineNo)
            .ToArrayAsync(ct);

    // Whole-list replace (OrderRepository.ReplaceLinesAsync precedent): the old rows leave and the
    // new ones enter the change set; EF issues a table's deletes before its inserts, so a size that
    // stays on the list never meets its own old row on the unique index.
    public async Task ReplaceLinesAsync(Guid tenantId, Guid shipmentId, ShipmentLine[] lines, CancellationToken ct)
    {
        var old = await db.Set<ShipmentLine>()
            .Where(l => l.TenantId == tenantId && l.ShipmentId == shipmentId)
            .ToArrayAsync(ct);
        db.RemoveRange(old);
        db.AddRange(lines);
    }

    // Same-module join, no navigation: per packed size, what the order's shipments OTHER than the
    // one given hold — every status, because nothing is ever cancelled in this module.
    public Task<PackedCell[]> PackedOnOtherShipmentsAsync(Guid tenantId, Guid customerOrderId, Guid excludeShipmentId, CancellationToken ct) =>
        (from line in db.Set<ShipmentLine>().AsNoTracking()
         join s in db.Set<Rmg.Modules.Shipment.Domain.Shipment>().AsNoTracking()
             on new { line.TenantId, line.ShipmentId } equals new { s.TenantId, ShipmentId = s.Id }
         where line.TenantId == tenantId && s.CustomerOrderId == customerOrderId && line.ShipmentId != excludeShipmentId
         group line by new { line.OrderLineId, line.ColorCode, line.SizeCode } into packed
         select new PackedCell(packed.Key.OrderLineId, packed.Key.ColorCode, packed.Key.SizeCode, packed.Sum(l => l.Qty)))
        .ToArrayAsync(ct);

    // Race backstop: a unique violation surfaces as a house problem, never a 500. The shipment code
    // is the usual culprit; the pack list's own unique index (two saves racing the same size) keeps
    // its own code instead of masquerading as a taken code.
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" } unique)
        {
            if (unique.ConstraintName == "ux_shipment_line_size")
                throw new BusinessRuleProblem("PACK_LINE_DUPLICATE", "This size is already on the shipment's pack list.");
            throw new BusinessRuleProblem("SHP_SHIPMENT_CODE_TAKEN", "This shipment code is already in use.");
        }
    }

    // Ruling W2-b: ord rows belong to another module — parameterized raw reads (no EF navigation).
    public Task<OrdCustomerOrderRef?> CustomerOrderStatusAsync(Guid tenantId, Guid customerOrderId, CancellationToken ct) =>
        db.Database.SqlQuery<OrdCustomerOrderRef>($"""
            SELECT status AS "Status"
            FROM customer_order
            WHERE tenant_id = {tenantId} AND id = {customerOrderId}
            """).SingleOrDefaultAsync(ct);

    // The ordered cells of one customer order (ord.order_line ⋈ ord.size_quantity) with each line's
    // style code (pdm.style) — one parameterized raw read joined in SQL. The service sorts.
    public Task<OrdOrderCell[]> OrderCellsAsync(Guid tenantId, Guid customerOrderId, CancellationToken ct) =>
        db.Database.SqlQuery<OrdOrderCell>($"""
            SELECT ol.id AS "OrderLineId", ol.line_no AS "OrderLineNo", st.code AS "StyleCode",
                   sq.color_code AS "ColorCode", sq.size_code AS "SizeCode", sq.qty AS "OrderedQty"
            FROM order_line ol
            JOIN style st ON st.tenant_id = ol.tenant_id AND st.id = ol.style_id
            JOIN size_quantity sq ON sq.tenant_id = ol.tenant_id AND sq.order_line_id = ol.id
            WHERE ol.tenant_id = {tenantId} AND ol.order_id = {customerOrderId}
            """).ToArrayAsync(ct);

    // Maker-checker policy flag: tenant belongs to another module — a parameterized raw read.
    public Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT require_maker_checker AS \"Value\" FROM tenant WHERE id = {tenantId}")
            .SingleAsync(ct);
}
