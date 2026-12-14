namespace Rmg.Modules.Identity.Contracts;

// IAM endpoint payloads; success responses are Envelope-wrapped by the controllers (R-1).
public sealed record UserCreateRequest(string Email, string DisplayName, string Password, string[]? RoleCodes);

public sealed record SetUserRolesRequest(string[]? RoleCodes);

public sealed record SetUserStatusRequest(bool IsActive);

// T4 rider (spec 2026-12-08): EmailVerified rides every users payload additively — init-only with a
// false default; UserService stamps it from AppUser.EmailVerifiedAtUtc in every projection.
public sealed record UserDto(Guid Id, string Email, string DisplayName, bool IsActive, string[] Roles)
{
    public bool EmailVerified { get; init; }
}

// Self summary for GET /iam/users/current (5R-b): the caller's own row, no IsActive (self-status is
// meaningless — an inactive user cannot hold a valid session to ask).
public sealed record SelfDto(Guid Id, string Email, string DisplayName, bool EmailVerified, string[] Roles);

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
