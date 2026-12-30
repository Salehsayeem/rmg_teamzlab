using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Costing.Domain;

namespace Rmg.Modules.Costing.Infrastructure;

// Cost sheets in the global search: code match, quoted price as the title, status for the badge.
// Reads ride the ambient scoped DbContext (tenant query filter) plus the explicit tenant
// predicate — the repository discipline (CostingRepository). The title is composed after the
// read: a decimal column cannot be concatenated server-side.
public sealed class CostingSearch(DbContext db) : ISearchSource
{
    public string Kind => "costing";
    public string RequiredPermission => "cst.costing.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct)
    {
        var rows = await db.Set<CostSheet>().AsNoTracking()
            .Where(s => s.TenantId == tenantId && s.Code.ToLower().Contains(query))
            .OrderBy(s => s.Code)
            .Take(take)
            .Select(s => new { s.Id, s.Code, s.Currency, s.QuotedPrice, s.Status })
            .ToListAsync(ct);
        return rows.Select(s => new SearchHit(s.Id, s.Code, $"{s.Currency} {s.QuotedPrice}", s.Status)).ToArray();
    }
}
