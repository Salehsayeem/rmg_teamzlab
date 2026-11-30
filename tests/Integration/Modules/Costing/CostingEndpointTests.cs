using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.Modules.Costing.Domain;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Merchandising.Domain;
using Rmg.Modules.Organization.Domain;
using Rmg.Modules.ProductEngineering.Domain;

namespace Rmg.IntegrationTests;

// Costing pilot slice (plan 2026-11-30-costing): create/read portion of the CST surface. A sheet is
// captured with all its lines (ruling R-CST-3 — no add/edit-line endpoints) against an Approved
// style version that carries a Released BOM (422 STYLE_VERSION_NOT_APPROVED / NO_RELEASED_BOM).
// Lines validate like BOM lines (material/UOM existence → 422, qty/sam > 0 → QTY_POSITIVE, rate ≥ 0
// and head-shape completeness → VALIDATION_FAILED per-field), amounts and totals are server-derived
// (R-CST-5), and every command emits one outbox + one audit row in its own transaction. Direct row
// asserts use IgnoreQueryFilters() (fail-closed tenant filter — see BomEndpointTests).
public class CostingEndpointTests : IntegrationTestBase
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

    private async Task<Guid> SeedBuyerAsync(Guid tenantId, string code = "BUY-CST")
    {
        var buyer = new Buyer
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = "Costing Test Buyer",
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

    private async Task<Guid> SeedMaterialAsync(Guid tenantId, string code = "RM-CST-01")
    {
        var material = new Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = code,
            Name = "Costing Fabric",
            BaseUomCode = "KG", // one of the six UOMs seeded by the master migration
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.Add(material);
        await Db.SaveChangesAsync();
        return material.Id;
    }

    // Style → approve → BOM → line → release: an Approved version WITH a Released BOM.
    private async Task<(Guid StyleId, Guid VersionId)> CreateReleasedBomVersionAsync(string token, Guid buyerId, string styleCode, Guid materialId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = styleCode,
            name = "Costing Style",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        Assert.True(style.StatusCode == HttpStatusCode.Created,
            $"style create failed: {(int)style.StatusCode} {await style.Content.ReadAsStringAsync()}");
        var styleData = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var styleId = styleData.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.OK,
            (await Client.PostAsync($"/api/v1/pdm/styles/{styleId}/approve", null)).StatusCode);
        var versionId = (await JsonDocument.ParseAsync(
                await (await Client.GetAsync($"/api/v1/pdm/styles/{styleId}")).Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Created,
            (await Client.PostAsJsonAsync("/api/v1/pdm/boms", new { styleVersionId = versionId })).StatusCode);
        var bomId = (await JsonDocument.ParseAsync(
                await (await Client.GetAsync("/api/v1/pdm/boms")).Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").EnumerateArray().Last().GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await Client.PostAsJsonAsync($"/api/v1/pdm/boms/{bomId}/lines", new
        {
            materialId,
            qtyPerUnit = 1.5m,
            uomCode = "KG",
            wastePct = 5m,
        })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client.PostAsync($"/api/v1/pdm/boms/{bomId}/approve", null)).StatusCode);

        return (styleId, versionId);
    }

    // Style → approve only: an Approved version WITHOUT a BOM (NO_RELEASED_BOM probe).
    private async Task<Guid> CreateApprovedVersionWithoutBomAsync(string token, Guid buyerId, string styleCode)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = styleCode,
            name = "Costing Style No BOM",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        Assert.Equal(HttpStatusCode.Created, style.StatusCode);
        var styleId = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK,
            (await Client.PostAsync($"/api/v1/pdm/styles/{styleId}/approve", null)).StatusCode);
        return (await JsonDocument.ParseAsync(
                await (await Client.GetAsync($"/api/v1/pdm/styles/{styleId}")).Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();
    }

    private Task<HttpResponseMessage> CreateSheetAsync(string token, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsJsonAsync("/api/v1/cst/cost-sheets", payload);
    }

    private static object ValidSheetPayload(Guid styleVersionId, Guid materialId, string code = "CST-LC-01", decimal quoted = 25m) => new
    {
        code,
        styleVersionId,
        currency = "USD",
        quotedPrice = quoted,
        overheadPct = 10m,
        commissionPct = 5m,
        lines = new object[]
        {
            new { costHead = "Material", materialId, description = "Fabric", samMinutes = (decimal?)null, qty = 2m, uomCode = "KG", rate = 3m },
            new { costHead = "Labor", materialId = (Guid?)null, description = "Sewing SAM", samMinutes = 4m, qty = (decimal?)null, uomCode = (string?)null, rate = 2.5m },
            new { costHead = "Other", materialId = (Guid?)null, description = "Packaging", samMinutes = (decimal?)null, qty = 1m, uomCode = (string?)null, rate = 1.4m },
        },
    };

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    // Failure messages carry the response body: a bare status diff hides which problem fired.
    private static async Task AssertUnprocessableAsync(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity,
            $"expected 422, got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task CostingLifecycle_Create_SeededFromRequest()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId);
        var materialId = await SeedMaterialAsync(tenantId);
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-LC", materialId);
        var payload = ValidSheetPayload(versionId, materialId);

        var created = await CreateSheetAsync(token, payload);

        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"create failed: {(int)created.StatusCode} {await created.Content.ReadAsStringAsync()}");
        var data = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var sheetId = data.GetProperty("id").GetGuid();
        Assert.Equal("Draft", data.GetProperty("status").GetString());
        Assert.Equal(1, data.GetProperty("revision").GetInt32());
        Assert.True(data.GetProperty("lines").GetArrayLength() == 3,
            $"create response: {data}");

        // Amounts are server-derived (R-CST-5): (qty ?? samMinutes) × rate.
        var lines = data.GetProperty("lines");
        Assert.Equal(6m, lines[0].GetProperty("amount").GetDecimal()); // 2 × 3
        Assert.Equal(10m, lines[1].GetProperty("amount").GetDecimal()); // 4 × 2.5
        Assert.Equal(1.4m, lines[2].GetProperty("amount").GetDecimal()); // 1 × 1.4

        // Totals: direct 17.4, overhead 10% 1.74, commission 5% 0.87, total 20.01, margin 4.99.
        var totals = data.GetProperty("totals");
        Assert.Equal(17.4m, totals.GetProperty("directCost").GetDecimal());
        Assert.Equal(1.74m, totals.GetProperty("overheadAmount").GetDecimal());
        Assert.Equal(0.87m, totals.GetProperty("commissionAmount").GetDecimal());
        Assert.Equal(20.01m, totals.GetProperty("totalCost").GetDecimal());
        Assert.Equal(4.99m, totals.GetProperty("marginAmount").GetDecimal());
        Assert.Equal(19.96m, Math.Round(totals.GetProperty("marginPct").GetDecimal(), 2));

        // GET {id} carries the same assembled detail.
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var detail = await Client.GetAsync($"/api/v1/cst/cost-sheets/{sheetId}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var detailTotals = (await JsonDocument.ParseAsync(await detail.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("totals");
        Assert.Equal(20.01m, detailTotals.GetProperty("totalCost").GetDecimal());

        // One command → one outbox row + one audit row, exact event/command names, same aggregate.
        var outboxRows = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == sheetId).ToListAsync();
        var outboxRow = Assert.Single(outboxRows);
        Assert.Equal("cst.costing.sheet.changed.v1", outboxRow.EventType);
        Assert.Equal("Pending", outboxRow.Status);
        var auditRows = await Db.Set<AuditEvent>().Where(a => a.EntityId == sheetId.ToString()).ToListAsync();
        var auditRow = Assert.Single(auditRows);
        Assert.Equal("cst.costing.create", auditRow.Command);
        Assert.Equal("cst.costing_sheet", auditRow.EntityType);
    }

    [Fact]
    public async Task Create_UnknownVersion_404()
    {
        var token = await AdminTokenAsync();
        // The material id never gets checked here: the unknown version 404s before the per-line
        // master-data lookups, so a random Guid is fine for the Material line.
        var payload = ValidSheetPayload(Guid.NewGuid(), Guid.NewGuid(), "CST-UNK-01");

        var response = await CreateSheetAsync(token, payload);

        Assert.True(response.StatusCode == HttpStatusCode.NotFound,
            $"unknown version → {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        // A problem+json body (not an empty route-miss 404): the route exists and the version lookup failed.
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Create_DraftVersion_422_STYLE_VERSION_NOT_APPROVED()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-DV");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-DV");
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = "STY-CST-DV",
            name = "Draft Version Style",
            buyerId,
            variants = new[] { new { colorCode = "NAVY", sizeCode = "M" } },
        });
        var versionId = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();

        var response = await CreateSheetAsync(token, ValidSheetPayload(versionId, Guid.NewGuid(), "CST-DV-01"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("STYLE_VERSION_NOT_APPROVED", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_NoReleasedBom_422_NO_RELEASED_BOM()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-NB");
        var versionId = await CreateApprovedVersionWithoutBomAsync(token, buyerId, "STY-CST-NB");

        var response = await CreateSheetAsync(token, ValidSheetPayload(versionId, Guid.NewGuid(), "CST-NB-01"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("NO_RELEASED_BOM", (await ProblemAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Create_LineValidations_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-LV");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-LV");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-LV", materialId);

        // qty 0 on the Material line → QTY_POSITIVE per-field (the qty throw precedes the
        // master-data lookups, so the real material id rides along harmlessly).
        var zeroQty = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-01")))!.AsObject();
        zeroQty["lines"]![0]!["qty"] = 0m;
        var qtyResponse = await CreateSheetAsync(token, zeroQty);
        await AssertUnprocessableAsync(qtyResponse);
        var qtyProblem = await ProblemAsync(qtyResponse);
        Assert.Equal("QTY_POSITIVE", qtyProblem.GetProperty("code").GetString());
        Assert.True(qtyProblem.TryGetProperty("errors", out var qtyErrors)
            && qtyErrors.ToString().Contains("lines[0]"), $"per-field errors missing: {qtyErrors}");

        // Unknown material → COSTING_LINE_MATERIAL_INVALID.
        var badMaterial = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-02")))!.AsObject();
        badMaterial["lines"]![0]!["materialId"] = Guid.NewGuid();
        var materialResponse = await CreateSheetAsync(token, badMaterial);
        await AssertUnprocessableAsync(materialResponse);
        Assert.Equal("COSTING_LINE_MATERIAL_INVALID", (await ProblemAsync(materialResponse)).GetProperty("code").GetString());

        // Unknown UOM → COSTING_LINE_INVALID_UOM (the real material passes its own check).
        var badUom = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-03")))!.AsObject();
        badUom["lines"]![0]!["uomCode"] = "XX";
        var uomResponse = await CreateSheetAsync(token, badUom);
        await AssertUnprocessableAsync(uomResponse);
        Assert.Equal("COSTING_LINE_INVALID_UOM", (await ProblemAsync(uomResponse)).GetProperty("code").GetString());

        // Negative rate → VALIDATION_FAILED (shape validation is 400, like a negative order price).
        var negRate = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-04")))!.AsObject();
        negRate["lines"]![0]!["rate"] = -1m;
        var rateResponse = await CreateSheetAsync(token, negRate);
        Assert.Equal(HttpStatusCode.BadRequest, rateResponse.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ProblemAsync(rateResponse)).GetProperty("code").GetString());

        // Junk cost head (mass-assignment probe) → VALIDATION_FAILED, no partial write.
        var junkHead = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-05")))!.AsObject();
        junkHead["lines"]![0]!["costHead"] = "Fabric";
        var headResponse = await CreateSheetAsync(token, junkHead);
        Assert.Equal(HttpStatusCode.BadRequest, headResponse.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ProblemAsync(headResponse)).GetProperty("code").GetString());

        // Empty lines → VALIDATION_FAILED.
        var emptyLines = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-06")))!.AsObject();
        emptyLines["lines"] = new System.Text.Json.Nodes.JsonArray();
        var emptyResponse = await CreateSheetAsync(token, emptyLines);
        Assert.Equal(HttpStatusCode.BadRequest, emptyResponse.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ProblemAsync(emptyResponse)).GetProperty("code").GetString());

        // Missing qty on a Material line → VALIDATION_FAILED per-field (a silently zero-valued
        // line is exactly the hole the head-shape completeness pass exists to close).
        var noQty = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV-07")))!.AsObject();
        ((System.Text.Json.Nodes.JsonObject)noQty["lines"]![0]!).Remove("qty");
        var noQtyResponse = await CreateSheetAsync(token, noQty);
        Assert.Equal(HttpStatusCode.BadRequest, noQtyResponse.StatusCode);
        var noQtyProblem = await ProblemAsync(noQtyResponse);
        Assert.Equal("VALIDATION_FAILED", noQtyProblem.GetProperty("code").GetString());
        Assert.True(noQtyProblem.TryGetProperty("errors", out var noQtyErrors)
            && noQtyErrors.ToString().Contains("lines[0].qty"), $"per-field errors missing: {noQtyErrors}");

        // A Labor line carrying materialId: null (the form's wire shape) must BIND and pass shape —
        // the nullable-contract regression pin (a non-nullable Guid turned null into a raw binding 400).
        var laborNullMaterial = System.Text.Json.Nodes.JsonNode.Parse(
            System.Text.Json.JsonSerializer.Serialize(ValidSheetPayload(versionId, materialId, "CST-LV8-OK")))!.AsObject();
        var laborLines = (System.Text.Json.Nodes.JsonArray)laborNullMaterial["lines"]!;
        laborLines.RemoveAt(2); // keep only the Labor line: [Material, Labor, Other] → [Labor]
        laborLines.RemoveAt(0);
        var laborResponse = await CreateSheetAsync(token, laborNullMaterial);
        Assert.True(laborResponse.StatusCode == HttpStatusCode.Created,
            $"labor-null-material create → {(int)laborResponse.StatusCode}: {await laborResponse.Content.ReadAsStringAsync()}");

        // No sheet persisted by any rejected attempt.
        Assert.Equal(0, await Db.Set<CostSheet>().IgnoreQueryFilters().CountAsync(s => s.Code.StartsWith("CST-LV-")));
    }

    [Fact]
    public async Task Create_DuplicateCode_422_COSTING_CODE_TAKEN()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-DUP");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-DUP");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-DUP", materialId);

        Assert.Equal(HttpStatusCode.Created,
            (await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-DUP-01"))).StatusCode);
        var second = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-DUP-01"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal("COSTING_CODE_TAKEN", (await ProblemAsync(second)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Concurrent_Creates_SameCode_Loser_Gets_House_4xx()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-RACE");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-RACE");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-RACE", materialId);
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var send = () => CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-RACE-01"));
        var firstTask = send();
        var secondTask = send();
        var first = await firstTask;
        var second = await secondTask;

        var statuses = new[] { first.StatusCode, second.StatusCode };
        Assert.True(statuses.Contains(HttpStatusCode.Created),
            $"neither create succeeded: {(int)first.StatusCode} + {(int)second.StatusCode}");
        var loser = first.StatusCode == HttpStatusCode.Created ? second : first;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, loser.StatusCode);
        Assert.Equal("COSTING_CODE_TAKEN", (await ProblemAsync(loser)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task CrossTenant_CostSheetId_404()
    {
        var token = await AdminTokenAsync();

        // Rival world: tenant → buyer → style → version → costing sheet, inserted directly
        // (the composite raw-SQL FKs require the full chain, mirroring BomEndpointTests).
        var rivalTenantId = Guid.NewGuid();
        var rivalBuyerId = Guid.NewGuid();
        var rivalStyleId = Guid.NewGuid();
        var rivalVersionId = Guid.NewGuid();
        var rivalSheetId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        // Two-phase save: the costing FKs are raw SQL, invisible to EF's topological insert sort —
        // the rival parents must be committed before the sheet (Seeder.DemoSeed precedent).
        Db.AddRange(
            new Tenant
            {
                Id = rivalTenantId, Name = "Rival Ltd.", Code = "RIV-C", DefaultLocale = "en",
                RequireMakerChecker = false, Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Buyer
            {
                Id = rivalBuyerId, TenantId = rivalTenantId, Code = "BUY-RIVC", Name = "Rival Buyer C",
                Country = "BD", Currency = "USD", Status = "Active", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new Style
            {
                Id = rivalStyleId, TenantId = rivalTenantId, Code = "STY-RIVC", Name = "Rival Style C",
                BuyerId = rivalBuyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = rivalVersionId, TenantId = rivalTenantId, StyleId = rivalStyleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync();
        Db.Add(new CostSheet
        {
            Id = rivalSheetId, TenantId = rivalTenantId, Code = "CST-RIVC-01", StyleVersionId = rivalVersionId,
            Currency = "USD", QuotedPrice = 10m, Status = "Draft", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var response = await Client.GetAsync($"/api/v1/cst/cost-sheets/{rivalSheetId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task List_Pagination_Cursor()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-PG");
        var styleId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new Style
            {
                Id = styleId, TenantId = tenantId, Code = "STY-CST-PG", Name = "Pagination Style",
                BuyerId = buyerId, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            },
            new StyleVersion
            {
                Id = versionId, TenantId = tenantId, StyleId = styleId,
                Version = 1, Status = "Approved", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
            });
        await Db.SaveChangesAsync(); // parents first: the raw costing FKs sort outside EF's insert plan
        // Codes sort before the boot-seeded CST-001 demo sheet, so first-page assertions hold
        // regardless of whether the Development boot's demo seed has run on this scratch DB.
        Db.AddRange(new[] { "CST-000-PG-01", "CST-000-PG-02", "CST-000-PG-03" }.Select(code => new CostSheet
        {
            Id = Guid.NewGuid(), TenantId = tenantId, Code = code, StyleVersionId = versionId,
            Currency = "USD", QuotedPrice = 5m, Status = "Draft", Revision = 1, CreatedAtUtc = now, CreatedBy = "test",
        }));
        await Db.SaveChangesAsync();

        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var page1 = await Client.GetAsync("/api/v1/cst/cost-sheets?pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page1.StatusCode);
        var page1Body = await JsonDocument.ParseAsync(await page1.Content.ReadAsStreamAsync());
        var page1Data = page1Body.RootElement.GetProperty("data");
        Assert.True(page1Data.GetArrayLength() == 2,
            $"page1 body: {page1Body.RootElement}");
        Assert.Equal("CST-000-PG-01", page1Data[0].GetProperty("code").GetString());
        Assert.Equal("CST-000-PG-02", page1Data[1].GetProperty("code").GetString());
        var cursor = page1Body.RootElement.GetProperty("meta").GetProperty("nextCursor").GetString();
        Assert.Equal("CST-000-PG-02", cursor);

        var page2 = await Client.GetAsync("/api/v1/cst/cost-sheets?pageSize=2&cursor=CST-000-PG-02");
        var page2Body = await JsonDocument.ParseAsync(await page2.Content.ReadAsStreamAsync());
        var page2Data = page2Body.RootElement.GetProperty("data");
        // The Development boot seeds CST-001 on every scratch DB, so the tail page carries it after
        // the fixture rows — the keyset contract, not pollution of page 1.
        Assert.Equal(2, page2Data.GetArrayLength());
        Assert.Equal("CST-000-PG-03", page2Data[0].GetProperty("code").GetString());
        Assert.Equal("CST-001", page2Data[1].GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, page2Body.RootElement.GetProperty("meta").GetProperty("nextCursor").ValueKind);
    }

    private Task<HttpResponseMessage> SubmitAsync(string token, Guid sheetId)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return Client.PostAsync($"/api/v1/cst/cost-sheets/{sheetId}/submit", null);
    }

    private Task<HttpResponseMessage> ApproveAsync(string token, Guid sheetId, int expectedRevision, string? idempotencyKey = null)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/cst/cost-sheets/{sheetId}/approve")
        {
            Content = JsonContent.Create(new { expectedRevision }),
        };
        if (idempotencyKey is not null) message.Headers.Add("Idempotency-Key", idempotencyKey);
        return Client.SendAsync(message);
    }

    // Task 3: Draft → Submitted → Approved. Submit moves Draft only (cst.costing.edit at the API);
    // approve (cst.costing.approve, [Idempotent]) is revision-guarded, maker-checker guarded, and
    // floor-guarded (quote ≥ total). Three commands → three outbox + three audit rows.
    [Fact]
    public async Task CostingLifecycle_Submit_Approve()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-SA");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-SA");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-SA", materialId);

        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-SA-01"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var submitted = await SubmitAsync(token, sheetId);
        Assert.True(submitted.StatusCode == HttpStatusCode.OK,
            $"submit failed: {(int)submitted.StatusCode} {await submitted.Content.ReadAsStringAsync()}");
        var subData = (await JsonDocument.ParseAsync(await submitted.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Submitted", subData.GetProperty("status").GetString());
        Assert.Equal(2, subData.GetProperty("revision").GetInt32());

        var approved = await ApproveAsync(token, sheetId, expectedRevision: 2);
        Assert.True(approved.StatusCode == HttpStatusCode.OK,
            $"approve failed: {(int)approved.StatusCode} {await approved.Content.ReadAsStringAsync()}");
        var appData = (await JsonDocument.ParseAsync(await approved.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Equal("Approved", appData.GetProperty("status").GetString());
        Assert.Equal(3, appData.GetProperty("revision").GetInt32());

        var row = await Db.Set<CostSheet>().IgnoreQueryFilters().SingleAsync(s => s.Id == sheetId);
        Assert.Equal("Approved", row.Status);
        Assert.Equal(3, row.Revision);

        var outboxRows = await Db.Set<OutboxMessage>().Where(o => o.AggregateId == sheetId).ToListAsync();
        Assert.Equal(3, outboxRows.Count);
        Assert.All(outboxRows, o => Assert.Equal("cst.costing.sheet.changed.v1", o.EventType));
        Assert.All(outboxRows, o => Assert.Equal("Pending", o.Status));
        var auditRows = await Db.Set<AuditEvent>().Where(a => a.EntityId == sheetId.ToString()).OrderBy(a => a.OccurredAtUtc).ToListAsync();
        Assert.Equal(["cst.costing.create", "cst.costing.submit", "cst.costing.approve"], auditRows.Select(a => a.Command).ToArray());
        Assert.All(auditRows, a => Assert.Equal("cst.costing_sheet", a.EntityType));

        // The approved detail carries the frozen totals (direct 17.4 → total 20.01, quoted 25).
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var detail = await Client.GetAsync($"/api/v1/cst/cost-sheets/{sheetId}");
        var totals = (await JsonDocument.ParseAsync(await detail.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("totals");
        Assert.Equal(20.01m, totals.GetProperty("totalCost").GetDecimal());
    }

    [Fact]
    public async Task Submit_Twice_422_INVALID_STATE()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-IT");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-IT");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-IT", materialId);
        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-IT-01"));
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(token, sheetId)).StatusCode);

        var again = await SubmitAsync(token, sheetId);

        await AssertUnprocessableAsync(again);
        Assert.Equal("INVALID_STATE", (await ProblemAsync(again)).GetProperty("code").GetString());
        Assert.Equal("Submitted", (await Db.Set<CostSheet>().IgnoreQueryFilters().SingleAsync(s => s.Id == sheetId)).Status);
        Assert.Equal(2, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == sheetId.ToString())); // no second submit audit
    }

    [Fact]
    public async Task Approve_BelowFloor_422_QUOTE_BELOW_FLOOR()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-BF");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-BF");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-BF", materialId);
        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-BF-01", quoted: 15m)); // total 20.01 > 15
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(token, sheetId)).StatusCode);

        var approved = await ApproveAsync(token, sheetId, expectedRevision: 2);

        await AssertUnprocessableAsync(approved);
        Assert.Equal("QUOTE_BELOW_FLOOR", (await ProblemAsync(approved)).GetProperty("code").GetString());
        Assert.Equal("Submitted", (await Db.Set<CostSheet>().IgnoreQueryFilters().SingleAsync(s => s.Id == sheetId)).Status);
        Assert.Equal(2, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == sheetId)); // create + submit only
    }

    [Fact]
    public async Task Approve_StaleRevision_409_COSTING_REVISION_CONFLICT()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-ST");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-ST");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-ST", materialId);
        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-ST-01"));
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(token, sheetId)).StatusCode);

        var stale = await ApproveAsync(token, sheetId, expectedRevision: 99);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("COSTING_REVISION_CONFLICT", (await ProblemAsync(stale)).GetProperty("code").GetString());
        Assert.Equal("Submitted", (await Db.Set<CostSheet>().IgnoreQueryFilters().SingleAsync(s => s.Id == sheetId)).Status);
    }

    [Fact]
    public async Task Approve_MakerChecker_422()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-MK");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-MK");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-MK", materialId);
        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-MK-01"));
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(token, sheetId)).StatusCode); // the maker may submit their own sheet

        // The flag matters at approve time: flipping it only now keeps the journey above (style
        // approve, BOM release are also approvals by the same admin) unaffected — the same trick
        // OrderEndpointTests' maker-checker test uses for its style step.
        var tenant = await Db.Set<Tenant>().SingleAsync();
        tenant.RequireMakerChecker = true;
        await Db.SaveChangesAsync();

        var approved = await ApproveAsync(token, sheetId, expectedRevision: 2);

        await AssertUnprocessableAsync(approved);
        Assert.Equal("MAKER_CHECKER_VIOLATION", (await ProblemAsync(approved)).GetProperty("code").GetString());
        Assert.Equal("Submitted", (await Db.Set<CostSheet>().IgnoreQueryFilters().SingleAsync(s => s.Id == sheetId)).Status);
    }

    [Fact]
    public async Task Approve_WithoutPerm_403()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-PM");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-PM");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-PM", materialId);
        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-PM-01"));
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(token, sheetId)).StatusCode);

        // A costing analyst: read/create/edit but NOT approve — approval must be forbidden.
        var hasher = new PasswordHasher<AppUser>();
        var analyst = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = "costing-analyst@tzl.demo",
            DisplayName = "Costing Analyst",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        analyst.PasswordHash = hasher.HashPassword(analyst, AdminPassword);
        var role = new Role
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "CostingAnalyst",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.AddRange(analyst, role,
            new RolePermission { RoleId = role.Id, PermissionCode = "cst.costing.read" },
            new RolePermission { RoleId = role.Id, PermissionCode = "cst.costing.create" },
            new RolePermission { RoleId = role.Id, PermissionCode = "cst.costing.edit" },
            new UserRole { TenantId = tenantId, UserId = analyst.Id, RoleId = role.Id });
        await Db.SaveChangesAsync();
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = analyst.Email, password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var analystToken = (await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("accessToken").GetString();

        var approved = await ApproveAsync(analystToken!, sheetId, expectedRevision: 2);

        Assert.Equal(HttpStatusCode.Forbidden, approved.StatusCode);
        Assert.Equal("PERMISSION_DENIED", (await ProblemAsync(approved)).GetProperty("code").GetString());
        Assert.Equal("Submitted", (await Db.Set<CostSheet>().IgnoreQueryFilters().SingleAsync(s => s.Id == sheetId)).Status);
    }

    [Fact]
    public async Task Approve_Replay_SameKey_NoDoubleEvent()
    {
        var token = await AdminTokenAsync();
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var buyerId = await SeedBuyerAsync(tenantId, "BUY-CST-RP");
        var materialId = await SeedMaterialAsync(tenantId, "RM-CST-RP");
        var (_, versionId) = await CreateReleasedBomVersionAsync(token, buyerId, "STY-CST-RP", materialId);
        var created = await CreateSheetAsync(token, ValidSheetPayload(versionId, materialId, "CST-RP-01"));
        var sheetId = (await JsonDocument.ParseAsync(await created.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await SubmitAsync(token, sheetId)).StatusCode);

        var first = await ApproveAsync(token, sheetId, expectedRevision: 2, idempotencyKey: "costing-approve-1");
        Assert.True(first.StatusCode == HttpStatusCode.OK,
            $"first approve failed: {(int)first.StatusCode} {await first.Content.ReadAsStringAsync()}");
        var firstJson = await first.Content.ReadAsStringAsync();

        var replay = await ApproveAsync(token, sheetId, expectedRevision: 2, idempotencyKey: "costing-approve-1");

        Assert.True(replay.StatusCode == HttpStatusCode.OK,
            $"replay failed: {(int)replay.StatusCode} {await replay.Content.ReadAsStringAsync()}");
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replay").Single());
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
            System.Text.Json.Nodes.JsonNode.Parse(firstJson),
            System.Text.Json.Nodes.JsonNode.Parse(await replay.Content.ReadAsStringAsync())));
        // Replay served the stored response — no second approve event/audit.
        Assert.Equal(3, await Db.Set<OutboxMessage>().CountAsync(o => o.AggregateId == sheetId));
        Assert.Equal(3, await Db.Set<AuditEvent>().CountAsync(a => a.EntityId == sheetId.ToString()));
    }

    // The seed's CST-001 (plan R-CST-7): Submitted queue example against STY-001 v1, lines mirroring
    // the released BOM + labor + other, totals matching the R-CST-5 demo vector. Idempotent re-seed.
    [Fact]
    public async Task DemoSeed_ProducesCostingCst001()
    {
        await Seeder.SeedAsync(Db);
        await Seeder.DemoSeedAsync(Db);
        await Seeder.DemoCostingSeedAsync(Db);
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var list = await Client.GetAsync("/api/v1/cst/cost-sheets?pageSize=100");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var sheets = (await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var cst001 = sheets.EnumerateArray().Single(s => s.GetProperty("code").GetString() == "CST-001");
        Assert.Equal("Submitted", cst001.GetProperty("status").GetString());
        Assert.Equal(5, cst001.GetProperty("lines").GetArrayLength());
        Assert.Equal(4.435m, cst001.GetProperty("totals").GetProperty("directCost").GetDecimal());
        Assert.Equal(5.01155m, cst001.GetProperty("totals").GetProperty("totalCost").GetDecimal());
        Assert.Equal(1.48845m, cst001.GetProperty("totals").GetProperty("marginAmount").GetDecimal());

        // Idempotent: re-running the costing demo seed adds nothing.
        await Seeder.DemoCostingSeedAsync(Db);
        var after = await Client.GetAsync("/api/v1/cst/cost-sheets?pageSize=100");
        var sheetsAfter = (await JsonDocument.ParseAsync(await after.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        Assert.Single(sheetsAfter.EnumerateArray().Where(s => s.GetProperty("code").GetString() == "CST-001"));
    }
}
