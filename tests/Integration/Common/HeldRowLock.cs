using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Rmg.Database;

namespace Rmg.IntegrationTests.Common;

// Forces a read-then-write race instead of hoping for one. The lock sits on its own connection in
// an open transaction: a request still reads the committed row, then queues its UPDATE behind the
// lock. ReleaseAsync rolls back, so the queued writes race each other; CommitAsync first rewrites
// the row (a newer xmin), so every queued write finds its snapshot stale and loses.
public sealed class HeldRowLock : IAsyncDisposable
{
    private const int TimeoutSeconds = 30;

    private readonly RmgDbContext _holder;
    private readonly RmgDbContext _probe;
    private readonly string _table;
    private readonly Guid _id;
    private IDbContextTransaction? _transaction;

    private HeldRowLock(RmgDbContext holder, RmgDbContext probe, string table, Guid id)
    {
        _holder = holder;
        _probe = probe;
        _table = table;
        _id = id;
    }

    public static async Task<HeldRowLock> TakeAsync(string connectionString, string table, Guid id)
    {
        var holder = FreshContext(connectionString);
        var held = new HeldRowLock(holder, FreshContext(connectionString), table, id);
        try
        {
            held._transaction = await holder.Database.BeginTransactionAsync();
            _ = await holder.Database.SqlQueryRaw<int>($"SELECT 1 AS \"Value\" FROM {table} WHERE id = '{id}' FOR UPDATE")
                .ToListAsync();
            return held;
        }
        catch
        {
            await held.DisposeAsync();
            throw;
        }
    }

    // Waits until `writers` UPDATEs of the locked table sit in a lock wait on the held row.
    public async Task WaitUntilQueuedAsync(int writers)
    {
        var deadline = DateTime.UtcNow.AddSeconds(TimeoutSeconds);
        List<SessionRow> sessions = [];
        var queued = 0;
        while (DateTime.UtcNow < deadline && queued < writers)
        {
            // Own connection: pg_stat_activity is read once per transaction, so polling from the
            // holding transaction would keep serving the snapshot taken before the writes arrived.
            sessions = await _probe.Database.SqlQuery<SessionRow>($"""
                SELECT wait_event_type AS "WaitEventType", left(query, 60) AS "Query"
                FROM pg_stat_activity
                WHERE datname = current_database() AND pid <> pg_backend_pid()
                """).ToListAsync();
            queued = sessions.Count(s => s.WaitEventType == "Lock" && s.Query?.StartsWith("UPDATE " + _table) == true);
            if (queued < writers) await Task.Delay(50);
        }
        if (queued < writers)
            throw new TimeoutException(
                $"{queued} of {writers} write(s) never queued on the {_table} row lock; last seen: {Describe(sessions)}");
    }

    // Lets the queued writes race each other for the unchanged row.
    public async Task ReleaseAsync()
    {
        await _transaction!.RollbackAsync();
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    // Lands a concurrent write first (writeBeforeCommit, else a no-op rewrite that only bumps the
    // xmin), so each queued write misses its snapshot.
    public async Task CommitAsync(string? writeBeforeCommit = null)
    {
        if (writeBeforeCommit is not null)
            await _holder.Database.ExecuteSqlRawAsync(writeBeforeCommit);
        else
            await _holder.Database.ExecuteSqlRawAsync($"UPDATE {_table} SET revision = revision WHERE id = '{_id}'");
        await _transaction!.CommitAsync();
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null) await ReleaseAsync();
        await _probe.DisposeAsync();
        await _holder.DisposeAsync();
    }

    private static RmgDbContext FreshContext(string connectionString) =>
        new(new DbContextOptionsBuilder<RmgDbContext>().UseNpgsql(connectionString).Options);

    private static string Describe(IEnumerable<SessionRow> sessions) =>
        string.Join(" ; ", sessions.Select(s => $"{s.WaitEventType}/{s.Query}"));

    // Property names map the SQL column aliases — SqlQuery<T> binds them positionally.
    private sealed record SessionRow(string? WaitEventType, string? Query);
}
