using Rmg.BuildingBlocks.Tenancy;

namespace Rmg.Modules.Costing.Domain;

// costing_line — one cost head of a sheet: Material (consumption + rate), Labor (SAM minutes ×
// rate per minute — ruling R-CST-1: SAM and rate provenance stay visible on the row), or Other
// (qty × rate). Amount is derived at the write (plan R-CST-5): (qty ?? sam_minutes) × rate.
public class CostSheetLine : TenantEntity
{
    public Guid CostSheetId { get; set; }
    public int LineNo { get; set; }
    public string CostHead { get; set; } = null!;
    public Guid? MaterialId { get; set; }
    public string? Description { get; set; }
    public decimal? SamMinutes { get; set; }
    public decimal? Qty { get; set; }
    public string? UomCode { get; set; }
    public decimal Rate { get; set; }
    public decimal Amount { get; set; }
}
