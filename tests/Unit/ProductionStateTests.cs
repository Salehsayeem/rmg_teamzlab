using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Production.Domain;

namespace Rmg.UnitTests;

// Production slice: the ProductionOrder state machine (Draft → Released, final) is the pure core —
// table-tested here, pinned end-to-end by the integration suite's production lifecycle tests.
public class ProductionStateTests
{
    [Theory]
    [InlineData("Draft", true)]
    [InlineData("Released", false)] // INVALID_STATE
    public void ProductionOrder_Release_State_Table(string status, bool allowed)
    {
        var order = new ProductionOrder { Status = status };

        if (allowed)
        {
            order.Release("tester", DateTime.UtcNow);
            Assert.Equal("Released", order.Status);
            Assert.NotNull(order.ReleasedAtUtc);
        }
        else
        {
            // Exact-type pin: a wrong-state move is INVALID_STATE, not any other problem code.
            Assert.Throws<InvalidStateProblem>(() => order.Release("tester", DateTime.UtcNow));
        }
    }
}
