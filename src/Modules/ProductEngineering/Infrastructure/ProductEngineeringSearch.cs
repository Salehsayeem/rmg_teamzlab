using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.ProductEngineering.Domain;

namespace Rmg.Modules.ProductEngineering.Infrastructure;

// Styles and materials in the global search. Reads ride the ambient scoped DbContext (tenant
// query filter) plus the explicit tenant predicate — the repository discipline.
public sealed class StyleSearch(DbContext db) : ISearchSource
{
    public string Kind => "styles";
    public string RequiredPermission => "pdm.style.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<Style>().AsNoTracking()
            .Where(s => s.TenantId == tenantId &&
                (s.Code.ToLower().Contains(query) || s.Name.ToLower().Contains(query)))
            .OrderBy(s => s.Code)
            .Take(take)
            .Select(s => new SearchHit(s.Id, s.Code, s.Name, s.Status))
            .ToArrayAsync(ct);
}

public sealed class MaterialSearch(DbContext db) : ISearchSource
{
    public string Kind => "materials";
    public string RequiredPermission => "pdm.material.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<Material>().AsNoTracking()
            .Where(m => m.TenantId == tenantId &&
                (m.Code.ToLower().Contains(query) || m.Name.ToLower().Contains(query)))
            .OrderBy(m => m.Code)
            .Take(take)
            .Select(m => new SearchHit(m.Id, m.Code, m.Name, m.Category))
            .ToArrayAsync(ct);
}
