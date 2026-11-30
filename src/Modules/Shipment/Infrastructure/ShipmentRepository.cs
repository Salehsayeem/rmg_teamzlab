using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Shipment.Application;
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

    // Race backstop: duplicate (tenant_id, code) on a concurrent create — house problem, never a 500.
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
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

    // Maker-checker policy flag: tenant belongs to another module — a parameterized raw read.
    public Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT require_maker_checker AS \"Value\" FROM tenant WHERE id = {tenantId}")
            .SingleAsync(ct);
}
