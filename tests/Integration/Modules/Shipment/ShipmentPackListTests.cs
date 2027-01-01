using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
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

// Shipment pack lists (plan ruling R-SHP-1's deferred part, 2026-12-31): a Draft consignment carries
// line-level pack detail — one row per packed (order line, color, size). Whole-list replace
// (PUT /shp/shipments/{id}/pack-list), Draft-only, revision-guarded; the read model (GET) returns the
// lines plus one option per ordered cell with the quantity still open on the order. The invariant
// (spec SHP-0161/0162/0168): "Shipment allocation cannot exceed open order quantity" — the open
// quantity is the ordered size quantity minus what the order's OTHER shipments pack (every status).
// Validation runs shape (400 per field) → duplicates (422 PACK_LINE_DUPLICATE) → membership
// (422 PACK_LINE_INVALID) → over-allocation (422 SHIPMENT_OVER_ALLOCATION), in that order. Dispatch
// reconciles a shipment that has lines: the pack list's carton total must equal the consignment's
// cartons (422 PACK_LIST_CARTON_MISMATCH) and the allocation rule is re-checked. A shipment without
// lines dispatches exactly as before (a totals-only consignment stays legal).
public class ShipmentPackListTests : IntegrationTestBase
{
    private const string PackListAuditCommand = "shp.shipment.pack_list.update";

    private static string AdminPassword =>
        Environment.GetEnvironmentVariable("Seed__AdminPassword") ?? Seeder.DefaultAdminPassword;

    // The standard grid: order line 1 NAVY / M 100 + NAVY / L 50, order line 2 RED / S 80.
    private static readonly GridLine[] StandardGrid =
    [
        new([("NAVY", "M", 100m), ("NAVY", "L", 50m)]),
        new([("RED", "S", 80m)]),
    ];

    private sealed record GridLine((string Color, string Size, decimal Qty)[] Cells);
    private sealed record SeededLine(Guid Id, int LineNo, string StyleCode);
    private sealed record SeededOrder(Guid Id, SeededLine[] Lines);

    private async Task<string> AdminTokenAsync()
    {
        await Seeder.SeedAsync(Db);
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "admin@tzl.demo", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync());
        return body.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    // Rival-world discipline (ShipmentEndpointTests.SeedOrderAsync) extended with the color × size
    // grid a pack list allocates against: buyer + one Approved style/version per grid line committed
    // first (the raw composite FKs are invisible to EF's sort), then the Confirmed order + its lines,
    // then the ordered cells. The style code per line is STY-{suffix}-{line no}.
    private async Task<SeededOrder> SeedGridOrderAsync(Guid tenantId, string suffix, params GridLine[] grid)
    {
        var now = DateTime.UtcNow;
        var buyerId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var lines = grid.Select((line, i) =>
        {
            var styleId = Guid.NewGuid();
            return (line.Cells, LineNo: i + 1, StyleId: styleId, StyleCode: $"STY-{suffix}-{i + 1}",
                VersionId: Guid.NewGuid(), OrderLineId: Guid.NewGuid());
        }).ToArray();

        // Two-phase save (DemoSeedAsync's discipline): the order rows' FKs into ord.buyer and pdm
        // are raw SQL, invisible to EF's topological insert sort — parents commit first.
        Db.Add(
            new Buyer
            {
                Id = buyerId, TenantId = tenantId, Code = $"BUY-{suffix}", Name = $"Pack Buyer {suffix}",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        Db.AddRange(lines.SelectMany(line => new object[]
        {
            new Style
            {
                Id = line.StyleId, TenantId = tenantId, Code = line.StyleCode, Name = $"Pack Style {line.StyleCode}",
                BuyerId = buyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = line.VersionId, TenantId = tenantId, StyleId = line.StyleId, Version = 1, Status = "Approved",
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
        }));
        await Db.SaveChangesAsync();

        // Order, lines and cells share one save: both FKs between them are EF-declared and sorted.
        var orderRows = new List<object>
        {
            new CustomerOrder
            {
                Id = orderId, TenantId = tenantId, Code = $"ORD-{suffix}", BuyerId = buyerId, BuyerPo = $"PO-{suffix}",
                Currency = "USD", OrderDate = DateOnly.FromDateTime(now), Status = "Confirmed",
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
        };
        foreach (var line in lines)
        {
            orderRows.Add(new OrderLine
            {
                Id = line.OrderLineId, TenantId = tenantId, OrderId = orderId, LineNo = line.LineNo,
                StyleId = line.StyleId, StyleVersionId = line.VersionId, Price = 4m,
                LineQty = line.Cells.Sum(c => c.Qty), Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
            orderRows.AddRange(line.Cells.Select(cell => new SizeQuantity
            {
                Id = Guid.NewGuid(), TenantId = tenantId, OrderLineId = line.OrderLineId, ColorCode = cell.Color,
                SizeCode = cell.Size, Qty = cell.Qty, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            }));
        }
        Db.AddRange(orderRows);
        await Db.SaveChangesAsync();

        return new SeededOrder(orderId, lines.Select(l => new SeededLine(l.OrderLineId, l.LineNo, l.StyleCode)).ToArray());
    }

    // The standard grid on a fresh order of the caller's tenant: (order, line 1, line 2).
    private async Task<(SeededOrder Order, SeededLine Line1, SeededLine Line2)> SeedStandardAsync(Guid tenantId, string suffix)
    {
        var order = await SeedGridOrderAsync(tenantId, suffix, StandardGrid);
        return (order, order.Lines[0], order.Lines[1]);
    }

    // Rival tenant world (ShipmentEndpointTests' cross-tenant discipline): tenant → buyer → style/
    // version → confirmed order (+ line, + cell NAVY / M 100) → a Draft shipment, parents first.
    private async Task<(Guid ShipmentId, Guid LineId)> SeedRivalWorldAsync()
    {
        var rivalTenantId = Guid.NewGuid();
        var buyerId = Guid.NewGuid();
        var styleId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var shipmentId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-PL", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = buyerId, TenantId = rivalTenantId, Code = "BUY-RIVPL", Name = "Rival Buyer PL",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = styleId, TenantId = rivalTenantId, Code = "STY-RIVPL", Name = "Rival Style PL",
                BuyerId = buyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = versionId, TenantId = rivalTenantId, StyleId = styleId, Version = 1, Status = "Approved",
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.AddRange(
            new CustomerOrder
            {
                Id = orderId, TenantId = rivalTenantId, Code = "ORD-RIVPL", BuyerId = buyerId, BuyerPo = "PO-RIVPL",
                Currency = "USD", OrderDate = DateOnly.FromDateTime(now), Status = "Confirmed",
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new OrderLine
            {
                Id = lineId, TenantId = rivalTenantId, OrderId = orderId, LineNo = 1, StyleId = styleId,
                StyleVersionId = versionId, Price = 4m, LineQty = 100m, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.AddRange(
            new SizeQuantity
            {
                Id = Guid.NewGuid(), TenantId = rivalTenantId, OrderLineId = lineId, ColorCode = "NAVY", SizeCode = "M",
                Qty = 100m, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Shipment
            {
                Id = shipmentId, TenantId = rivalTenantId, Code = "SHP-RIVPL-01", CustomerOrderId = orderId,
                Cartons = 10, ShipmentDate = DateOnly.FromDateTime(now), Status = "Draft",
                Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        return (shipmentId, lineId);
    }

    // ── HTTP helpers ──

    private void As(string token) => Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

    private async Task<Guid> CreateShipmentAsync(string token, Guid orderId, string code, int cartons)
    {
        As(token);
        var response = await Client.PostAsJsonAsync("/api/v1/shp/shipments", new
        {
            code, customerOrderId = orderId, facilityId = (Guid?)null, cartons,
            shipmentDate = "2026-12-20", carrier = "Pack Cargo", consignmentNo = $"CN-{code}",
        });
        return (await DataAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();
    }

    private static object Pack(Guid orderLineId, string color, string size, int cartons, int units) =>
        new { orderLineId, colorCode = color, sizeCode = size, cartons, unitsPerCarton = units };

    private async Task<HttpResponseMessage> PutPackListAsync(string token, Guid shipmentId, int expectedRevision, params object[] lines)
    {
        As(token);
        return await Client.PutAsJsonAsync($"/api/v1/shp/shipments/{shipmentId}/pack-list",
            new { expectedRevision, lines });
    }

    private async Task<HttpResponseMessage> GetPackListAsync(string token, Guid shipmentId)
    {
        As(token);
        return await Client.GetAsync($"/api/v1/shp/shipments/{shipmentId}/pack-list");
    }

    private async Task<HttpResponseMessage> DispatchAsync(string token, Guid shipmentId)
    {
        As(token);
        return await Client.PostAsync($"/api/v1/shp/shipments/{shipmentId}/dispatch", null);
    }

    private async Task<HttpResponseMessage> DeliverAsync(string token, Guid shipmentId)
    {
        As(token);
        return await Client.PostAsync($"/api/v1/shp/shipments/{shipmentId}/deliver", null);
    }

    // Consignment field edit (the existing PUT): the lever that aligns the carton count.
    private async Task<HttpResponseMessage> PutShipmentAsync(string token, Guid orderId, Guid shipmentId, int cartons, int expectedRevision)
    {
        As(token);
        return await Client.PutAsJsonAsync($"/api/v1/shp/shipments/{shipmentId}", new
        {
            customerOrderId = orderId, facilityId = (Guid?)null, cartons,
            shipmentDate = "2026-12-20", carrier = "Pack Cargo", consignmentNo = "CN-EDIT", expectedRevision,
        });
    }

    // ── Assertion helpers ──

    // Failure messages carry the response body: a bare status diff hides which problem fired.
    private static async Task<JsonElement> AssertStatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"expected {(int)expected}, got {(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var root = await AssertStatusAsync(response, expected);
        return root.GetProperty("data");
    }

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var problem = await AssertStatusAsync(response, status);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private static string[] ErrorKeys(JsonElement problem) =>
        [.. problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static void AssertLine(JsonElement line, int lineNo, Guid orderLineId, string color, string size,
        int cartons, int units, int qty)
    {
        Assert.NotEqual(Guid.Empty, line.GetProperty("id").GetGuid());
        Assert.Equal(lineNo, line.GetProperty("lineNo").GetInt32());
        Assert.Equal(orderLineId, line.GetProperty("orderLineId").GetGuid());
        Assert.Equal(color, line.GetProperty("colorCode").GetString());
        Assert.Equal(size, line.GetProperty("sizeCode").GetString());
        Assert.Equal(cartons, line.GetProperty("cartons").GetInt32());
        Assert.Equal(units, line.GetProperty("unitsPerCarton").GetInt32());
        Assert.Equal(qty, line.GetProperty("qty").GetInt32());
    }

    private static void AssertOption(JsonElement option, SeededLine line, string color, string size, int ordered, int allocated)
    {
        Assert.Equal(line.Id, option.GetProperty("orderLineId").GetGuid());
        Assert.Equal(line.LineNo, option.GetProperty("orderLineNo").GetInt32());
        Assert.Equal(line.StyleCode, option.GetProperty("styleCode").GetString());
        Assert.Equal(color, option.GetProperty("colorCode").GetString());
        Assert.Equal(size, option.GetProperty("sizeCode").GetString());
        Assert.Equal(ordered, option.GetProperty("orderedQty").GetInt32());
        Assert.Equal(allocated, option.GetProperty("allocatedQty").GetInt32());
        Assert.Equal(ordered - allocated, option.GetProperty("remainingQty").GetInt32());
    }

    private Task<decimal[]> StoredQtyAsync(Guid shipmentId) =>
        Db.Database.SqlQuery<decimal>(
                $"SELECT qty AS \"Value\" FROM shipment_line WHERE shipment_id = {shipmentId} ORDER BY line_no")
            .ToArrayAsync();

    private Task<int[]> StoredCartonsAsync(Guid shipmentId) =>
        Db.Database.SqlQuery<int>(
                $"SELECT cartons AS \"Value\" FROM shipment_line WHERE shipment_id = {shipmentId} ORDER BY line_no")
            .ToArrayAsync();

    private Task<int> AuditCountAsync(Guid shipmentId) =>
        Db.Set<AuditEvent>().CountAsync(a => a.EntityId == shipmentId.ToString() && a.Command == PackListAuditCommand);

    private Task<string[]> AuditCommandsAsync(Guid shipmentId) =>
        Db.Set<AuditEvent>().Where(a => a.EntityId == shipmentId.ToString()).OrderBy(a => a.OccurredAtUtc)
            .Select(a => a.Command).ToArrayAsync();

    private Task<int> OutboxCountAsync(Guid shipmentId) =>
        Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == shipmentId);

    private Task<int> RevisionAsync(Guid shipmentId) =>
        Db.Set<Shipment>().IgnoreQueryFilters().Where(s => s.Id == shipmentId).Select(s => s.Revision).SingleAsync();

    private Task<string> StatusAsync(Guid shipmentId) =>
        Db.Set<Shipment>().IgnoreQueryFilters().Where(s => s.Id == shipmentId).Select(s => s.Status).SingleAsync();

    // A refused write left no trace: no rows, no revision bump, no audit, no outbox row.
    private async Task AssertNothingWrittenAsync(Guid shipmentId)
    {
        Assert.Empty(await StoredCartonsAsync(shipmentId));
        Assert.Equal(1, await RevisionAsync(shipmentId));
        Assert.Equal(0, await AuditCountAsync(shipmentId));
        Assert.Equal(1, await OutboxCountAsync(shipmentId)); // the create row alone
    }

    // ── Replace + read ──

    [Fact]
    public async Task Replace_ThenRead_LinesInRequestOrder_QtyDerived_RevisionBumped()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "HP");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-HP-01", cartons: 10);

        // Deliberately not in grid order: the request order is the line order. The color arrives
        // padded — codes are trimmed before they are matched or stored.
        var put = await PutPackListAsync(token, shipmentId, expectedRevision: 1,
            Pack(line1.Id, " NAVY ", "L", 2, 25), Pack(line1.Id, "NAVY", "M", 8, 10));

        var data = await DataAsync(put, HttpStatusCode.OK);
        Assert.Equal(shipmentId, data.GetProperty("shipmentId").GetGuid());
        Assert.Equal("Draft", data.GetProperty("status").GetString());
        Assert.Equal(2, data.GetProperty("revision").GetInt32());
        var lines = data.GetProperty("lines");
        Assert.Equal(2, lines.GetArrayLength());
        AssertLine(lines[0], 1, line1.Id, "NAVY", "L", 2, 25, 50);
        AssertLine(lines[1], 2, line1.Id, "NAVY", "M", 8, 10, 80);
        Assert.NotEqual(lines[0].GetProperty("id").GetGuid(), lines[1].GetProperty("id").GetGuid());

        // Re-read: the same persisted rows, the same model the write answered with.
        var read = await DataAsync(await GetPackListAsync(token, shipmentId), HttpStatusCode.OK);
        Assert.Equal(data.GetRawText(), read.GetRawText());

        // Stored rows: qty is the stored derived column, cartons × units per carton.
        Assert.Equal(new[] { 50m, 80m }, await StoredQtyAsync(shipmentId));
        Assert.Equal(new[] { 2, 8 }, await StoredCartonsAsync(shipmentId));
        Assert.Equal(2, await RevisionAsync(shipmentId));
    }

    [Fact]
    public async Task Options_ListEveryOrderedCell_WithAllocatedOnOtherShipments_AndRemaining()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, line2) = await SeedStandardAsync(tenantId, "OPT");
        var sibling = await CreateShipmentAsync(token, order.Id, "SHP-PL-OPT-01", cartons: 8);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, sibling, 1, Pack(line1.Id, "NAVY", "M", 8, 10))).StatusCode);
        var own = await CreateShipmentAsync(token, order.Id, "SHP-PL-OPT-02", cartons: 1);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, own, 1, Pack(line1.Id, "NAVY", "L", 1, 10))).StatusCode);

        var data = await DataAsync(await GetPackListAsync(token, own), HttpStatusCode.OK);

        // Ordered by order line, then color, then size. Allocated = what the OTHER shipments pack;
        // the shipment's own 10 × NAVY / L never counts against it.
        var options = data.GetProperty("options");
        Assert.Equal(3, options.GetArrayLength());
        AssertOption(options[0], line1, "NAVY", "L", ordered: 50, allocated: 0);
        AssertOption(options[1], line1, "NAVY", "M", ordered: 100, allocated: 80);
        AssertOption(options[2], line2, "RED", "S", ordered: 80, allocated: 0);
    }

    [Fact]
    public async Task Clear_WithEmptyList_RemovesLines_AndBumpsRevision()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "CLR");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-CLR-01", cartons: 4);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, shipmentId, 1, Pack(line1.Id, "NAVY", "M", 4, 10))).StatusCode);

        var cleared = await DataAsync(await PutPackListAsync(token, shipmentId, 2), HttpStatusCode.OK);

        Assert.Equal(0, cleared.GetProperty("lines").GetArrayLength());
        Assert.Equal(3, cleared.GetProperty("revision").GetInt32());
        Assert.Equal(3, cleared.GetProperty("options").GetArrayLength()); // the order's cells stay offered
        Assert.Empty(await StoredCartonsAsync(shipmentId));
        Assert.Equal(3, await RevisionAsync(shipmentId));
        Assert.Equal(2, await AuditCountAsync(shipmentId)); // one audit row per write
        Assert.Equal(3, await OutboxCountAsync(shipmentId)); // create + two writes
    }

    [Fact]
    public async Task StaleRevision_409_NothingWritten()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "STL");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-STL-01", cartons: 4);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, shipmentId, 1, Pack(line1.Id, "NAVY", "M", 4, 10))).StatusCode);

        // Revision 1 is spent: the page behind this request predates the first write.
        var stale = await PutPackListAsync(token, shipmentId, 1, Pack(line1.Id, "NAVY", "M", 1, 10));

        await AssertProblemAsync(stale, HttpStatusCode.Conflict, "SHP_SHIPMENT_REVISION_CONFLICT");
        // The first write stands untouched.
        Assert.Equal(new[] { 4 }, await StoredCartonsAsync(shipmentId));
        Assert.Equal(2, await RevisionAsync(shipmentId));
        Assert.Equal(1, await AuditCountAsync(shipmentId));
        Assert.Equal(2, await OutboxCountAsync(shipmentId));
    }

    // State before revision (the module's existing order): a stale page on a non-Draft shipment is
    // 422 INVALID_STATE, not 409.
    [Fact]
    public async Task AfterDispatch_422_INVALID_STATE_BeforeTheRevisionCheck()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "ADS");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-ADS-01", cartons: 4);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, shipmentId, 1, Pack(line1.Id, "NAVY", "M", 4, 10))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, shipmentId)).StatusCode); // revision 3

        foreach (var revision in new[] { 3, 99 })
            await AssertProblemAsync(
                await PutPackListAsync(token, shipmentId, revision, Pack(line1.Id, "NAVY", "M", 1, 10)),
                HttpStatusCode.UnprocessableEntity, "INVALID_STATE");

        Assert.Equal("Dispatched", await StatusAsync(shipmentId));
        Assert.Equal(new[] { 4 }, await StoredCartonsAsync(shipmentId)); // the dispatched pack list is frozen
        Assert.Equal(1, await AuditCountAsync(shipmentId));
    }

    [Fact]
    public async Task UnknownShipment_404_ForReadAndWrite()
    {
        var token = await AdminTokenAsync();
        var unknown = Guid.NewGuid();

        await AssertProblemAsync(await GetPackListAsync(token, unknown), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertProblemAsync(
            await PutPackListAsync(token, unknown, 1, Pack(Guid.NewGuid(), "NAVY", "M", 1, 10)),
            HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // Another tenant's shipment is indistinguishable from a missing one — on both routes.
    [Fact]
    public async Task CrossTenantShipment_404_AndItsOrderLineIsNotOffered()
    {
        var token = await AdminTokenAsync();
        var (rivalShipmentId, rivalLineId) = await SeedRivalWorldAsync();

        await AssertProblemAsync(await GetPackListAsync(token, rivalShipmentId), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertProblemAsync(
            await PutPackListAsync(token, rivalShipmentId, 1, Pack(rivalLineId, "NAVY", "M", 1, 10)),
            HttpStatusCode.NotFound, "NOT_FOUND");
        Assert.Empty(await StoredCartonsAsync(rivalShipmentId));
    }

    // ── Shape ──

    [Theory]
    [InlineData("colorCode", "\"\"")]
    [InlineData("colorCode", "\"   \"")]
    [InlineData("colorCode", "null")]
    [InlineData("sizeCode", "\"\"")]
    [InlineData("sizeCode", "null")]
    [InlineData("cartons", "0")]
    [InlineData("cartons", "-3")]
    [InlineData("unitsPerCarton", "0")]
    [InlineData("unitsPerCarton", "-1")]
    [InlineData("orderLineId", "\"00000000-0000-0000-0000-000000000000\"")]
    public async Task Shape_InvalidField_400_PerField(string field, string jsonValue)
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "SHAPE");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-SHAPE-01", cartons: 10);
        var line = JsonNode.Parse(JsonSerializer.Serialize(Pack(line1.Id, "NAVY", "M", 2, 10)))!.AsObject();
        line[field] = JsonNode.Parse(jsonValue);

        As(token);
        var response = await Client.PutAsJsonAsync($"/api/v1/shp/shipments/{shipmentId}/pack-list",
            new { expectedRevision = 1, lines = new[] { line } });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal([$"lines[0].{field}"], ErrorKeys(problem));
        await AssertNothingWrittenAsync(shipmentId);
    }

    [Fact]
    public async Task Shape_CollectsEveryFieldProblem_AcrossRows()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "COLL");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-COLL-01", cartons: 10);

        var response = await PutPackListAsync(token, shipmentId, 1,
            new { orderLineId = line1.Id, colorCode = "NAVY", sizeCode = "", cartons = 0, unitsPerCarton = 10 },
            new { orderLineId = Guid.Empty, colorCode = "", sizeCode = "M", cartons = 1, unitsPerCarton = 0 });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(
        [
            "lines[0].cartons", "lines[0].sizeCode",
            "lines[1].colorCode", "lines[1].orderLineId", "lines[1].unitsPerCarton",
        ], ErrorKeys(problem));
        await AssertNothingWrittenAsync(shipmentId);
    }

    [Fact]
    public async Task Shape_NullRow_400()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, _, _) = await SeedStandardAsync(tenantId, "NULL");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-NULL-01", cartons: 10);

        As(token);
        var response = await Client.PutAsJsonAsync($"/api/v1/shp/shipments/{shipmentId}/pack-list",
            new { expectedRevision = 1, lines = new object?[] { null } });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Equal(["lines[0]"], ErrorKeys(problem));
        await AssertNothingWrittenAsync(shipmentId);
    }

    // ── Duplicates ──

    [Fact]
    public async Task Duplicate_OrderLineColorSize_422_PACK_LINE_DUPLICATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "DUP");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-DUP-01", cartons: 10);

        // The second row is the same size as the first (padded code and all).
        var response = await PutPackListAsync(token, shipmentId, 1,
            Pack(line1.Id, "NAVY", "M", 4, 10), Pack(line1.Id, "NAVY ", "M", 1, 10));

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "PACK_LINE_DUPLICATE");
        // The later row is the one flagged, on every field that makes it the same size.
        Assert.Equal(["lines[1].colorCode", "lines[1].orderLineId", "lines[1].sizeCode"], ErrorKeys(problem));
        await AssertNothingWrittenAsync(shipmentId);
    }

    // The same color / size on two order lines is two sizes, not a duplicate.
    [Fact]
    public async Task SameColorSizeOnDifferentOrderLines_IsNotADuplicate()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var order = await SeedGridOrderAsync(tenantId, "TWOLINE",
            new GridLine([("NAVY", "M", 100m)]), new GridLine([("NAVY", "M", 40m)]));
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-TWOLINE-01", cartons: 5);

        var data = await DataAsync(
            await PutPackListAsync(token, shipmentId, 1,
                Pack(order.Lines[0].Id, "NAVY", "M", 3, 10), Pack(order.Lines[1].Id, "NAVY", "M", 2, 20)),
            HttpStatusCode.OK);

        Assert.Equal(2, data.GetProperty("lines").GetArrayLength());
        Assert.Equal(new[] { 3, 2 }, await StoredCartonsAsync(shipmentId));
    }

    // ── Membership: the line and the cell must be on THIS shipment's customer order ──

    [Theory]
    [InlineData("unknown-line")]
    [InlineData("other-order-line")]
    [InlineData("rival-tenant-line")]
    [InlineData("color-not-on-line")]
    [InlineData("size-not-on-line")]
    public async Task LineOrCellNotOnThisShipmentOrder_422_PACK_LINE_INVALID(string kind)
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "INV");
        var lineId = line1.Id;
        var color = "NAVY";
        var size = "M";
        var expectedField = "orderLineId";
        switch (kind)
        {
            case "unknown-line":
                lineId = Guid.NewGuid();
                break;
            case "other-order-line":
                // A real line of the same tenant — but of another order.
                lineId = (await SeedGridOrderAsync(tenantId, "INV-OTHER", StandardGrid)).Lines[0].Id;
                break;
            case "rival-tenant-line":
                lineId = (await SeedRivalWorldAsync()).LineId;
                break;
            case "color-not-on-line":
                color = "BLACK";
                expectedField = "colorCode";
                break;
            case "size-not-on-line":
                size = "S"; // the line carries NAVY / M and NAVY / L only
                expectedField = "sizeCode";
                break;
        }
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-INV-01", cartons: 4);

        var response = await PutPackListAsync(token, shipmentId, 1, Pack(lineId, color, size, 1, 10));

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "PACK_LINE_INVALID");
        Assert.Equal([$"lines[0].{expectedField}"], ErrorKeys(problem));
        await AssertNothingWrittenAsync(shipmentId);
    }

    // A valid row never sneaks in beside an invalid one: the whole list is refused.
    [Fact]
    public async Task InvalidRow_RefusesTheWholeList()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, line2) = await SeedStandardAsync(tenantId, "WHOLE");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-WHOLE-01", cartons: 4);

        var response = await PutPackListAsync(token, shipmentId, 1,
            Pack(line1.Id, "NAVY", "M", 1, 10), Pack(line2.Id, "RED", "XL", 1, 10), Pack(line2.Id, "RED", "S", 2, 10));

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "PACK_LINE_INVALID");
        Assert.Equal(["lines[1].sizeCode"], ErrorKeys(problem)); // only the offending field
        await AssertNothingWrittenAsync(shipmentId);
    }

    // ── Open quantity: ordered − what the order's OTHER shipments pack (every status) ──

    [Fact]
    public async Task OverAllocation_AgainstSiblingShipment_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, line2) = await SeedStandardAsync(tenantId, "OVR");
        var sibling = await CreateShipmentAsync(token, order.Id, "SHP-PL-OVR-01", cartons: 8);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, sibling, 1, Pack(line1.Id, "NAVY", "M", 8, 10))).StatusCode); // 80 of 100
        var own = await CreateShipmentAsync(token, order.Id, "SHP-PL-OVR-02", cartons: 3);

        // Exactly the open quantity (100 ordered − 80 on the sibling) passes…
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, own, 1, Pack(line1.Id, "NAVY", "M", 2, 10))).StatusCode); // 20

        // …one unit more does not.
        var over = await PutPackListAsync(token, own, 2, Pack(line1.Id, "NAVY", "M", 3, 7)); // 21

        var problem = await AssertProblemAsync(over, HttpStatusCode.UnprocessableEntity, "SHIPMENT_OVER_ALLOCATION");
        Assert.Equal(["lines[0].cartons", "lines[0].unitsPerCarton"], ErrorKeys(problem));
        Assert.Equal(new[] { 2 }, await StoredCartonsAsync(own)); // the earlier 20 stands
        Assert.Equal(2, await RevisionAsync(own));

        // The sibling packed NAVY / M only: the other cells are still fully open.
        var others = await PutPackListAsync(token, own, 2,
            Pack(line1.Id, "NAVY", "L", 5, 10), Pack(line2.Id, "RED", "S", 8, 10));
        Assert.Equal(HttpStatusCode.OK, others.StatusCode);
    }

    // Nothing is ever cancelled in this module: a shipment packs against the order whether it is
    // still Draft, already Dispatched, or Delivered.
    [Theory]
    [InlineData("Draft")]
    [InlineData("Dispatched")]
    [InlineData("Delivered")]
    public async Task OverAllocation_CountsSiblingShipments_InEveryStatus(string siblingStatus)
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, $"SIB-{siblingStatus}");
        var sibling = await CreateShipmentAsync(token, order.Id, $"SHP-PL-SIB-{siblingStatus}", cartons: 8);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, sibling, 1, Pack(line1.Id, "NAVY", "M", 8, 10))).StatusCode); // 80 of 100
        if (siblingStatus != "Draft")
        {
            Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, sibling)).StatusCode); // 8 = 8 cartons
            if (siblingStatus == "Delivered")
                Assert.Equal(HttpStatusCode.OK, (await DeliverAsync(token, sibling)).StatusCode);
        }
        var own = await CreateShipmentAsync(token, order.Id, $"SHP-PL-SIB2-{siblingStatus}", cartons: 2);

        var response = await PutPackListAsync(token, own, 1, Pack(line1.Id, "NAVY", "M", 2, 11)); // 22 > 20 open

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "SHIPMENT_OVER_ALLOCATION");
        Assert.Equal(["lines[0].cartons", "lines[0].unitsPerCarton"], ErrorKeys(problem));
        Assert.Equal(siblingStatus, await StatusAsync(sibling));
        await AssertNothingWrittenAsync(own);
    }

    // The shipment being edited never counts against itself: replacing 10 by 20 is fine while the
    // order has room, up to the full ordered quantity.
    [Fact]
    public async Task OwnPreviousLines_NeverCountAgainstTheShipment()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "OWN");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-OWN-01", cartons: 10);
        var revision = 1;
        foreach (var cartons in new[] { 1, 2, 9, 10 }) // 10 → 20 → 90 → 100 units of the 100 ordered
        {
            Assert.Equal(HttpStatusCode.OK,
                (await PutPackListAsync(token, shipmentId, revision, Pack(line1.Id, "NAVY", "M", cartons, 10))).StatusCode);
            revision += 1;
            Assert.Equal(new[] { cartons }, await StoredCartonsAsync(shipmentId)); // replaced, never accumulated
        }

        // Past the ordered quantity the shipment's own history is no excuse.
        var over = await PutPackListAsync(token, shipmentId, revision, Pack(line1.Id, "NAVY", "M", 11, 10)); // 110

        await AssertProblemAsync(over, HttpStatusCode.UnprocessableEntity, "SHIPMENT_OVER_ALLOCATION");
        Assert.Equal(new[] { 10 }, await StoredCartonsAsync(shipmentId));
        Assert.Equal(revision, await RevisionAsync(shipmentId));
    }

    // ── Validation order ──

    [Fact]
    public async Task Validation_Runs_Shape_ThenDuplicates_ThenMembership_ThenAllocation()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "ORDV");
        var sibling = await CreateShipmentAsync(token, order.Id, "SHP-PL-ORDV-01", cartons: 8);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, sibling, 1, Pack(line1.Id, "NAVY", "M", 8, 10))).StatusCode); // 20 open
        var own = await CreateShipmentAsync(token, order.Id, "SHP-PL-ORDV-02", cartons: 2);

        // 1. A blank color outranks the duplicate the row would also be.
        await AssertProblemAsync(
            await PutPackListAsync(token, own, 1,
                new { orderLineId = line1.Id, colorCode = "", sizeCode = "M", cartons = 1, unitsPerCarton = 10 },
                new { orderLineId = line1.Id, colorCode = "", sizeCode = "M", cartons = 1, unitsPerCarton = 10 }),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");

        // 2. A duplicate outranks membership: the repeated line is not on this order, but the repeat is reported.
        var unknownLine = Guid.NewGuid();
        await AssertProblemAsync(
            await PutPackListAsync(token, own, 1,
                Pack(unknownLine, "NAVY", "M", 1, 10), Pack(unknownLine, "NAVY", "M", 1, 10)),
            HttpStatusCode.UnprocessableEntity, "PACK_LINE_DUPLICATE");

        // 3. Membership outranks allocation: row 0 names an unknown line, row 1 over-allocates.
        await AssertProblemAsync(
            await PutPackListAsync(token, own, 1,
                Pack(Guid.NewGuid(), "NAVY", "M", 1, 10), Pack(line1.Id, "NAVY", "M", 9, 10)),
            HttpStatusCode.UnprocessableEntity, "PACK_LINE_INVALID");

        // 4. Allocation is the last gate.
        await AssertProblemAsync(
            await PutPackListAsync(token, own, 1, Pack(line1.Id, "NAVY", "M", 9, 10)),
            HttpStatusCode.UnprocessableEntity, "SHIPMENT_OVER_ALLOCATION");

        await AssertNothingWrittenAsync(own);
    }

    // ── Dispatch reconciliation ──

    [Fact]
    public async Task Dispatch_CartonMismatch_422_StaysDraft_ThenDispatchesOnceReconciled()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "DCM");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-DCM-01", cartons: 12);

        // 10 packed cartons under a 12-carton consignment.
        Assert.Equal(HttpStatusCode.OK, (await PutPackListAsync(token, shipmentId, 1,
            Pack(line1.Id, "NAVY", "M", 4, 10), Pack(line1.Id, "NAVY", "L", 6, 5))).StatusCode);
        await AssertProblemAsync(await DispatchAsync(token, shipmentId), HttpStatusCode.UnprocessableEntity, "PACK_LIST_CARTON_MISMATCH");

        // 14 packed cartons under it — too many is a mismatch too.
        Assert.Equal(HttpStatusCode.OK, (await PutPackListAsync(token, shipmentId, 2,
            Pack(line1.Id, "NAVY", "M", 4, 10), Pack(line1.Id, "NAVY", "L", 10, 5))).StatusCode);
        await AssertProblemAsync(await DispatchAsync(token, shipmentId), HttpStatusCode.UnprocessableEntity, "PACK_LIST_CARTON_MISMATCH");

        // Both refusals left the shipment exactly as the two pack-list writes made it.
        Assert.Equal("Draft", await StatusAsync(shipmentId));
        Assert.Equal(3, await RevisionAsync(shipmentId));
        Assert.Equal(
            new[] { "shp.shipment.create", PackListAuditCommand, PackListAuditCommand },
            await AuditCommandsAsync(shipmentId));
        Assert.Equal(3, await OutboxCountAsync(shipmentId));

        // Align the consignment: the shipment edit is revision-guarded on its own.
        Assert.Equal(HttpStatusCode.OK, (await PutShipmentAsync(token, order.Id, shipmentId, cartons: 14, expectedRevision: 3)).StatusCode);

        var dispatched = await DataAsync(await DispatchAsync(token, shipmentId), HttpStatusCode.OK);

        Assert.Equal("Dispatched", dispatched.GetProperty("status").GetString());
        Assert.Equal(5, dispatched.GetProperty("revision").GetInt32());
        Assert.Equal(14, dispatched.GetProperty("cartons").GetInt32());

        // The read model answers for every status; the list is frozen with the consignment.
        var read = await DataAsync(await GetPackListAsync(token, shipmentId), HttpStatusCode.OK);
        Assert.Equal("Dispatched", read.GetProperty("status").GetString());
        Assert.Equal(5, read.GetProperty("revision").GetInt32());
        Assert.Equal(2, read.GetProperty("lines").GetArrayLength());
    }

    // Pilot behavior, kept: a totals-only consignment (no lines) dispatches exactly as before.
    [Fact]
    public async Task ShipmentWithoutLines_StillDispatches()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "NOLINE");

        var untouched = await CreateShipmentAsync(token, order.Id, "SHP-PL-NOLINE-01", cartons: 12);
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, untouched)).StatusCode);

        // A list that was explicitly saved empty is still "no lines".
        var cleared = await CreateShipmentAsync(token, order.Id, "SHP-PL-NOLINE-02", cartons: 12);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, cleared, 1, Pack(line1.Id, "NAVY", "M", 1, 10))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PutPackListAsync(token, cleared, 2)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, cleared)).StatusCode);

        Assert.Equal("Dispatched", await StatusAsync(untouched));
        Assert.Equal("Dispatched", await StatusAsync(cleared));
    }

    // Dispatch re-checks the open quantity: the rule was checked when the list was saved, but by
    // then another shipment of the order can hold quantity too (two saves that raced, or rows that
    // predate the rule). Through the API no such state exists, so the rival row goes straight to
    // the table.
    [Fact]
    public async Task Dispatch_ReChecksTheOpenQuantity_422_SHIPMENT_OVER_ALLOCATION()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "RCK");
        var own = await CreateShipmentAsync(token, order.Id, "SHP-PL-RCK-01", cartons: 2);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, own, 1, Pack(line1.Id, "NAVY", "M", 2, 10))).StatusCode); // 20 of 100
        var rival = await CreateShipmentAsync(token, order.Id, "SHP-PL-RCK-02", cartons: 9);
        Db.AddRange(new ShipmentLine
        {
            Id = Guid.NewGuid(), TenantId = tenantId, ShipmentId = rival, LineNo = 1, OrderLineId = line1.Id,
            ColorCode = "NAVY", SizeCode = "M", Cartons = 9, UnitsPerCarton = 10, Qty = 90m,
            Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        var problem = await AssertProblemAsync(await DispatchAsync(token, own), HttpStatusCode.UnprocessableEntity, "SHIPMENT_OVER_ALLOCATION");

        Assert.Contains("NAVY", problem.GetProperty("detail").GetString()); // the refusal names the size
        Assert.Equal("Draft", await StatusAsync(own));
        Assert.Equal(2, await RevisionAsync(own));
        Assert.Equal(new[] { "shp.shipment.create", PackListAuditCommand }, await AuditCommandsAsync(own)); // no dispatch row

        // With the rival quantity gone, the very same list dispatches untouched.
        await Db.Set<ShipmentLine>().IgnoreQueryFilters().Where(l => l.ShipmentId == rival).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.OK, (await DispatchAsync(token, own)).StatusCode);
        Assert.Equal("Dispatched", await StatusAsync(own));
    }

    // ── Audit + outbox ──

    [Fact]
    public async Task AuditAndOutbox_OneRowPerWrite_CarryingTheLineSets_AndNoneOnFailure()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var (order, line1, _) = await SeedStandardAsync(tenantId, "AUD");
        var shipmentId = await CreateShipmentAsync(token, order.Id, "SHP-PL-AUD-01", cartons: 10);
        Assert.Equal(HttpStatusCode.OK, (await PutPackListAsync(token, shipmentId, 1,
            Pack(line1.Id, "NAVY", "M", 4, 10), Pack(line1.Id, "NAVY", "L", 2, 5))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await PutPackListAsync(token, shipmentId, 2, Pack(line1.Id, "NAVY", "M", 6, 5))).StatusCode);

        // Create + two writes: one audit row and one outbox row each, nothing extra.
        Assert.Equal(new[] { "shp.shipment.create", PackListAuditCommand, PackListAuditCommand }, await AuditCommandsAsync(shipmentId));
        var auditRows = await Db.Set<AuditEvent>().Where(a => a.EntityId == shipmentId.ToString())
            .OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.All(auditRows, a => Assert.Equal("shp.shipment", a.EntityType));
        var changed = JsonDocument.Parse(auditRows[^1].ChangedFields).RootElement.GetProperty("lines");
        Assert.Equal(2, changed.GetProperty("before").GetArrayLength());
        Assert.Equal(1, changed.GetProperty("after").GetArrayLength());
        var after = changed.GetProperty("after")[0];
        Assert.Equal(1, after.GetProperty("lineNo").GetInt32());
        Assert.Equal(line1.Id, after.GetProperty("orderLineId").GetGuid());
        Assert.Equal("NAVY", after.GetProperty("colorCode").GetString());
        Assert.Equal("M", after.GetProperty("sizeCode").GetString());
        Assert.Equal(6, after.GetProperty("cartons").GetInt32());
        Assert.Equal(5, after.GetProperty("unitsPerCarton").GetInt32());
        Assert.Equal(30m, after.GetProperty("qty").GetDecimal());

        var outboxRows = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == shipmentId)
            .OrderBy(o => o.OccurredAtUtc).ToListAsync();
        Assert.Equal(3, outboxRows.Count);
        Assert.All(outboxRows, o => Assert.Equal("shp.shipment.changed.v1", o.EventType));
        Assert.All(outboxRows, o => Assert.Equal("Pending", o.Status));
        int[] PackLineCounts() =>
        [
            .. outboxRows.Select(o =>
                JsonDocument.Parse(o.Payload).RootElement.GetProperty("data").GetProperty("packLineCount").GetInt32()),
        ];
        Assert.Equal([0, 2, 1], PackLineCounts());

        // Refused writes add nothing: shape, duplicate, over-allocation, stale revision.
        await AssertProblemAsync(
            await PutPackListAsync(token, shipmentId, 3, new { orderLineId = line1.Id, colorCode = "NAVY", sizeCode = "", cartons = 1, unitsPerCarton = 1 }),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await AssertProblemAsync(
            await PutPackListAsync(token, shipmentId, 3, Pack(line1.Id, "NAVY", "M", 1, 10), Pack(line1.Id, "NAVY", "M", 2, 10)),
            HttpStatusCode.UnprocessableEntity, "PACK_LINE_DUPLICATE");
        await AssertProblemAsync(
            await PutPackListAsync(token, shipmentId, 3, Pack(line1.Id, "NAVY", "L", 11, 10)),
            HttpStatusCode.UnprocessableEntity, "SHIPMENT_OVER_ALLOCATION");
        await AssertProblemAsync(
            await PutPackListAsync(token, shipmentId, 1, Pack(line1.Id, "NAVY", "L", 1, 10)),
            HttpStatusCode.Conflict, "SHP_SHIPMENT_REVISION_CONFLICT");
        Assert.Equal(3, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == shipmentId.ToString()));
        Assert.Equal(3, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == shipmentId));
        Assert.Equal(3, await RevisionAsync(shipmentId));
    }

    // The demo consignment carries a pack list that accounts for its cartons (plan ruling R-SHP-6).
    [Fact]
    public async Task DemoSeed_ProducesShp001_WithAPackListMatchingItsCartons()
    {
        await Seeder.SeedAsync(Db);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoShipmentSeedAsync(Db);
        await Seeder.DemoShipmentPackListSeedAsync(db: Db);
        var token = await AdminTokenAsync();
        As(token);
        var shipments = (await DataAsync(
            await Client.GetAsync("/api/v1/shp/shipments?pageSize=100"), HttpStatusCode.OK));
        var shp001 = shipments.EnumerateArray().Single(r => r.GetProperty("code").GetString() == "SHP-001");

        var packList = await DataAsync(await Client.GetAsync($"/api/v1/shp/shipments/{shp001.GetProperty("id").GetGuid()}/pack-list"), HttpStatusCode.OK);

        var lines = packList.GetProperty("lines").EnumerateArray().ToArray();
        Assert.NotEmpty(lines);
        Assert.Equal(shp001.GetProperty("cartons").GetInt32(), lines.Sum(l => l.GetProperty("cartons").GetInt32()));
        Assert.All(lines, l => Assert.Equal(
            l.GetProperty("cartons").GetInt32() * l.GetProperty("unitsPerCarton").GetInt32(),
            l.GetProperty("qty").GetInt32()));
        // Every packed cell is one the order carries, and nothing is packed past the ordered quantity.
        var options = packList.GetProperty("options").EnumerateArray()
            .ToDictionary(o => (o.GetProperty("orderLineId").GetGuid(), o.GetProperty("colorCode").GetString()!, o.GetProperty("sizeCode").GetString()!));
        Assert.Equal(12, options.Count); // ORD-001: 3 colors × 4 sizes
        Assert.All(lines, l =>
        {
            var key = (l.GetProperty("orderLineId").GetGuid(), l.GetProperty("colorCode").GetString()!, l.GetProperty("sizeCode").GetString()!);
            Assert.True(options.ContainsKey(key), $"packed cell {key} is not on ORD-001");
            Assert.True(l.GetProperty("qty").GetInt32() <= options[key].GetProperty("orderedQty").GetInt32());
            Assert.Equal(0, options[key].GetProperty("allocatedQty").GetInt32()); // no other shipment packs ORD-001
        });

        // Idempotent: re-running the shipment seeds adds no second pack list.
        await Seeder.DemoShipmentSeedAsync(Db);
        await Seeder.DemoShipmentPackListSeedAsync(db: Db);
        var again = await DataAsync(await Client.GetAsync($"/api/v1/shp/shipments/{shp001.GetProperty("id").GetGuid()}/pack-list"), HttpStatusCode.OK);
        Assert.Equal(packList.GetRawText(), again.GetRawText());
    }
}
