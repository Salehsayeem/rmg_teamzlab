using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Production.Domain;

// production_order — a sewing order cut against an approved style version for a facility.
// Draft → Released, final: the release is the hand-off to the floor, so a Released order never
// returns to Draft (a correction is a new order).
public class ProductionOrder : TenantEntity
{
    public string Code { get; set; } = null!;
    public Guid StyleVersionId { get; set; }
    public Guid? FacilityId { get; set; }

    // Planned quantity in whole units; > 0 is enforced by the service and a DB CHECK (the plan's
    // ck_production_order_qty) — not guarded here, matching the module's validate-at-boundary shape.
    public decimal PlannedQty { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly DueDate { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime? ReleasedAtUtc { get; set; }

    // Write-side state machine: Draft→Released only (the order is released to the floor).
    public void Release(string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Production order is {Status}; only Draft orders can be released.");
        Status = "Released";
        ReleasedAtUtc = nowUtc;
        Touch(actor, nowUtc);
    }

    // Field edits (version/facility/qty/dates) are authoring-time: a Released order is on the floor.
    // Code is immutable identity.
    public void Edit(Guid styleVersionId, Guid? facilityId, decimal plannedQty, DateOnly orderDate, DateOnly dueDate, string actor, DateTime nowUtc)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Production order is {Status}; only Draft orders can be edited.");
        StyleVersionId = styleVersionId;
        FacilityId = facilityId;
        PlannedQty = plannedQty;
        OrderDate = orderDate;
        DueDate = dueDate;
        Touch(actor, nowUtc);
    }

    private void Touch(string actor, DateTime nowUtc)
    {
        Revision += 1;
        UpdatedAtUtc = nowUtc;
        UpdatedBy = actor;
    }
}
