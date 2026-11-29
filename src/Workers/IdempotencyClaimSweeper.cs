using Microsoft.EntityFrameworkCore;
using Rmg.Database;

namespace Rmg.Workers;

// Wave 3 item 5: reclaims idempotency claims stranded Pending by a crash mid-flight (the filter commits
// the claim before the endpoint runs, so without this the key 409s forever). Accepted race: a request
// still executing past the TTL loses its claim and that one request fails after completion — TTL ≫ any real request.
public sealed class IdempotencyClaimSweeper(
    IServiceScopeFactory scopes,
    ILogger<IdempotencyClaimSweeper> log) : BackgroundService
{
    public const int TtlMinutes = 15;
    internal static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(60);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var deleted = await RunSweepAsync(stoppingToken);
                if (deleted > 0)
                    log.LogInformation("Idempotency sweeper reclaimed {Count} stranded claim(s)", deleted);
                await Task.Delay(SweepInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                // a failed tick (transient DB error) must not stop the host
                log.LogError(ex, "Idempotency sweep tick failed; retrying next interval");
            }
        }
    }

    // Public so tests (and a future triggered mode) can run one sweep without the interval loop.
    // Returns the number of rows deleted.
    public async Task<int> RunSweepAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RmgDbContext>();
        return await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM idempotency_record WHERE response_status = 0 AND created_at_utc < {DateTime.UtcNow.AddMinutes(-TtlMinutes)}",
            ct);
    }
}
