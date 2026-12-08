using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Sampling.Domain;

namespace Rmg.UnitTests;

// Sampling pilot slice: the SamplingRound state machine (Draft → Sent → Approved | Rejected, both
// final) is the pure core — table-tested here, pinned end-to-end by the integration suite's
// sampling lifecycle tests (plan ruling R-SMP-3).
public class SamplingStateTests
{
    [Theory]
    [InlineData("Draft", true)]
    [InlineData("Sent", false)] // INVALID_STATE
    [InlineData("Approved", false)] // INVALID_STATE
    [InlineData("Rejected", false)] // INVALID_STATE
    public void SamplingRound_Send_State_Table(string status, bool allowed)
    {
        var round = new SamplingRound { Status = status, RequestedAtUtc = DateTime.UtcNow };

        if (allowed)
        {
            round.Send("tester", DateTime.UtcNow);
            Assert.Equal("Sent", round.Status);
            Assert.NotNull(round.SentAtUtc);
        }
        else
        {
            // Exact-type pin: a wrong-state move is INVALID_STATE, not any other problem code.
            Assert.Throws<InvalidStateProblem>(() => round.Send("tester", DateTime.UtcNow));
        }
    }

    [Theory]
    [InlineData("Draft", false)]
    [InlineData("Sent", true)]
    [InlineData("Approved", false)]
    [InlineData("Rejected", false)]
    public void SamplingRound_Approve_State_Table(string status, bool allowed)
    {
        var round = new SamplingRound { Status = status, RequestedAtUtc = DateTime.UtcNow };

        if (allowed)
        {
            round.Approve("tester", DateTime.UtcNow);
            Assert.Equal("Approved", round.Status);
            Assert.NotNull(round.DecisionAtUtc);
        }
        else
        {
            Assert.Throws<InvalidStateProblem>(() => round.Approve("tester", DateTime.UtcNow));
        }
    }

    [Theory]
    [InlineData("Draft", false)]
    [InlineData("Sent", true)]
    [InlineData("Approved", false)]
    [InlineData("Rejected", false)]
    public void SamplingRound_Reject_State_Table(string status, bool allowed)
    {
        var round = new SamplingRound { Status = status, RequestedAtUtc = DateTime.UtcNow };

        if (allowed)
        {
            round.Reject("tester", "Colour does not match the strike-off", DateTime.UtcNow);
            Assert.Equal("Rejected", round.Status);
            Assert.NotNull(round.DecisionAtUtc);
            Assert.Equal("Colour does not match the strike-off", round.RejectReason);
        }
        else
        {
            Assert.Throws<InvalidStateProblem>(() => round.Reject("tester", "reason", DateTime.UtcNow));
        }
    }

    [Fact]
    public void SamplingRound_Reject_WithoutReason_Throws()
    {
        var round = new SamplingRound { Status = "Sent", RequestedAtUtc = DateTime.UtcNow };

        var ex = Assert.Throws<BusinessRuleProblem>(() => round.Reject("tester", "  ", DateTime.UtcNow));

        Assert.Equal("REJECT_REASON_REQUIRED", ex.Code);
        Assert.Equal("Sent", round.Status); // the rejected write changed nothing
        Assert.Null(round.DecisionAtUtc);
    }

    [Fact]
    public void SamplingRound_Edit_OutsideDraft_Throws()
    {
        var round = new SamplingRound { Status = "Draft", RequestedAtUtc = DateTime.UtcNow };
        round.Edit(round.StyleVersionId, "Fit", null, "tester", DateTime.UtcNow); // Draft rounds edit freely

        round.Send("tester", DateTime.UtcNow);
        Assert.Throws<InvalidStateProblem>(
            () => round.Edit(round.StyleVersionId, "Fit", null, "tester", DateTime.UtcNow)); // Sent is with the buyer
    }
}
