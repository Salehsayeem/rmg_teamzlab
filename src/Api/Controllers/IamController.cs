using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rmg.BuildingBlocks.Auth;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Contracts;

namespace Rmg.Api.Controllers;

// Task 9: IAM user & role management. Reads need iam.user.read, writes iam.user.manage; every query
// runs on the scoped tenant context, whose AppUser query filter pins users to the caller's tenant.
// Services are ctor-injected from the DI composition root (IamConfig.AddIamApi, applied in Program.cs).
// Invites + email verification (spec 2026-12-08): create/list/revoke ride iam.user.manage — an invite
// is user management; accept/verify are anonymous BY DESIGN (signup precedent: TenantResolutionMiddleware
// passes unauthenticated requests through, the global rate-limit bucket covers them, [AllowAnonymous]
// overrides the class-level [Authorize]); resend is self-gated — any authenticated user, own account.
// UserDto.emailVerified rider: the service projections don't carry the entity field, so the controller
// stamps it here from AppUser.EmailVerifiedAtUtc (IUserRepository shares the scoped context, so the
// FindAsync stamps below resolve tracked rows — no extra round-trip).
[ApiController]
[Authorize]
[Route("api/v1/iam")]
public sealed class IamController(UserService users, RoleService roles, InviteService invites,
    IInviteRepository inviteRepo, IUserRepository userRows, ITenantContext tenant) : ControllerBase
{
    [HttpGet("users")]
    [RequirePerm("iam.user.read")]
    public async Task<ActionResult<Envelope<List<UserDto>>>> ListUsers(CancellationToken ct)
    {
        var dtos = await users.ListAsync(tenant.TenantId!.Value, ct);
        var rows = await userRows.ListAsync(tenant.TenantId!.Value, ct);
        var verified = rows.Where(u => u.EmailVerifiedAtUtc is not null).Select(u => u.Id).ToHashSet();
        return Ok(Envelope<List<UserDto>>.Of(
            dtos.Select(d => d with { EmailVerified = verified.Contains(d.Id) }).ToList()));
    }

    [HttpPost("users")]
    [RequirePerm("iam.user.manage")]
    public async Task<ActionResult<Envelope<UserDto>>> CreateUser([FromBody] UserCreateRequest request, CancellationToken ct)
    {
        var user = await users.CreateAsync(tenant.TenantId!.Value, Actor, request, ct);
        return StatusCode(StatusCodes.Status201Created, Envelope<UserDto>.Of(user));
    }

    // Replaces the user's whole role set with the given codes (empty = no roles).
    [HttpPost("users/{id:guid}/roles")]
    [RequirePerm("iam.user.manage")]
    public async Task<ActionResult<Envelope<UserDto>>> SetUserRoles(Guid id, [FromBody] SetUserRolesRequest request, CancellationToken ct)
    {
        var dto = await users.SetRolesAsync(tenant.TenantId!.Value, id, request.RoleCodes, ct);
        var row = await userRows.FindAsync(tenant.TenantId!.Value, id, ct);
        return Ok(Envelope<UserDto>.Of(dto with { EmailVerified = row?.EmailVerifiedAtUtc is not null }));
    }

    // Activates or deactivates a user; self-deactivation is refused in the service (SELF_DEACTIVATION).
    [HttpPost("users/{id:guid}/status")]
    [RequirePerm("iam.user.manage")]
    public async Task<ActionResult<Envelope<UserDto>>> SetUserStatus(Guid id, [FromBody] SetUserStatusRequest request, CancellationToken ct)
    {
        var dto = await users.SetStatusAsync(tenant.TenantId!.Value, id, request.IsActive, tenant.UserId!.Value, ct);
        var row = await userRows.FindAsync(tenant.TenantId!.Value, id, ct);
        return Ok(Envelope<UserDto>.Of(dto with { EmailVerified = row?.EmailVerifiedAtUtc is not null }));
    }

    [HttpGet("roles")]
    [RequirePerm("iam.user.read")]
    public async Task<ActionResult<Envelope<List<RoleDto>>>> ListRoles(CancellationToken ct) =>
        Ok(Envelope<List<RoleDto>>.Of(await roles.ListAsync(tenant.TenantId!.Value, ct)));

    // ── Invites + email verification (spec 2026-12-08) ─────────────────────────────────────────

    // House status truth: field errors are 400 VALIDATION_FAILED (incl. EMAIL_TAKEN riding the email
    // field); TOKEN_INVALID / ALREADY_VERIFIED / INVALID_STATE are 422 business rules.
    [HttpPost("invites")]
    [RequirePerm("iam.user.manage")]
    public async Task<ActionResult<Envelope<InviteCreatedDto>>> CreateInvite([FromBody] InviteCreateRequest request, CancellationToken ct)
    {
        var created = await invites.CreateInviteAsync(tenant.TenantId!.Value, Actor, request.Email, request.RoleCodes ?? [], ct);
        return StatusCode(StatusCodes.Status201Created,
            Envelope<InviteCreatedDto>.Of(new(created.Invite.Id, created.Invite.Email, created.Invite.ExpiresAtUtc, created.AcceptUrl)));
    }

    [HttpGet("invites")]
    [RequirePerm("iam.user.manage")]
    public async Task<ActionResult<Envelope<List<InviteDto>>>> PendingInvites(CancellationToken ct) =>
        Ok(Envelope<List<InviteDto>>.Of((await invites.PendingAsync(tenant.TenantId!.Value, ct))
            .Select(i => new InviteDto(i.Id, i.Email, [.. i.RoleCodes], i.ExpiresAtUtc, i.CreatedAtUtc)).ToList()));

    [HttpPost("invites/{id:guid}/revoke")]
    [RequirePerm("iam.user.manage")]
    public async Task<ActionResult<Envelope<InviteDto>>> RevokeInvite(Guid id, CancellationToken ct)
    {
        var invite = await invites.RevokeAsync(tenant.TenantId!.Value, id, Actor, ct);
        return Ok(Envelope<InviteDto>.Of(new(invite.Id, invite.Email, [.. invite.RoleCodes], invite.ExpiresAtUtc, invite.CreatedAtUtc)));
    }

    // Anonymous accept: the tenant lives in the invite ROW (never caller headers), so it is resolved
    // before the service call — the audit/outbox writers need it set. An unknown/expired token finds
    // nothing here; the service then answers the uniform TOKEN_INVALID without staging anything.
    [HttpPost("invites/accept")]
    [AllowAnonymous]
    public async Task<ActionResult<Envelope<InviteAcceptedDto>>> AcceptInvite([FromBody] InviteAcceptRequest request, CancellationToken ct)
    {
        var invite = await inviteRepo.FindByTokenHashAsync(InviteService.HashToken(request.Token ?? ""), ct);
        if (invite is not null)
            tenant.Set(invite.TenantId, null, null);
        var accepted = await invites.AcceptAsync(request.Token ?? "", request.DisplayName, request.Password, DateTime.UtcNow, ct);
        return StatusCode(StatusCodes.Status201Created,
            Envelope<InviteAcceptedDto>.Of(new(accepted.User.Id, accepted.User.Email, accepted.VerifyUrl)));
    }

    // Anonymous verification: the same self-resolving tenant pattern as accept, from the user row.
    [HttpPost("verify")]
    [AllowAnonymous]
    public async Task<ActionResult<Envelope<EmailVerifiedDto>>> Verify([FromBody] VerifyEmailRequest request, CancellationToken ct)
    {
        var user = await inviteRepo.FindUserByTokenHashAsync(InviteService.HashToken(request.Token ?? ""), ct);
        if (user is not null)
            tenant.Set(user.TenantId, null, null);
        await invites.ConfirmVerificationAsync(request.Token ?? "", DateTime.UtcNow, ct);
        return Ok(Envelope<EmailVerifiedDto>.Of(new(true)));
    }

    // Self-service resend for the JWT's user (no perm code — the spec gates it "authenticated (self)").
    [HttpPost("verify/resend")]
    public async Task<ActionResult<Envelope<VerifyLinkDto>>> ResendVerification(CancellationToken ct)
    {
        var user = await inviteRepo.FindUserByEmailAsync(tenant.TenantId!.Value,
                User.FindFirstValue("email") ?? "", ct) ?? throw new NotFoundProblem();
        var issued = await invites.IssueVerificationAsync(user, DateTime.UtcNow, ct);
        return Ok(Envelope<VerifyLinkDto>.Of(new(issued.VerifyUrl)));
    }

    // TenantResolutionMiddleware guarantees tid/sub for authenticated requests.
    private string Actor => tenant.UserId?.ToString() ?? "iam-api";
}
