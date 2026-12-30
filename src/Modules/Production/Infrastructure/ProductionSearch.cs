using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Production.Domain;

namespace Rmg.Modules.Production.Infrastructure;

// Production orders in the global search: code match, planned quantity as the title, status for
// the badge. Reads ride the ambient scoped DbContext (tenant query filter) plus the explicit
// tenant predicate — the repository discipline (ProductionRepository). The title is composed
// after the read: a decimal column cannot be concatenated server-side.
public sealed class ProductionSearch(DbContext db) : ISearchSource
{
    public string Kind => "production";
    public string RequiredPermission => "eng.order.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct)
    {
        var rows = await db.Set<ProductionOrder>().AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.Code.ToLower().Contains(query))
            .OrderBy(o => o.Code)
            .Take(take)
            .Select(o => new { o.Id, o.Code, o.PlannedQty, o.Status })
            .ToListAsync(ct);
        return rows.Select(o => new SearchHit(o.Id, o.Code, $"Qty {o.PlannedQty}", o.Status)).ToArray();
    }
}
