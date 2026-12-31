using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Organization.Application;
using Rmg.Modules.Organization.Contracts;
using Rmg.Modules.Organization.Domain;

namespace Rmg.UnitTests;

// TenantService settings update: validation (name 1–80, locale ∈ {en,bn}) + Touch/audit/outbox
// staging — the InviteServiceTests seam style (fake repo/audit/outbox, one Save per command).
public class TenantSettingsTests
{
    private class FakeRepo : ITenantRepository
    {
        public Tenant? Tenant;
        public int SaveCalls;
        public Task<Tenant?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(Tenant);
        public Task SaveAsync(CancellationToken ct) { SaveCalls++; return Task.CompletedTask; }
    }

    private class FakeAudit : IAuditWriter
    {
        public List<(string Command, object? Before, object? After)> Calls = [];
        public Task WriteAsync(string command, string entityType, Guid entityId, object? before, object? after, string? reason = null)
        {
            Calls.Add((command, before, after));
            return Task.CompletedTask;
        }
    }

    private class FakeOutbox : IOutboxWriter
    {
        public List<(string EventType, Guid AggregateId)> Events = [];
        public Task EnqueueAsync(string eventType, object payload, Guid aggregateId)
        {
            Events.Add((eventType, aggregateId));
            return Task.CompletedTask;
        }
    }

    private static readonly Guid TenantId = Guid.NewGuid();

    private static Tenant ExistingTenant() => new()
    {
        Id = TenantId,
        Name = "Acme Corp",
        Code = "acme-corp",
        DefaultLocale = "en",
        RequireMakerChecker = false,
        Revision = 1,
        CreatedAtUtc = DateTime.UtcNow,
        CreatedBy = "signup",
    };

    private static (TenantService Svc, FakeRepo Repo, FakeAudit Audit, FakeOutbox Outbox) Service(Tenant? tenant)
    {
        var repo = new FakeRepo { Tenant = tenant };
        var audit = new FakeAudit();
        var outbox = new FakeOutbox();
        return (new TenantService(repo, audit, outbox), repo, audit, outbox);
    }

    [Fact]
    public async Task Update_Happy_FieldsChanged_Touch_AuditOutboxOnce_CodeImmutable()
    {
        var tenant = ExistingTenant();
        var (svc, repo, audit, outbox) = Service(tenant);

        var dto = await svc.UpdateSettingsAsync(TenantId, "admin-1",
            new TenantUpdateRequest("Acme Textiles Ltd.", "bn", true));

        Assert.Equal("Acme Textiles Ltd.", dto.Name);
        Assert.Equal("bn", dto.DefaultLocale);
        Assert.True(dto.RequireMakerChecker);
        Assert.Equal("acme-corp", dto.Code); // code is identity — never updatable
        Assert.Equal(2, tenant.Revision); // Touch: revision bump + stamps
        Assert.Equal("admin-1", tenant.UpdatedBy);
        Assert.NotNull(tenant.UpdatedAtUtc);
        Assert.Equal(1, repo.SaveCalls); // one commit for settings + audit + outbox
        var call = Assert.Single(audit.Calls);
        Assert.Equal("org.tenant.settings.updated", call.Command);
        Assert.NotNull(call.Before);
        Assert.NotNull(call.After);
        var evt = Assert.Single(outbox.Events);
        Assert.Equal(("org.tenant.settings.changed.v1", TenantId), evt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("123456789012345678901234567890123456789012345678901234567890123456789012345678901")] // 81 chars
    public async Task Update_BadName_FieldError_NothingStaged(string? name)
    {
        var tenant = ExistingTenant();
        var (svc, repo, audit, outbox) = Service(tenant);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.UpdateSettingsAsync(TenantId, "admin-1", new TenantUpdateRequest(name!, "en", false)));

        Assert.Equal(["name"], ex.Errors!.Keys.ToArray());
        Assert.Equal(0, repo.SaveCalls);
        Assert.Null(tenant.UpdatedAtUtc); // the row is untouched
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("EN")]
    public async Task Update_BadLocale_FieldError_NothingStaged(string? locale)
    {
        var tenant = ExistingTenant();
        var (svc, repo, audit, outbox) = Service(tenant);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.UpdateSettingsAsync(TenantId, "admin-1", new TenantUpdateRequest("Acme", locale!, false)));

        Assert.Equal(["defaultLocale"], ex.Errors!.Keys.ToArray());
        Assert.Equal(0, repo.SaveCalls);
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task Update_OmittedRequireMakerChecker_FieldError_NothingStaged()
    {
        var tenant = ExistingTenant();
        tenant.RequireMakerChecker = true; // an omitted field must not read as "false" and switch it off
        var (svc, repo, audit, outbox) = Service(tenant);

        // null = the field was omitted from the request.
        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.UpdateSettingsAsync(TenantId, "admin-1", new TenantUpdateRequest("Acme", "bn", null)));

        Assert.Equal(["requireMakerChecker"], ex.Errors!.Keys.ToArray());
        Assert.Equal(0, repo.SaveCalls);
        Assert.True(tenant.RequireMakerChecker); // the row is untouched
        Assert.Equal("Acme Corp", tenant.Name);
        Assert.Equal("en", tenant.DefaultLocale);
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task Update_BadNameAndLocale_CollectsBothFieldErrors()
    {
        var (svc, repo, _, _) = Service(ExistingTenant());

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.UpdateSettingsAsync(TenantId, "admin-1", new TenantUpdateRequest("", "fr", false)));

        Assert.Equal(["defaultLocale", "name"], ex.Errors!.Keys.OrderBy(k => k).ToArray());
        Assert.Equal(0, repo.SaveCalls);
    }
}
