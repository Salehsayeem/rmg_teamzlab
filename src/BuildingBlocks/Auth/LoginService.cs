using Microsoft.AspNetCore.Identity;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Identity.Domain;

namespace Rmg.BuildingBlocks.Auth;

public sealed record LoginRequest(string Email, string Password, Guid? TenantId = null);
public sealed record LoginTenantOption(Guid TenantId, string TenantName);
// A 200 DATA answer, never an error path: the email + password verify against several tenants and
// the client must pick one. Only VERIFIED candidates' tenants appear here — names leak nothing
// before the password proves the caller owns the email.
public sealed record LoginAmbiguity(string Status, IReadOnlyList<LoginTenantOption> TenantOptions);
public sealed record LoginResult(string AccessToken, int ExpiresInSeconds, LoginUserSummary User)
{
    // Signup-only rider (spec 2026-12-08): the fresh admin's one-time verification link; login leaves it unset.
    public string? VerifyUrl { get; init; }
}
public sealed record LoginUserSummary(Guid Id, string DisplayName);

/// <summary>Seam over the identity tables — implemented in the Database project (the DbContext
/// lives there; referencing it from here would close a project-graph cycle via Contracts).</summary>
public interface IAuthUserStore
{
    Task<IReadOnlyList<AppUser>> FindAllActiveByEmailAsync(string email, CancellationToken ct);
    Task<IReadOnlyList<string>> GetPermissionCodesAsync(Guid userId, CancellationToken ct);
    Task<IReadOnlyList<string>> GetRoleCodesAsync(Guid userId, CancellationToken ct);
    Task<string> GetTenantNameAsync(Guid tenantId, CancellationToken ct);
    Task<IReadOnlyList<(Guid Id, string Name)>> GetTenantNamesAsync(IReadOnlyList<Guid> tenantIds, CancellationToken ct);
}

// Verifies credentials across every tenant the email exists in (uniqueness is (tenant_id, email)),
// then issues a JWT carrying the user's permission codes. Password verification happens BEFORE
// tenant names are ever revealed.
public sealed class LoginService(IAuthUserStore store, IJwtIssuer issuer)
{
    public async Task<object> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var candidates = await store.FindAllActiveByEmailAsync(request.Email, ct);
        if (candidates.Count == 0)
            throw new UnauthorizedProblem("Invalid email or password.", Code: "INVALID_CREDENTIALS");

        var hasher = new PasswordHasher<AppUser>();
        var verified = candidates
            .Where(u => hasher.VerifyHashedPassword(u, u.PasswordHash, request.Password) != PasswordVerificationResult.Failed)
            .ToList();
        if (verified.Count == 0)
            throw new UnauthorizedProblem("Invalid email or password.", Code: "INVALID_CREDENTIALS");

        var user = request.TenantId is Guid wanted
            ? verified.FirstOrDefault(u => u.TenantId == wanted)
            : verified.Count == 1 ? verified[0] : null;
        if (user is null && request.TenantId is not null)
            throw new UnauthorizedProblem("Invalid email or password.", Code: "INVALID_CREDENTIALS");
        if (user is null)
        {
            var names = await store.GetTenantNamesAsync(verified.Select(u => u.TenantId).ToList(), ct);
            return new LoginAmbiguity("ambiguous",
                names.Select(n => new LoginTenantOption(n.Id, n.Name)).ToList());
        }

        var perms = await store.GetPermissionCodesAsync(user.Id, ct);
        var roles = await store.GetRoleCodesAsync(user.Id, ct);
        var tenantName = await store.GetTenantNameAsync(user.TenantId, ct);
        var (token, expiresInSeconds) = await issuer.IssueAsync(user, perms, roles, tenantName);
        return new LoginResult(token, expiresInSeconds, new LoginUserSummary(user.Id, user.DisplayName));
    }
}
