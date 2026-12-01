using System;
using System.IO;
using System.Text.Json;
using Spiker.Core.AI.Foundation;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public sealed class NaturalMovementTests
{
    [Fact]
    public void Agility_MonotonicallyIncreasesAccelDecelAndTurnRate_AndFatigueReducesThem()
    {
        var lowAgi = new PlayerStats(60, 35, 60, 60, 60).ToPhysicalProfile();
        var highAgi = new PlayerStats(60, 92, 60, 60, 60).ToPhysicalProfile();
        var fatiguedHighAgi = new PlayerStats(60, 92, 60, 60, 60, StaminaRatio: 0.15f).ToPhysicalProfile();

        Assert.True(highAgi.Acceleration > lowAgi.Acceleration);
        Assert.True(highAgi.Deceleration > lowAgi.Deceleration);
        Assert.True(highAgi.TurnRateRadPerSec > lowAgi.TurnRateRadPerSec);
        Assert.True(highAgi.Deceleration > highAgi.Acceleration);

        Assert.True(fatiguedHighAgi.Deceleration < highAgi.Deceleration);
        Assert.True(fatiguedHighAgi.TurnRateRadPerSec < highAgi.TurnRateRadPerSec);
    }

    [Fact]
    public void LocomotionSolver_GaitHysteresisPreventsBoundaryFlicker_AndSupportsWalkMode()
    {
        var court = CourtSpec.Default4v4;
        var profile = new PlayerStats(70, 75, 70, 70, 70).ToPhysicalProfile();
        var agentPos = new Vec3(0f, 0f, -3.0f);
        var ballPos = new Vec3(0f, 2.5f, 3.0f); // straight ahead -> netYaw = 0

        // Direction right inside the hysteresis deadband (fwdDot = 0.40, below 0.45 but above 0.45 - 0.12 = 0.33)
        var borderDir = new Vec3(MathF.Sqrt(1f - 0.40f * 0.40f), 0f, 0.40f);

        var heldForward = LocomotionSolver.EvaluateFootwork(
            agentPos, borderDir, 2.0f, ballPos, CourtSide.TeamA, false, false, court, profile,
            previousGait: MovementGait.ForwardRun);
        var heldShuffle = LocomotionSolver.EvaluateFootwork(
            agentPos, borderDir, 2.0f, ballPos, CourtSide.TeamA, false, false, court, profile,
            previousGait: MovementGait.SideShuffleLeft);

        Assert.Equal(MovementGait.ForwardRun, heldForward.Gait);
        Assert.Equal(MovementGait.SideShuffleLeft, heldShuffle.Gait);

        var walk = LocomotionSolver.EvaluateFootwork(
            agentPos, borderDir, 2.0f, ballPos, CourtSide.TeamA, false, false, court, profile,
            isWalking: true);
        Assert.Equal(MovementGait.Walk, walk.Gait);
        Assert.Equal(StatScalingConfig.Default.WalkSpeedRatio, walk.SpeedMultiplier, precision: 3);
    }

    [Fact]
    public void FoundationControl_RoundsWaypointCornersInsideLookahead()
    {
        var court = CourtSpec.Default4v4;
        var profile = new PlayerStats(70, 80, 70, 70, 70).ToPhysicalProfile();
        var agentPos = new Vec3(0f, 0f, -4.0f);
        var currentVel = new Vec3(0f, 0f, 5.0f); // lookahead = 5.0 * 0.24 = 1.20m
        var wp1 = new Vec3(0f, 0f, -3.5f);       // 0.5m ahead (< lookahead)
        var wp2 = new Vec3(2.5f, 0f, -3.5f);     // 90-degree right turn (+X)
        var ballPos = new Vec3(0f, 3.0f, 2.0f);

        var withoutNext = FoundationControl.StepGroundedMotion(
            agentPos, currentVel, wp1, hasMoreWaypoints: true, ballPos, 0, CourtSide.TeamA,
            false, false, 0.05f, court, profile, Array.Empty<(int, Vec3)>());
        var withNext = FoundationControl.StepGroundedMotion(
            agentPos, currentVel, wp1, hasMoreWaypoints: true, ballPos, 0, CourtSide.TeamA,
            false, false, 0.05f, court, profile, Array.Empty<(int, Vec3)>(),
            nextWaypoint: wp2);

        Assert.True(withNext.DesiredVelocity.X > withoutNext.DesiredVelocity.X + 0.1f,
            "Steering should bend smoothly toward the next waypoint inside lookahead distance.");
    }

    [Fact]
    public void FoundationControl_ComputeSplitStep_HighWitHasSmallerTimingErrorThanLowWit()
    {
        var lowWit = new PlayerStats(65, 65, 65, 65, 30);
        var highWit = new PlayerStats(65, 65, 65, 65, 95);

        float lowMaxDelay = 0f;
        float highMaxDelay = 0f;
        for (int seed = 1; seed <= 24; seed++)
        {
            var lowPlan = FoundationControl.ComputeSplitStep(lowWit, 9.81f, seed);
            var highPlan = FoundationControl.ComputeSplitStep(highWit, 9.81f, seed);
            Assert.True(lowPlan.HopVelocityY > 0.5f && lowPlan.FlightDurationSec > 0.1f);
            lowMaxDelay = MathF.Max(lowMaxDelay, lowPlan.PostLandReactionDelaySec);
            highMaxDelay = MathF.Max(highMaxDelay, highPlan.PostLandReactionDelaySec);
        }

        Assert.True(highMaxDelay < lowMaxDelay * 0.35f,
            $"High Wit max split-step delay ({highMaxDelay:F3}s) should be much smaller than low Wit ({lowMaxDelay:F3}s).");
    }

    [Fact]
    public void RigPoseSolver_StridePhaseScalesWithSpeedAndLegLength_AndAppliesAccelLeanAndIdleStates()
    {
        var shortRig = RigConfig.FromBodyProfile(new BodyProfile(1.65f, 1.0f, BodyBuild.Slim));
        var tallRig = RigConfig.FromBodyProfile(new BodyProfile(2.02f, 1.0f, BodyBuild.Power));

        float slowDelta = RigPoseSolver.ComputeStridePhaseDelta(2.0f, 0.1f, shortRig);
        float fastDelta = RigPoseSolver.ComputeStridePhaseDelta(6.0f, 0.1f, shortRig);
        float tallFastDelta = RigPoseSolver.ComputeStridePhaseDelta(6.0f, 0.1f, tallRig);

        Assert.Equal(slowDelta * 3f, fastDelta, precision: 3);
        Assert.True(tallFastDelta < fastDelta, "Longer legs cover more ground per stride -> lower cadence at same speed.");

        var neutralRun = RigPoseSolver.Solve(new RigPoseInput(
            PlayerPoseAction.Run, 0.2f, 0.5f, 5.0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f,
            LocalForwardAccel: 0f, LocalLeftAccel: 0f));
        var accelTurnRun = RigPoseSolver.Solve(new RigPoseInput(
            PlayerPoseAction.Run, 0.2f, 0.5f, 5.0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f,
            LocalForwardAccel: 10f, LocalLeftAccel: 8f));

        Assert.True(accelTurnRun.TorsoEulerRad.X > neutralRun.TorsoEulerRad.X);
        Assert.True(accelTurnRun.TorsoEulerRad.Z < neutralRun.TorsoEulerRad.Z);

        var readyIdle = RigPoseSolver.Solve(new RigPoseInput(
            PlayerPoseAction.Idle, 0f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f));
        var relaxedIdle = RigPoseSolver.Solve(new RigPoseInput(
            PlayerPoseAction.RelaxedIdle, 0f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f));
        Assert.True(relaxedIdle.HipsOffset.Y > readyIdle.HipsOffset.Y,
            "RelaxedIdle should stand taller than athletic ReadyIdle.");
    }

    [Fact]
    public void BalanceJson_ContainsAllNaturalMovementKeys_MatchingDefaults()
    {
        string path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "godot", "config", "balance.json"));
        Assert.True(File.Exists(path), $"Expected balance.json at {path}");

        string json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var loaded = StatScalingConfig.FromJson(json);

        Assert.True(root.TryGetProperty("DecelBase", out _));
        Assert.True(root.TryGetProperty("TurnRateBaseRadPerSec", out _));
        Assert.True(root.TryGetProperty("GaitHysteresisMargin", out _));
        Assert.True(root.TryGetProperty("SplitStepHopHeightMeters", out _));
        Assert.True(root.TryGetProperty("BetweenRallyTimeoutSec", out _));
        Assert.True(root.TryGetProperty("StrideLengthLegRatio", out _));
        Assert.Equal(StatScalingConfig.Default, loaded);
    }
}
