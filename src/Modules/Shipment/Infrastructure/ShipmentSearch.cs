using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;

namespace Rmg.Modules.Shipment.Infrastructure;

// Shipments in the global search: code or consignment-number match, status for the badge. Reads
// ride the ambient scoped DbContext (tenant query filter) plus the explicit tenant predicate —
// the repository discipline (ShipmentRepository). The entity shares its name with the module
// namespace, so it is always spelled Rmg.Modules.Shipment.Domain.Shipment here.
public sealed class ShipmentSearch(DbContext db) : ISearchSource
{
    public string Kind => "shipment";
    public string RequiredPermission => "shp.shipment.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<Rmg.Modules.Shipment.Domain.Shipment>().AsNoTracking()
            .Where(s => s.TenantId == tenantId &&
                (s.Code.ToLower().Contains(query) ||
                    (s.ConsignmentNo != null && s.ConsignmentNo.ToLower().Contains(query))))
            .OrderBy(s => s.Code)
            .Take(take)
            .Select(s => new SearchHit(s.Id, s.Code, s.ConsignmentNo ?? s.Code, s.Status))
            .ToArrayAsync(ct);
}
