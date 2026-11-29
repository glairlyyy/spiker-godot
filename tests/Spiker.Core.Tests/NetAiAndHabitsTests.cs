using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class NetAiAndHabitsTests
{
    [Fact]
    public void CommitBlocker_SuffersFakePenaltyWhenSetterSetsToWing()
    {
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);
        var positions = Formations.GetBasePositions(team, court, 0);
        var wingAttack = new Vec3(2.9f, 2.9f, -0.8f);

        var plan = BlockBrain.PlanBlocks(team, positions, wingAttack, court, BlockOrder.Commit, isCommitPhase: false);
        var mbBlock = plan.First(b => team.Roster[b.PlayerIndex].Role == Role.MiddleBlocker);

        float expectedPenalty = BlockBrain.ComputeCommitFakePenaltySec(team.Roster[mbBlock.PlayerIndex].Stats);
        Assert.True(mbBlock.ExtraReactionDelaySec >= expectedPenalty - 0.01f);
    }

    [Fact]
    public void HighWitAttacker_ReadsBlockedLineAndChoosesCross()
    {
        var hitter = new PlayerDef("A", "Ace", Role.WingSpiker,
            new PlayerStats(90, 85, 80, 85, Wit: 96), PlayerHabits.High);
        var contactLeftWing = new Vec3(3.0f, 3.0f, -0.8f);
        // Defender sealed the Line (X = 3.1m)
        var blockers = new List<Vec3> { new(3.1f, 0f, 0.4f) };

        int crossCount = 0;
        var rng = new Random(11);
        for (int i = 0; i < 40; i++)
        {
            if (RallyBrain.ChooseSmartSpikeAim(hitter, contactLeftWing, blockers, rng) == SpikeAimOrder.Cross)
                crossCount++;
        }

        Assert.True(crossCount >= 32, $"Expected high-Wit hitter to exploit open Cross lane, got {crossCount}/40");
    }

    [Fact]
    public void MasteredHabit_ProducesTighterErrorConeThanRawHabit()
    {
        Assert.True(PlayerHabits.ErrorConeMultiplier(1.0f) < PlayerHabits.ErrorConeMultiplier(0.0f));
    }
}
