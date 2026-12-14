using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;
using Rmg.Modules.Organization.Domain;

namespace Rmg.Modules.Organization.Application;

/// <summary>Seam over the identity/org tables — implemented in the Database project (the DbContext
/// lives there; referencing it from here would close a project-graph cycle, the IAuthUserStore pattern).</summary>
public interface IOrganizationProvisioningStore
{
    Task<bool> TenantSlugExistsAsync(string slug, CancellationToken ct = default);
    Task AddProvisionedTenantAsync(Tenant tenant, IReadOnlyList<Role> roles, IReadOnlyList<RolePermission> grants, AppUser admin, UserRole adminLink, CancellationToken ct = default);
}

public sealed record SignupRequest(string TenantName, string Email, string Password);

public sealed record ProvisionedAccount(Tenant Tenant, AppUser Admin, IReadOnlyList<string> AllPermissionCodes, IReadOnlyList<string> AdminRoleCodes, string? VerifyUrl = null);

// Signup-time provisioning: tenant + pilot role catalogue + admin user in ONE store call (one
// SaveChanges on the Database side). Validation fails fast before any store traffic; the slug is
// uniquified against existing tenants (Bangla-only names fall back to "workspace").
public sealed class ProvisioningService(IOrganizationProvisioningStore store, string acceptBaseUrl = "http://localhost:3101")
{
    public async Task<ProvisionedAccount> ProvisionAsync(SignupRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        var name = request.TenantName.Trim();
        if (name.Length is 0 or > 80)
            errors["tenantName"] = ["Workspace name must be 1–80 characters."];
        if (!Regex.IsMatch(request.Email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            errors["email"] = ["Enter a valid email address."];
        if (request.Password.Length < 8)
            errors["password"] = ["Password must be at least 8 characters."];
        if (errors.Count > 0)
            throw new ValidationProblem(errors);

        var baseSlug = Slugify(name);
        var slug = baseSlug;
        for (var n = 2; await store.TenantSlugExistsAsync(slug, ct); n++)
            slug = $"{baseSlug}-{n}";

        var now = DateTime.UtcNow;
        var tenant = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = name,
            Code = slug,
            DefaultLocale = "en",
            RequireMakerChecker = false,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = "signup",
        };
        var roles = PermissionCatalogue.GrantSets
            .Select(g => new Role { Id = Guid.NewGuid(), TenantId = tenant.Id, Code = g.Key, Revision = 1, CreatedAtUtc = now, CreatedBy = "signup" })
            .ToList();
        var grants = roles
            .SelectMany(r => PermissionCatalogue.GrantSets[r.Code].Select(code => new RolePermission { RoleId = r.Id, PermissionCode = code }))
            .ToList();
        var admin = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            Email = request.Email,
            DisplayName = request.Email.Split('@')[0],
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = "signup",
        };
        admin.PasswordHash = new PasswordHasher<AppUser>().HashPassword(admin, request.Password);
        var link = new UserRole { TenantId = tenant.Id, UserId = admin.Id, RoleId = roles.Single(r => r.Code == "Admin").Id };

        // Signup issues the admin's one-time verification link (spec) — stamped on the admin row
        // BEFORE the single store call: the tenant-scoped InviteService save is unusable on the
        // anonymous signup request, so the same token model is applied directly (48h, SHA-256).
        var verifyRaw = InviteService.NewRawToken();
        admin.VerificationTokenHash = InviteService.HashToken(verifyRaw);
        admin.VerificationTokenExpiresUtc = now.AddHours(48);
        await store.AddProvisionedTenantAsync(tenant, roles, grants, admin, link, ct);
        return new ProvisionedAccount(tenant, admin, PermissionCatalogue.AllCodes, ["Admin"],
            InviteService.BuildVerifyUrl(acceptBaseUrl, verifyRaw));
    }

    // Lowercase; every non a–z0–9 run becomes one dash; empty result (Bangla-only name) → "workspace".
    public static string Slugify(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
            sb.Append(char.IsAsciiLetterOrDigit(ch) ? ch : '-');
        var slug = Regex.Replace(sb.ToString(), "-{2,}", "-").Trim('-');
        return slug.Length == 0 ? "workspace" : slug;
    }
}
