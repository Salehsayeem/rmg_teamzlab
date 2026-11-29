using System.Text;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;

namespace Rmg.Database;

// Read side of the audit trail (wave 1 viewer). Keyset-paged newest first on
// (occurred_at_utc desc, id desc); the opaque cursor carries the boundary pair
// so ties on the same timestamp cannot duplicate or skip rows.
public sealed class AuditEventReader(RmgDbContext db) : IAuditEventReader
{
    public async Task<AuditEventPage> ListAsync(
        Guid tenantId, int pageSize, string? cursor, string? entityType, string? entityId, CancellationToken ct)
    {
        var (size, after) = Page.Normalize(pageSize, cursor);

        var query = db.Set<AuditEvent>().AsNoTracking().Where(e => e.TenantId == tenantId);
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(e => e.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(e => e.EntityId == entityId);

        var boundary = Decode(cursor);
        if (boundary is not null)
        {
            var (at, id) = boundary.Value;
            // (occurred_at desc, id desc) order: rows after the boundary share `at` with a HIGHER id,
            // so the strict continuation is id < boundary-id.
            query = query.Where(e =>
                e.OccurredAtUtc < at || (e.OccurredAtUtc == at && e.Id < id));
        }

        var rows = await query
            .OrderByDescending(e => e.OccurredAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(size + 1) // one extra row decides whether a next page exists
            .ToListAsync(ct);

        var nextCursor = rows.Count > size ? Encode(rows[size - 1]) : null;
        var dtos = rows.Take(size)
            .Select(e => new AuditEventDto(e.Id, e.ActorDisplay, e.Command, e.EntityType, e.EntityId, e.Reason, e.OccurredAtUtc))
            .ToList();
        return new AuditEventPage(dtos, new PageMeta(size, nextCursor, null));
    }

    // Cursor = base64url("ticks|id"); any tampered/garbage cursor degrades to page one — a bad
    // cursor is a stale link or a crawler, never a 500 (buyers behave the same).
    private static string Encode(AuditEvent e) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{e.OccurredAtUtc.Ticks}|{e.Id}"))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static (DateTime At, Guid Id)? Decode(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor)) return null;
        try
        {
            var padded = cursor.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(padded)).Split('|');
            return (new DateTime(long.Parse(parts[0]), DateTimeKind.Utc), Guid.Parse(parts[1]));
        }
        catch
        {
            // FormatException (non-base64, junk guid), IndexOutOfRange (no separator),
            // OverflowException (ticks beyond Int64), ArgumentOutOfRange (negative ticks).
            return null;
        }
    }
}
