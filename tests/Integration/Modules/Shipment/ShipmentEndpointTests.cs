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
using Rmg.Modules.Shipment.Domain;

namespace Rmg.IntegrationTests;

// Shipment pilot slice (plan 2026-12-01-shipment-backend, R-SHP-1..7): the consignment command
// surface against ONE confirmed customer order. A shipment is created against a Confirmed order
// (404 unknown / 422 ORDER_NOT_CONFIRMED — you ship a confirmed order, never a Draft; R-SHP-1),
// positive cartons (400 field error + ck_shipment_cartons) and non-empty shipment date are shape
// gates, duplicate (tenant_id, code) → 422 SHP_SHIPMENT_CODE_TAKEN (pre-check + 23505 race
// backstop, both starts-in-flight pinned). Lifecycle Draft → Dispatched → Delivered, Delivered
// final: Dispatch is THE decision command (shp.shipment.dispatch, maker-checker-guarded, NOT
// revision-guarded — xmin backstop only, R-SHP-3); Deliver is operational (shp.shipment.edit, NO
// maker-checker — the warehouse confirms receipt; sampling's send-by-edit rule). facilityId rides
// the wire as a nullable Guid and is stored + echoed but NOT a query filter in the pilot (R-SHP-7).
// Every command emits one outbox row (shp.shipment.changed.v1) + one audit row (shp.shipment) in
// the same transaction. Direct row asserts use IgnoreQueryFilters() (fail-closed tenant filter).
public class ShipmentEndpointTests : IntegrationTestBase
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

    // Rival-world discipline: buyer → style → Approved version committed first (the raw composite
    // FKs are invisible to EF's sort), then the customer_order (+ line) and its children. status
    // defaults to Confirmed — the state R-SHP-1 lets you ship against; "Draft" produces the
    // ORDER_NOT_CONFIRMED fixture.
    private async Task<Guid> SeedOrderAsync(Guid tenantId, string suffix, string status = "Confirmed")
    {
        var now = DateTime.UtcNow;
        var buyerId = Guid.NewGuid();
        var styleId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        Db.AddRange(
            new Buyer
            {
                Id = buyerId, TenantId = tenantId, Code = $"BUY-SHP-{suffix}", Name = $"Shipment Buyer {suffix}",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = styleId, TenantId = tenantId, Code = $"STY-SHP-{suffix}", Name = $"Shipment Style {suffix}",
                BuyerId = buyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = versionId, TenantId = tenantId, StyleId = styleId, Version = 1, Status = "Approved",
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        var orderId = Guid.NewGuid();
        Db.AddRange(
            new CustomerOrder
            {
                Id = orderId, TenantId = tenantId, Code = $"ORD-SHP-{suffix}", BuyerId = buyerId,
                BuyerPo = $"PO-SHP-{suffix}", Currency = "USD", OrderDate = DateOnly.FromDateTime(now),
                Status = status, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new OrderLine
            {
                Id = Guid.NewGuid(), TenantId = tenantId, OrderId = orderId, LineNo = 1, StyleId = styleId,
                StyleVersionId = versionId, Price = 4m, LineQty = 1200m, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        return orderId;
    }

    private Task<HttpResponseMessage> CreateShipmentAsync(string token, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsJsonAsync("/api/v1/shp/shipments", payload);
    }

    // R-SHP-7: the client wire shape — facilityId binds Guid? and carrier/consignmentNo are plain
    // strings (nulls included in the lifecycle test).
    private static object ValidShipmentPayload(Guid orderId, string code = "SHP-LC-01", Guid? facilityId = null) => new
    {
        code,
        customerOrderId = orderId,
        facilityId,
        cartons = 120,
        shipmentDate = "2026-12-01",
        carrier = "Demo Air Cargo",
        consignmentNo = "CN-SHP-0001",
    };

    private Task<HttpResponseMessage> PutShipmentAsync(string token, Guid id, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PutAsJsonAsync($"/api/v1/shp/shipments/{id}", payload);
    }

    private Task<HttpResponseMessage> DispatchAsync(string token, Guid shipmentId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/shp/shipments/{shipmentId}/dispatch", null);
    }

    private Task<HttpResponseMessage> DeliverAsync(string token, Guid shipmentId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/shp/shipments/{shipmentId}/deliver", null);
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
    public async Task ShipmentLifecycle_Create_Dispatch_Deliver()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "LC");

        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId)); // facilityId: null on the wire
        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"create failed: {(int)created.StatusCode} {await created.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var shipmentId = data.GetProperty("id").GetGuid();
        Assert.Equal("Draft", data.GetProperty("status").GetString());
        Assert.Equal(1, data.GetProperty("revision").GetInt32());
        Assert.Equal(120, data.GetProperty("cartons").GetInt32());
        Assert.Equal("Demo Air Cargo", data.GetProperty("carrier").GetString());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("facilityId").ValueKind); // echoed null (R-SHP-7)

        var dispatched = await DispatchAsync(token, shipmentId);
        Assert.True(dispatched.StatusCode == HttpStatusCode.OK,
            $"dispatch failed: {(int)dispatched.StatusCode} {await dispatched.Content.ReadAsStringAsync()}");
        var dispatchedData = (await JsonDocument.ParseAsync(await dispatched.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Dispatched", dispatchedData.GetProperty("status").GetString());
        Assert.Equal(2, dispatchedData.GetProperty("revision").GetInt32());
        Assert.NotNull(dispatchedData.GetProperty("dispatchedAtUtc"));

        var delivered = await DeliverAsync(token, shipmentId);
        Assert.True(delivered.StatusCode == HttpStatusCode.OK,
            $"deliver failed: {(int)delivered.StatusCode} {await delivered.Content.ReadAsStringAsync()}");
        var deliveredData = (await JsonDocument.ParseAsync(await delivered.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Delivered", deliveredData.GetProperty("status").GetString());
        Assert.Equal(3, deliveredData.GetProperty("revision").GetInt32());
        Assert.NotNull(deliveredData.GetProperty("deliveredAtUtc"));

        var row = await Db.Set<Shipment>().IgnoreQueryFilters().SingleAsync(r => r.Id == shipmentId);
        Assert.Equal("Delivered", row.Status);
        Assert.Equal(3, row.Revision);
        Assert.NotNull(row.DispatchedAtUtc);
        Assert.NotNull(row.DeliveredAtUtc);

        // Three commands → three outbox rows + three audit rows, exact event/command names (R-SHP-2).
        var outboxRows = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == shipmentId).ToListAsync();
        Assert.Equal(3, outboxRows.Count);
        Assert.All(outboxRows, o => Assert.Equal("shp.shipment.changed.v1", o.EventType));
        Assert.All(outboxRows, o => Assert.Equal("Pending", o.Status));
        var auditRows = await Db.Set<AuditEvent>().Where(a => a.EntityId == shipmentId.ToString()).OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.Equal(["shp.shipment.create", "shp.shipment.dispatch", "shp.shipment.deliver"], auditRows.Select(a => a.Command).ToArray());
        Assert.All(auditRows, a => Assert.Equal("shp.shipment", a.EntityType));
    }

    [Fact]
    public async Task Deliver_Twice_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "ST");
        var facilityId = Guid.NewGuid(); // R-SHP-7: the non-null echo is pinned here (the lifecycle pins null)
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-ST-01", facilityId));
        var createdData = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var shipmentId = createdData.GetProperty("id").GetGuid();
        Assert.Equal(facilityId, createdData.GetProperty("facilityId").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, shipmentId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeliverAsync(token, shipmentId)).StatusCode);

        var again = await DeliverAsync(token, shipmentId);

        await AssertUnprocessableAsync(again);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(again)).GetProperty("code").GetString());
        Assert.Equal("Delivered", (await Db.Set<Shipment>().IgnoreQueryFilters().SingleAsync(r => r.Id == shipmentId)).Status);
        Assert.Equal(3, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == shipmentId.ToString())); // no second deliver audit
        Assert.Equal(3, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == shipmentId)); // no second deliver outbox row
    }

    [Fact]
    public async Task Deliver_FromDraft_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "DF");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-DF-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var delivered = await DeliverAsync(token, shipmentId);

        await AssertUnprocessableAsync(delivered);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(delivered)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<Shipment>().IgnoreQueryFilters().SingleAsync(r => r.Id == shipmentId)).Status);
        Assert.Equal(1, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == shipmentId.ToString())); // no deliver audit
    }

    [Fact]
    public async Task Dispatch_WithoutPerm_403()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "PM");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-PM-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        // A shipping clerk: read + edit (deliver) but NOT dispatch — the decision must be forbidden.
        var hasher = new PasswordHasher<AppUser>();
        var clerk = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = "shp-clerk@tzl.demo",
            DisplayName = "Shipping Clerk",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        clerk.PasswordHash = hasher.HashPassword(clerk, AdminPassword);
        var role = new Role
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "ShippingClerk",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.AddRange(clerk, role,
            new RolePermission { RoleId = role.Id, PermissionCode = "shp.shipment.read" },
            new RolePermission { RoleId = role.Id, PermissionCode = "shp.shipment.edit" },
            new UserRole { TenantId = tenantId, UserId = clerk.Id, RoleId = role.Id });
        await Db.SaveChangesAsync();
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = clerk.Email, password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var clerkToken = (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString();

        var dispatched = await DispatchAsync(clerkToken!, shipmentId);

        Assert.Equal(HttpStatusCode.Forbidden, dispatched.StatusCode);
        Assert.Equal("PERMISSION_DENIED", (await ProblemAsync(dispatched)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<Shipment>().IgnoreQueryFilters().SingleAsync(r => r.Id == shipmentId)).Status);
    }

    [Fact]
    public async Task Dispatch_MakerChecker_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "MK");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-MK-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        // The flag matters at decision time: flipping it only now (after create) keeps everything
        // above unaffected — OrderEndpointTests' maker-checker trick (R-SHP-3: dispatch IS guarded).
        var tenant = await Db.Set<Tenant>().SingleAsync();
        tenant.RequireMakerChecker = true;
        await Db.SaveChangesAsync();

        var dispatched = await DispatchAsync(token, shipmentId);

        await AssertUnprocessableAsync(dispatched);
        Assert.Equal("MAKER_CHECKER_VIOLATION", (await ProblemAsync(dispatched)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<Shipment>().IgnoreQueryFilters().SingleAsync(r => r.Id == shipmentId)).Status);
    }

    // Deliver is operational, NOT a decision: the warehouse confirms receipt, so the same user who
    // made the shipment may deliver it even with the tenant flag on (R-SHP-3 — no maker-checker).
    [Fact]
    public async Task Deliver_WithEditPerm_Ok_NoMakerChecker()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "NM");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-NM-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, shipmentId)).StatusCode); // flag still off

        var tenant = await Db.Set<Tenant>().SingleAsync();
        tenant.RequireMakerChecker = true;
        await Db.SaveChangesAsync();

        var delivered = await DeliverAsync(token, shipmentId); // creator = deliverer, same role

        Assert.True(delivered.StatusCode == HttpStatusCode.OK,
            $"deliver failed: {(int)delivered.StatusCode} {await delivered.Content.ReadAsStringAsync()}");
        Assert.Equal("Delivered", (await JsonDocument.ParseAsync(await delivered.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("status").GetString());
    }

    // R-SHP-1/R-SHP-5: you ship a Confirmed order — a Draft order draws 422 ORDER_NOT_CONFIRMED.
    [Fact]
    public async Task Create_DraftOrder_422_ORDER_NOT_CONFIRMED()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var draftOrderId = await SeedOrderAsync(tenantId, "DR", status: "Draft");

        var response = await CreateShipmentAsync(token, ValidShipmentPayload(draftOrderId, "SHP-DR-01"));

        await AssertUnprocessableAsync(response);
        Assert.Equal("ORDER_NOT_CONFIRMED", (await ProblemAsync(response)).GetProperty("code").GetString());
        Assert.Equal(0, await Db.Set<Shipment>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("SHP-DR-")));
    }

    [Fact]
    public async Task Create_UnknownOrder_404()
    {
        var token = await AdminTokenAsync();
        var payload = ValidShipmentPayload(Guid.NewGuid(), "SHP-UNK-01");

        var response = await CreateShipmentAsync(token, payload);

        Assert.True(response.StatusCode == HttpStatusCode.NotFound,
            $"unknown order → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        // A problem+json body (not an empty route-miss 404): the route exists and the order lookup failed.
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Create_ZeroCartons_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "QT");

        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidShipmentPayload(orderId, "SHP-QT-01")))!.AsObject();
        payload["cartons"] = 0;
        var response = await CreateShipmentAsync(token, payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains("cartons"), $"field error missing: {errors}");
        Assert.Equal(0, await Db.Set<Shipment>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("SHP-QT-")));
    }

    // ShipmentService.cs trims carrier/consignmentNo before the emptiness check — whitespace-only
    // strings are HTTP-pinned here (the same trim-then-empty rule as code).
    [Theory]
    [InlineData("carrier")]
    [InlineData("consignmentNo")]
    public async Task Create_WhitespaceOnlyStringField_400(string field)
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "WS");

        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidShipmentPayload(orderId, "SHP-WS-01")))!.AsObject();
        payload[field] = "   ";
        var response = await CreateShipmentAsync(token, payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains(field), $"field error missing: {errors}");
        Assert.Equal(0, await Db.Set<Shipment>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("SHP-WS-")));
    }

    [Fact]
    public async Task Create_BadShipmentDate_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "DT");

        var payload = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidShipmentPayload(orderId, "SHP-DT-01")))!.AsObject();
        payload["shipmentDate"] = "0001-01-01"; // DateOnly default — an absent date, not a real one
        var response = await CreateShipmentAsync(token, payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ProblemAsync(response);
        Assert.Equal("VALIDATION_FAILED", problem.GetProperty("code").GetString());
        Assert.True(problem.TryGetProperty("errors", out var errors)
            && errors.ToString().Contains("shipmentDate"), $"field error missing: {errors}");
        Assert.Equal(0, await Db.Set<Shipment>().IgnoreQueryFilters().CountAsync(r => r.Code.StartsWith("SHP-DT-")));
    }

    [Fact]
    public async Task Create_DuplicateCode_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "DUP");
        Assert.Equal(HttpStatusCode.Created,
            (await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-DUP-01"))).StatusCode);

        var second = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-DUP-01"));

        await AssertUnprocessableAsync(second);
        Assert.Equal("SHP_SHIPMENT_CODE_TAKEN", (await ProblemAsync(second)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Concurrent_Creates_SameCode_Loser_Gets_House_4xx()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "RACE");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var send = () => CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-RACE-01"));
        // Start BOTH before awaiting: sequential awaits never overlap, so the loser would always
        // exit via the pre-check and the 23505 → house-problem backstop would go untested (the
        // production race pin and sampling's race pin, 852cab8, both start-both-then-await).
        var firstTask = send();
        var secondTask = send();
        var first = await firstTask;
        var second = await secondTask;

        var statuses = new[] { first.StatusCode, second.StatusCode };
        Assert.True(statuses.Contains(HttpStatusCode.Created),
            $"neither create succeeded: {(int)first.StatusCode} + {(int)second.StatusCode}");
        var loser = first.StatusCode == HttpStatusCode.Created ? second : first;
        await AssertUnprocessableAsync(loser);
        Assert.Equal("SHP_SHIPMENT_CODE_TAKEN", (await ProblemAsync(loser)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CrossTenant_ShipmentId_404()
    {
        var token = await AdminTokenAsync();

        // Rival world: tenant → buyer → style → version → confirmed order → shipment, inserted
        // directly (parents committed before the children — the raw composite FK is invisible to
        // EF's sort).
        var rivalTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        var rivalOrderId = Guid.NewGuid();
        var rivalShipmentId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-H", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = rivalBuyerId, TenantId = rivalTenantId, Code = "BUY-RIVH", Name = "Rival Buyer H",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = rivalStyleId, TenantId = rivalTenantId, Code = "STY-RIVH", Name = "Rival Style H",
                BuyerId = rivalBuyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = rivalVersionId, TenantId = rivalTenantId, StyleId = rivalStyleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.AddRange(
            new CustomerOrder
            {
                Id = rivalOrderId, TenantId = rivalTenantId, Code = "ORD-RIVH", BuyerId = rivalBuyerId,
                BuyerPo = "PO-RIVH", Currency = "USD", OrderDate = DateOnly.FromDateTime(now),
                Status = "Confirmed", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new OrderLine
            {
                Id = Guid.NewGuid(), TenantId = rivalTenantId, OrderId = rivalOrderId, LineNo = 1,
                StyleId = rivalStyleId, StyleVersionId = rivalVersionId, Price = 4m, LineQty = 500m,
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.Add(new Shipment
        {
            Id = rivalShipmentId, TenantId = rivalTenantId, Code = "SHP-RIVH-01", CustomerOrderId = rivalOrderId,
            Cartons = 10, ShipmentDate = DateOnly.FromDateTime(now), Status = "Draft",
            Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var response = await Client.GetAsync($"/api/v1/shp/shipments/{rivalShipmentId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task List_Pagination_Cursor()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "PG");
        var now = DateTime.UtcNow;
        // Codes sort before the boot-seeded SHP-001 demo shipment, so first-page assertions hold
        // regardless of whether the Development boot's demo seed has run on this scratch DB.
        Db.AddRange(new[] { "SHP-000-PG-01", "SHP-000-PG-02", "SHP-000-PG-03" }.Select(code => new Shipment
        {
            Id = Guid.NewGuid(), TenantId = tenantId, Code = code, CustomerOrderId = orderId,
            Cartons = 10, ShipmentDate = DateOnly.FromDateTime(now), Status = "Draft",
            Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        }));
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var page1 = await Client.GetAsync("/api/v1/shp/shipments?pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page1.StatusCode);
        var page1Body = await JsonDocument.ParseAsync(await page1.Content.ReadAsStreamAsync());
        var page1Data = page1Body.RootElement.GetProperty("data");
        Assert.True(page1Data.GetArrayLength() == 2,
            $"page1 body: {page1Body.RootElement}");
        Assert.Equal("SHP-000-PG-01", page1Data[0].GetProperty("code").GetString());
        Assert.Equal("SHP-000-PG-02", page1Data[1].GetProperty("code").GetString());
        var cursor = page1Body.RootElement.GetProperty("meta").GetProperty("nextCursor").GetString();
        Assert.Equal("SHP-000-PG-02", cursor);

        var page2 = await Client.GetAsync("/api/v1/shp/shipments?pageSize=2&cursor=SHP-000-PG-02");
        var page2Body = await JsonDocument.ParseAsync(await page2.Content.ReadAsStreamAsync());
        var page2Data = page2Body.RootElement.GetProperty("data");
        Assert.Equal(2, page2Data.GetArrayLength());
        Assert.Equal("SHP-000-PG-03", page2Data[0].GetProperty("code").GetString());
        Assert.Equal("SHP-001", page2Data[1].GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, page2Body.RootElement.GetProperty("meta").GetProperty("nextCursor").ValueKind);
    }

    // The seed's SHP-001 (plan ruling R-SHP-6): a Dispatched consignment against ORD-001. Idempotent.
    // ── Draft shipment update (plan 2026-12-08-form-preservation, Task 10) ──
    // A Draft consignment's fields stay authorable; Dispatched+ are frozen (code immutable —
    // ruled). Update is revision-guarded (xmin + expectedRevision), Draft-only, and reuses the
    // create gates: the customer order must still be Confirmed (404 unknown / 422
    // ORDER_NOT_CONFIRMED). Atomicity pinned like production's update pin: exactly one outbox row
    // + one audit row per command, in the same transaction.

    [Fact]
    public async Task UpdateShipment_200_FieldsChanged_AuditOutboxAtomic()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "UPD");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-UPD-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var response = await PutShipmentAsync(token, shipmentId, new
        {
            customerOrderId = orderId,
            facilityId = (Guid?)null,
            cartons = 20,
            shipmentDate = "2026-12-05",
            carrier = "X",
            consignmentNo = "CN-2",
            expectedRevision = 1,
        });

        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"update failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal(20, data.GetProperty("cartons").GetInt32());
        Assert.Equal("2026-12-05", data.GetProperty("shipmentDate").GetString());
        Assert.Equal("X", data.GetProperty("carrier").GetString());
        Assert.Equal("CN-2", data.GetProperty("consignmentNo").GetString());
        Assert.Equal(2, data.GetProperty("revision").GetInt32());

        // Create + update: two outbox rows on the aggregate; distinct audit commands.
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == shipmentId));
        var auditCommands = await Db.Set<AuditEvent>().Where(a => a.EntityId == shipmentId.ToString())
            .Select(a => a.Command).ToArrayAsync();
        Assert.Equal(["shp.shipment.create", "shp.shipment.update"], auditCommands);
    }

    [Fact]
    public async Task UpdateShipment_StaleRevision_409()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "STL");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-STL-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var response = await PutShipmentAsync(token, shipmentId, new
        {
            customerOrderId = orderId, facilityId = (Guid?)null, cartons = 10,
            shipmentDate = "2026-12-01", carrier = "X", consignmentNo = "CN-2", expectedRevision = 99,
        });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("SHP_SHIPMENT_REVISION_CONFLICT", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateShipment_AfterDispatch_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var orderId = await SeedOrderAsync(tenantId, "ADL");
        var created = await CreateShipmentAsync(token, ValidShipmentPayload(orderId, "SHP-ADL-01"));
        var shipmentId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, shipmentId)).StatusCode); // Draft → Dispatched, revision 2

        var response = await PutShipmentAsync(token, shipmentId, new
        {
            customerOrderId = orderId, facilityId = (Guid?)null, cartons = 10,
            shipmentDate = "2026-12-01", carrier = "X", consignmentNo = "CN-2", expectedRevision = 2,
        });

        await AssertUnprocessableAsync(response);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateShipment_CrossTenant_404()
    {
        var token = await AdminTokenAsync();

        // Rival world, SeedOrderAsync's two-save discipline: parents committed before the order
        // (+ line), then the shipment row (its composite FK needs the rival order to exist).
        var rivalTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        var rivalOrderId = Guid.NewGuid();
        var rivalShipmentId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-U", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = rivalBuyerId, TenantId = rivalTenantId, Code = "BUY-RIVU", Name = "Rival Buyer U",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = rivalStyleId, TenantId = rivalTenantId, Code = "STY-RIVU", Name = "Rival Style U",
                BuyerId = rivalBuyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = rivalVersionId, TenantId = rivalTenantId, StyleId = rivalStyleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.AddRange(
            new CustomerOrder
            {
                Id = rivalOrderId, TenantId = rivalTenantId, Code = "ORD-RIVU", BuyerId = rivalBuyerId,
                BuyerPo = "PO-RIVU", Currency = "USD", OrderDate = DateOnly.FromDateTime(now),
                Status = "Confirmed", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new OrderLine
            {
                Id = Guid.NewGuid(), TenantId = rivalTenantId, OrderId = rivalOrderId, LineNo = 1,
                StyleId = rivalStyleId, StyleVersionId = rivalVersionId, Price = 4m, LineQty = 500m,
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.Add(new Shipment
        {
            Id = rivalShipmentId, TenantId = rivalTenantId, Code = "SHP-RIVU-01", CustomerOrderId = rivalOrderId,
            Cartons = 10, ShipmentDate = DateOnly.FromDateTime(now), Status = "Draft",
            Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        var response = await PutShipmentAsync(token, rivalShipmentId, new
        {
            customerOrderId = rivalOrderId, facilityId = (Guid?)null, cartons = 10,
            shipmentDate = "2026-12-01", carrier = "X", consignmentNo = "CN-2", expectedRevision = 1,
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task DemoSeed_ProducesShp001()
    {
        await Seeder.SeedAsync(Db);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoShipmentSeedAsync(Db);
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var list = await Client.GetAsync("/api/v1/shp/shipments?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var shipments = (await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var shp001 = shipments.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "SHP-001");
        Assert.Equal("Dispatched", shp001.GetProperty("status").GetString());
        Assert.NotNull(shp001.GetProperty("dispatchedAtUtc"));

        // Idempotent: re-running the shipment demo seed adds nothing.
        await Seeder.DemoShipmentSeedAsync(Db);
        var after = await Client.GetAsync("/api/v1/shp/shipments?pageSize=100");
        var shipmentsAfter = (await JsonDocument.ParseAsync(await after.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Single(shipmentsAfter.EnumerateArray().Where(r => r.GetProperty("code").GetString() == "SHP-001"));
    }
}
