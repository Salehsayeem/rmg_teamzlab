using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Identity.Contracts;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Modules.Identity.Application;

// Persistence seam for users — implemented in module Infrastructure against the scoped tenant context.
public interface IUserRepository
{
    Task<List<AppUser>> ListAsync(Guid tenantId, CancellationToken ct);
    Task<AppUser?> FindAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<AppUser?> FindTrackedAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<bool> EmailExistsAsync(Guid tenantId, string email, CancellationToken ct);
    Task AddAsync(AppUser user, IReadOnlyList<Guid> roleIds, CancellationToken ct);
    Task<Dictionary<Guid, string[]>> RoleCodesByUserAsync(Guid tenantId, IReadOnlyList<Guid> userIds, CancellationToken ct);
    Task ReplaceRolesAsync(Guid tenantId, Guid userId, IReadOnlyList<Guid> roleIds, CancellationToken ct);
    Task UpdateAsync(AppUser user, CancellationToken ct);
}

public interface IRoleRepository
{
    Task<List<Role>> ListAsync(Guid tenantId, CancellationToken ct);
    Task<List<Role>> FindByCodesAsync(Guid tenantId, IReadOnlyList<string> codes, CancellationToken ct);
}

// User management: creation hashes with PasswordHasher (the login verifier's counterpart), role codes
// resolve against the tenant's own catalogue — taken emails and unknown codes are 422s, never SQL errors.
// Repos save internally, so audit rows are added to the ambient context and committed by an explicit
// SaveChanges after the mutation — a deviation from BuyerService's single-SaveChanges pattern.
public sealed class UserService(IUserRepository users, IRoleRepository roles, IAuditWriter audit, DbContext db)
{
    public async Task<UserDto> CreateAsync(Guid tenantId, string createdBy, UserCreateRequest request, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email)) errors["email"] = ["Email is required."];
        if (string.IsNullOrWhiteSpace(request.DisplayName)) errors["displayName"] = ["Display name is required."];
        if (string.IsNullOrEmpty(request.Password)) errors["password"] = ["Password is required."];
        if (errors.Count > 0) throw new ValidationProblem(errors);

        var email = request.Email.Trim();
        if (await users.EmailExistsAsync(tenantId, email, ct))
            throw new BusinessRuleProblem("EMAIL_TAKEN", $"Email '{email}' is already in use.");

        var assigned = await ResolveAsync(tenantId, request.RoleCodes, ct);
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = createdBy,
        };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, request.Password);

        await users.AddAsync(user, assigned.Select(r => r.Id).ToList(), ct);
        await audit.WriteAsync("iam.user.create", "iam.user", user.Id, null,
            new { user.Email, user.DisplayName, user.IsActive, Roles = assigned.Select(r => r.Code).OrderBy(c => c).ToArray() });
        await db.SaveChangesAsync(ct);
        return ToDto(user, assigned);
    }

    public async Task<List<UserDto>> ListAsync(Guid tenantId, CancellationToken ct = default)
    {
        var all = await users.ListAsync(tenantId, ct);
        var rolesByUser = await users.RoleCodesByUserAsync(tenantId, all.Select(u => u.Id).ToList(), ct);
        return all.Select(u => new UserDto(u.Id, u.Email, u.DisplayName, u.IsActive, rolesByUser.GetValueOrDefault(u.Id, []))
        {
            EmailVerified = u.EmailVerifiedAtUtc is not null,
        }).ToList();
    }

    public async Task<UserDto> SetRolesAsync(Guid tenantId, Guid userId, string[]? roleCodes, CancellationToken ct = default)
    {
        var user = await users.FindAsync(tenantId, userId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        var assigned = await ResolveAsync(tenantId, roleCodes, ct);
        var current = await users.RoleCodesByUserAsync(tenantId, [userId], ct);
        await users.ReplaceRolesAsync(tenantId, userId, assigned.Select(r => r.Id).ToList(), ct);
        await audit.WriteAsync("iam.user.roles.set", "iam.user", userId,
            new { Roles = current.GetValueOrDefault(userId, []) },
            new { Roles = assigned.Select(r => r.Code).OrderBy(c => c).ToArray() });
        await db.SaveChangesAsync(ct);
        return ToDto(user, assigned);
    }

    // Wave 1 users screen: activate/deactivate. Deactivating your own account is refused — an
    // admin must never be able to lock themselves (and possibly every other admin) out. The row is
    // loaded tracked: the write is xmin-guarded, so a toggle that lost a race to another write of
    // the same user answers 409 USER_REVISION_CONFLICT and stages no audit row.
    public async Task<UserDto> SetStatusAsync(Guid tenantId, Guid userId, bool isActive, Guid actorId, CancellationToken ct = default)
    {
        if (!isActive && userId == actorId)
            throw new BusinessRuleProblem("SELF_DEACTIVATION", "You cannot deactivate your own account.");
        var user = await users.FindTrackedAsync(tenantId, userId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        var oldIsActive = user.IsActive;
        user.IsActive = isActive;
        user.Revision++;
        user.UpdatedAtUtc = DateTime.UtcNow;
        user.UpdatedBy = actorId.ToString();
        await users.UpdateAsync(user, ct);
        await audit.WriteAsync("iam.user.status.set", "iam.user", userId,
            new { IsActive = oldIsActive }, new { IsActive = isActive });
        await db.SaveChangesAsync(ct);
        var roleCodes = await users.RoleCodesByUserAsync(tenantId, [userId], ct);
        return new UserDto(user.Id, user.Email, user.DisplayName, user.IsActive, roleCodes.GetValueOrDefault(userId, []))
        {
            EmailVerified = user.EmailVerifiedAtUtc is not null,
        };
    }

    // Self-read for the JWT's caller (5R-b rider): any authenticated user, no perm code. The
    // tenant-scoped repo can only return the caller's own row — an unknown id is indistinguishable
    // from another tenant's (NOT_FOUND by design, same as the other Finds).
    public async Task<SelfDto> SelfAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
    {
        var user = await users.FindAsync(tenantId, userId, ct)
            ?? throw new NotFoundProblem();
        var roleCodes = await users.RoleCodesByUserAsync(tenantId, [userId], ct);
        return new SelfDto(user.Id, user.Email, user.DisplayName, user.EmailVerifiedAtUtc is not null,
            roleCodes.GetValueOrDefault(userId, []));
    }

    // Unknown codes are a per-field 422; an empty/omitted list legitimately means "no roles".
    private async Task<List<Role>> ResolveAsync(Guid tenantId, string[]? codes, CancellationToken ct)
    {
        codes ??= [];
        var wanted = codes.Distinct().ToList();
        var found = await roles.FindByCodesAsync(tenantId, wanted, ct);
        if (found.Count != wanted.Count)
            throw new RmgProblemException("ROLE_INVALID", "Unknown role codes.", 422,
                new Dictionary<string, string[]> { ["roleCodes"] = [.. wanted.Except(found.Select(r => r.Code))] });
        return found;
    }

    private static UserDto ToDto(AppUser user, IReadOnlyList<Role> assigned) =>
        new(user.Id, user.Email, user.DisplayName, user.IsActive, assigned.Select(r => r.Code).OrderBy(c => c).ToArray())
        {
            EmailVerified = user.EmailVerifiedAtUtc is not null,
        };
}
