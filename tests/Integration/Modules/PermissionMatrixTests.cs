using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests.Modules;

// Wave 2 permission-matrix sweep: every catalogue code probed through the HTTP surface on both
// sides — a bare zero-perm user must draw 403 PERMISSION_DENIED at the route the code gates
// (authorization runs before binding, so probe bodies are junk and ids are random GUIDs), and
// the seeded admin (full catalogue) must pass every gate: a read sweep plus a complete write
// chain. ord.buyer.manage is a field-visibility claim rather than a route gate (contacts
// emails/phones) — probed separately. pdm.style.edit gates no endpoint today; its absence from
// RouteProbes is the pin that a future style-edit route must arrive together with its matrix row.
public class PermissionMatrixTests : IntegrationTestBase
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

    private async Task<string> TokenForEmailsAsync(params (string Email, string[] Perms)[] users)
    {
        await Seeder.SeedAsync(Db);
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var hasher = new PasswordHasher<AppUser>();
        foreach (var (email, perms) in users)
        {
            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                Email = email,
                DisplayName = email.Split('@')[0],
                IsActive = true,
                Revision = 1,
                CreatedAtUtc = DateTime.UtcNow,
                CreatedBy = "test",
            };
            user.PasswordHash = hasher.HashPassword(user, AdminPassword);
            var role = new Role { Id = Guid.NewGuid(), TenantId = tenantId, Code = $"R-{email}", Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test" };
            Db.Add(user);
            Db.Add(role);
            Db.AddRange(perms.Select(code => new RolePermission { RoleId = role.Id, PermissionCode = code }));
            Db.Add(new UserRole { TenantId = tenantId, UserId = user.Id, RoleId = role.Id });
        }
        await Db.SaveChangesAsync();

        var first = users[0].Email;
        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new { email = first, password = AdminPassword });
        Assert.True(login.StatusCode == HttpStatusCode.OK,
            $"login {first} returned {(int)login.StatusCode}: {await login.Content.ReadAsStringAsync()}");
        var body = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync());
        return body.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    public sealed record Probe(string Code, string Method, string Path);

    public static IEnumerable<object[]> RouteProbes()
    {
        Probe P(string code, string method, string path) => new(code, method, path);
        var g = Guid.NewGuid(); // any GUID: 403 fires at authorization, before binding/lookup
        yield return new object[] { P("org.read", "GET", "/api/v1/org/facilities") };
        yield return new object[] { P("org.settings.manage", "PUT", "/api/v1/org/tenants/current") };
        yield return new object[] { P("iam.user.read", "GET", "/api/v1/iam/users") };
        yield return new object[] { P("iam.user.manage", "POST", "/api/v1/iam/users") };
        // Invites ride iam.user.manage (spec 2026-12-08: an invite is user management). The
        // anonymous accept/verify routes take NO row — the signup precedent.
        yield return new object[] { P("iam.user.manage", "POST", "/api/v1/iam/invites") };
        yield return new object[] { P("iam.user.manage", "GET", "/api/v1/iam/invites") };
        yield return new object[] { P("iam.user.manage", "POST", $"/api/v1/iam/invites/{g}/revoke") };
        yield return new object[] { P("pdm.material.read", "GET", "/api/v1/pdm/materials") };
        yield return new object[] { P("pdm.material.create", "POST", "/api/v1/pdm/materials") };
        yield return new object[] { P("pdm.material.edit", "PUT", $"/api/v1/pdm/materials/{g}") };
        yield return new object[] { P("pdm.style.read", "GET", "/api/v1/pdm/styles") };
        yield return new object[] { P("pdm.style.create", "POST", "/api/v1/pdm/styles") };
        yield return new object[] { P("pdm.style.edit", "PUT", $"/api/v1/pdm/styles/{g}") };
        yield return new object[] { P("pdm.style.approve", "POST", $"/api/v1/pdm/styles/{g}/approve") };
        yield return new object[] { P("pdm.bom.read", "GET", "/api/v1/pdm/boms") };
        yield return new object[] { P("pdm.bom.create", "POST", "/api/v1/pdm/boms") };
        yield return new object[] { P("pdm.bom.edit", "POST", $"/api/v1/pdm/boms/{g}/lines") };
        yield return new object[] { P("pdm.bom.edit", "PUT", $"/api/v1/pdm/boms/{g}/lines/{Guid.NewGuid()}") };
        yield return new object[] { P("pdm.bom.approve", "POST", $"/api/v1/pdm/boms/{g}/approve") };
        yield return new object[] { P("ord.buyer.read", "GET", "/api/v1/ord/buyers") };
        yield return new object[] { P("ord.buyer.create", "POST", "/api/v1/ord/buyers") };
        yield return new object[] { P("ord.buyer.manage", "PUT", $"/api/v1/ord/buyers/{g}") };
        yield return new object[] { P("ord.order.read", "GET", "/api/v1/ord/customer-orders") };
        yield return new object[] { P("ord.order.create", "POST", "/api/v1/ord/customer-orders") };
        yield return new object[] { P("ord.order.confirm", "POST", $"/api/v1/ord/customer-orders/{g}/confirm") };
        yield return new object[] { P("ord.order.edit", "POST", $"/api/v1/ord/customer-orders/{g}/cancel") };
        yield return new object[] { P("ord.order.edit", "PUT", $"/api/v1/ord/customer-orders/{g}") };
        yield return new object[] { P("audit.read", "GET", "/api/v1/audit/events") };
        yield return new object[] { P("cst.costing.read", "GET", "/api/v1/cst/cost-sheets") };
        yield return new object[] { P("cst.costing.create", "POST", "/api/v1/cst/cost-sheets") };
        yield return new object[] { P("cst.costing.edit", "POST", $"/api/v1/cst/cost-sheets/{g}/submit") };
        yield return new object[] { P("cst.costing.approve", "POST", $"/api/v1/cst/cost-sheets/{g}/approve") };
        yield return new object[] { P("smp.round.read", "GET", "/api/v1/smp/sampling-rounds") };
        yield return new object[] { P("smp.round.create", "POST", "/api/v1/smp/sampling-rounds") };
        yield return new object[] { P("smp.round.edit", "POST", $"/api/v1/smp/sampling-rounds/{g}/send") };
        yield return new object[] { P("smp.round.edit", "PUT", $"/api/v1/smp/sampling-rounds/{g}") };
        yield return new object[] { P("smp.round.approve", "POST", $"/api/v1/smp/sampling-rounds/{g}/approve") };
        yield return new object[] { P("eng.order.read", "GET", "/api/v1/eng/production-orders") };
        // The order's material list rides the same read code (no new permission — catalogue unchanged).
        yield return new object[] { P("eng.order.read", "GET", $"/api/v1/eng/production-orders/{g}/bom") };
        yield return new object[] { P("eng.order.create", "POST", "/api/v1/eng/production-orders") };
        yield return new object[] { P("eng.order.edit", "PUT", $"/api/v1/eng/production-orders/{g}") };
        yield return new object[] { P("eng.order.release", "POST", $"/api/v1/eng/production-orders/{g}/release") };
        yield return new object[] { P("shp.shipment.read", "GET", "/api/v1/shp/shipments") };
        yield return new object[] { P("shp.shipment.create", "POST", "/api/v1/shp/shipments") };
        yield return new object[] { P("shp.shipment.edit", "POST", $"/api/v1/shp/shipments/{g}/deliver") };
        yield return new object[] { P("shp.shipment.edit", "PUT", $"/api/v1/shp/shipments/{g}") };
        yield return new object[] { P("shp.shipment.dispatch", "POST", $"/api/v1/shp/shipments/{g}/dispatch") };
        // Pack list (R-SHP-1): the read model rides shp.shipment.read, the replace rides
        // shp.shipment.edit — no new catalogue code.
        yield return new object[] { P("shp.shipment.read", "GET", $"/api/v1/shp/shipments/{g}/pack-list") };
        yield return new object[] { P("shp.shipment.edit", "PUT", $"/api/v1/shp/shipments/{g}/pack-list") };
        // (The former eng.order.edit catalogue-only pin is retired: its PUT route now carries a
        // matrix row above. The pin's rule stands for any future catalogue-only code.)
    }

    // One bare JWT for the whole theory: authorization is claim-based (TenantResolutionMiddleware
    // trusts tid; the perm claim rides in the token), so the token outlives each test's fresh DB.
    // Logging in per case would trip the 10/min/IP login rate limiter around case #10.
    private static string? _bareToken;

    [Theory]
    [MemberData(nameof(RouteProbes))]
    public async Task Route_Denies_Users_Without_The_Gating_Code(Probe probe)
    {
        // Zero-perm user: login works, nothing authorizes.
        _bareToken ??= await TokenForEmailsAsync(("bare@tzl.demo", []));
        Client.DefaultRequestHeaders.Authorization = new("Bearer", _bareToken);

        var response = probe.Method switch
        {
            "GET" => await Client.GetAsync(probe.Path),
            "PUT" => await Client.PutAsync(probe.Path, new StringContent("{}", Encoding.UTF8, "application/json")),
            _ => await Client.PostAsync(probe.Path, new StringContent("{}", Encoding.UTF8, "application/json")),
        };

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("PERMISSION_DENIED", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task BuyerManage_Claim_Gates_Contact_Details()
    {
        // Seed a buyer WITH a contact email (admin has ord.buyer.manage), then read it back as
        // a read-only user: the email must be stripped; for an ord.buyer.manage holder it stays.
        var admin = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var create = await Client.PostAsJsonAsync("/api/v1/ord/buyers", new
        {
            code = "BUY-PM-01",
            name = "Perm Matrix Buyer",
            country = "BD",
            currency = "USD",
            contacts = new[] { new { name = "N", email = "n@buy.demo", phone = "" } },
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var buyerId = (await JsonDocument.ParseAsync(await create.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetString();

        var reader = await TokenForEmailsAsync(("reader@tzl.demo", ["ord.buyer.read"]));
        Client.DefaultRequestHeaders.Authorization = new("Bearer", reader);
        var stripped = await Client.GetAsync($"/api/v1/ord/buyers/{buyerId}");
        Assert.Equal(HttpStatusCode.OK, stripped.StatusCode);
        Assert.DoesNotContain("n@buy.demo", await stripped.Content.ReadAsStringAsync());

        var manager = await TokenForEmailsAsync(("manager@tzl.demo", ["ord.buyer.read", "ord.buyer.manage"]));
        Client.DefaultRequestHeaders.Authorization = new("Bearer", manager);
        var full = await Client.GetAsync($"/api/v1/ord/buyers/{buyerId}");
        Assert.True(full.IsSuccessStatusCode);
        Assert.Contains("n@buy.demo", await full.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Admin_Read_Sweep_Passes_Every_Gate()
    {
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        foreach (var path in new[]
                 {
                     "/api/v1/org/facilities", "/api/v1/iam/users", "/api/v1/iam/roles",
                     "/api/v1/iam/invites",
                     "/api/v1/pdm/materials", "/api/v1/pdm/uoms", "/api/v1/pdm/styles",
                     "/api/v1/pdm/boms", "/api/v1/ord/buyers", "/api/v1/ord/customer-orders",
                     "/api/v1/cst/cost-sheets",
                     "/api/v1/smp/sampling-rounds",
                     "/api/v1/eng/production-orders",
                     "/api/v1/shp/shipments",
                     "/api/v1/audit/events",
                 })
        {
            var response = await Client.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, $"{path} → {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task Admin_Write_Chain_Passes_Every_Gate()
    {
        // One pass through every route-gated write, in dependency order. Asserts the gate map
        // itself (each route admits a holder of its catalogue code) — deep behavior lives in the
        // per-module endpoint tests.
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var buyer = await Client.PostAsJsonAsync("/api/v1/ord/buyers", new
        {
            code = "BUY-WC-01",
            name = "Write Chain Buyer",
            country = "BD",
            currency = "USD",
            contacts = Array.Empty<object>(),
        });
        Assert.Equal(HttpStatusCode.Created, buyer.StatusCode);
        var buyerId = (await JsonDocument.ParseAsync(await buyer.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var material = await Client.PostAsJsonAsync("/api/v1/pdm/materials", new
        {
            code = "RM-WC-01",
            name = "Write Chain Fabric",
            category = "Fabric",
            baseUomCode = "KG",
        });
        Assert.Equal(HttpStatusCode.Created, material.StatusCode);
        var materialId = (await JsonDocument.ParseAsync(await material.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var style = await Client.PostAsJsonAsync("/api/v1/pdm/styles", new
        {
            code = "STY-WC-01",
            name = "Write Chain Style",
            buyerId,
            variants = new[] { new { colorCode = "RED", sizeCode = "S" }, new { colorCode = "RED", sizeCode = "M" } },
        });
        Assert.Equal(HttpStatusCode.Created, style.StatusCode);
        var styleData = (await JsonDocument.ParseAsync(await style.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var styleId = styleData.GetProperty("id").GetGuid();

        var approved = await Client.PostAsync($"/api/v1/pdm/styles/{styleId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var versionId = (await JsonDocument.ParseAsync(await approved.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("versions")[0].GetProperty("id").GetGuid();

        var bom = await Client.PostAsJsonAsync("/api/v1/pdm/boms", new { styleVersionId = versionId });
        Assert.Equal(HttpStatusCode.Created, bom.StatusCode);
        var bomId = (await JsonDocument.ParseAsync(await bom.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var line = await Client.PostAsJsonAsync($"/api/v1/pdm/boms/{bomId}/lines", new
        {
            materialId,
            qtyPerUnit = 0.5m,
            uomCode = "KG",
            wastePct = 5m,
        });
        Assert.True(line.IsSuccessStatusCode, $"line add → {(int)line.StatusCode}: {await line.Content.ReadAsStringAsync()}");

        var release = await Client.PostAsync($"/api/v1/pdm/boms/{bomId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, release.StatusCode);

        var order = await Client.PostAsJsonAsync("/api/v1/ord/customer-orders", new
        {
            code = "ORD-WC-01",
            buyerId,
            buyerPo = "PO-WC-01",
            currency = "USD",
            orderDate = "2026-12-01",
            lines = new[]
            {
                new
                {
                    styleVersionId = versionId,
                    price = 4m,
                    sizes = new[] { new { colorCode = "RED", sizeCode = "S", qty = 100m } },
                    schedules = new[] { new { shipDate = "2027-01-15", qty = 100m } },
                },
            },
        });
        Assert.Equal(HttpStatusCode.Created, order.StatusCode);
        var orderId = (await JsonDocument.ParseAsync(await order.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var confirm = await Client.PostAsJsonAsync($"/api/v1/ord/customer-orders/{orderId}/confirm",
            new { expectedRevision = 1 });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var user = await Client.PostAsJsonAsync("/api/v1/iam/users", new
        {
            email = "chain@tzl.demo",
            displayName = "Chain",
            password = "Chain#12345",
            roleCodes = Array.Empty<string>(),
        });
        Assert.Equal(HttpStatusCode.Created, user.StatusCode);
        var userData = (await JsonDocument.ParseAsync(await user.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var userId = userData.GetProperty("id").GetGuid();

        var roles = await Client.PostAsJsonAsync($"/api/v1/iam/users/{userId}/roles",
            new { roleCodes = new[] { "Approver" } });
        Assert.Equal(HttpStatusCode.OK, roles.StatusCode);

        var deactivate = await Client.PostAsJsonAsync($"/api/v1/iam/users/{userId}/status",
            new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        // Invite chain (iam.user.manage): create → list → revoke.
        var invite = await Client.PostAsJsonAsync("/api/v1/iam/invites", new
        {
            email = "chain-invite@tzl.demo",
            roleCodes = new[] { "Merchandiser" },
        });
        Assert.True(invite.StatusCode == HttpStatusCode.Created,
            $"invite create → {(int)invite.StatusCode}: {await invite.Content.ReadAsStringAsync()}");
        var inviteList = await Client.GetAsync("/api/v1/iam/invites");
        Assert.True(inviteList.IsSuccessStatusCode, $"invite list → {(int)inviteList.StatusCode}");
        var inviteId = (await JsonDocument.ParseAsync(await invite.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("inviteId").GetGuid();
        var inviteRevoke = await Client.PostAsJsonAsync($"/api/v1/iam/invites/{inviteId}/revoke", new { });
        Assert.True(inviteRevoke.StatusCode == HttpStatusCode.OK,
            $"invite revoke → {(int)inviteRevoke.StatusCode}: {await inviteRevoke.Content.ReadAsStringAsync()}");

        // Costing chain (the released-BOM versionId from the BOM step above): create → submit → approve.
        var sheet = await Client.PostAsJsonAsync("/api/v1/cst/cost-sheets", new
        {
            code = "CST-WC-01",
            styleVersionId = versionId,
            currency = "USD",
            quotedPrice = 9m,
            overheadPct = 5m,
            commissionPct = 5m,
            lines = new[] { new { costHead = "Labor", materialId = Guid.Empty, description = "Make", samMinutes = 20m, qty = (decimal?)null, uomCode = (string?)null, rate = 0.1m } },
        });
        Assert.True(sheet.StatusCode == HttpStatusCode.Created,
            $"costing create → {(int)sheet.StatusCode}: {await sheet.Content.ReadAsStringAsync()}");
        var sheetId = (await JsonDocument.ParseAsync(await sheet.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var costingSubmit = await Client.PostAsync($"/api/v1/cst/cost-sheets/{sheetId}/submit", null);
        Assert.True(costingSubmit.StatusCode == HttpStatusCode.OK,
            $"costing submit → {(int)costingSubmit.StatusCode}: {await costingSubmit.Content.ReadAsStringAsync()}");

        var costingApprove = await Client.PostAsJsonAsync($"/api/v1/cst/cost-sheets/{sheetId}/approve",
            new { expectedRevision = 2 });
        Assert.True(costingApprove.StatusCode == HttpStatusCode.OK,
            $"costing approve → {(int)costingApprove.StatusCode}: {await costingApprove.Content.ReadAsStringAsync()}");

        // Sampling chain (the approved versionId above — sampling needs no BOM): create → send → approve.
        var round = await Client.PostAsJsonAsync("/api/v1/smp/sampling-rounds", new
        {
            code = "SMP-WC-01",
            styleVersionId = versionId,
            roundType = "Fit",
            notes = (string?)"Write chain round",
        });
        Assert.True(round.StatusCode == HttpStatusCode.Created,
            $"sampling create → {(int)round.StatusCode}: {await round.Content.ReadAsStringAsync()}");
        var roundId = (await JsonDocument.ParseAsync(await round.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var roundSend = await Client.PostAsync($"/api/v1/smp/sampling-rounds/{roundId}/send", null);
        Assert.True(roundSend.StatusCode == HttpStatusCode.OK,
            $"sampling send → {(int)roundSend.StatusCode}: {await roundSend.Content.ReadAsStringAsync()}");

        var roundApprove = await Client.PostAsync($"/api/v1/smp/sampling-rounds/{roundId}/approve", null);
        Assert.True(roundApprove.StatusCode == HttpStatusCode.OK,
            $"sampling approve → {(int)roundApprove.StatusCode}: {await roundApprove.Content.ReadAsStringAsync()}");

        // Production chain (the approved versionId above, whose BOM was released in the BOM step —
        // a release needs a Released BOM): create → release → read the captured material list.
        var prodOrder = await Client.PostAsJsonAsync("/api/v1/eng/production-orders", new
        {
            code = "PRO-WC-01",
            styleVersionId = versionId,
            facilityId = (Guid?)null,
            plannedQty = 5000m,
            orderDate = "2026-12-01",
            dueDate = "2027-01-31",
        });
        Assert.True(prodOrder.StatusCode == HttpStatusCode.Created,
            $"production create → {(int)prodOrder.StatusCode}: {await prodOrder.Content.ReadAsStringAsync()}");
        var prodOrderId = (await JsonDocument.ParseAsync(await prodOrder.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var orderRelease = await Client.PostAsync($"/api/v1/eng/production-orders/{prodOrderId}/release", null);
        Assert.True(orderRelease.StatusCode == HttpStatusCode.OK,
            $"production release → {(int)orderRelease.StatusCode}: {await orderRelease.Content.ReadAsStringAsync()}");

        var prodBom = await Client.GetAsync($"/api/v1/eng/production-orders/{prodOrderId}/bom");
        Assert.True(prodBom.StatusCode == HttpStatusCode.OK,
            $"production bom read → {(int)prodBom.StatusCode}: {await prodBom.Content.ReadAsStringAsync()}");

        // Shipment chain (the confirmed ORD-WC-01 above): create → dispatch → deliver. Deliver rides
        // shp.shipment.edit (no approve-level code in the module) — R-SHP-4.
        var shipment = await Client.PostAsJsonAsync("/api/v1/shp/shipments", new
        {
            code = "SHP-WC-01",
            customerOrderId = orderId,
            facilityId = (Guid?)null,
            cartons = 150,
            shipmentDate = "2026-12-05",
            carrier = "Write Chain Cargo",
            consignmentNo = "CN-WC-01",
        });
        Assert.True(shipment.StatusCode == HttpStatusCode.Created,
            $"shipment create → {(int)shipment.StatusCode}: {await shipment.Content.ReadAsStringAsync()}");
        var shipmentData = (await JsonDocument.ParseAsync(await shipment.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data");
        var shipmentId = shipmentData.GetProperty("id").GetGuid();

        var shipmentDispatch = await Client.PostAsync($"/api/v1/shp/shipments/{shipmentId}/dispatch", null);
        Assert.True(shipmentDispatch.StatusCode == HttpStatusCode.OK,
            $"shipment dispatch → {(int)shipmentDispatch.StatusCode}: {await shipmentDispatch.Content.ReadAsStringAsync()}");

        var shipmentDeliver = await Client.PostAsync($"/api/v1/shp/shipments/{shipmentId}/deliver", null);
        Assert.True(shipmentDeliver.StatusCode == HttpStatusCode.OK,
            $"shipment deliver → {(int)shipmentDeliver.StatusCode}: {await shipmentDeliver.Content.ReadAsStringAsync()}");

        // Pack list chain (R-SHP-1): the replace rides shp.shipment.edit and the read model
        // shp.shipment.read. A second consignment of the same order: one carton of the order's
        // single cell (RED / S, 100 ordered).
        var packOrder = await Client.GetAsync($"/api/v1/ord/customer-orders/{orderId}");
        var packOrderLineId = (await JsonDocument.ParseAsync(await packOrder.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("lines")[0].GetProperty("id").GetGuid();
        var packShipment = await Client.PostAsJsonAsync("/api/v1/shp/shipments", new
        {
            code = "SHP-WC-02",
            customerOrderId = orderId,
            facilityId = (Guid?)null,
            cartons = 1,
            shipmentDate = "2026-12-06",
            carrier = "Write Chain Cargo",
            consignmentNo = "CN-WC-02",
        });
        Assert.True(packShipment.StatusCode == HttpStatusCode.Created,
            $"pack shipment create → {(int)packShipment.StatusCode}: {await packShipment.Content.ReadAsStringAsync()}");
        var packShipmentId = (await JsonDocument.ParseAsync(await packShipment.Content.ReadAsStreamAsync()))
            .RootElement.GetProperty("data").GetProperty("id").GetGuid();

        var packListPut = await Client.PutAsJsonAsync($"/api/v1/shp/shipments/{packShipmentId}/pack-list", new
        {
            expectedRevision = 1,
            lines = new[] { new { orderLineId = packOrderLineId, colorCode = "RED", sizeCode = "S", cartons = 1, unitsPerCarton = 100 } },
        });
        Assert.True(packListPut.StatusCode == HttpStatusCode.OK,
            $"pack list replace → {(int)packListPut.StatusCode}: {await packListPut.Content.ReadAsStringAsync()}");
        var packListGet = await Client.GetAsync($"/api/v1/shp/shipments/{packShipmentId}/pack-list");
        Assert.True(packListGet.StatusCode == HttpStatusCode.OK,
            $"pack list read → {(int)packListGet.StatusCode}: {await packListGet.Content.ReadAsStringAsync()}");
    }
}