using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Identity.Domain;

namespace Rmg.Modules.Identity.Application;

// Persistence seam for invites + accept-time user creation — implemented in module Infrastructure
// against the scoped tenant context. Mutating methods only STAGE; SaveAsync commits the whole
// command in one SaveChanges (the accept's user + role links + invite stamp are atomic, R-1).
public interface IInviteRepository
{
    Task<bool> ActiveInviteExistsAsync(Guid tenantId, string email, CancellationToken ct);
    Task<bool> EmailIsUserAsync(Guid tenantId, string email, CancellationToken ct);
    Task<IReadOnlyList<Role>> RolesForCodesAsync(Guid tenantId, IReadOnlyList<string> codes, CancellationToken ct);
    Task<Invite?> FindByTokenHashAsync(string tokenHash, CancellationToken ct);
    Task<Invite?> FindByIdAsync(Guid tenantId, Guid id, CancellationToken ct);
    Task<IReadOnlyList<Invite>> PendingForAsync(Guid tenantId, CancellationToken ct);
    Task AddAsync(Invite invite, CancellationToken ct);
    Task<AppUser?> FindUserByEmailAsync(Guid tenantId, string email, CancellationToken ct);
    Task<AppUser?> FindUserByIdAsync(Guid tenantId, Guid userId, CancellationToken ct);
    Task AddUserAsync(AppUser user, IReadOnlyList<(Role Role, UserRole Link)> membership, CancellationToken ct);
    Task<AppUser?> FindUserByTokenHashAsync(string tokenHash, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}

public sealed record InviteCreated(Invite Invite, string RawToken, string AcceptUrl);

public sealed record InviteAccepted(AppUser User, Invite Invite, string RawVerifyToken, string VerifyUrl);

public sealed record VerificationIssued(string RawToken, string VerifyUrl);

// Email invites with single-use expiring tokens + self-service email verification. Tokens are random
// 32 bytes, stored ONLY as SHA-256 hashes — the raw value is returned once, never persisted or
// logged. Unknown/expired/used/revoked tokens all answer the same 422 TOKEN_INVALID (no oracle).
// Dev-mode delivery: the creating response carries the link; no SMTP (spec decision 1).
public sealed class InviteService(IInviteRepository repo, IAuditWriter audit, IOutboxWriter outbox, string acceptBaseUrl = "http://localhost:3101")
{
    public const string InviteChangedEvent = "iam.invite.changed.v1";
    public const string UserVerifiedEvent = "iam.user.verified.v1";

    private const string EmailPattern = @"^[^@\s]+@[^@\s]+\.[^@\s]+$"; // signup's regex

    public async Task<InviteCreated> CreateInviteAsync(Guid tenantId, string actor, string email, IReadOnlyList<string> roleCodes, CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        email = email?.Trim() ?? "";
        var wanted = roleCodes?.Distinct().ToList() ?? [];
        if (wanted.Count == 0) // an invite without roles is dead on arrival — reject before any store traffic
            errors["roleCodes"] = ["Select at least one role."];
        var found = await repo.RolesForCodesAsync(tenantId, wanted, ct);
        if (found.Count != wanted.Count)
            errors["roleCodes"] = [.. wanted.Except(found.Select(r => r.Code))];
        if (await repo.EmailIsUserAsync(tenantId, email, ct))
            errors["email"] = ["EMAIL_TAKEN"];
        else if (await repo.ActiveInviteExistsAsync(tenantId, email, ct))
            errors["email"] = ["This email already has a pending invite."];
        if (!Regex.IsMatch(email, EmailPattern))
            errors["email"] = ["Enter a valid email address."];
        if (errors.Count > 0)
            throw new ValidationProblem(errors);

        var now = DateTime.UtcNow;
        var raw = NewRawToken();
        var invite = new Invite
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = email,
            RoleCodes = [.. found.Select(r => r.Code).OrderBy(c => c)],
            TokenHash = HashToken(raw),
            ExpiresAtUtc = now.AddDays(7),
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = actor,
        };
        await repo.AddAsync(invite, ct);
        await audit.WriteAsync("iam.invite.created", "iam.invite", invite.Id, null,
            new { invite.Email, Roles = invite.RoleCodes, invite.ExpiresAtUtc });
        await outbox.EnqueueAsync(InviteChangedEvent,
            new { inviteId = invite.Id, email = invite.Email, action = "created", roles = invite.RoleCodes, expiresAtUtc = invite.ExpiresAtUtc },
            invite.Id);
        await repo.SaveAsync(ct);
        return new InviteCreated(invite, raw, $"{acceptBaseUrl.TrimEnd('/')}/invite/{raw}");
    }

    public async Task<IReadOnlyList<Invite>> PendingAsync(Guid tenantId, CancellationToken ct = default)
    {
        var pending = await repo.PendingForAsync(tenantId, ct); // not accepted, not revoked
        return pending.Where(i => i.ExpiresAtUtc > DateTime.UtcNow).ToList();
    }

    public async Task<Invite> RevokeAsync(Guid tenantId, Guid inviteId, string actor, CancellationToken ct = default)
    {
        var invite = await repo.FindByIdAsync(tenantId, inviteId, ct)
            ?? throw new NotFoundProblem(); // unknown or other tenant's id — indistinguishable by design
        if (invite.AcceptedAtUtc is not null || invite.RevokedAtUtc is not null)
            throw AlreadyClosed();
        var now = DateTime.UtcNow;
        invite.RevokedAtUtc = now;
        invite.UpdatedAtUtc = now;
        invite.UpdatedBy = actor;
        await audit.WriteAsync("iam.invite.revoked", "iam.invite", invite.Id, null,
            new { invite.Email, revokedAtUtc = now });
        await outbox.EnqueueAsync(InviteChangedEvent,
            new { inviteId = invite.Id, email = invite.Email, action = "revoked" },
            invite.Id);
        try
        {
            await repo.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The invite is xmin-guarded: another revoke or an accept changed it since it was read.
            throw AlreadyClosed();
        }
        return invite;
    }

    public async Task<InviteAccepted> AcceptAsync(string rawToken, string displayName, string password, DateTime now, CancellationToken ct = default)
    {
        var invite = await repo.FindByTokenHashAsync(HashToken(rawToken ?? ""), ct);
        if (invite is null || invite.ExpiresAtUtc <= now || invite.AcceptedAtUtc is not null || invite.RevokedAtUtc is not null)
            throw InvalidInvite();

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(displayName))
            errors["displayName"] = ["Display name is required."];
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            errors["password"] = ["Password must be at least 8 characters."];
        var found = await repo.RolesForCodesAsync(invite.TenantId, invite.RoleCodes, ct);
        if (found.Count != invite.RoleCodes.Count)
            errors["roleCodes"] = [.. invite.RoleCodes.Except(found.Select(r => r.Code))]; // a role was deleted mid-flight
        if (await repo.FindUserByEmailAsync(invite.TenantId, invite.Email, ct) is not null)
            errors["email"] = ["EMAIL_TAKEN"]; // the email appeared while the invite was pending
        if (errors.Count > 0)
            throw new ValidationProblem(errors); // invite stays pending — nothing staged

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = invite.TenantId,
            Email = invite.Email,
            DisplayName = displayName.Trim(),
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = now,
            CreatedBy = "invite",
        };
        user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, password);

        // The invitee starts UNVERIFIED; the verification link rides the accept response (dev-mode).
        var verifyRaw = NewRawToken();
        user.VerificationTokenHash = HashToken(verifyRaw);
        user.VerificationTokenExpiresUtc = now.AddHours(48);

        await repo.AddUserAsync(user,
            found.Select(r => (r, new UserRole { TenantId = invite.TenantId, UserId = user.Id, RoleId = r.Id })).ToList(), ct);
        invite.AcceptedAtUtc = now;
        invite.AcceptedUserId = user.Id;
        invite.UpdatedAtUtc = now;
        invite.UpdatedBy = user.Id.ToString();

        await audit.WriteAsync("iam.invite.accepted", "iam.invite", invite.Id, null,
            new { invite.Email, userId = user.Id, Roles = found.Select(r => r.Code).OrderBy(c => c).ToArray() });
        await outbox.EnqueueAsync(InviteChangedEvent,
            new { inviteId = invite.Id, email = invite.Email, action = "accepted", userId = user.Id },
            invite.Id);
        try
        {
            await repo.SaveAsync(ct); // the ONE commit: user + role links + invite stamp
        }
        catch (DbUpdateConcurrencyException)
        {
            // The stamp is xmin-guarded: another accept or a revoke changed the invite since it was
            // read, and the user staged above went down with this save. The answer for a dead link.
            throw InvalidInvite();
        }
        return new InviteAccepted(user, invite, verifyRaw, VerifyUrl(verifyRaw));
    }

    // Re-issue: upserts the token columns, so any prior token is dead (one active per user).
    public async Task<VerificationIssued> IssueVerificationAsync(AppUser user, DateTime now, CancellationToken ct = default)
    {
        if (user.EmailVerifiedAtUtc is not null)
            throw new BusinessRuleProblem("ALREADY_VERIFIED", "This email is already verified.");
        var raw = NewRawToken();
        user.VerificationTokenHash = HashToken(raw);
        user.VerificationTokenExpiresUtc = now.AddHours(48);
        await SaveUserAsync(ct);
        return new VerificationIssued(raw, VerifyUrl(raw));
    }

    public async Task ConfirmVerificationAsync(string rawToken, DateTime now, CancellationToken ct = default)
    {
        var user = await repo.FindUserByTokenHashAsync(HashToken(rawToken ?? ""), ct);
        if (user is null || user.VerificationTokenExpiresUtc is null || user.VerificationTokenExpiresUtc <= now)
            throw new BusinessRuleProblem("TOKEN_INVALID", "This verification link is invalid or has expired.");
        user.EmailVerifiedAtUtc = now; // badge honesty: set ONLY by token confirmation
        user.VerificationTokenHash = null;
        user.VerificationTokenExpiresUtc = null;
        await audit.WriteAsync("iam.user.verified", "iam.user", user.Id, null, new { user.Email });
        await outbox.EnqueueAsync(UserVerifiedEvent, new { userId = user.Id, email = user.Email }, user.Id);
        await SaveUserAsync(ct);
    }

    // app_user is xmin-guarded: a resend/verify that lost a race to another write of the same user
    // row answers the house 409 (its staged rows roll back with it), never the raw exception.
    private async Task SaveUserAsync(CancellationToken ct)
    {
        try
        {
            await repo.SaveAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new RevisionConflictProblem("USER_REVISION_CONFLICT");
        }
    }

    public static string NewRawToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    // The uniform answer for a dead link: unknown, expired, used or revoked — or lost a race.
    private static BusinessRuleProblem InvalidInvite() =>
        new("TOKEN_INVALID", "This invite link is invalid or has expired.");

    // The invite is no longer pending — read that way, or found that way at the guarded write.
    private static InvalidStateProblem AlreadyClosed() =>
        new("The invite was already accepted or revoked.");

    public static string HashToken(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

    public static string BuildVerifyUrl(string baseUrl, string raw) => $"{baseUrl.TrimEnd('/')}/verify?token={raw}";
    private string VerifyUrl(string raw) => BuildVerifyUrl(acceptBaseUrl, raw);
}
