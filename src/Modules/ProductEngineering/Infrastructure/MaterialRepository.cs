using Rmg.BuildingBlocks.Common;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.ProductEngineering.Application;
using Rmg.Modules.ProductEngineering.Contracts;
using Rmg.Modules.ProductEngineering.Domain;

namespace Rmg.Modules.ProductEngineering.Infrastructure;

// Reads ride the ambient scoped DbContext — registered as the forwarded TenantScopedDbContext, whose
// query filter pins materials to the request tenant and fail-closes without one. UOMs are global
// reference data (no filter). The explicit ITenantContext predicate is defence in depth (and fails
// closed too: a null tenant matches no rows).
public sealed class MaterialRepository(DbContext db, ITenantContext tenant) : IMaterialRepository
{
    public Task<UomDto[]> ListUomsAsync(CancellationToken ct = default) =>
        db.Set<Uom>().AsNoTracking()
            .OrderBy(u => u.Code)
            .Select(u => new UomDto(u.Code, u.Name))
            .ToArrayAsync(ct);

    public Task<MaterialDto[]> ListAsync(CancellationToken ct = default) =>
        db.Set<Material>().AsNoTracking()
            .Where(m => m.TenantId == tenant.TenantId)
            .OrderBy(m => m.Code)
            .Select(m => new MaterialDto(m.Id, m.Code, m.Name, m.Category, m.BaseUomCode, m.Revision))
            .ToArrayAsync(ct);

    public Task<bool> UomExistsAsync(string code, CancellationToken ct = default) =>
        db.Set<Uom>().AnyAsync(u => u.Code == code, ct);

    public Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct = default) =>
        db.Set<Material>().AnyAsync(m => m.TenantId == tenantId && m.Code == code, ct);

    // Tracked load for the mutation path (update).
    public Task<Material?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct = default) =>
        db.Set<Material>().SingleOrDefaultAsync(m => m.TenantId == tenantId && m.Id == id, ct);

    public async Task UpdateAsync(Material material, CancellationToken ct = default)
    {
        db.Update(material);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // xmin token backstop: a concurrent write slipped past the revision pre-check.
            throw new RevisionConflictProblem("MATERIAL_REVISION_CONFLICT");
        }
    }

    // Race backstop: the service pre-check passed but a concurrent commit won the unique
    // (tenant_id, code) index — surface the house duplicate problem, never a 500.
    public async Task AddAsync(Material material, CancellationToken ct = default)
    {
        db.Add(material);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new BusinessRuleProblem("DUPLICATE_CODE", $"Material code '{material.Code}' is already in use.");
        }
    }
}
