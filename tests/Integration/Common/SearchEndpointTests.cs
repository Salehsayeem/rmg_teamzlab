using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.Database;
using Rmg.Modules.Merchandising.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests;

// Global search (GET /api/v1/search): one query over every module's listable records, filtered by
// the caller's read permissions and pinned to the caller's tenant. Each module registers its own
// ISearchSource; this pins the orchestration contract — kinds, permission filtering, tenant
// scoping, the two-character floor and the per-kind cap.
public class SearchEndpointTests : IntegrationTestBase
{
    private static string AdminPassword =>
        Environment.GetEnvironmentVariable("Seed__AdminPassword") ?? Seeder.DefaultAdminPassword;

    // The whole demo dataset (buyer, style, BOM, order + the four pilot slices) so every kind
    // has a row to find.
    private async Task SeedDemoAsync()
    {
        await Seeder.SeedAsync(Db, AdminPassword);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoCostingSeedAsync(Db);
        await Seeder.DemoSamplingSeedAsync(Db);
        await Seeder.DemoProductionSeedAsync(Db);
        await Seeder.DemoShipmentSeedAsync(Db);
    }

    private async Task<string> LoginAsync(string email, string password)
    {
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        await SeedDemoAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", await LoginAsync("admin@tzl.demo", AdminPassword));
        return Client;
    }

    // An approver holds the read permissions of every pilot module except iam.user.read.
    private async Task<HttpClient> ApproverClientAsync()
    {
        await SeedDemoAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", await LoginAsync("admin@tzl.demo", AdminPassword));
        var created = await Client.PostAsJsonAsync("/api/v1/iam/users", new
        {
            email = "search-approver@tzl.demo",
            displayName = "Search Approver",
            password = "Approver#12345",
            roleCodes = new[] { "Approver" },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Client.DefaultRequestHeaders.Authorization = new("Bearer", await LoginAsync("search-approver@tzl.demo", "Approver#12345"));
        return Client;
    }

    private static async Task<JsonElement> SearchDataAsync(HttpClient client, string query)
    {
        var response = await client.GetAsync($"/api/v1/search{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
    }

    private static string[] Kinds(JsonElement data) =>
        data.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("kind").GetString()!).ToArray();

    private static JsonElement Group(JsonElement data, string kind) =>
        data.GetProperty("groups").EnumerateArray().Single(g => g.GetProperty("kind").GetString() == kind);

    private static string[] Codes(JsonElement group) =>
        group.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("code").GetString()!).ToArray();

    [Fact]
    public async Task Search_FindsDemoRows_AcrossKinds_CaseInsensitive()
    {
        var client = await AdminClientAsync();

        // Lower-case query against upper-case codes: matching is case-insensitive.
        var data = await SearchDataAsync(client, "?q=001");

        Assert.Equal("001", data.GetProperty("query").GetString());
        Assert.Equal(
            new[] { "buyers", "orders", "styles", "costing", "sampling", "production", "shipment" },
            Kinds(data));
        Assert.Equal(new[] { "BUY-001" }, Codes(Group(data, "buyers")));
        Assert.Equal(new[] { "ORD-001" }, Codes(Group(data, "orders")));
        Assert.Equal(new[] { "STY-001" }, Codes(Group(data, "styles")));
        var style = Group(data, "styles").GetProperty("hits")[0];
        Assert.Equal("Approved", style.GetProperty("status").GetString());
        Assert.Equal("STY-001", style.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(style.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrEmpty(style.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Search_HidesKinds_TheCallerCannotRead()
    {
        var admin = await AdminClientAsync();
        var adminData = await SearchDataAsync(admin, "?q=admin");
        Assert.Contains("users", Kinds(adminData));
        Assert.Equal(new[] { "admin@tzl.demo" }, Codes(Group(adminData, "users")));

        // Same tenant, same letters — the approver has no iam.user.read, so the users kind is absent
        // (not merely empty).
        var approver = await ApproverClientAsync();
        var approverData = await SearchDataAsync(approver, "?q=admin");
        Assert.DoesNotContain("users", Kinds(approverData));
    }

    [Fact]
    public async Task Search_IsTenantScoped()
    {
        var client = await AdminClientAsync();

        // Another tenant's buyer, inserted directly — the ambient tenant filter plus the explicit
        // tenant predicate keep it out of this tenant's results.
        var otherBuyer = BuyerRow(Guid.NewGuid(), "RIVSRCH-XYZ");
        Db.AddRange(new Tenant
        {
            Id = otherBuyer.TenantId,
            Name = "Rival Ltd.",
            Code = "RIV",
            DefaultLocale = "en",
            RequireMakerChecker = false,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        }, otherBuyer);
        await Db.SaveChangesAsync();

        var data = await SearchDataAsync(client, "?q=RIVSRCH");

        Assert.Empty(data.GetProperty("groups").EnumerateArray());
    }

    [Fact]
    public async Task Search_TooShort_IsA400_FieldError()
    {
        var client = await AdminClientAsync();

        var response = await client.GetAsync("/api/v1/search?q=a");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("VALIDATION_FAILED", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("q", out _));
    }

    [Fact]
    public async Task Search_Missing_IsA400_FieldError()
    {
        var client = await AdminClientAsync();

        var response = await client.GetAsync("/api/v1/search");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("VALIDATION_FAILED", problem.RootElement.GetProperty("code").GetString());
        Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("q", out _));
    }

    [Fact]
    public async Task Search_Anonymous_401()
    {
        await SeedDemoAsync();

        var response = await Client.GetAsync("/api/v1/search?q=001");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Search_CapsEachKind()
    {
        var client = await AdminClientAsync();

        var tenantId = await Db.Set<Tenant>().Where(t => t.Code == "TZL").Select(t => t.Id).SingleAsync();
        Db.AddRange(Enumerable.Range(1, 7).Select(i => BuyerRow(tenantId, $"LIMSRCH-{i}")));
        await Db.SaveChangesAsync();

        var @default = await SearchDataAsync(client, "?q=LIMSRCH");
        Assert.Equal(5, Codes(Group(@default, "buyers")).Length);
        Assert.Equal($"LIMSRCH-1", Codes(Group(@default, "buyers"))[0]);

        var two = await SearchDataAsync(client, "?q=LIMSRCH&limit=2");
        Assert.Equal(2, Codes(Group(two, "buyers")).Length);

        // Above the ceiling the cap holds instead of paging the whole table.
        var ceiling = await SearchDataAsync(client, "?q=LIMSRCH&limit=500");
        Assert.True(Codes(Group(ceiling, "buyers")).Length <= 10);
    }

    private static Buyer BuyerRow(Guid tenantId, string code) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        Code = code,
        Name = $"Buyer {code}",
        Country = "BD",
        Currency = "USD",
        Status = "Active",
        Revision = 1,
        CreatedAtUtc = DateTime.UtcNow,
        CreatedBy = "test",
    };
}
