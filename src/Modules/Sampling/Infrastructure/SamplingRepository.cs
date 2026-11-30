using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Sampling.Application;
using Rmg.Modules.Sampling.Domain;

namespace Rmg.Modules.Sampling.Infrastructure;

// Reads ride the ambient scoped DbContext (forwarded TenantScopedDbContext, whose query filter pins
// sampling rows to the request tenant) plus an explicit tenant predicate on every query — defence in
// depth. Writers stage change sets only; the service interleaves audit + outbox and commits once.
public sealed class SamplingRepository(DbContext db) : ISamplingRepository
{
    // Keyset page over the tenant-unique code: (tenant_id, code) > cursor, ordered by code.
    public Task<SamplingRound[]> ListPageAsync(Guid tenantId, int take, string? afterCode, CancellationToken ct) =>
        db.Set<SamplingRound>().AsNoTracking()
            .Where(r => r.TenantId == tenantId && (afterCode == null || string.Compare(r.Code, afterCode) > 0))
            .OrderBy(r => r.Code)
            .Take(take)
            .ToArrayAsync(ct);

    public Task<SamplingRound?> FindAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<SamplingRound>().AsNoTracking()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);

    // Tracked variant for the send/approve/reject writes (state guards mutate the row).
    public Task<SamplingRound?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        db.Set<SamplingRound>()
            .SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, ct);

    public Task<bool> CodeExistsAsync(Guid tenantId, string code, CancellationToken ct) =>
        db.Set<SamplingRound>().AnyAsync(r => r.TenantId == tenantId && r.Code == code, ct);

    // Change-set only — the service adds audit + outbox rows afterwards and commits with SaveAsync.
    public Task AddAsync(SamplingRound round, CancellationToken ct)
    {
        db.Add(round);
        return Task.CompletedTask;
    }

    // Race backstop: duplicate (tenant_id, code) on a concurrent create — house problem, never a 500.
    public async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            throw new BusinessRuleProblem("SMP_ROUND_CODE_TAKEN", "This sampling round code is already in use.");
        }
    }

    // Ruling W2-b: pdm rows belong to another module — parameterized raw reads (no EF navigation).
    public Task<SmpStyleVersionRef?> StyleVersionStatusAsync(Guid tenantId, Guid styleVersionId, CancellationToken ct) =>
        db.Database.SqlQuery<SmpStyleVersionRef>($"""
            SELECT status AS "Status"
            FROM style_version
            WHERE tenant_id = {tenantId} AND id = {styleVersionId}
            """).SingleOrDefaultAsync(ct);

    // Maker-checker policy flag: tenant belongs to another module — a parameterized raw read.
    public Task<bool> RequireMakerCheckerAsync(Guid tenantId, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT require_maker_checker AS \"Value\" FROM tenant WHERE id = {tenantId}")
            .SingleAsync(ct);
}
