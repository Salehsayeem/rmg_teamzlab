using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Organization.Domain;

namespace Rmg.Modules.Organization.Infrastructure;

// Facilities in the global search: code or name match. Reads ride the ambient scoped DbContext
// (tenant query filter) plus the explicit tenant predicate — the repository discipline.
public sealed class OrganizationSearch(DbContext db) : ISearchSource
{
    public string Kind => "facilities";
    public string RequiredPermission => "org.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<Facility>().AsNoTracking()
            .Where(f => f.TenantId == tenantId &&
                (f.Code.ToLower().Contains(query) || f.Name.ToLower().Contains(query)))
            .OrderBy(f => f.Code)
            .Take(take)
            .Select(f => new SearchHit(f.Id, f.Code, f.Name, (string?)null))
            .ToArrayAsync(ct);
}
