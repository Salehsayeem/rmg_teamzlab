using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;

namespace Rmg.Workers;

// Polls outbox.outbox_message for due Pending rows and drives them through IOutboxDelivery.
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopes,
    ILogger<OutboxDispatcher> log) : BackgroundService
{
    public const int BatchSize = 50;
    public const int MaxAttempts = 10;
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessDueBatchAsync(stoppingToken);
                // Full batch → drain continuously (a 10k backlog must not wait 5s between
                // 50-row batches); idle batches wait out the poll interval.
                if (processed < BatchSize)
                    await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                // a failed tick (poll query / SaveChanges transient error) must not stop the host
                log.LogError(ex, "Outbox dispatch tick failed; retrying next poll");
            }
        }
    }

    // Public so tests (and a future triggered mode) can run one batch without the poll loop.
    // Returns the number of messages claimed in the batch.
    public async Task<int> ProcessDueBatchAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RmgDbContext>();
        var delivery = scope.ServiceProvider.GetRequiredService<IOutboxDelivery>();

        // Wave 3 item 4: claim the batch inside an explicit transaction under FOR UPDATE SKIP
        // LOCKED — concurrent dispatchers only see unlocked rows, so no message is handed to two
        // workers; the locks release at commit. (No tenant query filter applies to this table.)
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;
        var batch = await db.Set<OutboxMessage>()
            .FromSqlInterpolated($"""
                SELECT * FROM outbox_message
                WHERE status = 'Pending' AND next_attempt_at_utc <= {now}
                ORDER BY next_attempt_at_utc
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            try
            {
                await delivery.DeliverAsync(message, ct);
                message.Status = "Processed";
                log.LogInformation("Outbox delivered {EventType} {EventId} for aggregate {AggregateId}",
                    message.EventType, message.Id, message.AggregateId);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // shutdown mid-delivery, not a delivery failure — leave attempts untouched; the
                // rethrow exits the batch before SaveChanges and ExecuteAsync exits cleanly
                throw;
            }
            catch (Exception ex)
            {
                message.Attempts++;
                if (message.Attempts >= MaxAttempts)
                {
                    message.Status = "Failed";
                    log.LogError(ex, "OUTBOX_DEAD_LETTER {EventType} {EventId} after {Attempts} attempts",
                        message.EventType, message.Id, message.Attempts);
                }
                else
                {
                    message.NextAttemptAtUtc = DateTime.UtcNow + Backoff(message.Attempts);
                    log.LogWarning(ex, "Outbox delivery failed {EventType} {EventId}, attempt {Attempts}, retry at {NextAttemptAtUtc}",
                        message.EventType, message.Id, message.Attempts, message.NextAttemptAtUtc);
                }
            }
        }

        if (batch.Count > 0)
            await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return batch.Count;
    }

    // Retry spec: next_attempt = UtcNow + 60s · 2^attempts, capped at 15 minutes.
    internal static TimeSpan Backoff(int attempts) =>
        TimeSpan.FromSeconds(Math.Min(60d * Math.Pow(2, attempts), 900d));
}
