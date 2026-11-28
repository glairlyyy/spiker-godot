using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class BlockBrainTests
{
    [Fact]
    public void TwinTowers_FormsDoubleBlockWithSeamSpacing()
    {
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.TwinTowers);
        var positions = Formations.GetBasePositions(team, court);
        var wingAttack = new Vec3(2.8f, 2.9f, -0.8f);

        var blocks = BlockBrain.PlanBlocks(team, positions, wingAttack, court, BlockOrder.Read, isCommitPhase: false);

        Assert.Equal(2, blocks.Count);
        float sep = MathF.Abs(blocks[0].TargetSpot.X - blocks[1].TargetSpot.X);
        Assert.InRange(sep, BlockTuning.Default.DoubleBlockSeamOffsetMeters - 0.05f, BlockTuning.Default.DoubleBlockSeamOffsetMeters + 0.05f);
    }

    [Fact]
    public void StayBackOrder_ExcludesMiddleBlockers()
    {
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);
        var positions = Formations.GetBasePositions(team, court);
        var midAttack = new Vec3(0.2f, 2.9f, -0.8f);

        var blocks = BlockBrain.PlanBlocks(team, positions, midAttack, court, BlockOrder.StayBack, isCommitPhase: false);
        Assert.DoesNotContain(blocks, b => team.Roster[b.PlayerIndex].Role == Role.MiddleBlocker);
    }

    [Fact]
    public void CommitPhase_OnlyMovesMiddlesEarlyWithZeroReactionDelay()
    {
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);
        var positions = Formations.GetBasePositions(team, court);

        var readEarly = BlockBrain.PlanBlocks(team, positions, Vec3.Zero, court, BlockOrder.Read, isCommitPhase: true);
        var commitEarly = BlockBrain.PlanBlocks(team, positions, Vec3.Zero, court, BlockOrder.Commit, isCommitPhase: true);

        Assert.Empty(readEarly);
        Assert.Single(commitEarly);
        Assert.False(commitEarly[0].ApplyReactionDelay);
        Assert.Equal(Role.MiddleBlocker, team.Roster[commitEarly[0].PlayerIndex].Role);
    }

    [Fact]
    public void ClassifyBlockContact_DistinguishesStuffSoftTouchAndToolEdge()
    {
        var cfg = BlockTuning.Default;
        Assert.Equal(BlockContactKind.Stuff, BlockBrain.ClassifyBlockContact(new Vec3(0f, 0f, 0f), cfg));
        Assert.Equal(BlockContactKind.SoftTouch, BlockBrain.ClassifyBlockContact(new Vec3(0f, cfg.HandBoxHeightMeters * 0.45f, 0f), cfg));
        Assert.Equal(BlockContactKind.ToolEdge, BlockBrain.ClassifyBlockContact(new Vec3(cfg.HandBoxWidthMeters * 0.45f, 0f, 0f), cfg));
    }

    [Fact]
    public void PlanCoverage_KeepsAllTeammatesInsideOwnCourtAcrossSizes()
    {
        var courts = new[] { new CourtSpec(6f, 12f), CourtSpec.Default4v4, new CourtSpec(9f, 18f) };
        foreach (var court in courts)
        {
            var team = TeamPresets.CreateMedium(CourtSide.TeamA, TeamComp.Balanced);
            var atkSpot = Formations.AttackSpot(team, 2, court);
            var cov = BlockBrain.PlanCoverage(team, attackerIndex: 2, atkSpot, court);

            Assert.Equal(3, cov.Count);
            Assert.All(cov.Values, p => Assert.True(p.Z < 0f && court.IsInBounds(p)));
        }
    }
}
