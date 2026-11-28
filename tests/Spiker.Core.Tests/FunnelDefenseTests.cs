using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class FunnelDefenseTests
{
    private static TeamDef CreateTeam(CourtSide side, float wit)
    {
        var stats = new PlayerStats { Wit = wit };
        var habits = new PlayerHabits();
        var roster = new List<PlayerDef>
        {
            new("S", "S", Role.Setter, stats, habits),
            new("MB", "MB", Role.MiddleBlocker, stats, habits),
            new("WS1", "WS1", Role.WingSpiker, stats, habits),
            new("WS2", "WS2", Role.WingSpiker, stats, habits)
        };
        return new TeamDef($"Team-{side}", side, roster);
    }

    private static List<Vec3> DefaultPositions(CourtSide side, CourtSpec court)
    {
        float s = (int)side;
        return new List<Vec3>
        {
            new(court.HalfWidth * 0.25f, 0f, s * court.HalfLength * 0.20f),
            new(0f, 0f, s * court.HalfLength * 0.15f),
            new(-court.HalfWidth * 0.45f, 0f, s * court.HalfLength * 0.22f),
            new(court.HalfWidth * 0.40f, 0f, s * court.HalfLength * 0.60f)
        };
    }

    [Fact]
    public void Auto_HighWitWingAttack_SelectsTakeCrossOrTakeLineWithExpectedShiftAndTag()
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(CourtSide.TeamB, wit: 85f);
        var attackSpot = new Vec3(court.HalfWidth * 0.70f, 0f, -court.HalfLength * 0.15f);
        var expectedShiftMag = court.HalfWidth * FunnelTuning.Default.FunnelBlockShiftRatio;

        var decision = BlockBrain.ChooseFunnelMode(
            team,
            attackSpot,
            court,
            BlockFunnelOrder.Auto,
            new Random(42));

        Assert.True(decision.IsWingAttack);
        Assert.True(decision.Mode == FunnelMode.TakeCross || decision.Mode == FunnelMode.TakeLine);
        Assert.Equal(expectedShiftMag, MathF.Abs(decision.BlockShiftMeters), precision: 4);
        Assert.Equal(
            decision.Mode == FunnelMode.TakeCross ? "FUNNEL X" : "FUNNEL L",
            decision.CalloutTag);
    }

    [Fact]
    public void Auto_LowWitFrontRow_StaysNeutralWithZeroShift()
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(CourtSide.TeamB, wit: 45f);
        var attackSpot = new Vec3(court.HalfWidth * 0.75f, 0f, -court.HalfLength * 0.15f);

        var decision = BlockBrain.ChooseFunnelMode(
            team,
            attackSpot,
            court,
            BlockFunnelOrder.Auto,
            new Random(7));

        Assert.True(decision.IsWingAttack);
        Assert.Equal(FunnelMode.Neutral, decision.Mode);
        Assert.Equal(0f, decision.BlockShiftMeters);
        Assert.Equal("", decision.CalloutTag);
    }

    [Fact]
    public void Auto_MiddleAttack_StaysNeutral()
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(CourtSide.TeamB, wit: 92f);
        var attackSpot = new Vec3(court.HalfWidth * 0.10f, 0f, -court.HalfLength * 0.15f);

        var decision = BlockBrain.ChooseFunnelMode(
            team,
            attackSpot,
            court,
            BlockFunnelOrder.Auto,
            new Random(11));

        Assert.False(decision.IsWingAttack);
        Assert.Equal(FunnelMode.Neutral, decision.Mode);
        Assert.Equal(0f, decision.BlockShiftMeters);
        Assert.Equal("", decision.CalloutTag);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void ExplicitTakeCross_ShiftsBlockersInwardAndPlacesOpenDiggerOnLineSide(float attackSideSign)
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(CourtSide.TeamB, wit: 80f);
        var positions = DefaultPositions(CourtSide.TeamB, court);
        var attackSpot = new Vec3(attackSideSign * court.HalfWidth * 0.72f, 0f, -court.HalfLength * 0.12f);

        var baseBlocks = BlockBrain.PlanBlocks(team, positions, attackSpot, court, BlockOrder.Read, isCommitPhase: false);
        var plan = BlockBrain.PlanFunnelDefense(
            team,
            positions,
            attackSpot,
            court,
            BlockOrder.Read,
            BlockFunnelOrder.TakeCross);

        Assert.Equal(FunnelMode.TakeCross, plan.Decision.Mode);
        Assert.Equal("FUNNEL X", plan.Decision.CalloutTag);
        Assert.True(plan.Decision.BlockShiftMeters * attackSideSign < 0f);
        Assert.Equal(baseBlocks.Count, plan.BlockerAssignments.Count);
        for (int i = 0; i < baseBlocks.Count; i++)
        {
            float deltaX = plan.BlockerAssignments[i].TargetSpot.X - baseBlocks[i].TargetSpot.X;
            Assert.True(deltaX * attackSideSign < 0f);
        }

        var primaryDigger = Assert.Single(plan.BackcourtDiggers, d => d.LaneRole == "LINE DIG");
        Assert.True(primaryDigger.ApplyReactionDelay);
        Assert.True(primaryDigger.TargetSpot.X * attackSideSign > 0f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(-1f)]
    public void ExplicitTakeLine_ShiftsBlockersOutwardAndPlacesOpenDiggerOnCrossSide(float attackSideSign)
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(CourtSide.TeamB, wit: 80f);
        var positions = DefaultPositions(CourtSide.TeamB, court);
        var attackSpot = new Vec3(attackSideSign * court.HalfWidth * 0.72f, 0f, -court.HalfLength * 0.12f);

        var baseBlocks = BlockBrain.PlanBlocks(team, positions, attackSpot, court, BlockOrder.Read, isCommitPhase: false);
        var plan = BlockBrain.PlanFunnelDefense(
            team,
            positions,
            attackSpot,
            court,
            BlockOrder.Read,
            BlockFunnelOrder.TakeLine);

        Assert.Equal(FunnelMode.TakeLine, plan.Decision.Mode);
        Assert.Equal("FUNNEL L", plan.Decision.CalloutTag);
        Assert.True(plan.Decision.BlockShiftMeters * attackSideSign > 0f);
        Assert.Equal(baseBlocks.Count, plan.BlockerAssignments.Count);
        for (int i = 0; i < baseBlocks.Count; i++)
        {
            float deltaX = plan.BlockerAssignments[i].TargetSpot.X - baseBlocks[i].TargetSpot.X;
            Assert.True(deltaX * attackSideSign > 0f);
        }

        var primaryDigger = Assert.Single(plan.BackcourtDiggers, d => d.LaneRole == "CROSS DIG");
        Assert.True(primaryDigger.ApplyReactionDelay);
        Assert.True(primaryDigger.TargetSpot.X * attackSideSign < 0f);
    }

    [Fact]
    public void OverlayGeometry_EndpointsStayWithinCourtBoundsAndUseOverlayYOffset()
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(CourtSide.TeamB, wit: 85f);
        var positions = DefaultPositions(CourtSide.TeamB, court);
        var attackSpot = new Vec3(court.HalfWidth * 0.80f, 2.8f, -court.HalfLength * 0.12f);
        float expectedY = FunnelTuning.Default.FunnelOverlayYOffsetMeters;

        var plan = BlockBrain.PlanFunnelDefense(
            team,
            positions,
            attackSpot,
            court,
            BlockOrder.Read,
            BlockFunnelOrder.TakeCross);

        var overlay = plan.Overlay;
        Vec3[] points =
        {
            overlay.AttackOrigin,
            overlay.BlockedLaneStart,
            overlay.BlockedLaneEnd,
            overlay.BlockedSecondaryEnd,
            overlay.OpenLaneStart,
            overlay.OpenLaneEnd,
            overlay.DiggerSpot
        };

        foreach (var pt in points)
        {
            Assert.Equal(expectedY, pt.Y, precision: 4);
            Assert.InRange(pt.X, -court.HalfWidth, court.HalfWidth);
            Assert.InRange(pt.Z, -court.HalfLength, court.HalfLength);
        }
    }

    [Theory]
    [InlineData(CourtSide.TeamA)]
    [InlineData(CourtSide.TeamB)]
    public void PlanFunnelDefense_WorksForBothCourtSidesWithMatchingZSigns(CourtSide side)
    {
        var court = CourtSpec.Default4v4;
        var team = CreateTeam(side, wit: 82f);
        var positions = DefaultPositions(side, court);
        float s = (int)side;
        var attackSpot = new Vec3(court.HalfWidth * 0.70f, 0f, -s * court.HalfLength * 0.14f);

        var plan = BlockBrain.PlanFunnelDefense(
            team,
            positions,
            attackSpot,
            court,
            BlockOrder.Read,
            BlockFunnelOrder.TakeCross);

        Assert.NotEmpty(plan.BlockerAssignments);
        Assert.NotEmpty(plan.BackcourtDiggers);

        foreach (var blocker in plan.BlockerAssignments)
        {
            Assert.True(blocker.TargetSpot.Z * s > 0f);
        }

        foreach (var digger in plan.BackcourtDiggers)
        {
            Assert.True(digger.TargetSpot.Z * s > 0f);
        }

        Assert.True(plan.Overlay.BlockedLaneEnd.Z * s > 0f);
        Assert.True(plan.Overlay.OpenLaneEnd.Z * s > 0f);
        Assert.True(plan.Overlay.DiggerSpot.Z * s > 0f);
    }
}
