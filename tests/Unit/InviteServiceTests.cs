using Microsoft.AspNetCore.Identity;
using Rmg.BuildingBlocks.Audit;
using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Outbox;
using Rmg.Modules.Identity.Application;
using Rmg.Modules.Identity.Domain;

namespace Rmg.UnitTests;

// InviteService: token invites (create/revoke/list/accept) + email verification tokens —
// hash-only storage, uniform TOKEN_INVALID, atomic accept staged on the seam.
public class InviteServiceTests
{
    private class FakeRepo : IInviteRepository
    {
        public List<Role> Roles = [];
        public List<Invite> Invites = [];
        public List<AppUser> Users = [];
        public HashSet<string> ActiveInviteEmails = [];
        public bool EmailIsUser;
        public Invite? AddedInvite;
        public (AppUser User, IReadOnlyList<(Role Role, UserRole Link)> Membership)? AddedUser;
        public int SaveCalls;

        public Task<bool> ActiveInviteExistsAsync(Guid tenantId, string email, CancellationToken ct) =>
            Task.FromResult(ActiveInviteEmails.Contains(email));

        public Task<bool> EmailIsUserAsync(Guid tenantId, string email, CancellationToken ct) =>
            Task.FromResult(EmailIsUser);

        public Task<IReadOnlyList<Role>> RolesForCodesAsync(Guid tenantId, IReadOnlyList<string> codes, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Role>>(Roles.Where(r => codes.Contains(r.Code)).ToList());

        public Task<Invite?> FindByTokenHashAsync(string tokenHash, CancellationToken ct) =>
            Task.FromResult(Invites.FirstOrDefault(i => i.TokenHash == tokenHash));

        public Task<Invite?> FindByIdAsync(Guid tenantId, Guid id, CancellationToken ct) =>
            Task.FromResult(Invites.FirstOrDefault(i => i.TenantId == tenantId && i.Id == id));

        public Task<IReadOnlyList<Invite>> PendingForAsync(Guid tenantId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Invite>>(Invites.Where(i => i.TenantId == tenantId && i.AcceptedAtUtc is null && i.RevokedAtUtc is null).ToList());

        public Task AddAsync(Invite invite, CancellationToken ct)
        {
            AddedInvite = invite;
            Invites.Add(invite);
            return Task.CompletedTask;
        }

        public Task<AppUser?> FindUserByEmailAsync(Guid tenantId, string email, CancellationToken ct) =>
            Task.FromResult(Users.FirstOrDefault(u => u.TenantId == tenantId && u.Email == email));

        public Task<AppUser?> FindUserByIdAsync(Guid tenantId, Guid userId, CancellationToken ct) =>
            Task.FromResult(Users.FirstOrDefault(u => u.TenantId == tenantId && u.Id == userId));

        public Task AddUserAsync(AppUser user, IReadOnlyList<(Role Role, UserRole Link)> membership, CancellationToken ct)
        {
            AddedUser = (user, membership);
            Users.Add(user);
            return Task.CompletedTask;
        }

        public Task<AppUser?> FindUserByTokenHashAsync(string tokenHash, CancellationToken ct) =>
            Task.FromResult(Users.FirstOrDefault(u => u.VerificationTokenHash == tokenHash));

        public Task SaveAsync(CancellationToken ct)
        {
            SaveCalls++;
            return Task.CompletedTask;
        }
    }

    private class FakeAudit : IAuditWriter
    {
        public List<(string Command, Guid EntityId)> Calls = [];
        public Task WriteAsync(string command, string entityType, Guid entityId, object? before, object? after, string? reason = null)
        {
            Calls.Add((command, entityId));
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

    private static readonly Guid Tenant = Guid.NewGuid();

    private static Role Role(string code) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Tenant,
        Code = code,
        Revision = 1,
        CreatedAtUtc = DateTime.UtcNow,
        CreatedBy = "test",
    };

    private static (InviteService Svc, FakeRepo Repo, FakeAudit Audit, FakeOutbox Outbox) Service(FakeRepo repo)
    {
        var audit = new FakeAudit();
        var outbox = new FakeOutbox();
        return (new InviteService(repo, audit, outbox, "http://base.test"), repo, audit, outbox);
    }

    private static Invite PendingInvite(params string[] roleCodes)
    {
        var raw = "invite-raw-token";
        var invite = new Invite
        {
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            Email = "dev@acme.test",
            RoleCodes = [.. roleCodes],
            TokenHash = InviteService.HashToken(raw),
            ExpiresAtUtc = DateTime.UtcNow.AddDays(2),
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "admin",
        };
        return invite;
    }

    private static AppUser UserWithVerifyToken(DateTime expiresAt)
    {
        var raw = "verify-raw-token";
        return new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = Tenant,
            Email = "dev@acme.test",
            DisplayName = "Dev",
            IsActive = true,
            Revision = 1,
            CreatedAtUtc = DateTime.UtcNow,
            CreatedBy = "invite",
            VerificationTokenHash = InviteService.HashToken(raw),
            VerificationTokenExpiresUtc = expiresAt,
        };
    }

    // ---- Create ----

    [Fact]
    public async Task Create_Happy_RawTokenOnce_HashOnly_SevenDayExpiry_AuditOutboxOnce()
    {
        var repo = new FakeRepo { Roles = [Role("Admin"), Role("Merchandiser")] };
        var (svc, _, audit, outbox) = Service(repo);

        var result = await svc.CreateInviteAsync(Tenant, "admin", "dev@acme.test", ["Merchandiser", "Admin", "Merchandiser"]);

        // raw token appears only in the return (raw + acceptUrl); storage keeps the hash.
        Assert.Matches("^[0-9a-f]{64}$", result.RawToken);
        Assert.Equal($"http://base.test/invite/{result.RawToken}", result.AcceptUrl);
        Assert.Equal(InviteService.HashToken(result.RawToken), result.Invite.TokenHash);
        Assert.DoesNotContain(result.RawToken, result.Invite.TokenHash);
        Assert.Equal(["Admin", "Merchandiser"], result.Invite.RoleCodes); // deduped, role-codes re-resolved
        Assert.Equal("dev@acme.test", result.Invite.Email);
        Assert.Equal(DateTime.UtcNow.AddDays(7), result.Invite.ExpiresAtUtc, TimeSpan.FromSeconds(5));

        Assert.NotNull(repo.AddedInvite);
        Assert.Equal(1, repo.SaveCalls); // one commit for the whole command
        var auditCall = Assert.Single(audit.Calls);
        Assert.Equal(("iam.invite.created", result.Invite.Id), auditCall);
        var evt = Assert.Single(outbox.Events);
        Assert.Equal(("iam.invite.changed.v1", result.Invite.Id), evt);
    }

    [Fact]
    public async Task Create_DuplicateActiveInvite_FieldErrorOnEmail_NothingStaged()
    {
        var repo = new FakeRepo { Roles = [Role("Admin")], ActiveInviteEmails = ["dev@acme.test"] };
        var (svc, _, audit, outbox) = Service(repo);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.CreateInviteAsync(Tenant, "admin", "dev@acme.test", ["Admin"]));

        Assert.NotNull(ex.Errors);
        Assert.Equal(["email"], ex.Errors!.Keys.ToArray());
        Assert.Null(repo.AddedInvite);
        Assert.Equal(0, repo.SaveCalls);
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task Create_EmailAlreadyAUser_EMAIL_TAKEN_FieldError()
    {
        var repo = new FakeRepo { Roles = [Role("Admin")], EmailIsUser = true };
        var (svc, _, _, _) = Service(repo);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.CreateInviteAsync(Tenant, "admin", "dev@acme.test", ["Admin"]));

        Assert.Equal(["EMAIL_TAKEN"], ex.Errors!["email"]);
        Assert.Null(repo.AddedInvite);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("")]
    public async Task Create_InvalidEmail_FieldErrorOnEmail(string email)
    {
        var repo = new FakeRepo { Roles = [Role("Admin")] };
        var (svc, _, _, _) = Service(repo);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.CreateInviteAsync(Tenant, "admin", email, ["Admin"]));

        Assert.Equal(["email"], ex.Errors!.Keys.ToArray());
        Assert.Null(repo.AddedInvite);
    }

    [Fact]
    public async Task Create_EmptyRoleCodes_FieldError_NothingStaged()
    {
        var repo = new FakeRepo { Roles = [Role("Admin")] };
        var (svc, _, audit, outbox) = Service(repo);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.CreateInviteAsync(Tenant, "admin", "dev@acme.test", []));

        Assert.Equal(["roleCodes"], ex.Errors!.Keys.ToArray());
        Assert.Null(repo.AddedInvite);
        Assert.Equal(0, repo.SaveCalls);
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task Create_UnknownRole_FieldErrorRoleCodes()
    {
        var repo = new FakeRepo { Roles = [Role("Admin")] };
        var (svc, _, _, _) = Service(repo);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.CreateInviteAsync(Tenant, "admin", "dev@acme.test", ["Admin", "Ghost"]));

        Assert.Equal(["Ghost"], ex.Errors!["roleCodes"]);
        Assert.Null(repo.AddedInvite);
    }

    // ---- Accept ----

    [Fact]
    public async Task Accept_Happy_ActiveUser_Roles_InviteStamped_VerifyToken_UserStartsUnverified()
    {
        var admin = Role("Admin");
        var merchandiser = Role("Merchandiser");
        var repo = new FakeRepo { Roles = [admin, merchandiser], Invites = [PendingInvite("Admin", "Merchandiser")] };
        var (svc, _, audit, outbox) = Service(repo);
        var now = DateTime.UtcNow;

        var result = await svc.AcceptAsync("invite-raw-token", "  Dev Invitee  ", "Passw0rd!", now);

        // One SaveChanges for user + role links + invite stamp.
        Assert.Equal(1, repo.SaveCalls);
        var (user, membership) = repo.AddedUser!.Value;
        Assert.Equal(result.User.Id, user.Id);
        Assert.True(user.IsActive);
        Assert.Equal("Dev Invitee", user.DisplayName);
        Assert.Equal(Tenant, user.TenantId);
        Assert.Equal("dev@acme.test", user.Email);
        var hasher = new PasswordHasher<AppUser>();
        Assert.NotEqual(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(user, user.PasswordHash, "Passw0rd!"));
        Assert.Equal(["Admin", "Merchandiser"], membership.Select(m => m.Role.Code).OrderBy(c => c).ToArray());
        Assert.All(membership, m => Assert.Equal(Tenant, m.Link.TenantId));
        Assert.All(membership, m => Assert.Equal(user.Id, m.Link.UserId));

        // Badge honesty: the invitee starts UNVERIFIED, a fresh verification token is issued once.
        Assert.Null(user.EmailVerifiedAtUtc);
        Assert.Equal(InviteService.HashToken(result.RawVerifyToken), user.VerificationTokenHash);
        Assert.Equal(now.AddHours(48), user.VerificationTokenExpiresUtc);
        Assert.Equal($"http://base.test/verify?token={result.RawVerifyToken}", result.VerifyUrl);

        // The invite is stamped accepted in the same commit.
        var invite = result.Invite;
        Assert.Equal(now, invite.AcceptedAtUtc);
        Assert.Equal(user.Id, invite.AcceptedUserId);

        var auditCall = Assert.Single(audit.Calls);
        Assert.Equal(("iam.invite.accepted", invite.Id), auditCall);
        var evt = Assert.Single(outbox.Events);
        Assert.Equal(("iam.invite.changed.v1", invite.Id), evt);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("expired")]
    [InlineData("used")]
    [InlineData("revoked")]
    public async Task Accept_Unknown_Expired_Used_Or_Revoked_Token_Answers_TOKEN_INVALID(string scenario)
    {
        var repo = new FakeRepo { Roles = [Role("Admin")] };
        var invite = PendingInvite("Admin");
        var now = DateTime.UtcNow;
        switch (scenario)
        {
            case "expired": invite.ExpiresAtUtc = now.AddSeconds(-1); break;
            case "used": invite.AcceptedAtUtc = now.AddMinutes(-1); break;
            case "revoked": invite.RevokedAtUtc = now.AddMinutes(-1); break;
            case "unknown": invite.TokenHash = InviteService.HashToken("a-different-token"); break;
        }
        repo.Invites.Add(invite);
        var (svc, _, audit, outbox) = Service(repo);

        var ex = await Assert.ThrowsAsync<BusinessRuleProblem>(() =>
            svc.AcceptAsync("invite-raw-token", "Dev", "Passw0rd!", now));

        Assert.Equal("TOKEN_INVALID", ex.Code);
        Assert.Null(repo.AddedUser); // uniform answer, nothing leaks, nothing staged
        Assert.Equal(0, repo.SaveCalls);
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task Accept_EmailCollision_FieldError_InviteStaysPending()
    {
        // A user with this email appeared while the invite was pending.
        var repo = new FakeRepo
        {
            Roles = [Role("Admin")],
            Invites = [PendingInvite("Admin")],
            EmailIsUser = true,
        };
        repo.Users.Add(new AppUser { Id = Guid.NewGuid(), TenantId = Tenant, Email = "dev@acme.test", DisplayName = "First", IsActive = true, PasswordHash = "x", Revision = 1, CreatedAtUtc = DateTime.UtcNow, CreatedBy = "admin" });
        var (svc, _, audit, _) = Service(repo);
        var invite = repo.Invites.Single();

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.AcceptAsync("invite-raw-token", "Dev", "Passw0rd!", DateTime.UtcNow));

        Assert.Equal(["EMAIL_TAKEN"], ex.Errors!["email"]);
        Assert.Null(repo.AddedUser);
        Assert.Null(invite.AcceptedAtUtc); // admin revokes and re-invites
        Assert.Equal(0, repo.SaveCalls);
        Assert.Empty(audit.Calls);
    }

    [Fact]
    public async Task Accept_RoleDeletedMidFlight_FieldError_InviteStaysPending()
    {
        // The invite carries "Ghost"; the tenant's catalogue no longer has it.
        var repo = new FakeRepo { Roles = [Role("Admin")], Invites = [PendingInvite("Admin", "Ghost")] };
        var (svc, _, _, _) = Service(repo);
        var invite = repo.Invites.Single();

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.AcceptAsync("invite-raw-token", "Dev", "Passw0rd!", DateTime.UtcNow));

        Assert.Equal(["Ghost"], ex.Errors!["roleCodes"]);
        Assert.Null(repo.AddedUser);
        Assert.Null(invite.AcceptedAtUtc);
        Assert.Equal(0, repo.SaveCalls);
    }

    [Fact]
    public async Task Accept_WeakPassword_And_EmptyName_CollectBothFieldErrors()
    {
        var repo = new FakeRepo { Roles = [Role("Admin")], Invites = [PendingInvite("Admin")] };
        var (svc, _, _, _) = Service(repo);

        var ex = await Assert.ThrowsAsync<ValidationProblem>(() =>
            svc.AcceptAsync("invite-raw-token", " ", "short", DateTime.UtcNow));

        Assert.Equal(["displayName", "password"], ex.Errors!.Keys.OrderBy(k => k).ToArray());
        Assert.Null(repo.AddedUser);
    }

    // ---- Verify ----

    [Fact]
    public async Task Confirm_Verify_Happy_StampsAndClears_AuditOutboxOnce()
    {
        var now = DateTime.UtcNow;
        var repo = new FakeRepo { Users = [UserWithVerifyToken(now.AddHours(1))] };
        var (svc, _, audit, outbox) = Service(repo);
        var user = repo.Users.Single();

        await svc.ConfirmVerificationAsync("verify-raw-token", now);

        Assert.Equal(now, user.EmailVerifiedAtUtc);
        Assert.Null(user.VerificationTokenHash);
        Assert.Null(user.VerificationTokenExpiresUtc);
        Assert.Equal(1, repo.SaveCalls);
        var auditCall = Assert.Single(audit.Calls);
        Assert.Equal(("iam.user.verified", user.Id), auditCall);
        var evt = Assert.Single(outbox.Events);
        Assert.Equal(("iam.user.verified.v1", user.Id), evt);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("expired")]
    [InlineData("used")]
    public async Task Confirm_Verify_Expired_Or_Unknown_Token_Answers_TOKEN_INVALID(string scenario)
    {
        var now = DateTime.UtcNow;
        var repo = new FakeRepo();
        if (scenario == "expired") repo.Users.Add(UserWithVerifyToken(now.AddSeconds(-1)));
        if (scenario == "used")
        {
            var user = UserWithVerifyToken(now.AddHours(1));
            user.EmailVerifiedAtUtc = now.AddMinutes(-1); // verified stamps + clears → token gone
            user.VerificationTokenHash = null;
            user.VerificationTokenExpiresUtc = null;
            repo.Users.Add(user);
        }
        var (svc, _, audit, outbox) = Service(repo);

        var ex = await Assert.ThrowsAsync<BusinessRuleProblem>(() =>
            svc.ConfirmVerificationAsync("verify-raw-token", now));

        Assert.Equal("TOKEN_INVALID", ex.Code);
        if (scenario != "used") // "used" means already verified — that's the premise
            Assert.All(repo.Users, u => Assert.Null(u.EmailVerifiedAtUtc));
        Assert.Equal(0, repo.SaveCalls);
        Assert.Empty(audit.Calls);
        Assert.Empty(outbox.Events);
    }

    // ---- Resend ----

    [Fact]
    public async Task Resend_IssuesFreshToken_And_InvalidatesPrior()
    {
        var now = DateTime.UtcNow;
        var repo = new FakeRepo { Users = [UserWithVerifyToken(now.AddDays(-2).AddHours(48))] };
        var (svc, _, _, _) = Service(repo);
        var user = repo.Users.Single();
        var priorHash = user.VerificationTokenHash;

        var issued = await svc.IssueVerificationAsync(user, now);

        Assert.Matches("^[0-9a-f]{64}$", issued.RawToken);
        Assert.Equal($"http://base.test/verify?token={issued.RawToken}", issued.VerifyUrl);
        Assert.NotEqual(priorHash, user.VerificationTokenHash); // prior token is dead
        Assert.Equal(InviteService.HashToken(issued.RawToken), user.VerificationTokenHash);
        Assert.Equal(now.AddHours(48), user.VerificationTokenExpiresUtc);
        Assert.Equal(1, repo.SaveCalls);
    }

    [Fact]
    public async Task Resend_AlreadyVerified_Refused()
    {
        var now = DateTime.UtcNow;
        var repo = new FakeRepo();
        var user = UserWithVerifyToken(now.AddHours(1));
        user.EmailVerifiedAtUtc = now.AddMinutes(-1);
        repo.Users.Add(user);
        var (svc, _, _, _) = Service(repo);

        var ex = await Assert.ThrowsAsync<BusinessRuleProblem>(() =>
            svc.IssueVerificationAsync(user, now));

        Assert.Equal("ALREADY_VERIFIED", ex.Code);
    }

    // ---- Revoke / Pending ----

    [Fact]
    public async Task Revoke_Stamps_Once_AuditOutboxOnce()
    {
        var repo = new FakeRepo { Invites = [PendingInvite("Admin")] };
        var (svc, _, audit, outbox) = Service(repo);
        var invite = repo.Invites.Single();

        await svc.RevokeAsync(Tenant, invite.Id, "admin");

        Assert.NotNull(invite.RevokedAtUtc);
        Assert.Equal("admin", invite.UpdatedBy);
        Assert.Equal(1, repo.SaveCalls);
        var auditCall = Assert.Single(audit.Calls);
        Assert.Equal(("iam.invite.revoked", invite.Id), auditCall);
        var evt = Assert.Single(outbox.Events);
        Assert.Equal(("iam.invite.changed.v1", invite.Id), evt);
    }

    [Fact]
    public async Task Revoke_AlreadyAcceptedOrRevoked_InvalidState()
    {
        var repo = new FakeRepo();
        var accepted = PendingInvite("Admin");
        accepted.AcceptedAtUtc = DateTime.UtcNow.AddMinutes(-1);
        var revoked = PendingInvite("Admin");
        revoked.RevokedAtUtc = DateTime.UtcNow.AddMinutes(-1);
        repo.Invites.AddRange([accepted, revoked]);
        var (svc, _, _, _) = Service(repo);

        Assert.Equal("INVALID_STATE", (await Assert.ThrowsAsync<InvalidStateProblem>(() =>
            svc.RevokeAsync(Tenant, accepted.Id, "admin"))).Code);
        Assert.Equal("INVALID_STATE", (await Assert.ThrowsAsync<InvalidStateProblem>(() =>
            svc.RevokeAsync(Tenant, revoked.Id, "admin"))).Code);
    }

    [Fact]
    public async Task Pending_Lists_NonAccepted_NonRevoked_NonExpired()
    {
        var repo = new FakeRepo();
        var live = PendingInvite("Admin");
        var expired = PendingInvite("Admin");
        expired.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(-1);
        var accepted = PendingInvite("Admin");
        accepted.AcceptedAtUtc = DateTime.UtcNow;
        var revoked = PendingInvite("Admin");
        revoked.RevokedAtUtc = DateTime.UtcNow;
        repo.Invites.AddRange([live, expired, accepted, revoked]);
        var (svc, _, _, _) = Service(repo);

        var pending = await svc.PendingAsync(Tenant);

        var invite = Assert.Single(pending);
        Assert.Equal(live.Id, invite.Id);
    }
}
