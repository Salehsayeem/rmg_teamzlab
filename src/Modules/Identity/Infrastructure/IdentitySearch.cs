using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Modules.Identity.Infrastructure;

// Users in the global search: email or display-name match. Reads ride the ambient scoped
// DbContext (tenant query filter) plus the explicit tenant predicate — the repository discipline
// (UserRepository). Only the listable columns are projected; the password hash never leaves the row.
public sealed class IdentitySearch(DbContext db) : ISearchSource
{
    public string Kind => "users";
    public string RequiredPermission => "iam.user.read";

    public async Task<SearchHit[]> SearchAsync(Guid tenantId, string query, int take, CancellationToken ct) =>
        await db.Set<AppUser>().AsNoTracking()
            .Where(u => u.TenantId == tenantId &&
                (u.Email.ToLower().Contains(query) || u.DisplayName.ToLower().Contains(query)))
            .OrderBy(u => u.Email)
            .Take(take)
            .Select(u => new SearchHit(u.Id, u.Email, u.DisplayName, u.IsActive ? "Active" : "Inactive"))
            .ToArrayAsync(ct);
}
