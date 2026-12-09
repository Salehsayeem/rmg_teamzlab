using Microsoft.EntityFrameworkCore;
using Rmg.Modules.Organization.Application;
using Rmg.Modules.Organization.Domain;

namespace Rmg.Modules.Organization.Infrastructure;

// The tenant row IS the tenant (no tenant_id column, no query filter); the id arrives from the
// caller's resolved ITenantContext, behind the org.settings.manage gate.
public sealed class TenantRepository(DbContext db) : ITenantRepository
{
    public Task<Tenant?> FindAsync(Guid id, CancellationToken ct) =>
        db.Set<Tenant>().SingleOrDefaultAsync(t => t.Id == id, ct);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
