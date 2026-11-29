using Rmg.BuildingBlocks.Common;

namespace Rmg.BuildingBlocks.Audit;

/// <summary>One audit trail row for the read surface (changed_fields stays write-side for now).</summary>
public sealed record AuditEventDto(
    Guid Id, string ActorDisplay, string Command, string EntityType, string EntityId,
    string? Reason, DateTime OccurredAtUtc);

public sealed record AuditEventPage(IReadOnlyList<AuditEventDto> Events, PageMeta Meta);

/// <summary>Seam over the audit_event table — implemented in the Database project (the DbContext
/// lives there; the same pattern as IAuthUserStore). Keyset-paged, newest first.</summary>
public interface IAuditEventReader
{
    /// <param name="cursor">Opaque keyset cursor from the previous page's meta.nextCursor.</param>
    /// <param name="entityType">Optional exact-match filter.</param>
    /// <param name="entityId">Optional exact-match filter.</param>
    Task<AuditEventPage> ListAsync(
        Guid tenantId, int pageSize, string? cursor, string? entityType, string? entityId, CancellationToken ct);
}
