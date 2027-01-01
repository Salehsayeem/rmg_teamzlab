using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.Modules.ProductEngineering.Domain;

namespace Rmg.IntegrationTests.Modules;

// Wave 3 hardening item 1: two concurrent creates with the same unique key both pass the
// service pre-check before either commits, so the loser hits the unique index (23505) — it must
// surface as the house 4xx problem code, never a 500 INTERNAL_ERROR. One side of each pair is
// Created; the other must be the tenant-unique duplicate problem.
public class DuplicateRaceTests : IntegrationTestBase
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

    private async Task<(HttpStatusCode A, string? CodeA, HttpStatusCode B, string? CodeB)> RaceAsync(
        string path, Func<object> body)
    {
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var send = () => Client.PostAsJsonAsync(path, body());
        var firstTask = send();
        var secondTask = send();
        await Task.WhenAll(firstTask, secondTask);

        var first = await DescribeAsync(await firstTask);
        var second = await DescribeAsync(await secondTask);
        return (first.Status, first.Code, second.Status, second.Code);
    }

    private static async Task<(HttpStatusCode Status, string? Code)> DescribeAsync(HttpResponseMessage r)
    {
        if (r.StatusCode is not (HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity or HttpStatusCode.Conflict))
            return (r.StatusCode, null);
        var body = await JsonDocument.ParseAsync(await r.Content.ReadAsStreamAsync());
        return (r.StatusCode, body.RootElement.TryGetProperty("code", out var c) ? c.GetString() : null);
    }

    [Fact]
    public async Task Concurrent_Buyer_Creates_Loser_Gets_House_4xx()
    {
        var (statusA, codeA, statusB, codeB) = await RaceAsync("/api/v1/ord/buyers", () => new
        {
            code = "BUY-RACE-01",
            name = "Race Buyer",
            country = "BD",
            currency = "USD",
            contacts = Array.Empty<object>(),
        });
        // Exactly one winner (201); the loser surfaces the house duplicate problem, never a 500.
        var (loserStatus, loserCode) = statusA == HttpStatusCode.Created ? (statusB, codeB) : (statusA, codeA);
        Assert.True(statusA == HttpStatusCode.Created || statusB == HttpStatusCode.Created,
            $"neither create succeeded: {statusA}/{codeA} + {statusB}/{codeB}");
        Assert.Equal("BUYER_CODE_TAKEN", loserCode);
    }

    [Fact]
    public async Task Concurrent_Material_Creates_Loser_Gets_House_4xx()
    {
        var (statusA, codeA, statusB, codeB) = await RaceAsync("/api/v1/pdm/materials", () => new
        {
            code = "RM-RACE-01",
            name = "Race Fabric",
            category = (string?)"Fabric",
            baseUomCode = "KG",
        });

        Assert.True(statusA == HttpStatusCode.Created || statusB == HttpStatusCode.Created,
            $"neither create succeeded: {statusA}/{codeA} + {statusB}/{codeB}");
        Assert.Equal("DUPLICATE_CODE", statusA == HttpStatusCode.Created ? codeB : codeA);

        // The loser's failed insert took its staged audit + outbox rows down with it (one
        // SaveChanges): exactly one pair, for the one material that exists.
        var material = await Db.Set<Material>().IgnoreQueryFilters().SingleAsync(m => m.Code == "RM-RACE-01");
        var audit = Assert.Single(await Db.Set<AuditEvent>().ToListAsync(), a => a.Command == "pdm.material.create");
        Assert.Equal(material.Id.ToString(), audit.EntityId);
        var outbox = Assert.Single(await Db.Set<OutboxMessage>().ToListAsync(),
            o => o.EventType == "pdm.material.master.created.v1");
        Assert.Equal(material.Id, outbox.AggregateId);
    }

    [Fact]
    public async Task Concurrent_User_Creates_Loser_Gets_House_4xx()
    {
        var (statusA, codeA, statusB, codeB) = await RaceAsync("/api/v1/iam/users", () => new
        {
            email = "race@tzl.demo",
            displayName = "Race",
            password = "Race#12345",
            roleCodes = Array.Empty<string>(),
        });

        Assert.True(statusA == HttpStatusCode.Created || statusB == HttpStatusCode.Created,
            $"neither create succeeded: {statusA}/{codeA} + {statusB}/{codeB}");
        Assert.Equal("EMAIL_TAKEN", statusA == HttpStatusCode.Created ? codeB : codeA);
    }
}
