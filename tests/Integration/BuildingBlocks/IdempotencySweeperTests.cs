using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rmg.BuildingBlocks.Idempotency;
using Rmg.Database;
using Rmg.Workers;

namespace Rmg.IntegrationTests.BuildingBlocks;

// Wave 3 item 5: the sweeper reclaims only stranded Pending claims — a recent Pending row (its owner
// may still be executing) and a completed response (the permanent replay cache) must survive a sweep.
public class IdempotencySweeperTests : IntegrationTestBase
{
    [Fact]
    public async Task Sweep_DeletesOnlyStrandedPendingClaims()
    {
        var stranded = Claim(responseStatus: 0, ageMinutes: 16);
        var fresh = Claim(responseStatus: 0, ageMinutes: 0);
        var completed = Claim(responseStatus: 200, ageMinutes: 16, responseJson: "{}");
        Db.AddRange(stranded, fresh, completed);
        await Db.SaveChangesAsync();

        var deleted = await RunSweep();

        Assert.Equal(1, deleted);
        await using var readBack = FreshContext();
        Assert.Equal(0, await CountOf(readBack, stranded)); // past-TTL Pending is stranded — reclaimed
        Assert.Equal(1, await CountOf(readBack, fresh));    // recent Pending: owner may still be executing
        Assert.Equal(1, await CountOf(readBack, completed)); // completed responses replay forever — never swept
    }

    private async Task<int> RunSweep()
    {
        var services = new ServiceCollection();
        services.AddDbContext<RmgDbContext>(o => o.UseNpgsql(ConnectionString));
        await using var provider = services.BuildServiceProvider();
        var sweeper = new IdempotencyClaimSweeper(
            provider.GetRequiredService<IServiceScopeFactory>(), new ListLogger());
        return await sweeper.RunSweepAsync();
    }

    // Own connection, no shared change tracker — read-backs assert what Postgres actually stored.
    private RmgDbContext FreshContext() =>
        new(new DbContextOptionsBuilder<RmgDbContext>().UseNpgsql(ConnectionString).Options);

    private static async Task<int> CountOf(RmgDbContext db, IdempotencyRecord row) =>
        await db.Set<IdempotencyRecord>().CountAsync(r =>
            r.TenantId == row.TenantId && r.Endpoint == row.Endpoint && r.KeyHash == row.KeyHash);

    private static IdempotencyRecord Claim(int responseStatus, int ageMinutes, string responseJson = "null") => new()
    {
        TenantId = Guid.NewGuid(),
        Endpoint = "/test/sweep-" + Guid.NewGuid().ToString("N"),
        KeyHash = Guid.NewGuid().ToString("N"),
        RequestHash = Guid.NewGuid().ToString("N"),
        ResponseStatus = responseStatus,
        ResponseJson = responseJson,
        CreatedAtUtc = DateTime.UtcNow.AddMinutes(-ageMinutes),
    };

    private sealed class ListLogger : ILogger<IdempotencyClaimSweeper>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
