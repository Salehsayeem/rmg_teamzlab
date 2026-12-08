using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Sampling.Domain;

// sampling_round — one sample round of a style version (Proto/Fit/SizeSet/PreProduction/Shipment;
// ruling R-SMP-1). Draft → Sent → Approved | Rejected, both final (R-SMP-3): a revision is a NEW
// round row referencing the same version, so decided rounds are immutable.
public class SamplingRound : TenantEntity
{
    public string Code { get; set; } = null!;
    public Guid StyleVersionId { get; set; }
    public string RoundType { get; set; } = null!;
    public DateTime RequestedAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public DateTime? DecisionAtUtc { get; set; }
    public string? Notes { get; set; }
    public string? RejectReason { get; set; }
    public string Status { get; set; } = "Draft";

    // Write-side state machine: Draft→Sent only (the round is dispatched to the buyer).
    public void Send(string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Sampling round is {Status}; only Draft rounds can be sent.");
        Status = "Sent";
        SentAtUtc = nowUtc;
        Touch(actor, nowUtc);
    }

    // Sent→Approved: the buyer (or an internal approver) accepts the round. Final.
    public void Approve(string actor, DateTime nowUtc)
    {
        if (Status != "Sent")
            throw new InvalidStateProblem($"Sampling round is {Status}; only Sent rounds can be approved.");
        Status = "Approved";
        DecisionAtUtc = nowUtc;
        Touch(actor, nowUtc);
    }

    // Sent→Rejected: final, with a mandatory reason (a rejection without a reason is useless to a
    // merchandiser) — the service validates the shape; this backstop keeps the row consistent.
    public void Reject(string actor, string reason, DateTime nowUtc)
    {
        if (Status != "Sent")
            throw new InvalidStateProblem($"Sampling round is {Status}; only Sent rounds can be rejected.");
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessRuleProblem("REJECT_REASON_REQUIRED", "A rejection needs a reason.");
        Status = "Rejected";
        RejectReason = reason.Trim();
        DecisionAtUtc = nowUtc;
        Touch(actor, nowUtc);
    }

    // Field edits (style version/round type/notes) are authoring-time: a Sent round is with the
    // buyer (Approved/Rejected final). Code is immutable identity.
    public void Edit(Guid styleVersionId, string roundType, string? notes, string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Sampling round is {Status}; only Draft rounds can be edited.");
        StyleVersionId = styleVersionId;
        RoundType = roundType;
        Notes = notes;
        Touch(actor, nowUtc);
    }

    private void Touch(string actor, DateTime nowUtc)
    {
        Revision += 1;
        UpdatedAtUtc = nowUtc;
        UpdatedBy = actor;
    }
}
