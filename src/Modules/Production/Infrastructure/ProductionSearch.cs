using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Production.Domain;

namespace Rmg.Modules.Production.Infrastructure;

// Production orders in the global search: code match, status for the badge. A production order
// has no name column, so the code is also the title. Reads ride the ambient scoped DbContext
// (tenant query filter) plus the explicit tenant predicate — the repository discipline.
public sealed class ProductionSearch(DbContext db) : ISearchSource
{
    public string Kind => "production";
    public string RequiredPermission => "eng.order.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<ProductionOrder>().AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.Code.ToLower().Contains(query))
            .OrderBy(o => o.Code)
            .Take(take)
            .Select(o => new SearchHit(o.Id, o.Code, o.Code, o.Status))
            .ToArrayAsync(ct);
}
