using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class PerceptionAiTests
{
    [Fact]
    public void SampleInterval_HighWitSamplesFasterThanLowWit()
    {
        float lowInterval = PlayerPerception.SampleInterval(30f);
        float highInterval = PlayerPerception.SampleInterval(95f);

        Assert.True(highInterval < lowInterval, $"High Wit ({highInterval:F3}s) should sample faster than Low Wit ({lowInterval:F3}s)");
        Assert.InRange(highInterval, 0.07f, 0.12f);
        Assert.InRange(lowInterval, 0.18f, 0.23f);
    }

    [Fact]
    public void EstimateBallLanding_NoiseShrinksWithCloserDistanceAndHigherWit()
    {
        var court = CourtSpec.Default4v4;
        var vel = new Vec3(0.5f, 3.8f, 11.5f);
        var farPos = new Vec3(0f, 2.4f, -5.5f);
        float tMid = 0.55f;
        var closePos = BallTrajectory.PredictPosition(farPos, vel, tMid, court.Gravity);
        var closeVel = new Vec3(vel.X, vel.Y - court.Gravity * tMid, vel.Z);

        var farLow = PlayerPerception.EstimateBallLanding(farPos, vel, 1.05f, court.Gravity, wit: 35f, new Random(42));
        var closeLow = PlayerPerception.EstimateBallLanding(closePos, closeVel, 1.05f, court.Gravity, wit: 35f, new Random(42));
        var farHigh = PlayerPerception.EstimateBallLanding(farPos, vel, 1.05f, court.Gravity, wit: 95f, new Random(42));

        Assert.True(farLow.HasValue && closeLow.HasValue && farHigh.HasValue);
        Assert.True(closeLow.Value.NoiseRadiusMeters < farLow.Value.NoiseRadiusMeters,
            "Perception noise should shrink as the ball gets closer");
        Assert.True(farHigh.Value.NoiseRadiusMeters < farLow.Value.NoiseRadiusMeters,
            "High Wit should perceive the ball more tightly than Low Wit");
    }

    [Fact]
    public void EstimateBallLanding_TopspinMagnusDropLandsShorterThanStandardGravityEarlyRead()
    {
        var court = CourtSpec.Default4v4;
        var aero = AerodynamicsConfig.Default;
        var serveFrom = new Vec3(0f, 2.8f, -court.HalfLength - 0.5f);
        var trueTarget = new Vec3(0f, court.BallRadius, court.HalfLength * 0.72f);

        float magnusG = court.Gravity + aero.JumpServeMagnusDrop;
        var (vel, _) = BallTrajectory.SolvePassingThroughNet(
            serveFrom, trueTarget, court.NetHeight + 0.35f, magnusG);

        // Receiver does NOT know about Magnus dip and predicts strictly under standard gravity (9.81)
        var earlyPerceived = BallTrajectory.PredictLanding(serveFrom, vel, court.BallRadius, court.Gravity);
        var actualMagnusLanding = BallTrajectory.PredictLanding(serveFrom, vel, court.BallRadius, magnusG);

        Assert.True(earlyPerceived.HasValue && actualMagnusLanding.HasValue);
        Assert.True(actualMagnusLanding.Value.Position.Z < earlyPerceived.Value.Position.Z - 0.45f,
            $"Topspin ball should actually drop noticeably shorter ({actualMagnusLanding.Value.Position.Z:F2}m) than early standard-gravity read ({earlyPerceived.Value.Position.Z:F2}m)");
    }

    [Fact]
    public void ResolveReceiverCoordination_SeamBallCausesContentionForLowWitButCleanMineForHighWit()
    {
        var lowTeam = TeamPresets.CreateMedium(CourtSide.TeamB, TeamComp.Balanced);
        var highTeam = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);

        // Place two players symmetrically on either side of a seam spot at X = 0, Z = 3.5
        var seamSpot = new Vec3(0f, 1.05f, 3.5f);
        var positions = new List<Vec3>
        {
            new(-1.35f, 0f, 3.5f),
            new(1.38f, 0f, 3.5f),
            new(-3.2f, 0f, 1.0f),
            new(3.2f, 0f, 1.0f)
        };
        var spots = new List<Vec3?> { seamSpot, seamSpot, seamSpot, seamSpot };

        // Make low-Wit players explicitly low Wit so seam confusion window is wide
        var lowRoster = lowTeam.Roster
            .Select(p => p with { Stats = p.Stats with { Wit = 35f, Agility = 60f } })
            .ToList();
        var veryLowTeam = new TeamDef(lowTeam.Name, lowTeam.Side, lowRoster);

        // Make high-Wit players explicitly high Wit with slight distance advantage (0.38m)
        var highPositions = new List<Vec3>
        {
            new(-1.20f, 0f, 3.5f),
            new(1.58f, 0f, 3.5f),
            new(-3.2f, 0f, 1.0f),
            new(3.2f, 0f, 1.0f)
        };
        var highRoster = highTeam.Roster
            .Select(p => p with { Stats = p.Stats with { Wit = 95f, Agility = 88f } })
            .ToList();
        var eliteTeam = new TeamDef(highTeam.Name, highTeam.Side, highRoster);

        var lowRes = PlayerPerception.ResolveReceiverCoordination(veryLowTeam, positions, spots);
        var highRes = PlayerPerception.ResolveReceiverCoordination(eliteTeam, highPositions, spots);

        Assert.True(lowRes.IsSeamContested, "Two equidistant low-Wit receivers should contest a Seam ball");
        Assert.True(lowRes.SecondaryIndex >= 0);

        Assert.False(highRes.IsSeamContested, "High-Wit receivers should resolve a 0.38m gap cleanly with MINE!");
        Assert.True(highRes.PrimaryCalledMine);
        Assert.Equal(-1, highRes.SecondaryIndex);
    }

    [Fact]
    public void EvaluateBlockerSight_CommitBlockerIsFakedOutByMiddleDecoyWhenLiveSetFliesToWing()
    {
        var court = CourtSpec.Default4v4;
        var defTeam = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);
        var defPositions = Formations.GetBasePositions(defTeam, court);

        // Phase A (pre-set): opponent MB runs a real Decoy right down the center (X = 0.05) while WS approaches wing (X = 2.9)
        var oppApproaches = new List<Vec3>
        {
            new(0.05f, 0f, -0.8f),
            new(2.90f, 0f, -1.2f)
        };

        var preSet = PlayerPerception.EvaluateBlockerSight(
            defTeam, defPositions,
            observedBallPos: null, observedBallVel: null,
            approachingOppFrontPositions: oppApproaches,
            court: court, mbOrder: BlockOrder.Commit,
            ballReleasedBySetter: false, committedX: null);

        Assert.NotEmpty(preSet.Assignments);
        Assert.InRange(preSet.PerceivedAttackX, -0.5f, 0.5f);

        // Phase B (post-set): setter actually releases the ball toward the RIGHT WING (X = +2.85)
        var setFrom = new Vec3(0.4f, 2.2f, -0.7f);
        var wingTarget = new Vec3(2.85f, 2.85f, -0.7f);
        var (setVel, _) = BallTrajectory.SolveForApexHeight(setFrom, wingTarget, 4.1f, court.Gravity);

        var postSet = PlayerPerception.EvaluateBlockerSight(
            defTeam, defPositions,
            observedBallPos: setFrom, observedBallVel: setVel,
            approachingOppFrontPositions: Array.Empty<Vec3>(),
            court: court, mbOrder: BlockOrder.Commit,
            ballReleasedBySetter: true, committedX: preSet.PerceivedAttackX);

        Assert.True(postSet.WasFakedOut, "Commit MB pulled by center decoy should be flagged WasFakedOut when live set goes to wing");
        Assert.True(postSet.FakedBlockerIndex >= 0);
        float expectedFakePenalty = BlockBrain.ComputeCommitFakePenaltySec(defTeam.Roster[postSet.FakedBlockerIndex].Stats);
        Assert.Contains(postSet.Assignments, b => b.PlayerIndex == postSet.FakedBlockerIndex && b.ExtraReactionDelaySec >= expectedFakePenalty - 0.001f);
        Assert.True(postSet.PerceivedAttackX > 2.0f, $"Blocker should read wing lane from live ball vel, got X={postSet.PerceivedAttackX:F2}");
    }

    [Fact]
    public void EvaluateBlockerSight_ReadBlockerIgnoresPreSetDecoyAndReadsLiveSetWithoutFakePenalty()
    {
        var court = CourtSpec.Default4v4;
        var defTeam = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);
        var defPositions = Formations.GetBasePositions(defTeam, court);

        var preSet = PlayerPerception.EvaluateBlockerSight(
            defTeam, defPositions,
            observedBallPos: null, observedBallVel: null,
            approachingOppFrontPositions: new[] { new Vec3(0f, 0f, -0.8f) },
            court: court, mbOrder: BlockOrder.Read,
            ballReleasedBySetter: false, committedX: null);

        Assert.Empty(preSet.Assignments);

        var setFrom = new Vec3(0.4f, 2.2f, -0.7f);
        var wingTarget = new Vec3(2.85f, 2.85f, -0.7f);
        var (setVel, _) = BallTrajectory.SolveForApexHeight(setFrom, wingTarget, 4.1f, court.Gravity);

        var postSet = PlayerPerception.EvaluateBlockerSight(
            defTeam, defPositions,
            observedBallPos: setFrom, observedBallVel: setVel,
            approachingOppFrontPositions: Array.Empty<Vec3>(),
            court: court, mbOrder: BlockOrder.Read,
            ballReleasedBySetter: true, committedX: null);

        Assert.False(postSet.WasFakedOut);
        Assert.All(postSet.Assignments, b => Assert.Equal(0f, b.ExtraReactionDelaySec));
    }
}
