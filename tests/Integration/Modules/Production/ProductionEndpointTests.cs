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
using Rmg.Modules.Production.Domain;

namespace Rmg.IntegrationTests;

// Production pilot slice (plan 2026-11-30-production-backend, R-ENG-1..7): the production-order
// command surface. An order is created against an Approved style version (422
// STYLE_VERSION_NOT_APPROVED — you produce an approved design), starts Draft and moves Draft →
// Released (final; the release freezes the engineering reference). Release is the single decision
// command: eng.order.release-gated, maker-checker-guarded, NOT revision-guarded (xmin backstop
// only — R-ENG-3). Releasing also needs a Released BOM on the version — the release captures it
// as the order's material list (422 NO_RELEASED_BOM without one; the capture itself is
// ProductionBomSnapshotTests' contract) — so every release journey here gives its version one.
// facilityId rides the wire as a nullable Guid and is stored + echoed but NOT
// enforced as a query filter in the pilot (tenant is the boundary — R-ENG-7 + documented on the
// controller). Duplicate (tenant_id, code) → 422 ENG_ORDER_CODE_TAKEN (pre-check + 23505 race
// backstop, both starts-in-flight pinned). Every command emits one outbox row
// (eng.production.order.release.changed.v1) + one audit row (eng.production_order) in the same
// transaction. Direct row asserts use IgnoreQueryFilters() (fail-closed tenant filter).
public class ProductionEndpointTests : IntegrationTestBase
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

    // Style → approve only: an Approved version, which is all a create needs (no BOM prerequisite
    // for authoring an order). A release needs more — it captures the version's Released BOM
    // (R-ENG-1) — so a release journey adds one with ReleaseBomAsync below.
    private async Task<Guid> CreateApprovedVersionAsync(string token, Guid buyerId, string styleCode)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = styleCode,
            name = "Production Style",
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

    private Task<HttpResponseMessage> CreateOrderAsync(string token, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsJsonAsync("/api/v1/eng/production-orders", payload);
    }

    // R-ENG-7: the client wire shape — facilityId binds Guid? (nulls included in the lifecycle test).
    private static object ValidOrderPayload(Guid styleVersionId, string code = "PRO-LC-01", Guid? facilityId = null)
        => new
        {
            code,
            styleVersionId,
            facilityId,
            plannedQty = 12000m,
            orderDate = "2026-12-01",
            dueDate = "2027-01-31",
        };

    private Task<HttpResponseMessage> ReleaseAsync(string token, Guid orderId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/eng/production-orders/{orderId}/release", null);
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private async Task<Guid> SeedMaterialAsync(Guid tenantId, string code)
    {
        var material = new Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = "Production Fabric",
            BaseUomCode = "KG", // one of the six UOMs seeded by the master migration
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.Add(material);
        await Db.SaveChangesAsync();
        return material.Id;
    }

    // BOM → one line → release: the version now carries a Released BOM, which a release captures.
    private async Task<Guid> ReleaseBomAsync(string token, Guid versionId, Guid materialId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var bom = await Client.PostAsJsonAsync("/api/v1/pdm/boms", new { styleVersionId = versionId });
        Assert.Equal(HttpStatusCode.Created, bom.StatusCode);
        var bomId = (await JsonDocument.ParseAsync(await bom.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await Client.PostAsJsonAsync($"/api/v1/pdm/boms/{bomId}/lines", new
        {
            materialId,
            qtyPerUnit = 0.32m,
            uomCode = "KG",
            wastePct = 5m,
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/v1/pdm/boms/{bomId}/approve", null)).StatusCode);
        return bomId;
    }

    // Failure messages carry the response body: a bare status diff hides which problem fired.
    private static async Task AssertUnprocessableAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"expected 422, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task ProductionLifecycle_Create_Release()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-LC");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-LC");
        var bomId = await ReleaseBomAsync(token, versionId, await SeedMaterialAsync(tenantId, "RM-PRO-LC"));

        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId)); // facilityId: null on the wire
        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"create failed: {(int)created.StatusCode} {await created.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var orderId = data.GetProperty("id").GetGuid();
        Assert.Equal("Draft", data.GetProperty("status").GetString());
        Assert.Equal(1, data.GetProperty("revision").GetInt32());
        Assert.Equal(12000, data.GetProperty("plannedQty").GetDecimal());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("facilityId").ValueKind); // echoed null (R-ENG-7)

        var released = await ReleaseAsync(token, orderId);
        Assert.True(released.StatusCode == HttpStatusCode.OK,
            $"release failed: {(int)released.StatusCode} {await released.Content.ReadAsStringAsync()}");
        var releasedData = (await JsonDocument.ParseAsync(await released.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Released", releasedData.GetProperty("status").GetString());
        Assert.Equal(2, releasedData.GetProperty("revision").GetInt32());
        Assert.NotNull(releasedData.GetProperty("releasedAtUtc"));

        var row = await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId);
        Assert.Equal("Released", row.Status);
        Assert.Equal(2, row.Revision);
        Assert.NotNull(row.ReleasedAtUtc);

        // The release froze the engineering reference: the BOM's one line is now the order's own.
        var snapshot = await Db.Set<ProductionBomSnapshot>().IgnoreQueryFilters().Where(s => s.ProductionOrderId == orderId).ToArrayAsync();
        var line = Assert.Single(snapshot);
        Assert.Equal(1, line.LineNo);
        Assert.Equal(bomId, line.SourceBomId);
        Assert.Equal(4032m, line.RequiredQty); // 0.32 kg × 12 000 pcs × 1.05

        // Two commands → two outbox rows + two audit rows, exact event/command names (R-ENG-2).
        var outboxRows = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == orderId).ToListAsync();
        Assert.Equal(2, outboxRows.Count);
        Assert.All(outboxRows, o => Assert.Equal("eng.production.order.release.changed.v1", o.EventType));
        Assert.All(outboxRows, o => Assert.Equal("Pending", o.Status));
        var auditRows = await Db.Set<AuditEvent>().Where(a => a.EntityId == orderId.ToString()).OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.Equal(["eng.production_order.create", "eng.production_order.release"], auditRows.Select(a => a.Command).ToArray());
        Assert.All(auditRows, a => Assert.Equal("eng.production_order", a.EntityType));
    }

    [Fact]
    public async Task Release_Twice_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-ST");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-ST");
        await ReleaseBomAsync(token, versionId, await SeedMaterialAsync(tenantId, "RM-PRO-ST"));
        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-ST-01"));
        var orderId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, orderId)).StatusCode);

        var again = await ReleaseAsync(token, orderId);

        await AssertUnprocessableAsync(again);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(again)).GetProperty("code").GetString());
        Assert.Equal("Released", (await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId)).Status);
        Assert.Equal(2, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == orderId.ToString())); // no second release audit
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId)); // no second release outbox row
    }

    [Fact]
    public async Task Release_WithoutPerm_403()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-PM");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-PM");
        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-PM-01"));
        var orderId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        // A production planner: read/create but NOT release — the decision must be forbidden.
        var hasher = new PasswordHasher<AppUser>();
        var planner = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = "pro-planner@tzl.demo",
            DisplayName = "Production Planner",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        planner.PasswordHash = hasher.HashPassword(planner, AdminPassword);
        var role = new Role
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "ProductionPlanner",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.AddRange(planner, role,
            new RolePermission { RoleId = role.Id, PermissionCode = "eng.order.read" },
            new RolePermission { RoleId = role.Id, PermissionCode = "eng.order.create" },
            new UserRole { TenantId = tenantId, UserId = planner.Id, RoleId = role.Id });
        await Db.SaveChangesAsync();
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = planner.Email, password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var plannerToken = (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString();

        var released = await ReleaseAsync(plannerToken!, orderId);

        Assert.Equal(HttpStatusCode.Forbidden, released.StatusCode);
        Assert.Equal("PERMISSION_DENIED", (await ProblemAsync(released)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId)).Status);
    }

    [Fact]
    public async Task Release_MakerChecker_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-MK");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-MK");
        await ReleaseBomAsync(token, versionId, await SeedMaterialAsync(tenantId, "RM-PRO-MK")); // maker-checker is the only failing rule here
        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-MK-01"));
        var orderId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        // The flag matters at decision time: flipping it only now keeps the style journey above
        // (an approve by the same admin) unaffected — OrderEndpointTests' maker-checker trick.
        var tenant = await Db.Set<Tenant>().SingleAsync();
        tenant.RequireMakerChecker = true;
        await Db.SaveChangesAsync();

        var released = await ReleaseAsync(token, orderId);

        await AssertUnprocessableAsync(released);
        Assert.Equal("MAKER_CHECKER_VIOLATION", (await ProblemAsync(released)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId)).Status);
    }

    [Fact]
    public async Task Create_DraftVersion_422_STYLE_VERSION_NOT_APPROVED()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-DV");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = "STY-PRO-DV",
            name = "Draft Version Style",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        Assert.Equal(HttpStatusCode.Created, style.StatusCode);
        var versionId = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();

        var response = await CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-DV-01"));

        await AssertUnprocessableAsync(response);
        Assert.Equal("STYLE_VERSION_NOT_APPROVED", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_UnknownVersion_404()
    {
        var token = await AdminTokenAsync();
        var payload = ValidOrderPayload(Guid.NewGuid(), "PRO-UNK-01");

        var response = await CreateOrderAsync(token, payload);

        Assert.True(response.StatusCode == HttpStatusCode.NotFound,
            $"unknown version → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        // A problem+json body (not an empty route-miss 404): the route exists and the version lookup failed.
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Create_ZeroQty_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-QT");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-QT");

        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidOrderPayload(versionId, "PRO-QT-01")))!.AsObject();
        payload["plannedQty"] = 0;
        var response = await CreateOrderAsync(token, payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains("plannedQty"), $"field error missing: {errors}");
        Assert.Equal(0, await Db.Set<ProductionOrder>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("PRO-QT-")));
    }

    [Fact]
    public async Task Create_BadDates_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-DT");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-DT");

        // Due date before the order date — a physically impossible schedule (R-ENG-5).
        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidOrderPayload(versionId, "PRO-DT-01")))!.AsObject();
        payload["dueDate"] = "2026-11-30";
        var response = await CreateOrderAsync(token, payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains("dueDate"), $"field error missing: {errors}");
        Assert.Equal(0, await Db.Set<ProductionOrder>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("PRO-DT-")));
    }

    [Fact]
    public async Task Create_DuplicateCode_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-DUP");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-DUP");
        Assert.Equal(HttpStatusCode.Created,
            (await CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-DUP-01"))).StatusCode);

        var second = await CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-DUP-01"));

        await AssertUnprocessableAsync(second);
        Assert.Equal("ENG_ORDER_CODE_TAKEN", (await ProblemAsync(second)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Concurrent_Creates_SameCode_Loser_Gets_House_4xx()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-RACE");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-PRO-RACE");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var send = () => CreateOrderAsync(token, ValidOrderPayload(versionId, "PRO-RACE-01"));
        // Start BOTH before awaiting: sequential awaits never overlap, so the loser would always
        // exit via the pre-check and the 23505 → house-problem backstop would go untested (the
        // costing race pin and sampling's race pin, 852cab8, both start-both-then-await).
        var firstTask = send();
        var secondTask = send();
        var first = await firstTask;
        var second = await secondTask;

        var statuses = new[] { first.StatusCode, second.StatusCode };
        Assert.True(statuses.Contains(HttpStatusCode.Created),
            $"neither create succeeded: {(int)first.StatusCode} + {(int)second.StatusCode}");
        var loser = first.StatusCode == HttpStatusCode.Created ? second : first;
        await AssertUnprocessableAsync(loser);
        Assert.Equal("ENG_ORDER_CODE_TAKEN", (await ProblemAsync(loser)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CrossTenant_ProductionOrderId_404()
    {
        var token = await AdminTokenAsync();

        // Rival world: tenant → buyer → style → version → production order, inserted directly
        // (parents committed before the order — the raw composite FK is invisible to EF's sort).
        var rivalTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        var rivalOrderId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-P", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = rivalBuyerId, TenantId = rivalTenantId, Code = "BUY-RIVP", Name = "Rival Buyer P",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = rivalStyleId, TenantId = rivalTenantId, Code = "STY-RIVP", Name = "Rival Style P",
                BuyerId = rivalBuyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = rivalVersionId, TenantId = rivalTenantId, StyleId = rivalStyleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.Add(new ProductionOrder
        {
            Id = rivalOrderId, TenantId = rivalTenantId, Code = "PRO-RIVP-01", StyleVersionId = rivalVersionId,
            PlannedQty = 500m, OrderDate = DateOnly.FromDateTime(now), DueDate = DateOnly.FromDateTime(now).AddDays(30),
            Status = "Draft", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var response = await Client.GetAsync($"/api/v1/eng/production-orders/{rivalOrderId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task List_Pagination_Cursor()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-PRO-PG");
        var styleId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Style
            {
                Id = styleId, TenantId = tenantId, Code = "STY-PRO-PG", Name = "Pagination Style",
                BuyerId = buyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = versionId, TenantId = tenantId, StyleId = styleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync(); // parents first: the raw production FK sorts outside EF's insert plan
        // Codes sort before the boot-seeded PRO-001 demo order, so first-page assertions hold
        // regardless of whether the Development boot's demo seed has run on this scratch DB.
        Db.AddRange(new[] { "PRO-000-PG-01", "PRO-000-PG-02", "PRO-000-PG-03" }.Select(code => new ProductionOrder
        {
            Id = Guid.NewGuid(), TenantId = tenantId, Code = code, StyleVersionId = versionId,
            PlannedQty = 100m, OrderDate = DateOnly.FromDateTime(now), DueDate = DateOnly.FromDateTime(now).AddDays(30),
            Status = "Draft", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        }));
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var page1 = await Client.GetAsync("/api/v1/eng/production-orders?pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page1.StatusCode);
        var page1Body = await JsonDocument.ParseAsync(await page1.Content.ReadAsStreamAsync());
        var page1Data = page1Body.RootElement.GetProperty("data");
        Assert.True(page1Data.GetArrayLength() == 2,
            $"page1 body: {page1Body.RootElement}");
        Assert.Equal("PRO-000-PG-01", page1Data[0].GetProperty("code").GetString());
        Assert.Equal("PRO-000-PG-02", page1Data[1].GetProperty("code").GetString());
        var cursor = page1Body.RootElement.GetProperty("meta").GetProperty("nextCursor").GetString();
        Assert.Equal("PRO-000-PG-02", cursor);

        var page2 = await Client.GetAsync("/api/v1/eng/production-orders?pageSize=2&cursor=PRO-000-PG-02");
        var page2Body = await JsonDocument.ParseAsync(await page2.Content.ReadAsStreamAsync());
        var page2Data = page2Body.RootElement.GetProperty("data");
        Assert.Equal(2, page2Data.GetArrayLength());
        Assert.Equal("PRO-000-PG-03", page2Data[0].GetProperty("code").GetString());
        Assert.Equal("PRO-001", page2Data[1].GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, page2Body.RootElement.GetProperty("meta").GetProperty("nextCursor").ValueKind);
    }

    // The seed's PRO-001 (plan ruling R-ENG-6): a Released order against STY-001 v1. Idempotent.
    [Fact]
    public async Task DemoSeed_ProducesPro001()
    {
        await Seeder.SeedAsync(Db);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoProductionSeedAsync(Db);
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var list = await Client.GetAsync("/api/v1/eng/production-orders?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var orders = (await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var pro001 = orders.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "PRO-001");
        Assert.Equal("Released", pro001.GetProperty("status").GetString());
        Assert.NotNull(pro001.GetProperty("releasedAtUtc"));

        // Idempotent: re-running the production demo seed adds nothing.
        await Seeder.DemoProductionSeedAsync(Db);
        var after = await Client.GetAsync("/api/v1/eng/production-orders?pageSize=100");
        var ordersAfter = (await JsonDocument.ParseAsync(await after.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Single(ordersAfter.EnumerateArray().Where(r => r.GetProperty("code").GetString() == "PRO-001"));
    }

    private async Task<Guid> SeedBuyerAsync(Guid tenantId, string code)
    {
        var buyer = new Buyer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = "Production Test Buyer",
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

    private async Task<HttpResponseMessage> PutOrderAsync(string token, Guid id, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return await Client.PutAsJsonAsync($"/api/v1/eng/production-orders/{id}", payload);
    }

    [Fact]
    public async Task UpdateProductionOrder_200_FieldsChanged_AuditOutboxAtomic()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-ENGUPD");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-ENGUPD");
        var otherVersionId = await CreateApprovedVersionAsync(token, buyerId, "STY-ENGUPD2");
        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId, code: "PRO-UPD"));
        var orderId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var response = await PutOrderAsync(token, orderId, new
        {
            styleVersionId = otherVersionId,
            facilityId = (Guid?)null,
            plannedQty = 15000m,
            orderDate = "2026-12-05",
            dueDate = "2027-02-15",
            expectedRevision = 1,
        });

        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"update failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal(otherVersionId, data.GetProperty("styleVersionId").GetGuid());
        Assert.Equal(15000m, data.GetProperty("plannedQty").GetDecimal());
        Assert.Equal("2027-02-15", data.GetProperty("dueDate").GetString());
        Assert.Equal(2, data.GetProperty("revision").GetInt32());

        // Create + update: two outbox rows on the aggregate; distinct audit commands.
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId));
        var auditCommands = await Db.Set<AuditEvent>().Where(a => a.EntityId == orderId.ToString())
            .Select(a => a.Command).ToArrayAsync();
        Assert.Equal(["eng.production_order.create", "eng.production_order.update"], auditCommands);
    }

    [Fact]
    public async Task UpdateProductionOrder_StaleRevision_409()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-ENGSTALE");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-ENGSTALE");
        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId, code: "PRO-STALE"));
        var orderId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var response = await PutOrderAsync(token, orderId,
            new { styleVersionId = versionId, facilityId = (Guid?)null, plannedQty = 100m, orderDate = "2026-12-01", dueDate = "2027-01-31", expectedRevision = 99 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("ENG_ORDER_REVISION_CONFLICT", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateProductionOrder_AfterRelease_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-ENGLOCK");
        var versionId = await CreateApprovedVersionAsync(token, buyerId, "STY-ENGLOCK");
        await ReleaseBomAsync(token, versionId, await SeedMaterialAsync(tenantId, "RM-ENGLOCK"));
        var created = await CreateOrderAsync(token, ValidOrderPayload(versionId, code: "PRO-LOCK"));
        var orderData = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync())).RootElement.GetProperty("data");
        var orderId = orderData.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, orderId)).StatusCode);

        var response = await PutOrderAsync(token, orderId,
            new { styleVersionId = versionId, facilityId = (Guid?)null, plannedQty = 100m, orderDate = "2026-12-01", dueDate = "2027-01-31", expectedRevision = 2 });

        await AssertUnprocessableAsync(response);
        var problem = await ProblemAsync(response);
        Assert.Equal("INVALID_STATE", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateProductionOrder_CrossTenant_404()
    {
        var token = await AdminTokenAsync();

        // The rival chain: production_order's composite FK needs a rival (tenant, style_version);
        // two saves — no navigations between the entities, so the order must insert after its chain.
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
        await Db.SaveChangesAsync();
        Db.Add(new ProductionOrder
        {
            Id = Guid.NewGuid(), TenantId = otherTenantId, Code = "PRO-RIV", StyleVersionId = rivalVersionId,
            FacilityId = null, PlannedQty = 10m, OrderDate = new DateOnly(2026, 12, 1), DueDate = new DateOnly(2027, 1, 31),
            Status = "Draft", Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();
        var rivalOrderId = await Db.Set<ProductionOrder>().IgnoreQueryFilters()
            .Where(o => o.TenantId == otherTenantId).Select(o => o.Id).SingleAsync();

        var response = await PutOrderAsync(token, rivalOrderId,
            new { styleVersionId = rivalVersionId, facilityId = (Guid?)null, plannedQty = 10m, orderDate = "2026-12-01", dueDate = "2027-01-31", expectedRevision = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("NOT_FOUND", problem.GetProperty("code").GetString());
    }
}
