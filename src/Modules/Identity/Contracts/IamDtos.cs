namespace Rmg.Modules.Identity.Contracts;

// IAM endpoint payloads; success responses are Envelope-wrapped by the controllers (R-1).
public sealed record UserCreateRequest(string Email, string DisplayName, string Password, string[]? RoleCodes);

public sealed record SetUserRolesRequest(string[]? RoleCodes);

public sealed record SetUserStatusRequest(bool IsActive);

// T4 rider (spec 2026-12-08): EmailVerified rides every users payload additively — init-only with a
// false default, so the UserService projections compile untouched; IamController fills it from
// AppUser.EmailVerifiedAtUtc, the entity field the service DTO mapping does not carry.
public sealed record UserDto(Guid Id, string Email, string DisplayName, bool IsActive, string[] Roles)
{
    public bool EmailVerified { get; init; }
}

public sealed record RoleDto(Guid Id, string Code);

// Invites + email verification (spec 2026-12-08). Dev-mode delivery: acceptUrl/verifyUrl carry the
// raw token and are returned exactly once, in the response that created them.
public sealed record InviteCreateRequest(string Email, string[]? RoleCodes);

public sealed record InviteCreatedDto(Guid InviteId, string Email, DateTime ExpiresAtUtc, string AcceptUrl);

public sealed record InviteDto(Guid InviteId, string Email, string[] RoleCodes, DateTime ExpiresAtUtc, DateTime CreatedAtUtc);

public sealed record InviteAcceptRequest(string Token, string DisplayName, string Password);

public sealed record InviteAcceptedDto(Guid UserId, string Email, string VerifyUrl);

public sealed record VerifyEmailRequest(string Token);

public sealed record EmailVerifiedDto(bool Verified);

public sealed record VerifyLinkDto(string VerifyUrl);
