using Rmg.Modules.Costing.Contracts;

namespace Rmg.Modules.Costing.Application;

// Costing totals (plan ruling R-CST-5): direct = Σ line amounts; overhead and commission apply to
// the direct cost; total = direct + overhead + commission; margin = quoted − total. Margin percent
// exists only for a positive quote (zero or negative → null — a percentage of a non-positive base
// is undefined, not 0). No rounding: decimal arithmetic carried by numeric(18,4) is the pilot's
// precision contract.
public static class CostingMath
{
    public static CostTotalsDto Compute(decimal[] amounts, decimal overheadPct, decimal commissionPct, decimal quotedPrice)
    {
        var direct = amounts.Sum();
        var overhead = direct * overheadPct / 100m;
        var commission = direct * commissionPct / 100m;
        var total = direct + overhead + commission;
        var margin = quotedPrice - total;
        return new CostTotalsDto(direct, overhead, commission, total, quotedPrice, margin,
            quotedPrice > 0m ? margin / quotedPrice * 100m : null);
    }
}
