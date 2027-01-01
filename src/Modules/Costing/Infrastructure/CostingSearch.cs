using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Costing.Domain;

namespace Rmg.Modules.Costing.Infrastructure;

// Cost sheets in the global search: code match, status for the badge. A cost sheet has no name
// column, so the code is also the title (money is formatted by the module's own screens).
// Reads ride the ambient scoped DbContext (tenant query filter) plus the explicit tenant
// predicate — the repository discipline (CostingRepository).
public sealed class CostingSearch(DbContext db) : ISearchSource
{
    public string Kind => "costing";
    public string RequiredPermission => "cst.costing.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<CostSheet>().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Code.ToLower().Contains(query))
            .OrderBy(s => s.Code)
            .Take(take)
            .Select(s => new SearchHit(s.Id, s.Code, s.Code, s.Status))
            .ToArrayAsync(ct);
}
