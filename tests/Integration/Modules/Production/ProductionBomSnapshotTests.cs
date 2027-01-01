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

// Production BOM snapshot (R-ENG-1, the part that landed 2026-12-31): the release of an order
// captures the pinned style version's Released BOM into production_bom_snapshot — one row per BOM
// line, RequiredQty = QtyPerUnit × PlannedQty × (1 + WastePct / 100) — in the same transaction as
// the release, and the release audit + outbox payloads carry bomLineCount. Releasing needs a
// Released BOM: without one the release is 422 NO_RELEASED_BOM before any write. The read
// GET /eng/production-orders/{id}/bom answers Snapshot (captured), Preview (a Draft order's
// current Released BOM at the planned quantity) or None. Direct row asserts use IgnoreQueryFilters()
// (fail-closed tenant filter — ProductionEndpointTests).
public class ProductionBomSnapshotTests : IntegrationTestBase
{
    private static string AdminPassword =>
        Environment.GetEnvironmentVariable("Seed__AdminPassword") ?? Seeder.DefaultAdminPassword;

    // One BOM line to seed through the pdm API.
    private sealed record Line(Guid MaterialId, decimal QtyPerUnit, string UomCode, decimal WastePct);

    private async Task<string> AdminTokenAsync()
    {
        await Seeder.SeedAsync(Db);
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = "admin@tzl.demo", password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return (await DataAsync(login)).GetProperty("accessToken").GetString()!;
    }

    private async Task<Guid> SeedBuyerAsync(Guid tenantId, string code)
    {
        var buyer = new Buyer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = "Snapshot Test Buyer",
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

    private async Task<Guid> SeedMaterialAsync(Guid tenantId, string code, string name)
    {
        var material = new Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = name,
            Category = "Fabric",
            BaseUomCode = "KG", // one of the UOMs the master migration seeds
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.Add(material);
        await Db.SaveChangesAsync();
        return material.Id;
    }

    // Style → approve, then the BOM the caller asks for: none (lines = null), a Released one (the
    // lines added in order, then released) or a Draft one (releaseBom = false).
    private async Task<(Guid VersionId, Guid? BomId)> CreateVersionAsync(
        string token, Guid buyerId, string styleCode, Line[]? lines, bool releaseBom = true)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = styleCode,
            name = "Snapshot Style",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        Assert.True(style.StatusCode == HttpStatusCode.Created,
            $"style create failed: {(int)style.StatusCode} {await style.Content.ReadAsStringAsync()}");
        var styleId = (await DataAsync(style)).GetProperty("id").GetGuid();

        var approve = await Client.PostAsync($"/api/v1/pdm/styles/{styleId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var versionId = (await DataAsync(approve)).GetProperty("versions")[0].GetProperty("id").GetGuid();
        if (lines is null) return (versionId, null);

        var bom = await Client.PostAsJsonAsync("/api/v1/pdm/boms", new { styleVersionId = versionId });
        Assert.Equal(HttpStatusCode.Created, bom.StatusCode);
        var bomId = (await DataAsync(bom)).GetProperty("id").GetGuid();
        foreach (var line in lines)
        {
            var added = await Client.PostAsJsonAsync($"/api/v1/pdm/boms/{bomId}/lines", new
            {
                materialId = line.MaterialId,
                qtyPerUnit = line.QtyPerUnit,
                uomCode = line.UomCode,
                wastePct = line.WastePct,
            });
            Assert.True(added.StatusCode == HttpStatusCode.Created,
                $"bom line add failed: {(int)added.StatusCode} {await added.Content.ReadAsStringAsync()}");
        }

        if (!releaseBom) return (versionId, bomId);
        var release = await Client.PostAsync($"/api/v1/pdm/boms/{bomId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);
        return (versionId, bomId);
    }

    private async Task<Guid> CreateOrderAsync(string token, Guid versionId, string code, decimal plannedQty = 12000m)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var created = await Client.PostAsJsonAsync("/api/v1/eng/production-orders", new
        {
            code,
            styleVersionId = versionId,
            facilityId = (Guid?)null,
            plannedQty,
            orderDate = "2026-12-01",
            dueDate = "2027-01-31",
        });
        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"order create failed: {(int)created.StatusCode} {await created.Content.ReadAsStringAsync()}");
        return (await DataAsync(created)).GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> ReleaseAsync(string token, Guid orderId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/eng/production-orders/{orderId}/release", null);
    }

    private Task<HttpResponseMessage> ReadBomAsync(string token, Guid orderId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.GetAsync($"/api/v1/eng/production-orders/{orderId}/bom");
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("data");

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    // Failure messages carry the response body: a bare status diff hides which problem fired.
    private static async Task AssertUnprocessableAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"expected 422, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    // The order's captured rows, by line number — read past the fail-closed tenant filter.
    private Task<ProductionBomSnapshot[]> SnapshotRowsAsync(Guid orderId) =>
        Db.Set<ProductionBomSnapshot>().IgnoreQueryFilters()
            .Where(s => s.ProductionOrderId == orderId)
            .OrderBy(s => s.LineNo)
            .ToArrayAsync();

    private async Task<(Guid Fabric, Guid Thread, Guid Button)> SeedThreeMaterialsAsync(Guid tenantId)
    {
        var fabric = await SeedMaterialAsync(tenantId, "RM-SNP-FAB", "Snapshot Fabric");
        var thread = await SeedMaterialAsync(tenantId, "RM-SNP-THR", "Snapshot Thread");
        var button = await SeedMaterialAsync(tenantId, "RM-SNP-BTN", "Snapshot Button");
        return (fabric, thread, button);
    }

    // fabric 0.32 kg / 5 % waste, thread 0.02 kg / 5 % waste, buttons 12 pc — the demo BOM's shape.
    private static Line[] ThreeLines(Guid fabric, Guid thread, Guid button) =>
    [
        new(fabric, 0.32m, "KG", 5m), new(thread, 0.02m, "KG", 5m), new(button, 12m, "PC", 0m),
    ];

    [Fact]
    public async Task Release_CapturesTheReleasedBom_AsTheOrdersSnapshot()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var adminId = await Db.Set<AppUser>().Where(u => u.Email == "admin@tzl.demo").Select(u => u.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-LC");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, bomId) = await CreateVersionAsync(token, buyerId, "STY-SNP-LC", ThreeLines(fabric, thread, button));
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-LC", 12000m);

        var released = await ReleaseAsync(token, orderId);

        Assert.True(released.StatusCode == HttpStatusCode.OK,
            $"release failed: {(int)released.StatusCode} {await released.Content.ReadAsStringAsync()}");

        // One row per BOM line, numbered in the BOM's own line order (the order the lines were added),
        // every value copied from its source line and pinned to the releasing tenant and actor.
        var rows = await SnapshotRowsAsync(orderId);
        Assert.Equal(3, rows.Length);
        Assert.Equal([1, 2, 3], rows.Select(r => r.LineNo).ToArray());
        Assert.Equal([fabric, thread, button], rows.Select(r => r.MaterialId).ToArray());
        Assert.Equal([0.32m, 0.02m, 12m], rows.Select(r => r.QtyPerUnit).ToArray());
        Assert.Equal(["KG", "KG", "PC"], rows.Select(r => r.UomCode).ToArray());
        Assert.Equal([5m, 5m, 0m], rows.Select(r => r.WastePct).ToArray());
        Assert.All(rows, r => Assert.Equal(bomId, r.SourceBomId));
        Assert.All(rows, r => Assert.Equal(tenantId, r.TenantId));
        Assert.All(rows, r => Assert.Equal(adminId.ToString(), r.CreatedBy));
        // QtyPerUnit × PlannedQty × (1 + WastePct / 100): 0.32 × 12 000 × 1.05 = 4 032,
        // 0.02 × 12 000 × 1.05 = 252, 12 × 12 000 = 144 000.
        Assert.Equal([4032m, 252m, 144000m], rows.Select(r => r.RequiredQty).ToArray());
    }

    [Fact]
    public async Task ReleasedOrder_BomRead_ReturnsTheSnapshot_WithMaterialsResolved()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-RD");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-RD", ThreeLines(fabric, thread, button));
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-RD", 12000m);
        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, orderId)).StatusCode);

        var read = await ReadBomAsync(token, orderId);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var bom = await DataAsync(read);
        Assert.Equal(orderId, bom.GetProperty("productionOrderId").GetGuid());
        Assert.Equal("Released", bom.GetProperty("orderStatus").GetString());
        Assert.Equal("Snapshot", bom.GetProperty("source").GetString());
        Assert.Equal(12000, bom.GetProperty("plannedQty").GetDecimal());

        var lines = bom.GetProperty("lines");
        Assert.Equal(3, lines.GetArrayLength());
        var items = lines.EnumerateArray().ToArray();
        Assert.Equal([1, 2, 3], items.Select(l => l.GetProperty("lineNo").GetInt32()).ToArray());
        Assert.Equal([fabric, thread, button], items.Select(l => l.GetProperty("materialId").GetGuid()).ToArray());
        // Material code and name come resolved from pdm.material — the client never joins.
        Assert.Equal(["RM-SNP-FAB", "RM-SNP-THR", "RM-SNP-BTN"], items.Select(l => l.GetProperty("materialCode").GetString()).ToArray());
        Assert.Equal(["Snapshot Fabric", "Snapshot Thread", "Snapshot Button"], items.Select(l => l.GetProperty("materialName").GetString()).ToArray());
        Assert.Equal(["KG", "KG", "PC"], items.Select(l => l.GetProperty("uomCode").GetString()).ToArray());
        Assert.Equal([0.32m, 0.02m, 12m], items.Select(l => l.GetProperty("qtyPerUnit").GetDecimal()).ToArray());
        Assert.Equal([5m, 5m, 0m], items.Select(l => l.GetProperty("wastePct").GetDecimal()).ToArray());
        Assert.Equal([4032m, 252m, 144000m], items.Select(l => l.GetProperty("requiredQty").GetDecimal()).ToArray());
    }

    [Fact]
    public async Task Release_AuditAndOutboxPayloads_CarryBomLineCount()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-AU");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-AU", ThreeLines(fabric, thread, button));
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-AU");
        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, orderId)).StatusCode);

        // The release audit row: the status diff plus the number of lines the release captured.
        var audit = await Db.Set<AuditEvent>()
            .SingleAsync(a => a.EntityId == orderId.ToString() && a.Command == "eng.production_order.release");
        var changed = JsonDocument.Parse(audit.ChangedFields).RootElement;
        Assert.Equal("Draft", changed.GetProperty("status").GetProperty("before").GetString());
        Assert.Equal("Released", changed.GetProperty("status").GetProperty("after").GetString());
        Assert.Equal(3, changed.GetProperty("bomLineCount").GetProperty("after").GetInt32());

        // The release outbox event: same count in the event data. (The payload column is jsonb —
        // no SQL string search — so the create and the release events are told apart in memory.)
        var events = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == orderId).ToListAsync();
        Assert.Equal(2, events.Count);
        var payload = events
            .Select(o => JsonDocument.Parse(o.Payload).RootElement)
            .Single(p => p.GetProperty("data").GetProperty("status").GetString() == "Released");
        Assert.Equal("eng.production.order.release.changed.v1", payload.GetProperty("type").GetString());
        Assert.Equal(3, payload.GetProperty("data").GetProperty("bomLineCount").GetInt32());
    }

    [Fact]
    public async Task Release_WithoutReleasedBom_422_NO_RELEASED_BOM_NothingWritten()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-NB");
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-NB", null);
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-NB");
        // Baseline: the create's own audit + outbox rows — a refused release must add none.
        var auditBefore = await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == orderId.ToString());
        var outboxBefore = await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId);
        Assert.Equal(1, auditBefore);
        Assert.Equal(1, outboxBefore);

        var response = await ReleaseAsync(token, orderId);

        await AssertUnprocessableAsync(response);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("NO_RELEASED_BOM", (await ProblemAsync(response)).GetProperty("code").GetString());

        // The order never moved and nothing was staged: Draft at revision 1, no release timestamp,
        // no snapshot rows, no audit row, no outbox row.
        var row = await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId);
        Assert.Equal("Draft", row.Status);
        Assert.Equal(1, row.Revision);
        Assert.Null(row.ReleasedAtUtc);
        Assert.Empty(await SnapshotRowsAsync(orderId));
        Assert.Equal(auditBefore, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == orderId.ToString()));
        Assert.Equal(outboxBefore, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId));
    }

    // Only a Released BOM counts: a Draft BOM — with a line or still empty — is the same refusal.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Release_DraftBomDoesNotCount_422_NO_RELEASED_BOM(bool withLine)
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-DB");
        var fabric = await SeedMaterialAsync(tenantId, "RM-SNP-DB", "Draft Bom Fabric");
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-DB",
            withLine ? [new(fabric, 0.32m, "KG", 5m)] : [], releaseBom: false);
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-DB");

        var response = await ReleaseAsync(token, orderId);

        await AssertUnprocessableAsync(response);
        Assert.Equal("NO_RELEASED_BOM", (await ProblemAsync(response)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId)).Status);
        Assert.Empty(await SnapshotRowsAsync(orderId));
        Assert.Equal(1, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == orderId.ToString()));
        Assert.Equal(1, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId));
    }

    // Guard order: maker-checker first, then the BOM. The maker-checker refusal wins even when the
    // version has no Released BOM either — the release stays a decision rule before a data rule.
    [Fact]
    public async Task Release_MakerCheckerRefusal_WinsOverTheMissingBom()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-MK");
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-MK", null);
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-MK");
        var tenant = await Db.Set<Tenant>().SingleAsync();
        tenant.RequireMakerChecker = true;
        await Db.SaveChangesAsync();

        var response = await ReleaseAsync(token, orderId);

        await AssertUnprocessableAsync(response);
        Assert.Equal("MAKER_CHECKER_VIOLATION", (await ProblemAsync(response)).GetProperty("code").GetString());
        Assert.Equal("Draft", (await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(r => r.Id == orderId)).Status);
    }

    [Fact]
    public async Task DraftOrder_BomRead_PreviewsTheReleasedBom_AtThePlannedQuantity()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-PV");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-PV", ThreeLines(fabric, thread, button));
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-PV", 100m);

        var read = await ReadBomAsync(token, orderId);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var bom = await DataAsync(read);
        Assert.Equal("Draft", bom.GetProperty("orderStatus").GetString());
        Assert.Equal("Preview", bom.GetProperty("source").GetString());
        Assert.Equal(100, bom.GetProperty("plannedQty").GetDecimal());
        var items = bom.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(3, items.Length);
        Assert.Equal([1, 2, 3], items.Select(l => l.GetProperty("lineNo").GetInt32()).ToArray());
        Assert.Equal(["RM-SNP-FAB", "RM-SNP-THR", "RM-SNP-BTN"], items.Select(l => l.GetProperty("materialCode").GetString()).ToArray());
        // Computed for THIS order's planned quantity: 0.32 × 100 × 1.05 = 33.6, 0.02 × 100 × 1.05 = 2.1, 12 × 100 = 1 200.
        Assert.Equal([33.6m, 2.1m, 1200m], items.Select(l => l.GetProperty("requiredQty").GetDecimal()).ToArray());

        // A preview is a read: nothing is captured before the release.
        Assert.Empty(await SnapshotRowsAsync(orderId));

        // Release captures exactly what the preview showed.
        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, orderId)).StatusCode);
        var after = await DataAsync(await ReadBomAsync(token, orderId));
        Assert.Equal("Snapshot", after.GetProperty("source").GetString());
        var captured = after.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal([1, 2, 3], captured.Select(l => l.GetProperty("lineNo").GetInt32()).ToArray());
        Assert.Equal([33.6m, 2.1m, 1200m], captured.Select(l => l.GetProperty("requiredQty").GetDecimal()).ToArray());
    }

    // No lines to show: no BOM at all, or only a Draft one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DraftOrder_BomRead_None_WhenTheVersionHasNoReleasedBom(bool noBom)
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-NONE");
        var fabric = await SeedMaterialAsync(tenantId, "RM-SNP-NONE", "No Bom Fabric");
        var (versionId, _) = noBom
            ? await CreateVersionAsync(token, buyerId, "STY-SNP-NONE", null)
            : await CreateVersionAsync(token, buyerId, "STY-SNP-NONE", [new(fabric, 0.32m, "KG", 5m)], releaseBom: false);
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-NONE");

        var read = await ReadBomAsync(token, orderId);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var bom = await DataAsync(read);
        Assert.Equal(orderId, bom.GetProperty("productionOrderId").GetGuid());
        Assert.Equal("Draft", bom.GetProperty("orderStatus").GetString());
        Assert.Equal("None", bom.GetProperty("source").GetString());
        Assert.Equal(0, bom.GetProperty("lines").GetArrayLength());
    }

    // A Released order that predates snapshots has no captured lines. The read answers None — it
    // never falls back to the version's live BOM, which is not what that order was released with.
    [Fact]
    public async Task ReleasedOrder_WithoutCapturedLines_BomRead_None()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-LEG");
        var (fabric, _, _) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-LEG", [new(fabric, 0.32m, "KG", 5m)]);
        var now = DateTime.UtcNow;
        var legacyId = Guid.NewGuid();
        Db.Add(new ProductionOrder
        {
            Id = legacyId, TenantId = tenantId, Code = "PRO-SNP-LEG", StyleVersionId = versionId,
            PlannedQty = 500m, OrderDate = DateOnly.FromDateTime(now), DueDate = DateOnly.FromDateTime(now).AddDays(30),
            Status = "Released", ReleasedAtUtc = now, Revision = 2, CreatedAtUtc = now, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        var read = await ReadBomAsync(token, legacyId);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var bom = await DataAsync(read);
        Assert.Equal("Released", bom.GetProperty("orderStatus").GetString());
        Assert.Equal("None", bom.GetProperty("source").GetString());
        Assert.Equal(0, bom.GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task BomRead_UnknownOrder_404()
    {
        var token = await AdminTokenAsync();

        var response = await ReadBomAsync(token, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        // A problem+json body (not an empty route-miss 404): the route exists and the order lookup failed.
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("NOT_FOUND", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    // Tenant scoping, both directions. The rival tenant's order id answers 404 to the admin — the
    // same as an unknown id — and the rival, reading its own order, sees its own captured lines and
    // only those.
    [Fact]
    public async Task BomRead_OtherTenantsOrder_404_AndEachTenantSeesOnlyItsOwnSnapshot()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-ADMIN");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-ADMIN", ThreeLines(fabric, thread, button));
        var adminOrderId = await CreateOrderAsync(token, versionId, "PRO-SNP-ADMIN");
        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, adminOrderId)).StatusCode);

        // Rival world, inserted directly: tenant → buyer → material → style → version → BOM + line →
        // Released order → its captured rows. Parents with raw cross-module FKs commit first.
        var rivalTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalMaterialId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        var rivalBomId = Guid.NewGuid();
        var rivalOrderId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-SNP", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = rivalBuyerId, TenantId = rivalTenantId, Code = "BUY-RIVSNP", Name = "Rival Buyer SNP",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Material
            {
                Id = rivalMaterialId, TenantId = rivalTenantId, Code = "RM-RIVSNP", Name = "Rival Fabric",
                BaseUomCode = "KG", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = rivalStyleId, TenantId = rivalTenantId, Code = "STY-RIVSNP", Name = "Rival Style SNP",
                BuyerId = rivalBuyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = rivalVersionId, TenantId = rivalTenantId, StyleId = rivalStyleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Bom
            {
                Id = rivalBomId, TenantId = rivalTenantId, StyleVersionId = rivalVersionId, Status = "Released",
                Revision = 2, CreatedAtUtc = now, CreatedBy = "test",
            },
            new BomLine
            {
                Id = Guid.NewGuid(), TenantId = rivalTenantId, BomId = rivalBomId, MaterialId = rivalMaterialId,
                QtyPerUnit = 0.5m, UomCode = "KG", WastePct = 10m, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.AddRange(
            new ProductionOrder
            {
                Id = rivalOrderId, TenantId = rivalTenantId, Code = "PRO-RIVSNP", StyleVersionId = rivalVersionId,
                PlannedQty = 200m, OrderDate = DateOnly.FromDateTime(now), DueDate = DateOnly.FromDateTime(now).AddDays(30),
                Status = "Released", ReleasedAtUtc = now, Revision = 2, CreatedAtUtc = now, CreatedBy = "test",
            },
            new ProductionBomSnapshot
            {
                Id = Guid.NewGuid(), TenantId = rivalTenantId, ProductionOrderId = rivalOrderId, LineNo = 1,
                SourceBomId = rivalBomId, MaterialId = rivalMaterialId, QtyPerUnit = 0.5m, UomCode = "KG", WastePct = 10m,
                RequiredQty = 110m, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();

        // The admin: the rival's order is indistinguishable from an unknown one.
        var adminRead = await ReadBomAsync(token, rivalOrderId);
        Assert.Equal(HttpStatusCode.NotFound, adminRead.StatusCode);
        Assert.Equal("NOT_FOUND", (await ProblemAsync(adminRead)).GetProperty("code").GetString());

        // The rival reads its own order through its own login.
        var hasher = new PasswordHasher<AppUser>();
        var rival = new AppUser
        {
            Id = Guid.NewGuid(), TenantId = rivalTenantId, Email = "rival-snp@riv.demo", DisplayName = "Rival Reader",
            IsActive = true, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        };
        rival.PasswordHash = hasher.HashPassword(rival, AdminPassword);
        var role = new Role { Id = Guid.NewGuid(), TenantId = rivalTenantId, Code = "RivalReader", Revision = 1, CreatedAtUtc = now, CreatedBy = "test" };
        Db.AddRange(rival, role,
            new RolePermission { RoleId = role.Id, PermissionCode = "eng.order.read" },
            new UserRole { TenantId = rivalTenantId, UserId = rival.Id, RoleId = role.Id });
        await Db.SaveChangesAsync();
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email = rival.Email, password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var rivalToken = (await DataAsync(login)).GetProperty("accessToken").GetString()!;

        var rivalRead = await ReadBomAsync(rivalToken, rivalOrderId);

        Assert.Equal(HttpStatusCode.OK, rivalRead.StatusCode);
        var bom = await DataAsync(rivalRead);
        Assert.Equal("Snapshot", bom.GetProperty("source").GetString());
        var items = bom.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Single(items);
        Assert.Equal("RM-RIVSNP", items[0].GetProperty("materialCode").GetString());
        Assert.Equal("Rival Fabric", items[0].GetProperty("materialName").GetString());
        Assert.Equal(110m, items[0].GetProperty("requiredQty").GetDecimal());

        // And the rival is locked out of the admin's order the same way.
        Assert.Equal(HttpStatusCode.NotFound, (await ReadBomAsync(rivalToken, adminOrderId)).StatusCode);

        // The rows themselves carry their owner. This tenant's demo order holds its own three
        // captured lines; the order under test holds exactly its three, none of them the rival's.
        var adminRows = await SnapshotRowsAsync(adminOrderId);
        Assert.Equal(3, adminRows.Length);
        Assert.All(adminRows, r => Assert.Equal(tenantId, r.TenantId));
        Assert.Equal([fabric, thread, button], adminRows.Select(r => r.MaterialId).ToArray());
        // The rival tenant holds exactly one row — its own — and it is not any of the admin's.
        var rivalRows = await Db.Set<ProductionBomSnapshot>().IgnoreQueryFilters().Where(s => s.TenantId == rivalTenantId).ToArrayAsync();
        var rivalRow = Assert.Single(rivalRows);
        Assert.Equal(rivalOrderId, rivalRow.ProductionOrderId);
        Assert.Equal(rivalMaterialId, rivalRow.MaterialId);
    }

    // The snapshot is written once. A second release is refused by the state guard and leaves every
    // captured row untouched — same ids, same values, nothing re-stamped.
    [Fact]
    public async Task Release_SecondAttempt_AddsNoRows_AndLeavesTheSnapshotUntouched()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-2X");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-2X", ThreeLines(fabric, thread, button));
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-2X");
        Assert.Equal(HttpStatusCode.OK, (await ReleaseAsync(token, orderId)).StatusCode);
        var captured = await SnapshotRowsAsync(orderId);
        var capturedAt = await Db.Set<ProductionOrder>().IgnoreQueryFilters().Where(o => o.Id == orderId).Select(o => o.ReleasedAtUtc).SingleAsync();
        Assert.Equal(3, captured.Length);

        var again = await ReleaseAsync(token, orderId);

        await AssertUnprocessableAsync(again);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(again)).GetProperty("code").GetString());
        var after = await SnapshotRowsAsync(orderId);
        Assert.Equal(3, after.Length);
        Assert.Equal(captured.Select(r => (r.Id, r.LineNo, r.SourceBomId, r.MaterialId, r.QtyPerUnit, r.UomCode, r.WastePct, r.RequiredQty, r.Revision, r.CreatedAtUtc, r.UpdatedAtUtc)),
            after.Select(r => (r.Id, r.LineNo, r.SourceBomId, r.MaterialId, r.QtyPerUnit, r.UomCode, r.WastePct, r.RequiredQty, r.Revision, r.CreatedAtUtc, r.UpdatedAtUtc)));
        Assert.Equal(capturedAt, await Db.Set<ProductionOrder>().IgnoreQueryFilters().Where(o => o.Id == orderId).Select(o => o.ReleasedAtUtc).SingleAsync());
        // One release: two commands on the order, two outbox rows, two audit rows.
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId));
        Assert.Equal(["eng.production_order.create", "eng.production_order.release"],
            (await Db.Set<AuditEvent>().Where(a => a.EntityId == orderId.ToString()).OrderBy(a => a.OccurredAtUtc).Select(a => a.Command).ToListAsync()));
    }

    // Two releases in flight on one order: both may read Draft and both stage the same lines. The
    // loser must lose cleanly — a house 4xx, never a 500 and never the code-taken problem — and the
    // winner's capture is the only one that lands.
    [Fact]
    public async Task Concurrent_Releases_CaptureExactlyOnce()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-SNP-RACE");
        var (fabric, thread, button) = await SeedThreeMaterialsAsync(tenantId);
        var (versionId, _) = await CreateVersionAsync(token, buyerId, "STY-SNP-RACE", ThreeLines(fabric, thread, button));
        var orderId = await CreateOrderAsync(token, versionId, "PRO-SNP-RACE");

        // Start BOTH before awaiting: sequential awaits never overlap (the create race pin's trick).
        var firstTask = ReleaseAsync(token, orderId);
        var secondTask = ReleaseAsync(token, orderId);
        var first = await firstTask;
        var second = await secondTask;

        Assert.Single(new[] { first.StatusCode, second.StatusCode }, HttpStatusCode.OK);
        var loser = first.StatusCode == HttpStatusCode.OK ? second : first;
        // A loser that read Draft loses on xmin or on the snapshot's unique (order, line_no) index →
        // 409; one that arrived after the winner committed read Released → 422 INVALID_STATE.
        Assert.Contains(loser.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity });
        Assert.Contains((await ProblemAsync(loser)).GetProperty("code").GetString(),
            new[] { "ENG_ORDER_REVISION_CONFLICT", "INVALID_STATE" });

        var rows = await SnapshotRowsAsync(orderId);
        Assert.Equal(3, rows.Length);
        Assert.Equal([1, 2, 3], rows.Select(r => r.LineNo).ToArray());
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == orderId));
        Assert.Equal(2, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == orderId.ToString()));
    }

    // The demo order (plan ruling R-ENG-6): PRO-001 is seeded Released against STY-001 v1 and
    // carries that version's released BOM as its snapshot — what its release would have captured.
    [Fact]
    public async Task DemoSeed_Pro001_CarriesItsBomSnapshot()
    {
        await Seeder.SeedAsync(Db);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoProductionSeedAsync(Db);
        var pro001 = await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(o => o.Code == "PRO-001");
        var token = await AdminTokenAsync();

        var read = await ReadBomAsync(token, pro001.Id);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var bom = await DataAsync(read);
        Assert.Equal("Released", bom.GetProperty("orderStatus").GetString());
        Assert.Equal("Snapshot", bom.GetProperty("source").GetString());
        Assert.Equal(14400, bom.GetProperty("plannedQty").GetDecimal());
        var items = bom.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(3, items.Length);
        // The seeded lines share one timestamp, so their order (and line numbers) follow the id
        // tie-break — the demo BOM's own order. Every line is there with its required quantity:
        // 0.32 × 14 400 × 1.05 = 4 838.4, 0.02 × 14 400 × 1.05 = 302.4, 12 × 14 400 = 172 800.
        Assert.Equal(
            new Dictionary<string, decimal> { ["RM-FAB-01"] = 4838.4m, ["RM-THR-01"] = 302.4m, ["RM-BTN-01"] = 172800m },
            items.ToDictionary(l => l.GetProperty("materialCode").GetString()!, l => l.GetProperty("requiredQty").GetDecimal()));
        Assert.Equal([1, 2, 3], items.Select(l => l.GetProperty("lineNo").GetInt32()).ToArray());

        // Seed data, not commands: no audit row, no outbox row — like the other demo seeds.
        Assert.Equal(0, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == pro001.Id.ToString()));
        Assert.Equal(0, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == pro001.Id));

        // Idempotent: re-running the production demo seed adds nothing.
        await Seeder.DemoProductionSeedAsync(Db);
        Assert.Equal(3, (await SnapshotRowsAsync(pro001.Id)).Length);
    }

    // A database demo-seeded before snapshots existed holds PRO-001 without rows. The seed
    // back-fills them from the version's released BOM and leaves the order itself untouched.
    [Fact]
    public async Task DemoSeed_BackfillsTheSnapshot_ForAPro001ThatPredatesIt()
    {
        // Log in before touching rows: the Development boot seeds on startup, and the app answering
        // means those writes are done — the arrangement below is then this test's alone.
        await AdminTokenAsync();
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoProductionSeedAsync(Db);
        var before = await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(o => o.Code == "PRO-001");
        Assert.Equal(3, (await SnapshotRowsAsync(before.Id)).Length); // captured, as a current seed leaves it
        await Db.Set<ProductionBomSnapshot>().IgnoreQueryFilters().ExecuteDeleteAsync(); // the pre-snapshot state
        Assert.Empty(await SnapshotRowsAsync(before.Id));

        await Seeder.DemoProductionSeedAsync(Db);

        var rows = await SnapshotRowsAsync(before.Id);
        Assert.Equal(3, rows.Length);
        Assert.Equal([1, 2, 3], rows.Select(r => r.LineNo).ToArray());
        // 0.02 × 14 400 × 1.05 = 302.4, 0.32 × 14 400 × 1.05 = 4 838.4, 12 × 14 400 = 172 800.
        Assert.Equal([302.4m, 4838.4m, 172800m], rows.Select(r => r.RequiredQty).OrderBy(q => q).ToArray());
        var after = await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(o => o.Code == "PRO-001");
        Assert.Equal((before.Id, before.Revision, before.Status, before.ReleasedAtUtc), (after.Id, after.Revision, after.Status, after.ReleasedAtUtc));
        Assert.Equal(0, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == before.Id.ToString()));

        // And a third run is a no-op again: the back-filled list counts as seeded.
        await Seeder.DemoProductionSeedAsync(Db);
        Assert.Equal(3, (await SnapshotRowsAsync(before.Id)).Length);
    }

    // Soft skip: a demo style whose BOM is not released gives PRO-001 no material list. The seed
    // must neither crash the boot nor invent rows — the order reads as a pre-snapshot release.
    [Fact]
    public async Task DemoSeed_SoftSkipsTheSnapshot_WhenTheDemoBomIsNotReleased()
    {
        // Log in first (see the back-fill test above), then arrange an order-less database whose
        // demo BOM is not released: drop PRO-001 (its list cascades) and take the BOM back to Draft.
        var token = await AdminTokenAsync();
        await Seeder.DemoSeedAsync(Db);
        await Db.Set<ProductionOrder>().IgnoreQueryFilters().Where(o => o.Code == "PRO-001").ExecuteDeleteAsync();
        await Db.Set<Bom>().IgnoreQueryFilters().ExecuteUpdateAsync(set => set.SetProperty(b => b.Status, "Draft"));

        await Seeder.DemoProductionSeedAsync(Db);

        var pro001 = await Db.Set<ProductionOrder>().IgnoreQueryFilters().SingleAsync(o => o.Code == "PRO-001");
        Assert.Equal("Released", pro001.Status);
        Assert.Empty(await SnapshotRowsAsync(pro001.Id));
        var bom = await DataAsync(await ReadBomAsync(token, pro001.Id));
        Assert.Equal("Released", bom.GetProperty("orderStatus").GetString());
        Assert.Equal("None", bom.GetProperty("source").GetString());
    }
}
