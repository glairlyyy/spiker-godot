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

    [Fact]
    public void ResolveBlockDeflection_HeavySpikeOverpowersWeakBlocker_ProducesBreakthrough()
    {
        var cfg = BlockTuning.Default;
        // TeamA spikes (+Z) at 24 m/s into TeamB's weak blocker (stiffness 0.50 -> threshold ~13.25 m/s)
        var incoming = new Vec3(1.5f, -4.5f, 23.5f);
        var res = BlockBrain.ResolveBlockDeflection(Vec3.Zero, incoming, blockStiffness: 0.50f, CourtSide.TeamB, cfg);

        Assert.Equal(BlockContactKind.Breakthrough, res.Kind);
        Assert.True(res.OutgoingVelocity.Z > 4f, $"Breakthrough should smash into TeamB (+Z), got Z={res.OutgoingVelocity.Z:F2}");
        Assert.True(res.OutgoingVelocity.Y < 0f, "Breakthrough should continue downward into defender's court");
    }

    [Fact]
    public void ResolveBlockDeflection_StrongBlockerStopsSpike_ProducesStuff()
    {
        var cfg = BlockTuning.Default;
        // TeamA spikes (+Z) at 18 m/s into TeamB's strong blocker (stiffness 0.90 -> threshold ~23.85 m/s)
        var incoming = new Vec3(1.0f, -3.5f, 17.5f);
        var res = BlockBrain.ResolveBlockDeflection(Vec3.Zero, incoming, blockStiffness: 0.90f, CourtSide.TeamB, cfg);

        Assert.Equal(BlockContactKind.Stuff, res.Kind);
        Assert.True(res.OutgoingVelocity.Z < -4f, $"Stuff should rebound back into TeamA (-Z), got Z={res.OutgoingVelocity.Z:F2}");
        Assert.True(res.OutgoingVelocity.Y < -3f, $"Stuff should press sharply downward, got Y={res.OutgoingVelocity.Y:F2}");
    }

    [Fact]
    public void ResolveBlockDeflection_ToolEdge_DeflectsSharplySidewaysMatchingHitSide()
    {
        var cfg = BlockTuning.Default;
        var incoming = new Vec3(0.5f, -3.0f, 19.0f);

        var rightEdge = BlockBrain.ResolveBlockDeflection(new Vec3(cfg.HandBoxWidthMeters * 0.45f, 0f, 0f), incoming, 0.85f, CourtSide.TeamB, cfg);
        var leftEdge = BlockBrain.ResolveBlockDeflection(new Vec3(-cfg.HandBoxWidthMeters * 0.45f, 0f, 0f), incoming, 0.85f, CourtSide.TeamB, cfg);

        Assert.Equal(BlockContactKind.ToolEdge, rightEdge.Kind);
        Assert.Equal(BlockContactKind.ToolEdge, leftEdge.Kind);
        Assert.True(rightEdge.OutgoingVelocity.X > 6f, $"Right-edge tool should deflect +X, got X={rightEdge.OutgoingVelocity.X:F2}");
        Assert.True(leftEdge.OutgoingVelocity.X < -6f, $"Left-edge tool should deflect -X, got X={leftEdge.OutgoingVelocity.X:F2}");
        Assert.True(rightEdge.OutgoingVelocity.Y > 0f && rightEdge.OutgoingVelocity.Z > 0f);
    }

    [Fact]
    public void ResolveBlockDeflection_SoftTouch_PopsBallHighIntoDefenderCourt()
    {
        var cfg = BlockTuning.Default;
        var incoming = new Vec3(2.0f, -4.0f, 20.0f);
        var res = BlockBrain.ResolveBlockDeflection(new Vec3(0f, cfg.HandBoxHeightMeters * 0.45f, 0f), incoming, 0.80f, CourtSide.TeamB, cfg);

        Assert.Equal(BlockContactKind.SoftTouch, res.Kind);
        Assert.True(res.OutgoingVelocity.Y >= cfg.SoftTouchMinUpSpeed, "SoftTouch should pop the ball up");
        Assert.True(res.OutgoingVelocity.Z > 0f, "SoftTouch should carry into defender's court");
    }

    [Fact]
    public void StuffBlock_PressesSharplyDownward_AndMidWidthHitIsStuffNotToolEdge()
    {
        var cfg = BlockTuning.Default;
        Assert.Equal(BlockContactKind.Stuff, BlockBrain.ClassifyBlockContact(new Vec3(cfg.HandBoxWidthMeters * 0.28f, 0f, 0f), cfg));

        var res = BlockBrain.ResolveBlockDeflection(Vec3.Zero, new Vec3(0.5f, -3.5f, 18.0f), 0.90f, CourtSide.TeamB, cfg);
        Assert.Equal(BlockContactKind.Stuff, res.Kind);
        Assert.True(
            MathF.Abs(res.OutgoingVelocity.Y) >= MathF.Abs(res.OutgoingVelocity.Z) * 0.80f,
            $"Stuff block should press sharply downward, got Y={res.OutgoingVelocity.Y:F2}, Z={res.OutgoingVelocity.Z:F2}");
    }
}
