using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Database;
using Rmg.Modules.ProductEngineering.Contracts;

namespace Rmg.IntegrationTests;

// Task 11 (PDM): material master + UOM reference data. Materials are tenant-scoped (context-rooted
// query filter) and validated on create — unknown baseUomCode is 422 UOM_INVALID, a taken code is
// 422 DUPLICATE_CODE. The six UOMs come from the 003_PdmMaster migration seed (scratch databases
// are migrated but NOT seeded), so the uoms list proves the migration data too.
public class PdmEndpointTests : IntegrationTestBase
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

    private async Task<HttpResponseMessage> PostMaterialAsync(string token, object body)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return await Client.PostAsJsonAsync("/api/v1/pdm/materials", body);
    }

    [Fact]
    public async Task CreateMaterial_Happy()
    {
        var token = await AdminTokenAsync();

        var response = await PostMaterialAsync(token,
            new MaterialCreateRequest("RM-001", "Cotton Fabric", "Fabric", "KG"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<Envelope<MaterialDto>>();
        Assert.NotNull(created);
        Assert.Equal("RM-001", created!.Data.Code);
        Assert.Equal("Cotton Fabric", created.Data.Name);
        Assert.Equal("Fabric", created.Data.Category);
        Assert.Equal("KG", created.Data.BaseUomCode);

        // Readable again through the tenant-scoped list endpoint.
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var list = await Client.GetAsync("/api/v1/pdm/materials");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await list.Content.ReadFromJsonAsync<Envelope<MaterialDto[]>>();
        var row = Assert.Single(page!.Data, m => m.Code == "RM-001");
        Assert.Equal(created.Data.Id, row.Id);
        Assert.Equal("KG", row.BaseUomCode);
    }

    // Create writes the same audit + outbox pair the update does, committed with the insert: one
    // SaveChanges (material + exactly 1 outbox row + 1 audit row). Staging after AddAsync would
    // leave the pair uncommitted — the repository saves internally.
    [Fact]
    public async Task CreateMaterial_201_AuditOutboxAtomic()
    {
        var token = await AdminTokenAsync();

        var response = await PostMaterialAsync(token, new MaterialCreateRequest("RM-CRT", "New Fabric", "Fabric", "KG"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<Envelope<MaterialDto>>())!.Data;

        var outbox = Assert.Single(await Db.Set<OutboxMessage>().ToListAsync());
        Assert.Equal("pdm.material.master.created.v1", outbox.EventType);
        Assert.Equal(created.Id, outbox.AggregateId);
        var audit = Assert.Single(await Db.Set<AuditEvent>().ToListAsync());
        Assert.Equal("pdm.material.create", audit.Command);
        Assert.Equal("pdm.material", audit.EntityType);
        Assert.Equal(created.Id.ToString(), audit.EntityId);
        Assert.Contains("New Fabric", audit.ChangedFields);
    }

    // A create rejected before the write stages nothing — no orphan audit/outbox rows.
    [Fact]
    public async Task CreateMaterial_Rejected_StagesNoAuditOrOutbox()
    {
        var token = await AdminTokenAsync();
        // A taken code, seeded directly: no API write, so no audit/outbox pair of its own.
        var tenantId = await Db.Set<Rmg.Modules.Organization.Domain.Tenant>().Select(t => t.Id).SingleAsync();
        Db.Add(new Rmg.Modules.ProductEngineering.Domain.Material
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Code = "RM-REJ-TAKEN",
            Name = "Taken Code",
            BaseUomCode = "KG",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        });
        await Db.SaveChangesAsync();

        var badUom = await PostMaterialAsync(token, new MaterialCreateRequest("RM-REJ", "Mystery", "Fabric", "XX"));
        var duplicate = await PostMaterialAsync(token, new MaterialCreateRequest("RM-REJ-TAKEN", "Second", "Fabric", "KG"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, badUom.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);
        Assert.Empty(await Db.Set<OutboxMessage>().ToListAsync());
        Assert.Empty(await Db.Set<AuditEvent>().ToListAsync());
    }

    [Fact]
    public async Task CreateMaterial_BadUom_422_UOM_INVALID()
    {
        var token = await AdminTokenAsync();

        var response = await PostMaterialAsync(token,
            new MaterialCreateRequest("RM-BAD", "Mystery Fabric", "Fabric", "XX"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("UOM_INVALID", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(422, problem.RootElement.GetProperty("status").GetInt32());
        var errors = problem.RootElement.GetProperty("errors").GetProperty("baseUomCode");
        Assert.Equal(["XX"], errors.EnumerateArray().Select(e => e.GetString()).ToArray());

        // Nothing persisted.
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var list = await Client.GetAsync("/api/v1/pdm/materials");
        var page = await list.Content.ReadFromJsonAsync<Envelope<MaterialDto[]>>();
        // Scoped: the boot-seeded demo dataset carries its own materials; assert only the rejected one is absent.
        Assert.DoesNotContain(page!.Data, m => m.Code == "RM-BAD");
    }

    [Fact]
    public async Task DuplicateCode_422()
    {
        var token = await AdminTokenAsync();

        var first = await PostMaterialAsync(token,
            new MaterialCreateRequest("RM-DUP", "First", null, "PC"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await PostMaterialAsync(token,
            new MaterialCreateRequest("RM-DUP", "Second", null, "PC"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        var problem = await JsonDocument.ParseAsync(await second.Content.ReadAsStreamAsync());
        Assert.Equal("DUPLICATE_CODE", problem.RootElement.GetProperty("code").GetString());
        Assert.Equal(422, problem.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Uoms_List_Seeded6()
    {
        // Scratch databases are migrated but never seeded — the six rows here come from the
        // 003_PdmMaster migration's InsertData, not Seeder.cs. Login needs the pilot seed.
        var token = await AdminTokenAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var response = await Client.GetAsync("/api/v1/pdm/uoms");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Envelope<UomDto[]>>();
        Assert.NotNull(body);
        Assert.Equal(6, body!.Data.Length);
        Assert.Equal(
            new HashSet<string> { "PC", "KG", "M", "YD", "M2", "DOZ" },
            body.Data.Select(u => u.Code).ToHashSet());
        Assert.All(body.Data, u => Assert.False(string.IsNullOrWhiteSpace(u.Name)));
    }

    private async Task<HttpResponseMessage> PutMaterialAsync(string token, Guid id, object payload)
    {
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return await Client.PutAsJsonAsync($"/api/v1/pdm/materials/{id}", payload);
    }

    [Fact]
    public async Task UpdateMaterial_200_FieldsChanged_AuditOutboxAtomic()
    {
        var token = await AdminTokenAsync();
        var create = await PostMaterialAsync(token, new MaterialCreateRequest("RM-UPD", "Old Name", "Fabric", "KG"));
        var created = await create.Content.ReadFromJsonAsync<Envelope<MaterialDto>>();

        var response = await PutMaterialAsync(token, created!.Data.Id,
            new { name = "Renamed Fabric", category = "Trims", baseUomCode = "PC", expectedRevision = 1 });

        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"update failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        var data = (await response.Content.ReadFromJsonAsync<Envelope<MaterialDto>>())!.Data;
        Assert.Equal("Renamed Fabric", data.Name);
        Assert.Equal("Trims", data.Category);
        Assert.Equal("PC", data.BaseUomCode);
        Assert.Equal("RM-UPD", data.Code); // code immutable post-create
        Assert.Equal(2, data.Revision);

        // One SaveChanges: material update + exactly 1 outbox row + 1 audit row, together. The
        // create's own pair (CreateMaterial_201_AuditOutboxAtomic) is scoped out by event/command.
        var outbox = Assert.Single(await Db.Set<OutboxMessage>().ToListAsync(),
            o => o.EventType == "pdm.material.master.updated.v1");
        Assert.Equal(data.Id, outbox.AggregateId);
        var audit = Assert.Single(await Db.Set<AuditEvent>().ToListAsync(), a => a.Command == "pdm.material.update");
        Assert.Equal("pdm.material", audit.EntityType);
        Assert.Equal(data.Id.ToString(), audit.EntityId);
    }

    [Fact]
    public async Task UpdateMaterial_StaleRevision_409()
    {
        var token = await AdminTokenAsync();
        var create = await PostMaterialAsync(token, new MaterialCreateRequest("RM-STALE", "Stale", null, "PC"));
        var created = await create.Content.ReadFromJsonAsync<Envelope<MaterialDto>>();

        var response = await PutMaterialAsync(token, created!.Data.Id,
            new { name = "X", category = (string?)null, baseUomCode = "PC", expectedRevision = 99 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("MATERIAL_REVISION_CONFLICT", problem.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task UpdateMaterial_BadUom_422_UOM_INVALID()
    {
        var token = await AdminTokenAsync();
        var create = await PostMaterialAsync(token, new MaterialCreateRequest("RM-UOMBAD", "Uom Bad", null, "PC"));
        var created = await create.Content.ReadFromJsonAsync<Envelope<MaterialDto>>();

        var response = await PutMaterialAsync(token, created!.Data.Id,
            new { name = "Uom Bad", category = (string?)null, baseUomCode = "XX", expectedRevision = 1 });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("UOM_INVALID", problem.RootElement.GetProperty("code").GetString());
        var errors = problem.RootElement.GetProperty("errors").GetProperty("baseUomCode");
        Assert.Equal(["XX"], errors.EnumerateArray().Select(e => e.GetString()).ToArray());
    }

    [Fact]
    public async Task UpdateMaterial_CrossTenant_404()
    {
        var token = await AdminTokenAsync();

        var otherMaterial = new Rmg.Modules.ProductEngineering.Domain.Material
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            Code = "RM-OTH",
            Name = "Rival Material",
            BaseUomCode = "PC",
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        Db.AddRange(new Rmg.Modules.Organization.Domain.Tenant
        {
            Id = otherMaterial.TenantId,
            Name = "Rival Ltd.",
            Code = "RIV",
            DefaultLocale = "en",
            RequireMakerChecker = false,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        }, otherMaterial);
        await Db.SaveChangesAsync();

        var response = await PutMaterialAsync(token, otherMaterial.Id,
            new { name = "Hijack", category = (string?)null, baseUomCode = "PC", expectedRevision = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        Assert.Equal("NOT_FOUND", problem.RootElement.GetProperty("code").GetString());
    }
}
