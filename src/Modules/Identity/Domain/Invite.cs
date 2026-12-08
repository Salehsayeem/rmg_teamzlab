namespace Rmg.Modules.Identity.Domain;

// iam.invite — single-use expiring invitation. The token is stored ONLY as a SHA-256 hash;
// the raw value lives exactly once, in the API response that created the invite.
public class Invite
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Email { get; set; } = null!;
    public List<string> RoleCodes { get; set; } = [];
    public string TokenHash { get; set; } = null!;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public DateTime? AcceptedAtUtc { get; set; }
    public Guid? AcceptedUserId { get; set; }

    // Baseline.
    public int Revision { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = null!;
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
}
