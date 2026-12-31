using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Shipment.Domain;

namespace Rmg.UnitTests;

// Shipment slice: the Shipment state machine (Draft → Dispatched → Delivered, Delivered final) is
// the pure core — table-tested here, pinned end-to-end by the integration suite's shipment
// lifecycle tests.
public class ShipmentStateTests
{
    [Theory]
    [InlineData("Draft", true)]
    [InlineData("Dispatched", false)] // INVALID_STATE
    [InlineData("Delivered", false)] // INVALID_STATE
    public void Shipment_Dispatch_State_Table(string status, bool allowed)
    {
        var shipment = new Shipment { Status = status };

        if (allowed)
        {
            shipment.Dispatch("tester", DateTime.UtcNow);
            Assert.Equal("Dispatched", shipment.Status);
            Assert.NotNull(shipment.DispatchedAtUtc);
        }
        else
        {
            // Exact-type pin: a wrong-state move is INVALID_STATE, not any other problem code.
            Assert.Throws<InvalidStateProblem>(() => shipment.Dispatch("tester", DateTime.UtcNow));
        }
    }

    [Theory]
    [InlineData("Draft", false)] // INVALID_STATE
    [InlineData("Dispatched", true)]
    [InlineData("Delivered", false)] // INVALID_STATE
    public void Shipment_Deliver_State_Table(string status, bool allowed)
    {
        var shipment = new Shipment { Status = status, DispatchedAtUtc = DateTime.UtcNow };

        if (allowed)
        {
            shipment.Deliver("tester", DateTime.UtcNow);
            Assert.Equal("Delivered", shipment.Status);
            Assert.NotNull(shipment.DeliveredAtUtc);
        }
        else
        {
            // Exact-type pin: a wrong-state move is INVALID_STATE, not any other problem code.
            Assert.Throws<InvalidStateProblem>(() => shipment.Deliver("tester", DateTime.UtcNow));
        }
    }

    [Fact]
    public void Shipment_Delivered_Rejected_Move_Leaves_Timestamps_Immutable()
    {
        var dispatchedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var deliveredAt = new DateTime(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);
        var shipment = new Shipment { Status = "Delivered", DispatchedAtUtc = dispatchedAt, DeliveredAtUtc = deliveredAt };

        // Delivered is final: neither move is legal, and a rejected move must not mutate the row.
        Assert.Throws<InvalidStateProblem>(() => shipment.Dispatch("tester", DateTime.UtcNow));
        Assert.Throws<InvalidStateProblem>(() => shipment.Deliver("tester", DateTime.UtcNow));

        Assert.Equal("Delivered", shipment.Status);
        Assert.Equal(dispatchedAt, shipment.DispatchedAtUtc);
        Assert.Equal(deliveredAt, shipment.DeliveredAtUtc);
    }

    // Field edits are authoring-time: a Draft shipment edits freely (revision bumps); once
    // dispatched the cartons are with the carrier — Edit is frozen like Dispatch is from Draft.
    [Fact]
    public void Shipment_Edit_OutsideDraft_Throws()
    {
        var shipment = new Shipment { Status = "Draft" };
        shipment.Edit(Guid.NewGuid(), null, 10, new DateOnly(2026, 12, 1), null, null, "tester", DateTime.UtcNow);
        Assert.Equal(1, shipment.Revision);

        shipment.Dispatch("tester", DateTime.UtcNow);
        Assert.Throws<InvalidStateProblem>(() =>
            shipment.Edit(Guid.NewGuid(), null, 12, new DateOnly(2026, 12, 2), null, null, "tester", DateTime.UtcNow));
        Assert.Equal(10, shipment.Cartons); // a rejected edit must not mutate the row
    }

    // The pack list is authoring-time like the field edits (plan ruling R-SHP-1): a Draft
    // shipment's list may be replaced and the write bumps the revision; once dispatched the
    // packed contents are with the carrier, so the list is frozen with the consignment.
    [Theory]
    [InlineData("Dispatched")] // INVALID_STATE
    [InlineData("Delivered")] // INVALID_STATE
    public void Shipment_ReplacePackList_OutsideDraft_Throws(string status)
    {
        var shipment = new Shipment { Status = status };

        // Exact-type pin: a wrong-state write is INVALID_STATE, not any other problem code.
        Assert.Throws<InvalidStateProblem>(() => shipment.ReplacePackList("tester", DateTime.UtcNow));
        Assert.Equal(0, shipment.Revision); // a rejected write must not bump the revision
    }

    [Fact]
    public void Shipment_ReplacePackList_InDraft_BumpsTheRevision()
    {
        var shipment = new Shipment { Status = "Draft" };

        shipment.ReplacePackList("tester", DateTime.UtcNow);

        Assert.Equal(1, shipment.Revision);
        Assert.Equal("tester", shipment.UpdatedBy);
        Assert.Equal("Draft", shipment.Status); // the pack list is not a state move
    }
}
