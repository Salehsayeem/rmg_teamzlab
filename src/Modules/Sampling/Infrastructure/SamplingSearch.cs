using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Sampling.Domain;

namespace Rmg.Modules.Sampling.Infrastructure;

// Sampling rounds in the global search: code match, round type as the title, status for the
// badge. Reads ride the ambient scoped DbContext (tenant query filter) plus the explicit tenant
// predicate — the repository discipline (SamplingRepository).
public sealed class SamplingSearch(DbContext db) : ISearchSource
{
    public string Kind => "sampling";
    public string RequiredPermission => "smp.round.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<SamplingRound>().AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.Code.ToLower().Contains(query))
            .OrderBy(r => r.Code)
            .Take(take)
            .Select(r => new SearchHit(r.Id, r.Code, r.RoundType, r.Status))
            .ToArrayAsync(ct);
}
