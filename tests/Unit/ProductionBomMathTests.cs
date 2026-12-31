using Rmg.Modules.Production.Application;

namespace Rmg.UnitTests;

// Production BOM snapshot (R-ENG-1): the required-quantity formula the release captures per BOM
// line — RequiredQty = QtyPerUnit × PlannedQty × (1 + WastePct / 100). One helper feeds both the
// capture and the Draft preview, so the preview a planner reads is the list the release stores.
public class ProductionBomMathTests
{
    public static IEnumerable<object[]> Vectors()
    {
        yield return [0.32m, 12000m, 5m, 4032m]; // fabric: 0.32 kg × 12 000 pcs, 5 % waste
        yield return [0.02m, 12000m, 5m, 252m]; // thread: same cut, a lighter consumption
        yield return [12m, 12000m, 0m, 144000m]; // buttons: no waste → the plain product
        yield return [1.5m, 1000m, 0m, 1500m];
        yield return [0.32m, 12000m, 100m, 7680m]; // 100 % waste doubles the requirement
        yield return [0.32m, 12000m, 2.5m, 3936m]; // fractional waste percent
        yield return [0.1234m, 1m, 0m, 0.1234m]; // four decimals survive at the column scale
        // The demo order PRO-001 (STY-001 v1's released BOM, 14 400 pcs) — the same numbers the
        // integration suite pins through the API and the demo seed.
        yield return [0.32m, 14400m, 5m, 4838.4m];
        yield return [0.02m, 14400m, 5m, 302.4m];
        yield return [12m, 14400m, 0m, 172800m];
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void RequiredQty_IsPerUnitTimesPlannedQty_IncludingWaste(
        decimal qtyPerUnit, decimal plannedQty, decimal wastePct, decimal expected)
    {
        Assert.Equal(expected, ProductionBomMath.RequiredQty(qtyPerUnit, plannedQty, wastePct));
    }

    // required_qty is numeric(18,4): the exact product can carry six decimals (4-dp consumption × a
    // 2-dp waste factor), so the helper rounds to the storage scale — half away from zero, the rule
    // PostgreSQL applies on store — and the preview equals the captured row digit for digit.
    [Fact]
    public void RequiredQty_RoundsToFourDecimals_AwayFromZero()
    {
        Assert.Equal(0.0377m, ProductionBomMath.RequiredQty(0.0251m, 1m, 50m)); // exact 0.03765 — the halfway case
        Assert.Equal(0.1296m, ProductionBomMath.RequiredQty(0.1234m, 1m, 5m)); // exact 0.129570
    }
}
