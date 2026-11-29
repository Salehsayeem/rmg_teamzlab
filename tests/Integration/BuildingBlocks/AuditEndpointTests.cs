using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.Database;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.IntegrationTests.BuildingBlocks;

// Wave 1 audit viewer: GET /api/v1/audit/events (audit.read) — newest-first, tenant-scoped,
// entityType/entityId filters, keyset cursor paging; a user without audit.read gets 403.
public class AuditEndpointTests : IntegrationTestBase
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

    // Seed inside the seeded tenant: one Buyer change, then (newer) one Order change; plus a second
    // tenant whose events must never leak across the list.
    private async Task<(Guid Mine, Guid OtherEntity)> SeedEventsAsync()
    {
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var otherTenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Other Ltd.",
            Code = "OTH",
            DefaultLocale = "en",
            RequireMakerChecker = false,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        var mine = Guid.NewGuid();
        var otherEntity = Guid.NewGuid();
        var now = DateTime.UtcNow;
        Db.AddRange(
            new AuditEvent
            {
                Id = Guid.NewGuid(), TenantId = tenantId, ActorId = "system", ActorDisplay = "system",
                Command = "CreateBuyer", EntityType = "Buyer", EntityId = mine.ToString(),
                ChangedFields = "{}", CorrelationId = Guid.NewGuid().ToString(),
                OccurredAtUtc = now.AddMinutes(-10),
            },
            new AuditEvent
            {
                Id = Guid.NewGuid(), TenantId = tenantId, ActorId = "system", ActorDisplay = "system",
                Command = "ConfirmOrder", EntityType = "Order", EntityId = mine.ToString(),
                ChangedFields = "{}", CorrelationId = Guid.NewGuid().ToString(),
                OccurredAtUtc = now.AddMinutes(-5),
            },
            new AuditEvent
            {
                Id = Guid.NewGuid(), TenantId = otherTenant.Id, ActorId = "system", ActorDisplay = "system",
                Command = "CreateBuyer", EntityType = "Buyer", EntityId = otherEntity.ToString(),
                ChangedFields = "{}", CorrelationId = Guid.NewGuid().ToString(),
                OccurredAtUtc = now.AddMinutes(-1),
            });
        Db.Add(otherTenant);
        await Db.SaveChangesAsync();
        return (mine, otherEntity);
    }

    [Fact]
    public async Task List_NewestFirst_TenantScoped()
    {
        var token = await AdminTokenAsync();
        var (mine, otherEntity) = await SeedEventsAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var list = await Client.GetAsync("/api/v1/audit/events");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var body = await JsonDocument.ParseAsync(await list.Content.ReadAsStreamAsync());
        var data = body.RootElement.GetProperty("data");
        Assert.Equal(JsonValueKind.Array, data.ValueKind);
        var rows = data.EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        // Newest first: the Order change (5 min ago) before the Buyer change (10 min ago).
        Assert.Equal("Order", rows[0].GetProperty("entityType").GetString());
        Assert.Equal("ConfirmOrder", rows[0].GetProperty("command").GetString());
        Assert.Equal("Buyer", rows[1].GetProperty("entityType").GetString());
        Assert.Equal(mine.ToString(), rows[1].GetProperty("entityId").GetString());
        Assert.DoesNotContain(otherEntity.ToString(), data.ToString());
    }

    [Fact]
    public async Task Filter_EntityType_And_EntityId()
    {
        var token = await AdminTokenAsync();
        var (mine, _) = await SeedEventsAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var byType = await Client.GetAsync("/api/v1/audit/events?entityType=Buyer");
        Assert.Equal(HttpStatusCode.OK, byType.StatusCode);
        var typeBody = await JsonDocument.ParseAsync(await byType.Content.ReadAsStreamAsync());
        var typeRows = typeBody.RootElement.GetProperty("data").EnumerateArray().ToArray();
        Assert.Equal(1, typeRows.Length);
        Assert.Equal("Buyer", typeRows[0].GetProperty("entityType").GetString());

        var byId = await Client.GetAsync($"/api/v1/audit/events?entityId={mine}");
        Assert.Equal(HttpStatusCode.OK, byId.StatusCode);
        var idBody = await JsonDocument.ParseAsync(await byId.Content.ReadAsStreamAsync());
        Assert.Equal(2, idBody.RootElement.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task Cursor_Paging_Walks_Newest_To_Oldest()
    {
        var token = await AdminTokenAsync();
        await SeedEventsAsync();
        Client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var first = await Client.GetAsync("/api/v1/audit/events?pageSize=1");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await JsonDocument.ParseAsync(await first.Content.ReadAsStreamAsync());
        var firstRows = firstBody.RootElement.GetProperty("data");
        Assert.Equal(1, firstRows.GetArrayLength());
        Assert.Equal("Order", firstRows[0].GetProperty("entityType").GetString());
        var cursor = firstBody.RootElement.GetProperty("meta").GetProperty("nextCursor").GetString();
        Assert.False(string.IsNullOrEmpty(cursor));

        var second = await Client.GetAsync($"/api/v1/audit/events?pageSize=1&cursor={Uri.EscapeDataString(cursor!)}");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondBody = await JsonDocument.ParseAsync(await second.Content.ReadAsStreamAsync());
        var secondRows = secondBody.RootElement.GetProperty("data");
        Assert.Equal(1, secondRows.GetArrayLength());
        Assert.Equal("Buyer", secondRows[0].GetProperty("entityType").GetString());
        Assert.Equal(JsonValueKind.Null,
            secondBody.RootElement.GetProperty("meta").GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task WithoutAuditRead_403()
    {
        await Seeder.SeedAsync(Db);
        var tenantId = await Db.Set<Tenant>().Select(t => t.Id).SingleAsync();
        var hasher = new PasswordHasher<AppUser>();
        var reader = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = "noread@tzl.demo",
            DisplayName = "NoRead",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "test",
        };
        reader.PasswordHash = hasher.HashPassword(reader, AdminPassword);
        var readRole = new Role { Id = Guid.NewGuid(), TenantId = tenantId, Code = "NoAudit", Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "test" };
        Db.AddRange(reader, readRole,
            new UserRole { TenantId = tenantId, UserId = reader.Id, RoleId = readRole.Id });
        await Db.SaveChangesAsync();

        var login = await Client.PostAsJsonAsync("/api/v1/auth/login",
            new { email = reader.Email, password = AdminPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await JsonDocument.ParseAsync(await login.Content.ReadAsStreamAsync());
        Client.DefaultRequestHeaders.Authorization =
            new("Bearer", body.RootElement.GetProperty("data").GetProperty("accessToken").GetString());

        var denied = await Client.GetAsync("/api/v1/audit/events");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var problem = await JsonDocument.ParseAsync(await denied.Content.ReadAsStreamAsync());
        Assert.Equal("PERMISSION_DENIED", problem.RootElement.GetProperty("code").GetString());
    }
}
