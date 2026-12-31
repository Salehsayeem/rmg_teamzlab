namespace Rmg.Modules.Production.Application;

// Production BOM snapshot (plan ruling R-ENG-1): what one BOM line needs for a whole order —
// QtyPerUnit × PlannedQty, plus the line's waste allowance. One helper feeds both the release
// capture and the Draft preview, so the preview a planner reads is the list the release stores.
public static class ProductionBomMath
{
    // required_qty is numeric(18,4). The exact product can carry six decimals (a 4-dp consumption
    // times a 2-dp waste factor), so it is rounded here — half away from zero, the rule PostgreSQL
    // applies on store — rather than letting the column round one side of a release and not the
    // other. No other rounding: decimal arithmetic is the pilot's precision contract (R-CST-5).
    public static decimal RequiredQty(decimal qtyPerUnit, decimal plannedQty, decimal wastePct) =>
        decimal.Round(qtyPerUnit * plannedQty * (1m + wastePct / 100m), 4, MidpointRounding.AwayFromZero);
}
