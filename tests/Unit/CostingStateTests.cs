using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Costing.Application;
using Rmg.Modules.Costing.Domain;

namespace Rmg.UnitTests;

// Costing pilot slice: the CostSheet state machine (Draft → Submitted → Approved) and the totals
// math (plan ruling R-CST-5) are the pure core — table-tested here, pinned end-to-end by the
// integration suite's costing lifecycle tests.
public class CostingStateTests
{
    [Theory]
    [InlineData("Draft", 1, true)]
    [InlineData("Submitted", 1, false)] // INVALID_STATE (the Draft+0 NO_LINES case: dedicated fact below)
    [InlineData("Approved", 1, false)] // INVALID_STATE
    public void CostSheet_Submit_State_Table(string status, int lines, bool allowed)
    {
        var sheet = new CostSheet { Status = status };

        if (allowed)
        {
            sheet.Submit(lines);
            Assert.Equal("Submitted", sheet.Status);
        }
        else
        {
            // Exact-type pin: a wrong-state move is INVALID_STATE, not any other problem code.
            Assert.Throws<InvalidStateProblem>(() => sheet.Submit(lines));
        }
    }

    [Fact]
    public void CostSheet_Submit_WithoutLines_Throws_NO_LINES()
    {
        var sheet = new CostSheet { Status = "Draft" };

        var ex = Assert.Throws<BusinessRuleProblem>(() => sheet.Submit(0));

        Assert.Equal("NO_LINES", ex.Code);
        Assert.Equal("Draft", sheet.Status); // nothing moved on the rejected write
    }

    [Theory]
    [InlineData("Draft", false)]
    [InlineData("Submitted", true)]
    [InlineData("Approved", false)]
    public void CostSheet_Approve_State_Table(string status, bool allowed)
    {
        var sheet = new CostSheet { Status = status };

        if (allowed)
        {
            sheet.Approve(10m, 8m); // quoted above the floor
            Assert.Equal("Approved", sheet.Status);
        }
        else
        {
            // Exact-type pin: a wrong-state move is INVALID_STATE, not any other problem code.
            Assert.Throws<InvalidStateProblem>(() => sheet.Approve(10m, 8m));
        }
    }

    [Fact]
    public void CostSheet_Approve_BelowFloor_Throws_QUOTE_BELOW_FLOOR()
    {
        var sheet = new CostSheet { Status = "Submitted" };

        var ex = Assert.Throws<BusinessRuleProblem>(() => sheet.Approve(7.99m, 8m));

        Assert.Equal("QUOTE_BELOW_FLOOR", ex.Code);
        Assert.Equal("Submitted", sheet.Status); // the rejected write changed nothing
    }

    [Fact]
    public void CostSheet_Approve_AtFloor_IsAllowed()
    {
        var sheet = new CostSheet { Status = "Submitted" };

        sheet.Approve(8m, 8m); // quoted == total: the floor itself passes

        Assert.Equal("Approved", sheet.Status);
    }

    // The seed's CST-001 numbers (plan R-CST-5 table): direct 4.435, overhead 8%, commission 5%.
    [Fact]
    public void CostingMath_DemoNumbers()
    {
        var totals = CostingMath.Compute([1.512m, 0.063m, 0.60m, 2.16m, 0.10m], 8m, 5m, 6.50m);

        Assert.Equal(4.435m, totals.DirectCost);
        Assert.Equal(0.3548m, totals.OverheadAmount);
        Assert.Equal(0.22175m, totals.CommissionAmount);
        Assert.Equal(5.01155m, totals.TotalCost);
        Assert.Equal(1.48845m, totals.MarginAmount);
        Assert.Equal(22.90m, Math.Round(totals.MarginPct!.Value, 2)); // margin / quoted × 100
    }

    [Fact]
    public void CostingMath_ZeroQuoted_MarginPctNull()
    {
        var totals = CostingMath.Compute([2m], 0m, 0m, 0m);

        Assert.Equal(2m, totals.TotalCost);
        Assert.Equal(-2m, totals.MarginAmount); // an under-quoted sheet surfaces the negative honestly
        Assert.Null(totals.MarginPct); // percentage of zero is undefined — null, not a crash

        // R-CST-5 literal: a margin percent exists only for a POSITIVE quote — negative → null too.
        var negative = CostingMath.Compute([], 0m, 0m, -1m);
        Assert.Equal(-1m, negative.MarginAmount);
        Assert.Null(negative.MarginPct);
    }

    [Fact]
    public void CostingMath_EmptyLines_AllZero()
    {
        var totals = CostingMath.Compute([], 0m, 0m, 5m);

        Assert.Equal(0m, totals.DirectCost);
        Assert.Equal(0m, totals.TotalCost);
        Assert.Equal(5m, totals.MarginAmount);
        Assert.Equal(100m, totals.MarginPct); // a no-cost sheet quoting 5 is all margin
    }
}
