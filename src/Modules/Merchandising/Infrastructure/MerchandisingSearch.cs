using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Merchandising.Domain;

namespace Rmg.Modules.Merchandising.Infrastructure;

// Buyers and customer orders in the global search. Reads ride the ambient scoped DbContext
// (tenant query filter) plus the explicit tenant predicate — the repository discipline.
public sealed class BuyerSearch(DbContext db) : ISearchSource
{
    public string Kind => "buyers";
    public string RequiredPermission => "ord.buyer.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<Buyer>().AsNoTracking()
            .Where(b => b.TenantId == tenantId &&
                (b.Code.ToLower().Contains(query) || b.Name.ToLower().Contains(query)))
            .OrderBy(b => b.Code)
            .Take(take)
            .Select(b => new SearchHit(b.Id, b.Code, b.Name, b.Status))
            .ToArrayAsync(ct);
}

public sealed class CustomerOrderSearch(DbContext db) : ISearchSource
{
    public string Kind => "orders";
    public string RequiredPermission => "ord.order.read";

    // The buyer's PO is what merchandisers remember — it is searched and shown beside the code.
    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<CustomerOrder>().AsNoTracking()
            .Where(o => o.TenantId == tenantId &&
                (o.Code.ToLower().Contains(query) || o.BuyerPo.ToLower().Contains(query)))
            .OrderBy(o => o.Code)
            .Take(take)
            .Select(o => new SearchHit(o.Id, o.Code, o.BuyerPo, o.Status))
            .ToArrayAsync(ct);
}
