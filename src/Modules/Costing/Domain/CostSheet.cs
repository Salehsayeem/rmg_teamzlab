using Rmg.BuildingBlocks.Common;
using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Costing.Domain;

// costing_sheet — quote/margin sheet against an approved style version (released BOM required).
// Draft → Submitted → Approved; Approved is final (no cancel, ruling R-CST-6, like style/BOM).
public class CostSheet : TenantEntity
{
    public string Code { get; set; } = null!;
    public Guid StyleVersionId { get; set; }
    public string Currency { get; set; } = null!;
    public decimal QuotedPrice { get; set; }
    public decimal OverheadPct { get; set; }
    public decimal CommissionPct { get; set; }
    public string Status { get; set; } = "Draft";

    // Write-side state machine: Draft→Submitted only, and only with at least one line.
    public void Submit(int lineCount)
    {
        if (Status != "Draft")
            throw new InvalidStateProblem($"Costing sheet is {Status}; only Draft sheets can be submitted.");
        if (lineCount < 1)
            throw new BusinessRuleProblem("NO_LINES", "A costing sheet needs at least one line before submission.");
        Status = "Submitted";
    }

    // Write-side guard: Submitted only, and a quote may not release below the floor (total cost).
    public void Approve(decimal quotedPrice, decimal totalCost)
    {
        if (Status != "Submitted")
            throw new InvalidStateProblem($"Costing sheet is {Status}; only Submitted sheets can be approved.");
        if (quotedPrice < totalCost)
            throw new BusinessRuleProblem("QUOTE_BELOW_FLOOR", "The quote is below the costing floor (total cost).");
        Status = "Approved";
    }
}
