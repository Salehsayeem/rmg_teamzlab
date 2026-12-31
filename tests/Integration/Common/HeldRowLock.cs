using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Rmg.Database;

namespace Rmg.IntegrationTests.Common;

// Forces a read-then-write race instead of hoping for one. Something blocks a request's write on
// the holder's own connection inside an open transaction: a row lock (TakeAsync) — the request
// still reads the committed row, then queues its UPDATE behind the lock — or an uncommitted insert
// that holds a unique-index entry (HoldAsync). ReleaseAsync rolls back, so the queued writes race
// each other; CommitAsync commits, so the queued writes find their snapshot stale (a rewritten row)
// or their index entry taken, and lose.
public sealed class HeldRowLock : IAsyncDisposable
{
    private const int TimeoutSeconds = 30;

    private readonly RmgDbContext _holder;
    private readonly RmgDbContext _probe;
    private readonly string _blockingSql;
    private readonly string? _bumpSql;
    private IDbContextTransaction? _transaction;

    private HeldRowLock(RmgDbContext holder, RmgDbContext probe, string blockingSql, string? bumpSql)
    {
        _holder = holder;
        _probe = probe;
        _blockingSql = blockingSql;
        _bumpSql = bumpSql;
    }

    // Row lock on one row. CommitAsync() with no argument rewrites the row first, so a queued
    // write guarded by xmin finds its snapshot stale.
    public static Task<HeldRowLock> TakeAsync(string connectionString, string table, Guid id) =>
        HoldAsync(connectionString,
            $"SELECT 1 FROM {table} WHERE id = '{id}' FOR UPDATE",
            $"UPDATE {table} SET revision = revision WHERE id = '{id}'");

    // `blockingSql` runs on the holder's connection and stays uncommitted until Release/Commit.
    public static async Task<HeldRowLock> HoldAsync(string connectionString, string blockingSql, string? bumpSql = null)
    {
        var holder = FreshContext(connectionString);
        var held = new HeldRowLock(holder, FreshContext(connectionString), blockingSql, bumpSql);
        try
        {
            held._transaction = await holder.Database.BeginTransactionAsync();
            await holder.Database.ExecuteSqlRawAsync(blockingSql);
            return held;
        }
        catch
        {
            await held.DisposeAsync();
            throw;
        }
    }

    // Waits until `writers` writes (INSERT / UPDATE / DELETE of this database) sit in a lock wait
    // behind the block. Any table: which statement queues depends on the command's statement
    // order — an accept inserts its new user before it stamps the invite, or the other way round.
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
            queued = sessions.Count(s => s.WaitEventType == "Lock" && IsWrite(s.Query));
            if (queued < writers) await Task.Delay(50);
        }
        if (queued < writers)
            throw new TimeoutException(
                $"{queued} of {writers} write(s) never queued behind: {_blockingSql}; last seen: {Describe(sessions)}");
    }

    // Lets the queued writes race each other against the unchanged committed state.
    public async Task ReleaseAsync()
    {
        await _transaction!.RollbackAsync();
        await _transaction.DisposeAsync();
        _transaction = null;
    }

    // Commits what the holder did (after its bump rewrite, if it holds a row lock).
    public Task CommitAsync() => CommitCoreAsync(_bumpSql);

    // Lands `writeBeforeCommit` first, then commits: a concurrent write the queued writes lose to.
    public Task CommitAsync(string writeBeforeCommit) => CommitCoreAsync(writeBeforeCommit);

    private async Task CommitCoreAsync(string? writeBeforeCommit)
    {
        if (writeBeforeCommit is not null)
            await _holder.Database.ExecuteSqlRawAsync(writeBeforeCommit);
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

    private static bool IsWrite(string? query) =>
        query?.StartsWith("INSERT INTO ") == true
        || query?.StartsWith("UPDATE ") == true
        || query?.StartsWith("DELETE FROM ") == true;

    private static string Describe(IEnumerable<SessionRow> sessions) =>
        string.Join(" ; ", sessions.Select(s => $"{s.WaitEventType}/{s.Query}"));

    // Property names map the SQL column aliases — SqlQuery<T> binds them positionally.
    private sealed record SessionRow(string? WaitEventType, string? Query);
}
