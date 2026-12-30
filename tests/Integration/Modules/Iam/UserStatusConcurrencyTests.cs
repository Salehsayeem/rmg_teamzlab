using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.Database;
using Rmg.IntegrationTests.Common;
using Rmg.Modules.Identity.Domain;

namespace Rmg.IntegrationTests.Modules.Iam;

// SetStatusAsync under a genuine race: two toggles that both read the same row must not both win.
// HeldRowLock forces the interleaving — the user's row lock is held until BOTH writes are queued
// on it — so the loser's write really does miss its snapshot. It answers 409
// USER_REVISION_CONFLICT (never a 500), writes no audit row, and its retry wins.
public class UserStatusConcurrencyTests : IntegrationTestBase
{
    private static string AdminPassword =>
        Environment.GetEnvironmentVariable("Seed__AdminPassword") ?? Seeder.DefaultAdminPassword;

    private async Task<string> AdminTokenAsync()
    {
        await Seeder.SeedAsync(Db);
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "admin@tzl.demo", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync());
        return body.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private async Task<Guid> CreateUserAsync(string token, string email)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var response = await Client.PostAsJsonAsync("/api/v1/iam/users",
            new { email, displayName = "Race", password = "Race#12345", roleCodes = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ToggleAsync(Guid userId, bool isActive) =>
        Client.PostAsJsonAsync($"/api/v1/iam/users/{userId}/status", new { isActive });

    [Fact]
    public async Task ConcurrentToggles_OneWins_Loser_409_UserRevisionConflict()
    {
        var token = await AdminTokenAsync();
        var userId = await CreateUserAsync(token, "status-race@tzl.demo");

        HttpResponseMessage deactivate, activate;
        await using (var held = await HeldRowLock.TakeAsync(ConnectionString, "app_user", userId))
        {
            var first = ToggleAsync(userId, isActive: false);
            var second = ToggleAsync(userId, isActive: true);
            await held.WaitUntilQueuedAsync(writers: 2);
            await held.ReleaseAsync(); // both read the same row; now their writes race

            deactivate = await first;
            activate = await second;
        }

        var responses = new[] { deactivate, activate };
        var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        var statuses = responses.Select(r => r.StatusCode).ToArray();
        var losers = statuses.Count(s => s == HttpStatusCode.Conflict);
        var winners = statuses.Count(s => s == HttpStatusCode.OK);
        Assert.True(losers == 1 && winners == 1,
            $"expected one 200 and one 409, got {(int)statuses[0]} + {(int)statuses[1]}: {bodies[0]} | {bodies[1]}");

        var loserIndex = statuses[0] == HttpStatusCode.Conflict ? 0 : 1;
        Assert.Equal("USER_REVISION_CONFLICT",
            JsonDocument.Parse(bodies[loserIndex]).RootElement.GetProperty("code").GetString());

        // The winner's answer is the stored truth, and it is the ONLY status audit row — the loser's
        // failed write staged none.
        var winnerIsActive = loserIndex == 0; // responses[1] (activate) won when the deactivate lost
        var row = await Db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Id == userId);
        Assert.Equal(winnerIsActive, row.IsActive);
        Assert.Equal(2, row.Revision); // exactly one bump
        var audit = Assert.Single(await Db.Set<AuditEvent>().ToListAsync(), a => a.Command == "iam.user.status.set");
        Assert.Equal(userId.ToString(), audit.EntityId);

        // The 409 is retryable: the loser re-reads the fresh row and wins.
        var retry = await ToggleAsync(userId, !winnerIsActive);
        Assert.True(retry.StatusCode == HttpStatusCode.OK,
            $"retry after 409 failed: {(int)retry.StatusCode} {await retry.Content.ReadAsStringAsync()}");
        Assert.Equal(!winnerIsActive,
            (await Db.Set<AppUser>().AsNoTracking().SingleAsync(u => u.Id == userId)).IsActive);
    }
}
