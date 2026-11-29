using System;
using System.IO;
using Spiker.Core.Animation;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class StatScalingAndJumpTimingTests
{
    private static PlayerDef MakePlayer(string id, Role role, PlayerStats stats, PlayerHabits habits = default) =>
        new(id, id, role, stats, habits);

    [Fact]
    public void StatScalingConfig_JsonRoundTrip_PreservesCustomOverrides()
    {
        var custom = StatScalingConfig.Default with
        {
            BlockSpreadBaseSec = 0.31f,
            MoraleErrorConeSwing = 0.33f,
            TopspinMaxScale = 1.35f,
            QuickRejumpMinAgility = 84f
        };

        string json = custom.ToJson();
        Assert.False(string.IsNullOrWhiteSpace(json));

        var parsed = StatScalingConfig.FromJson(json);
        Assert.Equal(custom.BlockSpreadBaseSec, parsed.BlockSpreadBaseSec, precision: 4);
        Assert.Equal(custom.MoraleErrorConeSwing, parsed.MoraleErrorConeSwing, precision: 4);
        Assert.Equal(custom.TopspinMaxScale, parsed.TopspinMaxScale, precision: 4);
        Assert.Equal(custom.QuickRejumpMinAgility, parsed.QuickRejumpMinAgility, precision: 4);
        Assert.Equal(custom, parsed);
    }

    [Fact]
    public void StatScalingConfig_LoadFromJsonFile_MissingPathFallsBackToDefault()
    {
        string missingPath = Path.Combine(Path.GetTempPath(), $"spiker_missing_scaling_{Guid.NewGuid():N}.json");

        var loaded = StatScalingConfig.LoadFromJsonFile(missingPath);

        Assert.Equal(StatScalingConfig.Default, loaded);
    }

    [Fact]
    public void PhysicalProfile_HighStats_ScaleAllDerivedCapabilitiesMonotonically()
    {
        var lowStats = new PlayerStats(35f, 35f, 35f, 35f, 35f);
        var highStats = new PlayerStats(95f, 95f, 95f, 95f, 95f);

        var low = lowStats.ToPhysicalProfile(StatScalingConfig.Default);
        var high = highStats.ToPhysicalProfile(StatScalingConfig.Default);

        Assert.True(high.ErrorConeDeg < low.ErrorConeDeg);
        Assert.True(high.BlockSpreadDurationSec < low.BlockSpreadDurationSec);
        Assert.True(high.SwingStrikeDurationSec < low.SwingStrikeDurationSec);
        Assert.True(high.SwingWindupDurationSec < low.SwingWindupDurationSec);
        Assert.True(high.SwingFollowDurationSec < low.SwingFollowDurationSec);
        Assert.True(high.DiveExtendDurationSec < low.DiveExtendDurationSec);
        Assert.True(high.DiveRecoverySec < low.DiveRecoverySec);
        Assert.True(high.LandingRecoverySec < low.LandingRecoverySec);
        Assert.True(high.JumpLoadLeadSec > 0f && low.JumpLoadLeadSec > 0f);

        Assert.True(high.BlockPressTiltDeg > low.BlockPressTiltDeg);
        Assert.True(high.ToolEdgeZoneRatio < low.ToolEdgeZoneRatio);
        Assert.True(high.SoftTouchTopZoneRatio > low.SoftTouchTopZoneRatio);
        Assert.True(high.PipeBroadJumpImpulse > low.PipeBroadJumpImpulse);
        Assert.True(high.TopspinScale > low.TopspinScale);
        Assert.True(high.FloatWobbleScale > low.FloatWobbleScale);
        Assert.True(high.StaminaRecoveryScale > low.StaminaRecoveryScale);
        Assert.True(high.StaminaDrainScale < low.StaminaDrainScale);
    }

    [Fact]
    public void PhysicalProfile_FatigueAndMorale_ScaleOutputAndPrecisionMonotonically()
    {
        var freshNeutral = new PlayerStats(80f, 82f, 75f, 80f, 78f, StaminaRatio: 1.0f, Morale: 0.5f);
        var fatigued = freshNeutral with { StaminaRatio = 0.15f };
        var zone = freshNeutral with { Morale = 1.0f };
        var tilt = freshNeutral with { Morale = 0.0f };

        var freshProf = freshNeutral.ToPhysicalProfile();
        var fatiguedProf = fatigued.ToPhysicalProfile();
        var zoneProf = zone.ToPhysicalProfile();
        var tiltProf = tilt.ToPhysicalProfile();

        // Stamina fatigue (< 40%) degrades speed, jump, strike power, reach, recovery, and accuracy
        Assert.True(fatiguedProf.ErrorConeDeg > freshProf.ErrorConeDeg);
        Assert.True(fatiguedProf.MaxRunSpeed < freshProf.MaxRunSpeed);
        Assert.True(fatiguedProf.JumpHeight < freshProf.JumpHeight);
        Assert.True(fatiguedProf.MaxSpikeSpeed < freshProf.MaxSpikeSpeed);
        Assert.True(fatiguedProf.DiveReach < freshProf.DiveReach);
        Assert.True(fatiguedProf.LandingRecoverySec > freshProf.LandingRecoverySec);
        Assert.True(fatiguedProf.DiveRecoverySec > freshProf.DiveRecoverySec);

        // Morale (Zone > Neutral > Tilt) sharpens precision and boosts physical output
        Assert.True(zoneProf.ErrorConeDeg < freshProf.ErrorConeDeg);
        Assert.True(freshProf.ErrorConeDeg < tiltProf.ErrorConeDeg);
        Assert.True(zoneProf.JumpHeight > freshProf.JumpHeight);
        Assert.True(freshProf.JumpHeight > tiltProf.JumpHeight);
        Assert.True(zoneProf.MaxSpikeSpeed > freshProf.MaxSpikeSpeed);
        Assert.True(freshProf.MaxSpikeSpeed > tiltProf.MaxSpikeSpeed);
        Assert.True(zoneProf.MaxRunSpeed > freshProf.MaxRunSpeed);
        Assert.True(freshProf.MaxRunSpeed > tiltProf.MaxRunSpeed);
    }

    [Fact]
    public void PhysicalProfile_NormalLandingRecovery_DistinctFromFakedReflexRejump()
    {
        var eliteFresh = new PlayerStats(80f, 92f, 80f, 90f, 80f, StaminaRatio: 0.90f);
        var eliteTired = eliteFresh with { StaminaRatio = 0.25f };
        var heavyPlayer = new PlayerStats(85f, 55f, 75f, 55f, 70f, StaminaRatio: 0.90f);

        var eliteProf = eliteFresh.ToPhysicalProfile();
        var tiredProf = eliteTired.ToPhysicalProfile();
        var heavyProf = heavyPlayer.ToPhysicalProfile();

        Assert.True(eliteProf.CanQuickRejump);
        Assert.False(tiredProf.CanQuickRejump);
        Assert.False(heavyProf.CanQuickRejump);

        // Faked-only ReflexRejump is faster than normal landing recovery, with reduced height and extra stamina cost
        Assert.True(eliteProf.ReflexRejumpRecoverySec > 0f);
        Assert.True(eliteProf.ReflexRejumpRecoverySec < eliteProf.LandingRecoverySec);
        Assert.True(eliteProf.ReflexRejumpHeightScale > 0f && eliteProf.ReflexRejumpHeightScale < 1f);
        Assert.True(eliteProf.ReflexRejumpStaminaCostMult > 1f);
    }

    [Fact]
    public void PlayerMatchState_EnduranceScalesDrainAndRallyRecovery()
    {
        var lowEndDef = MakePlayer("P_LOW_END", Role.WingSpiker, new PlayerStats(70f, 70f, 30f, 70f, 70f), PlayerHabits.Medium);
        var highEndDef = MakePlayer("P_HIGH_END", Role.WingSpiker, new PlayerStats(70f, 70f, 95f, 70f, 70f), PlayerHabits.Medium);

        var lowState = new PlayerMatchState(lowEndDef);
        var highState = new PlayerMatchState(highEndDef);

        Assert.True(highState.StaminaDrainScale < lowState.StaminaDrainScale);
        Assert.True(highState.StaminaRecoveryScale > lowState.StaminaRecoveryScale);

        float lowStart = lowState.CurrentStamina;
        float highStart = highState.CurrentStamina;

        lowState.DrainActionStamina(20f);
        highState.DrainActionStamina(20f);

        float lowDrained = lowStart - lowState.CurrentStamina;
        float highDrained = highStart - highState.CurrentStamina;
        Assert.True(highDrained > 0f);
        Assert.True(highDrained < lowDrained);

        // Drain further so both have headroom below MaxStamina before testing recovery
        lowState.DrainActionStamina(30f);
        highState.DrainActionStamina(30f);

        float lowBeforeRec = lowState.CurrentStamina;
        float highBeforeRec = highState.CurrentStamina;

        lowState.RecoverRallyStamina(10f);
        highState.RecoverRallyStamina(10f);

        float lowRecovered = lowState.CurrentStamina - lowBeforeRec;
        float highRecovered = highState.CurrentStamina - highBeforeRec;
        Assert.True(lowRecovered > 0f);
        Assert.True(highRecovered > lowRecovered);
    }

    [Fact]
    public void RigPoseSolver_ComputeStrikeHandApexLocalY_ScalesWithSwingFactor()
    {
        float lowApex = RigPoseSolver.ComputeStrikeHandApexLocalY(0.55f);
        float midApex = RigPoseSolver.ComputeStrikeHandApexLocalY(0.80f);
        float highApex = RigPoseSolver.ComputeStrikeHandApexLocalY(1.00f);

        Assert.True(lowApex > 1.5f);
        Assert.True(lowApex < midApex);
        Assert.True(midApex < highApex);
    }

    [Fact]
    public void RigPoseSolver_Solve_HonorsStatDurationOverridesForBlockAndSwing()
    {
        var fastBlockInput = new RigPoseInput(
            Action: PlayerPoseAction.BlockReach,
            ActionElapsedSec: 0.12f,
            MoveCyclePhase: 0f,
            HorizontalSpeed: 0f,
            VerticalVelocity: 0f,
            FacingYawRad: 0f,
            SwingFactor: 0.90f,
            LoadDepthFactor: 0.90f,
            DiveReachMeters: 1.6f,
            BlockPressTiltDeg: 40f,
            IsRightHanded: true,
            BlockSpreadDurationSec: 0.12f);

        var slowBlockInput = fastBlockInput with { BlockSpreadDurationSec = 0.36f };

        var fastBlockPose = RigPoseSolver.Solve(fastBlockInput);
        var slowBlockPose = RigPoseSolver.Solve(slowBlockInput);

        Assert.True(fastBlockPose.BlockSpreadProgress > slowBlockPose.BlockSpreadProgress);
        Assert.True(fastBlockPose.BlockSpreadProgress >= 0.99f);
        Assert.True(slowBlockPose.BlockSpreadProgress < 0.70f);

        var fastSwingInput = new RigPoseInput(
            Action: PlayerPoseAction.SpikeSwing,
            ActionElapsedSec: 0.08f,
            MoveCyclePhase: 0f,
            HorizontalSpeed: 0f,
            VerticalVelocity: 0f,
            FacingYawRad: 0f,
            SwingFactor: 0.90f,
            LoadDepthFactor: 0.90f,
            DiveReachMeters: 1.6f,
            BlockPressTiltDeg: 40f,
            IsRightHanded: true,
            SwingStrikeDurationSec: 0.08f);

        var slowSwingInput = fastSwingInput with { SwingStrikeDurationSec = 0.24f };

        var fastSwingPose = RigPoseSolver.Solve(fastSwingInput);
        var slowSwingPose = RigPoseSolver.Solve(slowSwingInput);

        Assert.True(fastSwingPose.SwingProgress > slowSwingPose.SwingProgress);
        Assert.True(fastSwingPose.SwingProgress >= 0.99f);
        Assert.True(slowSwingPose.SwingProgress < 0.50f);
    }

    [Fact]
    public void JumpTiming_Attacker_LoadsBeforeTakeoffAndJumpsAtTimeToApex()
    {
        var court = CourtSpec.Default4v4;
        float g = court.Gravity;
        var attackerProf = new PlayerStats(84f, 84f, 80f, 84f, 82f).ToPhysicalProfile();

        float apexY = JumpTiming.ComputeAttackerStrikeApexY(attackerProf);
        float timeToPeak = attackerProf.JumpVelocity(g) / g;

        Assert.True(apexY > attackerProf.JumpHeight + 1.5f);

        const float vy = -0.5f;
        var ballVel = new Vec3(0f, vy, 0f);
        Vec3 BallPosForTime(float tSec) =>
            new(0f, apexY - vy * tSec + 0.5f * g * tSec * tSec, -1.0f);

        // 1. Far before jump window: neither loading nor jumping
        float tFar = timeToPeak + attackerProf.JumpLoadLeadSec + 0.45f;
        var farDecision = JumpTiming.EvaluateAttackerJump(
            BallPosForTime(tFar), ballVel, horizDistMeters: 0.4f, maxHorizTriggerMeters: 2.5f,
            attackerProf, sampledTimingErrorSec: 0f, gravity: g);
        Assert.False(farDecision.ShouldLoadCrouch);
        Assert.False(farDecision.ShouldJump);

        // 2. Inside pre-jump JumpLoad crouch window: loads crouch before takeoff
        float tLoad = timeToPeak + attackerProf.JumpLoadLeadSec * 0.5f;
        var loadDecision = JumpTiming.EvaluateAttackerJump(
            BallPosForTime(tLoad), ballVel, horizDistMeters: 0.4f, maxHorizTriggerMeters: 2.5f,
            attackerProf, sampledTimingErrorSec: 0f, gravity: g);
        Assert.True(loadDecision.ShouldLoadCrouch);
        Assert.False(loadDecision.ShouldJump);

        // 3. At Time-to-Apex: triggers takeoff
        float tJump = timeToPeak - 0.015f;
        var jumpPos = BallPosForTime(tJump);
        float predicted = JumpTiming.PredictBallTimeToHeight(jumpPos, ballVel, apexY, g);
        Assert.InRange(predicted, tJump - 0.01f, tJump + 0.01f);

        var jumpDecision = JumpTiming.EvaluateAttackerJump(
            jumpPos, ballVel, horizDistMeters: 0.4f, maxHorizTriggerMeters: 2.5f,
            attackerProf, sampledTimingErrorSec: 0f, gravity: g);
        Assert.True(jumpDecision.ShouldJump);
    }

    [Fact]
    public void JumpTiming_Blocker_DelaysMoreOnBackRowPipeThanQuick_AndCommitJumpsEarly()
    {
        var court = CourtSpec.Default4v4;
        float g = court.Gravity;
        var blockerProf = new PlayerStats(82f, 82f, 80f, 80f, 82f).ToPhysicalProfile();

        var quickSpot = new Vec3(0f, 2.95f, -0.75f);
        var pipeSpot = new Vec3(0f, 2.95f, -3.60f);

        float tQuick = JumpTiming.ComputeFlightToNetSec(quickSpot, court, expectedSpikeSpeed: 22f);
        float tPipe = JumpTiming.ComputeFlightToNetSec(pipeSpot, court, expectedSpikeSpeed: 22f);
        Assert.True(tQuick > 0f);
        Assert.True(tPipe > tQuick);

        const float vy = -0.5f;
        var ballVel = new Vec3(0f, vy, 0f);
        Vec3 BallPosForTime(float targetY, float tSec, float z) =>
            new(0f, targetY - vy * tSec + 0.5f * g * tSec * tSec, z);

        // Probe target contact Y and TimeToPeak directly from EvaluateBlockerJump
        var probeQuick = JumpTiming.EvaluateBlockerJump(
            new Vec3(0f, 4.5f, quickSpot.Z), ballVel, quickSpot,
            blockerX: 0f, maxLateralReachMeters: 2.0f, blockerProf,
            BlockOrder.Read, isAttackerAirborne: true, sampledTimingErrorSec: 0f,
            court, expectedSpikeSpeed: 22f);
        var probePipe = JumpTiming.EvaluateBlockerJump(
            new Vec3(0f, 4.5f, pipeSpot.Z), ballVel, pipeSpot,
            blockerX: 0f, maxLateralReachMeters: 2.0f, blockerProf,
            BlockOrder.Read, isAttackerAirborne: true, sampledTimingErrorSec: 0f,
            court, expectedSpikeSpeed: 22f);

        float tPeak = probeQuick.TimeToPeakSec;
        float tBetween = tPeak - (tQuick + tPipe) * 0.5f;
        Assert.True(tBetween > 0.02f);

        // At tBetween: Quick arrives at net <= tPeak (Read jumps), Pipe arrives at net > tPeak (Read waits)
        var quickBallPos = BallPosForTime(probeQuick.TargetContactY, tBetween, quickSpot.Z);
        var pipeBallPos = BallPosForTime(probePipe.TargetContactY, tBetween, pipeSpot.Z);

        var quickRead = JumpTiming.EvaluateBlockerJump(
            quickBallPos, ballVel, quickSpot,
            blockerX: 0f, maxLateralReachMeters: 2.0f, blockerProf,
            BlockOrder.Read, isAttackerAirborne: false, sampledTimingErrorSec: 0f,
            court, expectedSpikeSpeed: 22f);
        var pipeRead = JumpTiming.EvaluateBlockerJump(
            pipeBallPos, ballVel, pipeSpot,
            blockerX: 0f, maxLateralReachMeters: 2.0f, blockerProf,
            BlockOrder.Read, isAttackerAirborne: false, sampledTimingErrorSec: 0f,
            court, expectedSpikeSpeed: 22f);

        Assert.True(quickRead.ShouldJump);
        Assert.False(pipeRead.ShouldJump);

        // Commit jumps earlier than Read when the attacker is airborne
        var midSpot = new Vec3(0f, 2.95f, -1.25f);
        float tEarlyForRead = tPeak + 0.12f;
        var earlyBallPos = BallPosForTime(probeQuick.TargetContactY, tEarlyForRead, midSpot.Z);

        var readEarly = JumpTiming.EvaluateBlockerJump(
            earlyBallPos, ballVel, midSpot,
            blockerX: 0f, maxLateralReachMeters: 2.0f, blockerProf,
            BlockOrder.Read, isAttackerAirborne: true, sampledTimingErrorSec: 0f,
            court, expectedSpikeSpeed: 22f);
        var commitEarly = JumpTiming.EvaluateBlockerJump(
            earlyBallPos, ballVel, midSpot,
            blockerX: 0f, maxLateralReachMeters: 2.0f, blockerProf,
            BlockOrder.Commit, isAttackerAirborne: true, sampledTimingErrorSec: 0f,
            court, expectedSpikeSpeed: 22f);

        Assert.False(readEarly.ShouldJump);
        Assert.True(commitEarly.ShouldJump);
    }

    [Fact]
    public void JumpTiming_SampleTimingErrorSec_ScalesByWitStaminaAndTempo()
    {
        const int samples = 400;

        static float MeanAbsError(PlayerStats stats, AttackTempo tempo, int seed)
        {
            var rng = new Random(seed);
            float sum = 0f;
            for (int i = 0; i < samples; i++)
                sum += MathF.Abs(JumpTiming.SampleTimingErrorSec(stats, tempo, rng));
            return sum / samples;
        }

        var lowWit = new PlayerStats(75f, 75f, 75f, 75f, Wit: 30f, StaminaRatio: 1.0f);
        var highWit = lowWit with { Wit = 95f };
        var fatigued = highWit with { StaminaRatio = 0.15f };

        float errLowWit = MeanAbsError(lowWit, AttackTempo.SecondShoot, seed: 101);
        float errHighWit = MeanAbsError(highWit, AttackTempo.SecondShoot, seed: 101);
        float errFatigued = MeanAbsError(fatigued, AttackTempo.SecondShoot, seed: 101);
        float errQuick = MeanAbsError(lowWit, AttackTempo.FirstQuick, seed: 202);
        float errHigh = MeanAbsError(lowWit, AttackTempo.ThirdHigh, seed: 202);

        Assert.True(errHighWit < errLowWit);
        Assert.True(errFatigued > errHighWit);
        Assert.True(errQuick > errHigh);
    }

    [Fact]
    public void AerodynamicsConfig_ScalesTopspinDropAndFloatWobbleByPlayerScale()
    {
        var aero = AerodynamicsConfig.Default;

        float stdAccel = aero.ExtraDownwardAccel(BallFlightMode.Standard, isSpike: true, topspinScale: 1.20f);
        float lowTopspinSpike = aero.ExtraDownwardAccel(BallFlightMode.Topspin, isSpike: true, topspinScale: 0.80f);
        float highTopspinSpike = aero.ExtraDownwardAccel(BallFlightMode.Topspin, isSpike: true, topspinScale: 1.20f);

        float lowTopspinServe = aero.ExtraDownwardAccel(BallFlightMode.Topspin, isSpike: false, topspinScale: 0.80f);
        float highTopspinServe = aero.ExtraDownwardAccel(BallFlightMode.Topspin, isSpike: false, topspinScale: 1.20f);

        Assert.Equal(0f, stdAccel);
        Assert.True(lowTopspinSpike > 0f);
        Assert.True(highTopspinSpike > lowTopspinSpike);
        Assert.True(lowTopspinServe > 0f);
        Assert.True(highTopspinServe > lowTopspinServe);

        float stdWobble = aero.EffectiveFloatWobbleAccel(BallFlightMode.Standard, floatWobbleScale: 1.20f);
        float lowWobble = aero.EffectiveFloatWobbleAccel(BallFlightMode.Float, floatWobbleScale: 0.80f);
        float highWobble = aero.EffectiveFloatWobbleAccel(BallFlightMode.Float, floatWobbleScale: 1.20f);

        Assert.Equal(0f, stdWobble);
        Assert.True(lowWobble > 0f);
        Assert.True(highWobble > lowWobble);
    }

    [Fact]
    public void RallyBrain_ComputeServeAndSpike_ScaleAerodynamicsByPlayerStats()
    {
        var court = CourtSpec.Default4v4;
        var weakPlayer = MakePlayer("P_WEAK", Role.WingSpiker, new PlayerStats(35f, 35f, 50f, 35f, 35f), PlayerHabits.Medium);
        var elitePlayer = MakePlayer("P_ELITE", Role.WingSpiker, new PlayerStats(95f, 95f, 85f, 95f, 95f), PlayerHabits.High);

        var floatOrders = TeamOrders.Default with { Serve = ServeOrder.Float };
        var weakFloat = RallyBrain.ComputeServe(weakPlayer, CourtSide.TeamA, court, new Random(42), orders: floatOrders);
        var eliteFloat = RallyBrain.ComputeServe(elitePlayer, CourtSide.TeamA, court, new Random(42), orders: floatOrders);

        Assert.Equal(BallFlightMode.Float, weakFloat.FlightMode);
        Assert.Equal(BallFlightMode.Float, eliteFloat.FlightMode);
        Assert.True(weakFloat.FloatWobbleAccel > 0f);
        Assert.True(eliteFloat.FloatWobbleAccel > weakFloat.FloatWobbleAccel);

        var jumpOrders = TeamOrders.Default with { Serve = ServeOrder.Jump };
        var weakJump = RallyBrain.ComputeServe(weakPlayer, CourtSide.TeamA, court, new Random(42), orders: jumpOrders);
        var eliteJump = RallyBrain.ComputeServe(elitePlayer, CourtSide.TeamA, court, new Random(42), orders: jumpOrders);

        Assert.Equal(BallFlightMode.Topspin, weakJump.FlightMode);
        Assert.Equal(BallFlightMode.Topspin, eliteJump.FlightMode);
        Assert.True(eliteJump.ExtraDownwardAccel > weakJump.ExtraDownwardAccel);

        var contactPos = new Vec3(0f, 3.0f, -1.0f);
        var weakSpike = RallyBrain.ComputeSpike(weakPlayer, contactPos, CourtSide.TeamA, court, new Random(42));
        var eliteSpike = RallyBrain.ComputeSpike(elitePlayer, contactPos, CourtSide.TeamA, court, new Random(42));

        Assert.True(eliteSpike.ExtraDownwardAccel > weakSpike.ExtraDownwardAccel);
    }

    [Fact]
    public void BlockBrain_ClassifyAndDeflect_HonorStatScaledZonesAndPressTilt()
    {
        var tuning = BlockTuning.Default;

        // Lateral edge offset (~70% of half-width): ToolEdge for wide ratio, Stuff for tight elite ratio
        var edgeOffset = new Vec3(0.26f, 0f, 0f);
        Assert.Equal(
            BlockContactKind.ToolEdge,
            BlockBrain.ClassifyBlockContact(edgeOffset, tuning, toolEdgeZoneRatio: 0.22f));
        Assert.Equal(
            BlockContactKind.Stuff,
            BlockBrain.ClassifyBlockContact(edgeOffset, tuning, toolEdgeZoneRatio: 0.08f));

        // Upper fingertip offset (~61% of half-height): SoftTouch for generous ratio, Stuff for narrow ratio
        var topOffset = new Vec3(0f, 0.17f, 0f);
        Assert.Equal(
            BlockContactKind.SoftTouch,
            BlockBrain.ClassifyBlockContact(topOffset, tuning, softTouchTopZoneRatio: 0.26f));
        Assert.Equal(
            BlockContactKind.Stuff,
            BlockBrain.ClassifyBlockContact(topOffset, tuning, softTouchTopZoneRatio: 0.10f));

        // PressTiltDegrees steers Stuff block sharper downward into the attacker's court
        var incoming = new Vec3(0f, -3.0f, 20.0f);
        var shallowPress = BlockBrain.ResolveBlockDeflection(
            Vec3.Zero, incoming, blockStiffness: 0.95f, CourtSide.TeamB, tuning, pressTiltDegrees: 24f);
        var steepPress = BlockBrain.ResolveBlockDeflection(
            Vec3.Zero, incoming, blockStiffness: 0.95f, CourtSide.TeamB, tuning, pressTiltDegrees: 52f);

        Assert.Equal(BlockContactKind.Stuff, shallowPress.Kind);
        Assert.Equal(BlockContactKind.Stuff, steepPress.Kind);
        Assert.True(steepPress.OutgoingVelocity.Y < shallowPress.OutgoingVelocity.Y);
        Assert.True(steepPress.OutgoingVelocity.Z < 0f);
    }

    [Fact]
    public void BlockBrain_ComputeCommitFakePenaltySec_ScalesByBlockerStats()
    {
        var lowStatBlocker = new PlayerStats(80f, 35f, 70f, 70f, 35f, StaminaRatio: 1.0f);
        var highStatBlocker = new PlayerStats(80f, 95f, 70f, 70f, 95f, StaminaRatio: 1.0f);
        var fatiguedBlocker = highStatBlocker with { StaminaRatio = 0.15f };

        float lowPenalty = BlockBrain.ComputeCommitFakePenaltySec(lowStatBlocker);
        float highPenalty = BlockBrain.ComputeCommitFakePenaltySec(highStatBlocker);
        float fatiguedPenalty = BlockBrain.ComputeCommitFakePenaltySec(fatiguedBlocker);

        Assert.True(highPenalty > 0f);
        Assert.True(highPenalty < lowPenalty);
        Assert.True(fatiguedPenalty >= highPenalty);
    }

    [Fact]
    public void PlayerPerception_WitVsWit_ScalesSetReadDelayAndDumpDeceptionMonotonically()
    {
        var geniusSetter = new PlayerStats(65f, 80f, 75f, 80f, Wit: 96f);
        var averageSetter = new PlayerStats(65f, 70f, 75f, 70f, Wit: 62f);
        var noviceSetter = new PlayerStats(65f, 65f, 75f, 65f, Wit: 30f);

        var lowWitDefs = new[]
        {
            new PlayerStats(80f, 70f, 75f, 70f, Wit: 32f),
            new PlayerStats(80f, 70f, 75f, 70f, Wit: 36f)
        };
        var averageDefs = new[]
        {
            new PlayerStats(80f, 70f, 75f, 70f, Wit: 62f),
            new PlayerStats(80f, 70f, 75f, 70f, Wit: 62f)
        };
        var highWitDefs = new[]
        {
            new PlayerStats(80f, 70f, 75f, 70f, Wit: 94f),
            new PlayerStats(80f, 70f, 75f, 70f, Wit: 92f)
        };

        float readDelaySetterWins = PlayerPerception.ComputeSetReadDelaySec(geniusSetter, lowWitDefs);
        float readDelayEven = PlayerPerception.ComputeSetReadDelaySec(averageSetter, averageDefs);
        float readDelayDefWins = PlayerPerception.ComputeSetReadDelaySec(noviceSetter, highWitDefs);

        Assert.True(readDelaySetterWins > readDelayEven);
        Assert.True(readDelayEven > readDelayDefWins);
        Assert.True(readDelayDefWins >= 0f);

        float dumpSetterWins = PlayerPerception.ComputeSetterDumpDeceptionSec(geniusSetter, lowWitDefs);
        float dumpEven = PlayerPerception.ComputeSetterDumpDeceptionSec(averageSetter, averageDefs);
        float dumpDefWins = PlayerPerception.ComputeSetterDumpDeceptionSec(noviceSetter, highWitDefs);

        Assert.True(dumpSetterWins > dumpEven);
        Assert.True(dumpEven > dumpDefWins);
        Assert.True(dumpDefWins >= 0f);
    }
}
