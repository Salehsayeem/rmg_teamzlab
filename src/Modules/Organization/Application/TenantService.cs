using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Organization.Contracts;
using Rmg.Modules.Organization.Domain;

namespace Rmg.Modules.Organization.Application;

/// <summary>Persistence seam for the tenant row — implemented in module Infrastructure. Mutating
/// methods STAGE; SaveAsync commits settings + audit + outbox in one SaveChanges.</summary>
public interface ITenantRepository
{
    Task<Tenant?> FindAsync(Guid id, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}

// Tenant settings update (spec 2026-12-08): name/locale/maker-checker only — code stays immutable
// (house rule: codes are identity). Validation matches signup's field contract (name 1–80); audit
// carries before/after and the outbox fans the change out, all in the caller's change set.
public sealed class TenantService(ITenantRepository tenants, IAuditWriter audit, IOutboxWriter outbox)
{
    public const string SettingsChangedEvent = "org.tenant.settings.changed.v1";

    private static readonly string[] SupportedLocales = ["en", "bn"];

    // Prefill read (5R-a): the settings editor must see stored values before force-writing them —
    // a write-only card would let a save silently reset locale/maker-checker.
    public async Task<TenantDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default) =>
        await tenants.FindAsync(tenantId, ct) is { } tenant
            ? new TenantDto(tenant.Id, tenant.Code, tenant.Name, tenant.DefaultLocale, tenant.RequireMakerChecker)
            : throw new NotFoundProblem();

    public async Task<TenantDto> UpdateSettingsAsync(Guid tenantId, string actor, TenantUpdateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.Name?.Trim() ?? "";
        if (name.Length is 0 or > 80)
            errors["name"] = ["Name must be 1–80 characters."];
        if (!SupportedLocales.Contains(request.DefaultLocale))
            errors["defaultLocale"] = ["Locale must be 'en' or 'bn'."];
        if (request.RequireMakerChecker is null)
            errors["requireMakerChecker"] = ["Choose whether maker-checker is required."];
        if (errors.Count > 0)
            throw new ValidationProblem(errors);

        var tenant = await tenants.FindAsync(tenantId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        var before = new { tenant.Name, tenant.DefaultLocale, tenant.RequireMakerChecker };
        tenant.Name = name;
        tenant.DefaultLocale = request.DefaultLocale;
        tenant.RequireMakerChecker = request.RequireMakerChecker.Value;
        tenant.Revision++;
        tenant.UpdatedAtUtc = DateTime.UtcNow;
        tenant.UpdatedBy = actor;
        await audit.WriteAsync("org.tenant.settings.updated", "org.tenant", tenant.Id, before,
            new { tenant.Name, tenant.DefaultLocale, tenant.RequireMakerChecker });
        await outbox.EnqueueAsync(SettingsChangedEvent,
            new { tenantId = tenant.Id, name = tenant.Name, defaultLocale = tenant.DefaultLocale, requireMakerChecker = tenant.RequireMakerChecker },
            tenant.Id);
        await tenants.SaveAsync(ct);
        return new TenantDto(tenant.Id, tenant.Code, tenant.Name, tenant.DefaultLocale, tenant.RequireMakerChecker);
    }
}
