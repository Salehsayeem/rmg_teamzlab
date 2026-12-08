using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Merchandising.Domain;
using Rmg.Modules.Organization.Domain;
using Rmg.Modules.ProductEngineering.Domain;
using Rmg.Modules.Sampling.Domain;

namespace Rmg.IntegrationTests;

// Sampling pilot slice (plan 2026-11-30-sampling-backend): the sampling-round command surface.
// A round is created against an Approved style version (422 STYLE_VERSION_NOT_APPROVED — you sample
// an approved design; no BOM prerequisite, unlike costing), moves Draft → Sent (smp.round.edit) and
// Sent → Approved | Rejected (smp.round.approve; reject needs a reason → 400 field error; decisions
// are maker-checker-guarded but NOT revision-guarded, ruling R-SMP-5). Junk round type → 400
// VALIDATION_FAILED per-field. Every command emits one outbox row (smp.sampling.round.changed.v1)
// + one audit row (smp.sampling_round) in the same transaction. Direct row asserts use
// IgnoreQueryFilters() (fail-closed tenant filter — see BomEndpointTests).
public class SamplingEndpointTests : IntegrationTestBase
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

    // Style → approve only: sampling pins an Approved version (no BOM prerequisite — R-SMP-5).
    private async Task<Guid> CreateApprovedVersionAsync(string token, Guid buyerId, string styleCode)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = styleCode,
            name = "Sampling Style",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        Assert.True(style.StatusCode == HttpStatusCode.Created,
            $"style create failed: {(int)style.StatusCode} {await style.Content.ReadAsStringAsync()}");
        var styleId = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK,
            (await Client.PostAsync($"/api/v1/pdm/styles/{styleId}/approve", null)).StatusCode);
        return (await JsonDocument.ParseAsync(
                await (await Client.GetAsync($"/api/v1/pdm/styles/{styleId}")).Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> CreateRoundAsync(string token, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsJsonAsync("/api/v1/smp/sampling-rounds", payload);
    }

    private static object ValidRoundPayload(Guid styleVersionId, string code = "SMP-LC-01", string roundType = "Fit") => new
    {
        code,
        styleVersionId,
        roundType,
        notes = "Strike-off approved; send to buyer",
    };

    private Task<HttpResponseMessage> SendAsync(string token, Guid roundId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/smp/sampling-rounds/{roundId}/send", null);
    }

    private Task<HttpResponseMessage> ApproveAsync(string token, Guid roundId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/smp/sampling-rounds/{roundId}/approve", null);
    }

    private Task<HttpResponseMessage> RejectAsync(string token, Guid roundId, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsJsonAsync($"/api/v1/smp/sampling-rounds/{roundId}/reject", payload);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    // Failure messages carry the response body: a bare status diff hides which problem fired.
    private static async Task AssertUnprocessableAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"expected 422, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task SamplingLifecycle_Create_Send_Approve()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-LC");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-LC");

        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId));
        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"create failed: {(int)created.StatusCode} {await created.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var roundId = data.GetProperty("id").GetGuid();
        Assert.Equal("Draft", data.GetProperty("status").GetString());
        Assert.Equal(1, data.GetProperty("revision").GetInt32());
        Assert.Equal("Fit", data.GetProperty("roundType").GetString());

        var sent = await SendAsync(token, roundId);
        Assert.True(sent.StatusCode == HttpStatusCode.OK,
            $"send failed: {(int)sent.StatusCode} {await sent.Content.ReadAsStringAsync()}");
        var sentData = (await JsonDocument.ParseAsync(await sent.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Sent", sentData.GetProperty("status").GetString());
        Assert.Equal(2, sentData.GetProperty("revision").GetInt32());
        Assert.NotNull(sentData.GetProperty("sentAtUtc"));

        var approved = await ApproveAsync(token, roundId);
        Assert.True(approved.StatusCode == HttpStatusCode.OK,
            $"approve failed: {(int)approved.StatusCode} {await approved.Content.ReadAsStringAsync()}");
        var approvedData = (await JsonDocument.ParseAsync(await approved.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Approved", approvedData.GetProperty("status").GetString());
        Assert.Equal(3, approvedData.GetProperty("revision").GetInt32());
        Assert.NotNull(approvedData.GetProperty("decisionAtUtc"));

        var row = await Db.Set<SamplingRound>().IgnoreQueryFilters().SingleAsync(r => r.Id == roundId);
        Assert.Equal("Approved", row.Status);
        Assert.Equal(3, row.Revision);

        // Three commands → three outbox rows + three audit rows, exact event/command names.
        var outboxRows = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == roundId).ToListAsync();
        Assert.Equal(3, outboxRows.Count);
        Assert.All(outboxRows, o => Assert.Equal("smp.sampling.round.changed.v1", o.EventType));
        Assert.All(outboxRows, o => Assert.Equal("Pending", o.Status));
        var auditRows = await Db.Set<AuditEvent>().Where(a => a.EntityId == roundId.ToString()).OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.Equal(["smp.sampling.create", "smp.sampling.send", "smp.sampling.approve"], auditRows.Select(a => a.Command).ToArray());
        Assert.All(auditRows, a => Assert.Equal("smp.sampling_round", a.EntityType));
    }

    [Fact]
    public async Task SamplingLifecycle_Create_Send_Reject()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-RJ");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-RJ");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-RJ-01", "Proto"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, roundId)).StatusCode);

        var rejected = await RejectAsync(token, roundId, new { reason = "Colour does not match the strike-off" });

        Assert.True(rejected.StatusCode == HttpStatusCode.OK,
            $"reject failed: {(int)rejected.StatusCode} {await rejected.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await rejected.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Rejected", data.GetProperty("status").GetString());
        Assert.Equal("Colour does not match the strike-off", data.GetProperty("rejectReason").GetString());
        Assert.Equal(3, data.GetProperty("revision").GetInt32());
        var row = await Db.Set<SamplingRound>().IgnoreQueryFilters().SingleAsync(r => r.Id == roundId);
        Assert.Equal("Colour does not match the strike-off", row.RejectReason);
    }

    [Fact]
    public async Task Send_Twice_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-ST");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-ST");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-ST-01"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, roundId)).StatusCode);

        var again = await SendAsync(token, roundId);

        await AssertUnprocessableAsync(again);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(again)).GetProperty("code").GetString());
        Assert.Equal("Sent", (await Db.Set<SamplingRound>().IgnoreQueryFilters().SingleAsync(r => r.Id == roundId)).Status);
        Assert.Equal(2, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == roundId.ToString())); // no second send audit
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == roundId)); // no second send outbox row
    }

    [Fact]
    public async Task Reject_WithoutReason_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-RR");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-RR");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-RR-01"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, roundId)).StatusCode);

        var rejected = await RejectAsync(token, roundId, new { reason = "   " });

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var problem = await ProblemAsync(rejected);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains("reason"), $"field error missing: {errors}");
        Assert.Equal("Sent", (await Db.Set<SamplingRound>().IgnoreQueryFilters().SingleAsync(r => r.Id == roundId)).Status);
    }

    [Fact]
    public async Task Approve_WithoutPerm_403()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-PM");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-PM");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-PM-01"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, roundId)).StatusCode);

        // A sampling coordinator: read/create/edit but NOT approve — decisions must be forbidden.
        var hasher = new PasswordHasher<AppUser>();
        var coordinator = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = "smp-coordinator@tzl.demo",
            DisplayName = "Sampling Coordinator",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        coordinator.PasswordHash = hasher.HashPassword(coordinator, AdminPassword);
        var role = new Role
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "SamplingCoordinator",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.AddRange(coordinator, role,
            new RolePermission { RoleId = role.Id, PermissionCode = "smp.round.read" },
            new RolePermission { RoleId = role.Id, PermissionCode = "smp.round.create" },
            new RolePermission { RoleId = role.Id, PermissionCode = "smp.round.edit" },
            new UserRole { TenantId = tenantId, UserId = coordinator.Id, RoleId = role.Id });
        await Db.SaveChangesAsync();
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = coordinator.Email, password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var coordinatorToken = (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString();

        var approved = await ApproveAsync(coordinatorToken!, roundId);

        Assert.Equal(HttpStatusCode.Forbidden, approved.StatusCode);
        Assert.Equal("PERMISSION_DENIED", (await ProblemAsync(approved)).GetProperty("code").GetString());
        Assert.Equal("Sent", (await Db.Set<SamplingRound>().IgnoreQueryFilters().SingleAsync(r => r.Id == roundId)).Status);
    }

    [Fact]
    public async Task Approve_MakerChecker_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-MK");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-MK");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-MK-01"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, roundId)).StatusCode); // the maker may send their own round

        // The flag matters at decision time: flipping it only now keeps the style journey above
        // (an approve by the same admin) unaffected — OrderEndpointTests' maker-checker trick.
        var tenant = await Db.Set<Tenant>().SingleAsync();
        tenant.RequireMakerChecker = true;
        await Db.SaveChangesAsync();

        var approved = await ApproveAsync(token, roundId);

        await AssertUnprocessableAsync(approved);
        Assert.Equal("MAKER_CHECKER_VIOLATION", (await ProblemAsync(approved)).GetProperty("code").GetString());
        Assert.Equal("Sent", (await Db.Set<SamplingRound>().IgnoreQueryFilters().SingleAsync(r => r.Id == roundId)).Status);
    }

    [Fact]
    public async Task Create_DraftVersion_422_STYLE_VERSION_NOT_APPROVED()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-DV");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = "STY-SMP-DV",
            name = "Draft Version Style",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        Assert.Equal(HttpStatusCode.Created, style.StatusCode);
        var versionId = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();

        var response = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-DV-01"));

        await AssertUnprocessableAsync(response);
        Assert.Equal("STYLE_VERSION_NOT_APPROVED", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_UnknownVersion_404()
    {
        var token = await AdminTokenAsync();
        var payload = ValidRoundPayload(Guid.NewGuid(), "SMP-UNK-01");

        var response = await CreateRoundAsync(token, payload);

        Assert.True(response.StatusCode == HttpStatusCode.NotFound,
            $"unknown version → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        // A problem+json body (not an empty route-miss 404): the route exists and the version lookup failed.
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Create_BadRoundType_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-RT");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-RT");

        var junk = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidRoundPayload(versionId, "SMP-RT-01")))!.AsObject();
        junk["roundType"] = "Fit2";
        var response = await CreateRoundAsync(token, junk);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains("roundType"), $"field error missing: {errors}");
        Assert.Equal(0, await Db.Set<SamplingRound>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("SMP-RT-")));
    }

    [Fact]
    public async Task Create_DuplicateCode_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-DUP");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-DUP");
        Assert.Equal(HttpStatusCode.Created,
            (await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-DUP-01"))).StatusCode);

        var second = await CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-DUP-01"));

        await AssertUnprocessableAsync(second);
        Assert.Equal("SMP_ROUND_CODE_TAKEN", (await ProblemAsync(second)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Concurrent_Creates_SameCode_Loser_Gets_House_4xx()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-RACE");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMP-RACE");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var send = () => CreateRoundAsync(token, ValidRoundPayload(versionId, "SMP-RACE-01"));
        // Start BOTH before awaiting: sequential awaits never overlap, so the loser would always
        // exit via the pre-check and the 23505 → house-problem backstop would go untested (the
        // costing race pin and DuplicateRaceTests both start-both-then-await — final review fix).
        var firstTask = send();
        var secondTask = send();
        var first = await firstTask;
        var second = await secondTask;

        var statuses = new[] { first.StatusCode, second.StatusCode };
        Assert.True(statuses.Contains(HttpStatusCode.Created),
            $"neither create succeeded: {(int)first.StatusCode} + {(int)second.StatusCode}");
        var loser = first.StatusCode == HttpStatusCode.Created ? second : first;
        await AssertUnprocessableAsync(loser);
        Assert.Equal("SMP_ROUND_CODE_TAKEN", (await ProblemAsync(loser)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CrossTenant_SamplingRoundId_404()
    {
        var token = await AdminTokenAsync();

        // Rival world: tenant → buyer → style → version → sampling round, inserted directly
        // (parents committed before the round — the raw composite FK is invisible to EF's sort).
        var rivalTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        var rivalRoundId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-S", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = rivalBuyerId, TenantId = rivalTenantId, Code = "BUY-RIVS", Name = "Rival Buyer S",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = rivalStyleId, TenantId = rivalTenantId, Code = "STY-RIVS", Name = "Rival Style S",
                BuyerId = rivalBuyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = rivalVersionId, TenantId = rivalTenantId, StyleId = rivalStyleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.Add(new SamplingRound
        {
            Id = rivalRoundId, TenantId = rivalTenantId, Code = "SMP-RIVS-01", StyleVersionId = rivalVersionId,
            RoundType = "Fit", RequestedAtUtc = now, Status = "Draft", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var response = await Client.GetAsync($"/api/v1/smp/sampling-rounds/{rivalRoundId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task List_Pagination_Cursor()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMP-PG");
        var styleId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Style
            {
                Id = styleId, TenantId = tenantId, Code = "STY-SMP-PG", Name = "Pagination Style",
                BuyerId = buyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = versionId, TenantId = tenantId, StyleId = styleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync(); // parents first: the raw sampling FK sorts outside EF's insert plan
        // Codes sort before the boot-seeded SMP-001 demo round, so first-page assertions hold
        // regardless of whether the Development boot's demo seed has run on this scratch DB.
        Db.AddRange(new[] { "SMP-000-PG-01", "SMP-000-PG-02", "SMP-000-PG-03" }.Select(code => new SamplingRound
        {
            Id = Guid.NewGuid(), TenantId = tenantId, Code = code, StyleVersionId = versionId,
            RoundType = "Proto", RequestedAtUtc = now, Status = "Draft", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        }));
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var page1 = await Client.GetAsync("/api/v1/smp/sampling-rounds?pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page1.StatusCode);
        var page1Body = await JsonDocument.ParseAsync(await page1.Content.ReadAsStreamAsync());
        var page1Data = page1Body.RootElement.GetProperty("data");
        Assert.True(page1Data.GetArrayLength() == 2,
            $"page1 body: {page1Body.RootElement}");
        Assert.Equal("SMP-000-PG-01", page1Data[0].GetProperty("code").GetString());
        Assert.Equal("SMP-000-PG-02", page1Data[1].GetProperty("code").GetString());
        var cursor = page1Body.RootElement.GetProperty("meta").GetProperty("nextCursor").GetString();
        Assert.Equal("SMP-000-PG-02", cursor);

        var page2 = await Client.GetAsync("/api/v1/smp/sampling-rounds?pageSize=2&cursor=SMP-000-PG-02");
        var page2Body = await JsonDocument.ParseAsync(await page2.Content.ReadAsStreamAsync());
        var page2Data = page2Body.RootElement.GetProperty("data");
        Assert.Equal(2, page2Data.GetArrayLength());
        Assert.Equal("SMP-000-PG-03", page2Data[0].GetProperty("code").GetString());
        Assert.Equal("SMP-001", page2Data[1].GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, page2Body.RootElement.GetProperty("meta").GetProperty("nextCursor").ValueKind);
    }

    // The seed's SMP-001 (plan ruling R-SMP-6): a Sent Fit round against STY-001 v1. Idempotent.
    [Fact]
    public async Task DemoSeed_ProducesSmp001()
    {
        await Seeder.SeedAsync(Db);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoSamplingSeedAsync(Db);
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var list = await Client.GetAsync("/api/v1/smp/sampling-rounds?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var rounds = (await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var smp001 = rounds.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "SMP-001");
        Assert.Equal("Sent", smp001.GetProperty("status").GetString());
        Assert.Equal("Fit", smp001.GetProperty("roundType").GetString());

        // Idempotent: re-running the sampling demo seed adds nothing.
        await Seeder.DemoSamplingSeedAsync(Db);
        var after = await Client.GetAsync("/api/v1/smp/sampling-rounds?pageSize=100");
        var roundsAfter = (await JsonDocument.ParseAsync(await after.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Single(roundsAfter.EnumerateArray().Where(r => r.GetProperty("code").GetString() == "SMP-001"));
    }

    private async Task<Guid> SeedBuyerAsync(Guid tenantId, string code)
    {
        var buyer = new Buyer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = "Sampling Test Buyer",
            Country = "BD",
            Currency = "USD",
            Status = "Active",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.Add(buyer);
        await Db.SaveChangesAsync();
        return buyer.Id;
    }

    private async Task<HttpResponseMessage> PutRoundAsync(string token, Guid id, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return await Client.PutAsJsonAsync($"/api/v1/smp/sampling-rounds/{id}", payload);
    }

    [Fact]
    public async Task UpdateSamplingRound_200_FieldsChanged_AuditOutboxAtomic()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMPUPD");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMPUPD");
        var otherVersionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMPUPD2");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, code: "SMP-UPD"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var response = await PutRoundAsync(token, roundId, new
        {
            styleVersionId = otherVersionId,
            roundType = "Proto",
            notes = "Switched to proto after buyer feedback",
            expectedRevision = 1,
        });

        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"update failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal(otherVersionId, data.GetProperty("styleVersionId").GetGuid());
        Assert.Equal("Proto", data.GetProperty("roundType").GetString());
        Assert.Equal(2, data.GetProperty("revision").GetInt32());

        // Create + update: two outbox rows on the aggregate; distinct audit commands.
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == roundId));
        var auditCommands = await Db.Set<AuditEvent>().Where(a => a.EntityId == roundId.ToString())
            .Select(a => a.Command).ToArrayAsync();
        Assert.Equal(["smp.sampling.create", "smp.sampling.update"], auditCommands);
    }

    [Fact]
    public async Task UpdateSamplingRound_StaleRevision_409()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMPSTALE");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMPSTALE");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, code: "SMP-STALE"));
        var roundId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var response = await PutRoundAsync(token, roundId,
            new { styleVersionId = versionId, roundType = "Fit", expectedRevision = 99 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("SMP_ROUND_REVISION_CONFLICT", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateSamplingRound_AfterSent_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SMPLOCK");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-SMPLOCK");
        var created = await CreateRoundAsync(token, ValidRoundPayload(versionId, code: "SMP-LOCK"));
        var roundData = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync())).RootElement.GetProperty("data");
        var roundId = roundData.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await SendAsync(token, roundId)).StatusCode);

        var response = await PutRoundAsync(token, roundId,
            new { styleVersionId = versionId, roundType = "Fit", expectedRevision = 2 });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("INVALID_STATE", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateSamplingRound_CrossTenant_404()
    {
        var token = await AdminTokenAsync();

        // The rival chain: sampling_round's composite FK needs a rival (tenant, style_version).
        var otherTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        Db.AddRange(new Tenant
        {
            Id = otherTenantId, Name = "Rival Ltd.", Code = "RIV", DefaultLocale = "en",
            RequireMakerChecker = false, Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        }, new Buyer
        {
            Id = rivalBuyerId, TenantId = otherTenantId, Code = "BUY-RIV", Name = "Rival Buyer",
            Country = "BD", Currency = "USD", Status = "Active", Revision = 1,
            CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        }, new Style
        {
            Id = rivalStyleId, TenantId = otherTenantId, Code = "STY-RIV", Name = "Rival Style",
            BuyerId = rivalBuyerId, Status = "Approved", Revision = 1,
            CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        }, new StyleVersion
        {
            Id = rivalVersionId, TenantId = otherTenantId, StyleId = rivalStyleId, Version = 1,
            Status = "Approved", Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        });
        // Two saves: no navigations between the entities, so the round must insert after its FK chain.
        await Db.SaveChangesAsync();
        Db.Add(new SamplingRound
        {
            Id = Guid.NewGuid(), TenantId = otherTenantId, Code = "SMP-RIV", StyleVersionId = rivalVersionId,
            RoundType = "Fit", RequestedAtUtc = DateTime.UtcNow, Status = "Draft", Revision = 1,
            CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();
        var rivalRoundId = await Db.Set<SamplingRound>().IgnoreQueryFilters()
            .Where(r => r.TenantId == otherTenantId).Select(r => r.Id).SingleAsync();

        var response = await PutRoundAsync(token, rivalRoundId,
            new { styleVersionId = rivalVersionId, roundType = "Fit", expectedRevision = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("NOT_FOUND", problem.RootElement.GetProperty("code").GetString());
    }
}
