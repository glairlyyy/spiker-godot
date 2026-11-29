using System;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

/// <summary>
/// Deterministic xUnit tests covering pro volleyball footwork (<see cref="LocomotionSolver"/>),
/// procedural rig gaits &amp; head look-at (<see cref="RigPoseSolver"/>), wide-arc wing approach runways,
/// kinetic approach momentum (<see cref="JumpTiming"/> &amp; <see cref="RallyBrain"/>), and stat/JSON scaling.
/// </summary>
public class LocomotionAndMomentumTests
{
    private static float AngleDeltaRad(float a, float b)
    {
        float diff = (a - b) % (2f * MathF.PI);
        if (diff > MathF.PI) diff -= 2f * MathF.PI;
        if (diff < -MathF.PI) diff += 2f * MathF.PI;
        return MathF.Abs(diff);
    }

    private static RigPoseInput MakeRigInput(
        PlayerPoseAction action,
        float moveCyclePhase = 1.1f,
        float horizontalSpeed = 4.2f,
        float headLookYawRad = 0f,
        float headLookPitchRad = 0f) =>
        new(
            Action: action,
            ActionElapsedSec: 0.25f,
            MoveCyclePhase: moveCyclePhase,
            HorizontalSpeed: horizontalSpeed,
            VerticalVelocity: 0f,
            FacingYawRad: 0f,
            SwingFactor: 0.85f,
            LoadDepthFactor: 0.85f,
            DiveReachMeters: 1.5f,
            BlockPressTiltDeg: 36f,
            IsRightHanded: true,
            HeadLookYawRad: headLookYawRad,
            HeadLookPitchRad: headLookPitchRad);

    [Fact]
    public void Locomotion_ShortRetreatSelectsBackpedal_FacingCourtWithScaledSpeed()
    {
        var court = CourtSpec.Default4v4;
        var scaling = StatScalingConfig.Default;
        var lowAgiProfile = new PlayerStats(60f, 35f, 60f, 50f, 60f).ToPhysicalProfile(scaling);
        var highAgiProfile = new PlayerStats(60f, 95f, 60f, 85f, 60f).ToPhysicalProfile(scaling);
        float shortDist = MathF.Min(1.5f, court.HalfLength * scaling.TurnSprintDistanceThresholdRatio * 0.5f);

        // TeamA (Z < 0, net toward +Z) retreating toward own endline (-Z)
        var decisionLowA = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -2.0f),
            desiredMoveDir: new Vec3(0f, 0f, -1f),
            distToTarget: shortDist,
            ballPos: new Vec3(0f, 3.0f, 2.0f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: lowAgiProfile,
            scaling: scaling);

        var decisionHighA = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -2.0f),
            desiredMoveDir: new Vec3(0f, 0f, -1f),
            distToTarget: shortDist,
            ballPos: new Vec3(0f, 3.0f, 2.0f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: highAgiProfile,
            scaling: scaling);

        Assert.Equal(MovementGait.Backpedal, decisionLowA.Gait);
        Assert.Equal(MovementGait.Backpedal, decisionHighA.Gait);
        Assert.False(decisionLowA.IsTurnAndSprint);
        Assert.False(decisionHighA.IsTurnAndSprint);

        // Player keeps facing court/ball (+Z = yaw 0), never turning their back on a short retreat
        Assert.True(AngleDeltaRad(decisionHighA.TargetFacingYawRad, 0f) < MathF.PI * 0.45f);
        Assert.Equal(lowAgiProfile.BackpedalSpeedRatio, decisionLowA.SpeedMultiplier, precision: 3);
        Assert.Equal(highAgiProfile.BackpedalSpeedRatio, decisionHighA.SpeedMultiplier, precision: 3);
        Assert.True(decisionHighA.SpeedMultiplier > decisionLowA.SpeedMultiplier);
        Assert.True(decisionHighA.SpeedMultiplier < 1.0f);

        // TeamB (Z > 0, net toward -Z) retreating toward +Z also backpedals facing the net (-Z = yaw PI)
        var decisionB = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, 2.0f),
            desiredMoveDir: new Vec3(0f, 0f, 1f),
            distToTarget: shortDist,
            ballPos: new Vec3(0f, 3.0f, -2.0f),
            side: CourtSide.TeamB,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: highAgiProfile,
            scaling: scaling);

        Assert.Equal(MovementGait.Backpedal, decisionB.Gait);
        Assert.False(decisionB.IsTurnAndSprint);
        Assert.True(AngleDeltaRad(decisionB.TargetFacingYawRad, MathF.PI) < MathF.PI * 0.45f);
    }

    [Fact]
    public void Locomotion_LateralShiftSelectsSideShuffleLeftAndRight_KeepingHipsSquareToNet()
    {
        var court = CourtSpec.Default4v4;
        var scaling = StatScalingConfig.Default;
        var lowAgiProfile = new PlayerStats(65f, 35f, 65f, 50f, 65f).ToPhysicalProfile(scaling);
        var highAgiProfile = new PlayerStats(65f, 95f, 65f, 85f, 65f).ToPhysicalProfile(scaling);

        // Right-handed Y-up (+Z forward toward net for TeamA, +X left, -X right)
        var leftShift = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -0.55f),
            desiredMoveDir: new Vec3(1f, 0f, 0f),
            distToTarget: 1.8f,
            ballPos: new Vec3(0f, 3.2f, 1.4f),
            side: CourtSide.TeamA,
            isBlocking: true,
            isCurvedApproach: false,
            court: court,
            profile: highAgiProfile,
            scaling: scaling);

        var rightShift = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -0.55f),
            desiredMoveDir: new Vec3(-1f, 0f, 0f),
            distToTarget: 1.8f,
            ballPos: new Vec3(0f, 3.2f, 1.4f),
            side: CourtSide.TeamA,
            isBlocking: true,
            isCurvedApproach: false,
            court: court,
            profile: highAgiProfile,
            scaling: scaling);

        var slowLeftShift = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -0.55f),
            desiredMoveDir: new Vec3(1f, 0f, 0f),
            distToTarget: 1.8f,
            ballPos: new Vec3(0f, 3.2f, 1.4f),
            side: CourtSide.TeamA,
            isBlocking: true,
            isCurvedApproach: false,
            court: court,
            profile: lowAgiProfile,
            scaling: scaling);

        Assert.Equal(MovementGait.SideShuffleLeft, leftShift.Gait);
        Assert.Equal(MovementGait.SideShuffleRight, rightShift.Gait);
        Assert.False(leftShift.IsTurnAndSprint);
        Assert.False(rightShift.IsTurnAndSprint);
        Assert.True(AngleDeltaRad(leftShift.TargetFacingYawRad, 0f) < 0.35f);
        Assert.True(AngleDeltaRad(rightShift.TargetFacingYawRad, 0f) < 0.35f);
        Assert.Equal(highAgiProfile.SideShuffleSpeedRatio, leftShift.SpeedMultiplier, precision: 3);
        Assert.Equal(highAgiProfile.SideShuffleSpeedRatio, rightShift.SpeedMultiplier, precision: 3);
        Assert.Equal(lowAgiProfile.SideShuffleSpeedRatio, slowLeftShift.SpeedMultiplier, precision: 3);
        Assert.True(leftShift.SpeedMultiplier > slowLeftShift.SpeedMultiplier);
        Assert.True(leftShift.SpeedMultiplier < 1.0f);
    }

    [Fact]
    public void Locomotion_ForwardApproachAndIdle_SelectExpectedGaits()
    {
        var court = CourtSpec.Default4v4;
        var profile = new PlayerStats(80f, 84f, 76f, 80f, 80f).ToPhysicalProfile();

        var forwardApproach = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(-2.5f, 0f, -3.8f),
            desiredMoveDir: new Vec3(0f, 0f, 1f),
            distToTarget: 2.6f,
            ballPos: new Vec3(-2.2f, 3.4f, -0.9f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: profile);

        Assert.Equal(MovementGait.ForwardRun, forwardApproach.Gait);
        Assert.False(forwardApproach.IsTurnAndSprint);
        Assert.Equal(1.0f, forwardApproach.SpeedMultiplier, precision: 3);
        Assert.True(AngleDeltaRad(forwardApproach.TargetFacingYawRad, 0f) < 0.35f);

        var idle = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -3.5f),
            desiredMoveDir: Vec3.Zero,
            distToTarget: 0f,
            ballPos: new Vec3(0f, 3.0f, 2.0f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: profile);

        Assert.Equal(MovementGait.Idle, idle.Gait);
        Assert.False(idle.IsTurnAndSprint);
    }

    [Fact]
    public void Locomotion_LongEmergencyRetreatAndCurvedSlide_TriggerTurnAndSprint()
    {
        var court = CourtSpec.Default4v4;
        var scaling = StatScalingConfig.Default;
        var profile = new PlayerStats(78f, 86f, 75f, 80f, 82f).ToPhysicalProfile(scaling);
        float longRetreatDist = MathF.Max(7.0f, court.HalfLength * (scaling.TurnSprintDistanceThresholdRatio + 0.35f));

        // Long emergency retreat deep to the endline forces Turn-and-Sprint at full speed
        var emergencyRetreat = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0f, 0f, -1.0f),
            desiredMoveDir: new Vec3(0f, 0f, -1f),
            distToTarget: longRetreatDist,
            ballPos: new Vec3(0f, 4.5f, -6.5f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: profile,
            scaling: scaling);

        Assert.True(emergencyRetreat.IsTurnAndSprint);
        Assert.Equal(MovementGait.ForwardRun, emergencyRetreat.Gait);
        Assert.True(emergencyRetreat.SpeedMultiplier >= 0.99f);
        Assert.True(AngleDeltaRad(emergencyRetreat.TargetFacingYawRad, MathF.PI) < 0.40f);

        // Curved Slide approach behind the setter also uses Turn-and-Sprint forward drive
        var curvedSlide = LocomotionSolver.EvaluateFootwork(
            agentPos: new Vec3(0.4f, 0f, -1.4f),
            desiredMoveDir: new Vec3(-0.92f, 0f, 0.39f).Normalized(),
            distToTarget: 2.2f,
            ballPos: new Vec3(-1.8f, 3.3f, -0.9f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: true,
            court: court,
            profile: profile,
            scaling: scaling);

        Assert.True(curvedSlide.IsTurnAndSprint);
        Assert.Equal(MovementGait.ForwardRun, curvedSlide.Gait);
        Assert.True(curvedSlide.SpeedMultiplier >= 0.99f);
    }

    [Fact]
    public void Locomotion_HeadLookAtTracksHighAndLateralBallsWithinAnatomicalLimits()
    {
        var court = CourtSpec.Default4v4;
        var profile = new PlayerStats(75f, 80f, 75f, 78f, 82f).ToPhysicalProfile();
        var agentPos = new Vec3(0f, 0f, -3.0f);

        var highLeftBall = LocomotionSolver.EvaluateFootwork(
            agentPos: agentPos,
            desiredMoveDir: Vec3.Zero,
            distToTarget: 0f,
            ballPos: new Vec3(2.4f, 6.5f, -0.5f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: profile);

        var highRightBall = LocomotionSolver.EvaluateFootwork(
            agentPos: agentPos,
            desiredMoveDir: Vec3.Zero,
            distToTarget: 0f,
            ballPos: new Vec3(-2.4f, 6.5f, -0.5f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: profile);

        var lowFrontBall = LocomotionSolver.EvaluateFootwork(
            agentPos: agentPos,
            desiredMoveDir: Vec3.Zero,
            distToTarget: 0f,
            ballPos: new Vec3(0f, 0.20f, -0.5f),
            side: CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court: court,
            profile: profile);

        // Lateral ball tracking reverses head yaw sign and stays within human neck limits
        Assert.True(MathF.Abs(highLeftBall.HeadLookYawRad) > 0.10f);
        Assert.True(MathF.Abs(highRightBall.HeadLookYawRad) > 0.10f);
        Assert.True(highLeftBall.HeadLookYawRad * highRightBall.HeadLookYawRad < 0f);
        Assert.True(MathF.Abs(highLeftBall.HeadLookYawRad) <= 1.35f);
        Assert.True(MathF.Abs(highRightBall.HeadLookYawRad) <= 1.35f);

        // High ball vs low floor ball reverses head pitch sign and stays clamped
        Assert.True(MathF.Abs(highLeftBall.HeadLookPitchRad) > 0.15f);
        Assert.True(MathF.Abs(lowFrontBall.HeadLookPitchRad) > 0.10f);
        Assert.True(highLeftBall.HeadLookPitchRad * lowFrontBall.HeadLookPitchRad < 0f);
        Assert.True(MathF.Abs(highLeftBall.HeadLookPitchRad) <= 1.25f);
        Assert.True(MathF.Abs(lowFrontBall.HeadLookPitchRad) <= 1.25f);
    }

    [Fact]
    public void RigPoseSolver_BackpedalAndSideShuffleGaits_ProduceDistinctArticulatedPoses()
    {
        var runPose = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.Run));
        var backpedalPose = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.Backpedal));
        var shuffleLeftPose = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.SideShuffleLeft));
        var shuffleRightPose = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.SideShuffleRight));

        Assert.NotEqual(runPose, backpedalPose);
        Assert.NotEqual(runPose, shuffleLeftPose);
        Assert.NotEqual(runPose, shuffleRightPose);
        Assert.NotEqual(backpedalPose, shuffleLeftPose);
        Assert.NotEqual(backpedalPose, shuffleRightPose);
        Assert.NotEqual(shuffleLeftPose, shuffleRightPose);

        // Every locomotion gait articulates knees/hips below neutral standing posture
        Assert.True(backpedalPose.LeftKneeEulerRad.X > 0f || backpedalPose.RightKneeEulerRad.X > 0f);
        Assert.True(shuffleLeftPose.LeftKneeEulerRad.X > 0f || shuffleLeftPose.RightKneeEulerRad.X > 0f);
        Assert.True(shuffleRightPose.LeftKneeEulerRad.X > 0f || shuffleRightPose.RightKneeEulerRad.X > 0f);
    }

    [Fact]
    public void RigPoseSolver_HeadLookAt_AppliesAndClampsHeadEulerRad()
    {
        var neutral = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.Idle, moveCyclePhase: 0f, horizontalSpeed: 0f, headLookYawRad: 0f, headLookPitchRad: 0f));
        var lookPos = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.Idle, moveCyclePhase: 0f, horizontalSpeed: 0f, headLookYawRad: 0.45f, headLookPitchRad: 0.35f));
        var lookNeg = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.Idle, moveCyclePhase: 0f, horizontalSpeed: 0f, headLookYawRad: -0.45f, headLookPitchRad: -0.35f));
        var extreme = RigPoseSolver.Solve(MakeRigInput(PlayerPoseAction.Idle, moveCyclePhase: 0f, horizontalSpeed: 0f, headLookYawRad: 3.0f, headLookPitchRad: 3.0f));

        float deltaPosYaw = lookPos.HeadEulerRad.Y - neutral.HeadEulerRad.Y;
        float deltaNegYaw = lookNeg.HeadEulerRad.Y - neutral.HeadEulerRad.Y;
        float deltaPosPitch = lookPos.HeadEulerRad.X - neutral.HeadEulerRad.X;
        float deltaNegPitch = lookNeg.HeadEulerRad.X - neutral.HeadEulerRad.X;

        Assert.True(MathF.Abs(deltaPosYaw) > 0.10f);
        Assert.True(MathF.Abs(deltaPosPitch) > 0.10f);
        Assert.True(deltaPosYaw * deltaNegYaw < 0f);
        Assert.True(deltaPosPitch * deltaNegPitch < 0f);

        // Extreme angles are clamped to anatomical limits rather than spinning the head 170+ degrees
        Assert.True(MathF.Abs(extreme.HeadEulerRad.Y) < 1.60f);
        Assert.True(MathF.Abs(extreme.HeadEulerRad.X) < 1.30f);
        Assert.True(MathF.Abs(extreme.HeadEulerRad.Y) >= MathF.Abs(lookPos.HeadEulerRad.Y));
        Assert.True(MathF.Abs(extreme.HeadEulerRad.X) >= MathF.Abs(lookPos.HeadEulerRad.X));
    }

    [Fact]
    public void Formations_WideArcApproachStartSpot_FlaresOutsideSidelineAndScalesWithAgility()
    {
        var court = CourtSpec.Default4v4;
        var lowAgiProfile = new PlayerStats(75f, 35f, 70f, 70f, 70f).ToPhysicalProfile();
        var highAgiProfile = new PlayerStats(75f, 96f, 70f, 90f, 70f).ToPhysicalProfile();

        Assert.True(highAgiProfile.WideArcApproachWidthRatio > lowAgiProfile.WideArcApproachWidthRatio);

        // TeamA Front-Row Wing Spiker (index 0 in Balanced preset)
        var teamA = TeamPresets.CreateHigh(CourtSide.TeamA);
        var takeoffA = Formations.AttackSpot(teamA, playerIndex: 0, court, isFrontRow: true);

        var lowStartA = Formations.WideArcApproachStartSpot(takeoffA, CourtSide.TeamA, court, lowAgiProfile.WideArcApproachWidthRatio);
        var highStartA = Formations.WideArcApproachStartSpot(takeoffA, CourtSide.TeamA, court, highAgiProfile.WideArcApproachWidthRatio);

        Assert.True(MathF.Abs(lowStartA.X) > court.HalfWidth);
        Assert.True(MathF.Abs(highStartA.X) > court.HalfWidth);
        Assert.True(MathF.Abs(highStartA.X) > MathF.Abs(lowStartA.X));
        Assert.Equal(MathF.Sign(takeoffA.X), MathF.Sign(highStartA.X));
        Assert.True(highStartA.Z < takeoffA.Z); // Deeper back on TeamA's side (Z < 0)

        // Symmetric check for TeamB (Z > 0)
        var teamB = TeamPresets.CreateHigh(CourtSide.TeamB);
        var takeoffB = Formations.AttackSpot(teamB, playerIndex: 0, court, isFrontRow: true);
        var highStartB = Formations.WideArcApproachStartSpot(takeoffB, CourtSide.TeamB, court, highAgiProfile.WideArcApproachWidthRatio);

        Assert.True(MathF.Abs(highStartB.X) > court.HalfWidth);
        Assert.Equal(MathF.Sign(takeoffB.X), MathF.Sign(highStartB.X));
        Assert.True(highStartB.Z > takeoffB.Z); // Deeper back on TeamB's side (Z > 0)
    }

    [Fact]
    public void JumpTiming_ApproachMomentum_RewardsNetApproachAndCurvedSlide_ZeroWhenBackingUp()
    {
        var profile = new PlayerStats(82f, 86f, 78f, 84f, 80f).ToPhysicalProfile();

        // TeamA: net is toward +Z
        float fullApproachA = JumpTiming.ComputeApproachMomentum01(new Vec3(0f, 0f, profile.MaxRunSpeed), CourtSide.TeamA, profile);
        float halfApproachA = JumpTiming.ComputeApproachMomentum01(new Vec3(0f, 0f, profile.MaxRunSpeed * 0.5f), CourtSide.TeamA, profile);
        float standingA = JumpTiming.ComputeApproachMomentum01(Vec3.Zero, CourtSide.TeamA, profile);
        float backingUpA = JumpTiming.ComputeApproachMomentum01(new Vec3(0f, 0f, -profile.MaxRunSpeed), CourtSide.TeamA, profile);

        Assert.InRange(fullApproachA, 0.90f, 1.0f);
        Assert.True(halfApproachA > 0.10f && halfApproachA < fullApproachA);
        Assert.Equal(0f, standingA, precision: 4);
        Assert.Equal(0f, backingUpA, precision: 4);

        // TeamB: net is toward -Z
        float fullApproachB = JumpTiming.ComputeApproachMomentum01(new Vec3(0f, 0f, -profile.MaxRunSpeed), CourtSide.TeamB, profile);
        float backingUpB = JumpTiming.ComputeApproachMomentum01(new Vec3(0f, 0f, profile.MaxRunSpeed), CourtSide.TeamB, profile);

        Assert.InRange(fullApproachB, 0.90f, 1.0f);
        Assert.Equal(0f, backingUpB, precision: 4);

        // Curved Slide converts lateral speed parallel to the net into kinetic approach momentum
        var lateralSlideVel = new Vec3(-profile.MaxRunSpeed * 0.95f, 0f, profile.MaxRunSpeed * 0.15f);
        float curvedSlideMom = JumpTiming.ComputeApproachMomentum01(lateralSlideVel, CourtSide.TeamA, profile, isCurvedApproach: true);
        float linearSlideMom = JumpTiming.ComputeApproachMomentum01(lateralSlideVel, CourtSide.TeamA, profile, isCurvedApproach: false);

        Assert.True(curvedSlideMom > 0.50f);
        Assert.True(curvedSlideMom > linearSlideMom);
    }

    [Fact]
    public void JumpTiming_EffectiveJumpAndEvaluateAttackerJump_AdaptToApproachMomentum()
    {
        var court = CourtSpec.Default4v4;
        var profile = new PlayerStats(84f, 86f, 78f, 86f, 82f).ToPhysicalProfile();

        float standingHeight = JumpTiming.ComputeEffectiveJumpHeight(profile, approachMomentum01: 0.0f);
        float midHeight = JumpTiming.ComputeEffectiveJumpHeight(profile, approachMomentum01: 0.5f);
        float fullHeight = JumpTiming.ComputeEffectiveJumpHeight(profile, approachMomentum01: 1.0f);

        Assert.True(standingHeight > 0.30f);
        Assert.True(standingHeight < midHeight);
        Assert.True(midHeight < fullHeight);

        // Out-of-bounds momentum inputs clamp cleanly to [0, 1]
        Assert.Equal(standingHeight, JumpTiming.ComputeEffectiveJumpHeight(profile, -0.5f), precision: 4);
        Assert.Equal(fullHeight, JumpTiming.ComputeEffectiveJumpHeight(profile, 1.5f), precision: 4);

        // Velocity matches pure kinematics sqrt(2 * g * h)
        float standingVel = JumpTiming.ComputeEffectiveJumpVelocity(profile, 0.0f, court.Gravity);
        float fullVel = JumpTiming.ComputeEffectiveJumpVelocity(profile, 1.0f, court.Gravity);

        Assert.Equal(MathF.Sqrt(2f * court.Gravity * standingHeight), standingVel, precision: 3);
        Assert.Equal(MathF.Sqrt(2f * court.Gravity * fullHeight), fullVel, precision: 3);
        Assert.True(fullVel > standingVel);

        // Strike apex height & EvaluateAttackerJump adapt TimeToPeakSec and TargetContactY to momentum
        float standingApex = JumpTiming.ComputeAttackerStrikeApexY(profile, approachMomentum01: 0.0f);
        float fullApex = JumpTiming.ComputeAttackerStrikeApexY(profile, approachMomentum01: 1.0f);
        Assert.True(fullApex > standingApex);

        // High set whose apex (4.31m) exceeds both strike heights so TargetContactY tracks strike apex directly
        var ballPos = new Vec3(-2.5f, 4.20f, -1.0f);
        var ballVel = new Vec3(0f, 1.50f, 0f);

        var standingDecision = JumpTiming.EvaluateAttackerJump(
            ballPos, ballVel,
            horizDistMeters: 0.4f,
            maxHorizTriggerMeters: 1.2f,
            attackerProfile: profile,
            sampledTimingErrorSec: 0f,
            gravity: court.Gravity,
            approachMomentum01: 0.0f);

        var fullDecision = JumpTiming.EvaluateAttackerJump(
            ballPos, ballVel,
            horizDistMeters: 0.4f,
            maxHorizTriggerMeters: 1.2f,
            attackerProfile: profile,
            sampledTimingErrorSec: 0f,
            gravity: court.Gravity,
            approachMomentum01: 1.0f);

        Assert.True(fullDecision.TimeToPeakSec > standingDecision.TimeToPeakSec);
        Assert.True(fullDecision.TargetContactY > standingDecision.TargetContactY);
        Assert.Equal(standingApex, standingDecision.TargetContactY, precision: 3);
        Assert.Equal(fullApex, fullDecision.TargetContactY, precision: 3);
    }

    [Fact]
    public void RallyBrain_ComputeSpikeAndToolSpike_HitFasterWithFullApproachMomentum()
    {
        var court = CourtSpec.Default4v4;

        // 1. Standard Spike: identical RNG seed & target, full approach vs standing jump
        var spikeAttacker = new PlayerDef(
            "WS_SPIKE",
            "AceSpiker",
            Role.WingSpiker,
            new PlayerStats(86f, 84f, 78f, 88f, 90f),
            PlayerHabits.Raw);
        var spikeContact = new Vec3(-2.6f, 3.55f, -0.75f);
        var spikeTuning = MatchTuning.Default with { SpikeMinFlightSec = 0.18f };

        var standingSpike = RallyBrain.ComputeSpike(
            spikeAttacker, spikeContact, CourtSide.TeamA, court,
            new Random(42),
            tuning: spikeTuning,
            blockerPositions: null,
            approachMomentum01: 0.0f);

        var fullApproachSpike = RallyBrain.ComputeSpike(
            spikeAttacker, spikeContact, CourtSide.TeamA, court,
            new Random(42),
            tuning: spikeTuning,
            blockerPositions: null,
            approachMomentum01: 1.0f);

        Assert.Equal(standingSpike.AimPoint, fullApproachSpike.AimPoint);
        Assert.True(fullApproachSpike.IdealVelocity.Length() > standingSpike.IdealVelocity.Length() + 0.5f);
        Assert.True(fullApproachSpike.ActualVelocity.Length() > standingSpike.ActualVelocity.Length() + 0.5f);

        // 2. Intentional Tool Spike: full approach hits measurably faster than standing
        var toolAttacker = new PlayerDef(
            "WS_TOOL",
            "ToolAce",
            Role.WingSpiker,
            new PlayerStats(92f, 90f, 80f, 92f, 88f),
            PlayerHabits.High);
        var toolContact = new Vec3(-2.6f, 3.30f, -0.80f);
        var toolAim = new ToolAimDecision(
            TargetBlockerIndex: 0,
            HandEdgeTarget: new Vec3(-2.95f, 2.88f, 0.35f),
            FloorAimPoint: new Vec3(-3.20f, court.BallRadius, 6.20f),
            EdgeOffsetX: -0.35f,
            OuterSideSign: -1f);

        var standingTool = RallyBrain.ComputeToolSpike(
            toolAttacker, toolContact, toolAim, court,
            new Random(77),
            approachMomentum01: 0.0f);

        var fullApproachTool = RallyBrain.ComputeToolSpike(
            toolAttacker, toolContact, toolAim, court,
            new Random(77),
            approachMomentum01: 1.0f);

        Assert.True(fullApproachTool.IdealVelocity.Length() > standingTool.IdealVelocity.Length() + 0.5f);
        Assert.True(fullApproachTool.ActualVelocity.Length() > standingTool.ActualVelocity.Length() + 0.5f);
    }

    [Fact]
    public void StatScalingConfig_JsonRoundTripAndPhysicalProfile_PreserveAndScaleFootworkMomentumFields()
    {
        // 1. JSON round-trip preserves all 9 footwork/momentum/wide-arc config keys
        var custom = StatScalingConfig.Default with
        {
            BackpedalSpeedBaseRatio = 0.69f,
            SideShuffleSpeedBaseRatio = 0.77f,
            TurnSprintDistanceThresholdRatio = 0.44f,
            StandingJumpBaseRatio = 0.71f,
            ApproachJumpBonusBaseRatio = 0.29f,
            FrontRowAirCarryScale = 0.62f,
            StandingSpikeSpeedBaseRatio = 0.74f,
            ApproachSpikeBonusBaseRatio = 0.26f,
            WideArcApproachBaseWidthRatio = 1.19f
        };

        string json = custom.ToJson();
        var roundTripped = StatScalingConfig.FromJson(json);

        Assert.Equal(0.69f, roundTripped.BackpedalSpeedBaseRatio, precision: 4);
        Assert.Equal(0.77f, roundTripped.SideShuffleSpeedBaseRatio, precision: 4);
        Assert.Equal(0.44f, roundTripped.TurnSprintDistanceThresholdRatio, precision: 4);
        Assert.Equal(0.71f, roundTripped.StandingJumpBaseRatio, precision: 4);
        Assert.Equal(0.29f, roundTripped.ApproachJumpBonusBaseRatio, precision: 4);
        Assert.Equal(0.62f, roundTripped.FrontRowAirCarryScale, precision: 4);
        Assert.Equal(0.74f, roundTripped.StandingSpikeSpeedBaseRatio, precision: 4);
        Assert.Equal(0.26f, roundTripped.ApproachSpikeBonusBaseRatio, precision: 4);
        Assert.Equal(1.19f, roundTripped.WideArcApproachBaseWidthRatio, precision: 4);

        // 2. PhysicalProfile scales footwork, wide-arc, and kinetic ratios monotonically by stats & fatigue
        var lowStats = new PlayerStats(35f, 35f, 35f, 35f, 35f, StaminaRatio: 1.0f).ToPhysicalProfile();
        var highFresh = new PlayerStats(95f, 95f, 95f, 95f, 95f, StaminaRatio: 1.0f).ToPhysicalProfile();
        var highFatigued = new PlayerStats(95f, 95f, 95f, 95f, 95f, StaminaRatio: 0.05f).ToPhysicalProfile();

        // Monotonic stat scaling (high > low)
        Assert.True(highFresh.BackpedalSpeedRatio > lowStats.BackpedalSpeedRatio);
        Assert.True(highFresh.SideShuffleSpeedRatio > lowStats.SideShuffleSpeedRatio);
        Assert.True(highFresh.WideArcApproachWidthRatio > lowStats.WideArcApproachWidthRatio);
        Assert.True(highFresh.StandingJumpRatio > 0f && highFresh.ApproachJumpBonusRatio > 0f);
        Assert.True(highFresh.StandingSpikeSpeedRatio > 0f && highFresh.ApproachSpikeBonusRatio > 0f);
        Assert.True(highFresh.StandingJumpRatio + highFresh.ApproachJumpBonusRatio >= lowStats.StandingJumpRatio + lowStats.ApproachJumpBonusRatio);
        Assert.True(highFresh.StandingSpikeSpeedRatio + highFresh.ApproachSpikeBonusRatio >= lowStats.StandingSpikeSpeedRatio + lowStats.ApproachSpikeBonusRatio);

        // Monotonic fatigue degradation (fatigued <= fresh on ratios and strictly < on effective physical outputs)
        Assert.True(highFatigued.BackpedalSpeedRatio <= highFresh.BackpedalSpeedRatio);
        Assert.True(highFatigued.SideShuffleSpeedRatio <= highFresh.SideShuffleSpeedRatio);
        Assert.True(highFatigued.ApproachJumpBonusRatio <= highFresh.ApproachJumpBonusRatio);
        Assert.True(highFatigued.ApproachSpikeBonusRatio <= highFresh.ApproachSpikeBonusRatio);
        Assert.True(highFatigued.WideArcApproachWidthRatio <= highFresh.WideArcApproachWidthRatio);

        Assert.True(highFatigued.MaxRunSpeed * highFatigued.BackpedalSpeedRatio < highFresh.MaxRunSpeed * highFresh.BackpedalSpeedRatio);
        Assert.True(highFatigued.MaxRunSpeed * highFatigued.SideShuffleSpeedRatio < highFresh.MaxRunSpeed * highFresh.SideShuffleSpeedRatio);
        Assert.True(JumpTiming.ComputeEffectiveJumpHeight(highFatigued, 1.0f) < JumpTiming.ComputeEffectiveJumpHeight(highFresh, 1.0f));
        Assert.True(
            highFatigued.MaxSpikeSpeed * (highFatigued.StandingSpikeSpeedRatio + highFatigued.ApproachSpikeBonusRatio)
            < highFresh.MaxSpikeSpeed * (highFresh.StandingSpikeSpeedRatio + highFresh.ApproachSpikeBonusRatio));
    }
}
