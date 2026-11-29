using System;
using Spiker.Core.Animation;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Result of pure-physics time-to-apex jump and crouch-load timing evaluation.
/// </summary>
public readonly record struct JumpTimingDecision(
    bool ShouldJump,
    bool ShouldLoadCrouch,
    float TimeToBallSec,
    float TimeToPeakSec,
    float TargetContactY);

/// <summary>
/// Pure-physics time-to-apex jump timing solver for attackers and blockers.
/// Derives strike height from articulated rig FK, synchronizes Read blockers with
/// spike flight time to the net, and samples per-set timing error from Wit, stamina, and tempo.
/// </summary>
public static class JumpTiming
{
    /// <summary>
    /// Converts horizontal approach velocity into normalized kinetic approach momentum (0..1)
    /// relative to <see cref="PhysicalProfile.MaxRunSpeed"/>.
    /// Standard approaches reward net-bound velocity plus diagonal angle; curved/slide approaches
    /// convert total horizontal speed as long as the athlete is not retreating away from the net.
    /// </summary>
    public static float ComputeApproachMomentum01(
        Vec3 horizontalVelocity,
        CourtSide side,
        PhysicalProfile profile,
        bool isCurvedApproach = false)
    {
        float maxSpd = MathF.Max(0.5f, profile.MaxRunSpeed);
        float towardNet = -horizontalVelocity.Z * (int)side;
        if (isCurvedApproach)
        {
            if (towardNet < -0.5f)
                return 0f;
            float speed = MathF.Sqrt(horizontalVelocity.X * horizontalVelocity.X + horizontalVelocity.Z * horizontalVelocity.Z);
            return System.Math.Clamp(speed / maxSpd, 0f, 1f);
        }

        if (towardNet <= 0.05f)
            return 0f;
        float effectiveApproachSpeed = MathF.Sqrt(towardNet * towardNet + (horizontalVelocity.X * 0.45f) * (horizontalVelocity.X * 0.45f));
        return System.Math.Clamp(effectiveApproachSpeed / maxSpd, 0f, 1f);
    }

    /// <summary>
    /// Computes effective vertical jump height (meters) by combining standing vertical ratio
    /// with penultimate-step horizontal approach momentum conversion.
    /// </summary>
    public static float ComputeEffectiveJumpHeight(
        PhysicalProfile profile,
        float approachMomentum01)
    {
        float m = System.Math.Clamp(approachMomentum01, 0f, 1f);
        float scale = profile.StandingJumpRatio + profile.ApproachJumpBonusRatio * m;
        return MathF.Max(0.20f, profile.JumpHeight * scale);
    }

    /// <summary>
    /// Computes initial vertical takeoff velocity (m/s) required to reach the momentum-scaled jump height.
    /// </summary>
    public static float ComputeEffectiveJumpVelocity(
        PhysicalProfile profile,
        float approachMomentum01,
        float gravity = 9.81f)
    {
        float g = MathF.Max(0.01f, gravity);
        return MathF.Sqrt(2f * g * ComputeEffectiveJumpHeight(profile, approachMomentum01));
    }

    /// <summary>
    /// Computes the world-space Y height of the attacker's striking hand at peak jump,
    /// derived strictly from momentum-scaled effective jump height and articulated rig FK.
    /// </summary>
    public static float ComputeAttackerStrikeApexY(
        PhysicalProfile attackerProfile,
        RigConfig? rigConfig = null,
        float approachMomentum01 = 0.75f)
    {
        return ComputeEffectiveJumpHeight(attackerProfile, approachMomentum01)
            + RigPoseSolver.ComputeStrikeHandApexLocalY(attackerProfile.SwingFactor, rigConfig);
    }

    /// <summary>
    /// Computes expected spike flight time from <paramref name="attackSpot"/> to the blocker wall plane.
    /// Back-row attacks naturally produce larger travel times than net-tight quicks.
    /// </summary>
    public static float ComputeFlightToNetSec(
        Vec3 attackSpot,
        CourtSpec court,
        BlockTuning? blockTuning = null,
        float expectedSpikeSpeed = 0f,
        StatScalingConfig? scaling = null)
    {
        var tuning = blockTuning ?? BlockTuning.Default;
        var cfg = scaling ?? StatScalingConfig.Default;
        float blockWallZ = court.HalfLength * tuning.BlockNetOffsetRatio;
        float dist = MathF.Max(0f, MathF.Abs(attackSpot.Z) - blockWallZ);
        float speed = expectedSpikeSpeed > 1f
            ? expectedSpikeSpeed
            : cfg.JumpTimingExpectedSpikeSpeedBase;
        return dist / speed;
    }

    /// <summary>
    /// Samples a single signed timing error (seconds) once per set from live Wit, stamina fatigue, and attack tempo.
    /// Negative values trigger early takeoffs; positive values trigger late takeoffs.
    /// </summary>
    public static float SampleTimingErrorSec(
        PlayerStats liveStats,
        AttackTempo tempo,
        Random rng,
        StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        float witN = (float)(PlayerStats.ClampStat(liveStats.Wit) - PlayerStats.MinStat)
            / (float)(PlayerStats.MaxStat - PlayerStats.MinStat);
        float fresh = System.Math.Clamp(liveStats.StaminaRatio / MathF.Max(0.01f, cfg.FatigueThreshold), 0f, 1f);
        float fatigueMult = 1f + cfg.JumpTimingFatigueErrorMult * (1f - fresh);
        float tempoMult = tempo is AttackTempo.MinusTempo or AttackTempo.FirstQuick or AttackTempo.Slide
            ? cfg.JumpTimingFastTempoErrorMult
            : 1.0f;
        float maxErr = (cfg.JumpTimingMaxErrorSec - (cfg.JumpTimingMaxErrorSec - cfg.JumpTimingMinErrorSec) * witN)
            * fatigueMult
            * tempoMult;
        return (float)(rng.NextDouble() - rng.NextDouble()) * maxErr;
    }

    /// <summary>
    /// Predicts remaining time in seconds until the ball reaches <paramref name="targetY"/> on descent,
    /// or time to true parabolic apex if the ball will never climb to <paramref name="targetY"/>.
    /// </summary>
    public static float PredictBallTimeToHeight(
        Vec3 ballPos,
        Vec3 ballVel,
        float targetY,
        float gravity)
    {
        float g = MathF.Max(0.01f, gravity);
        float tApex = MathF.Max(0f, ballVel.Y / g);
        float setApexY = ballPos.Y + (ballVel.Y > 0f ? (ballVel.Y * ballVel.Y) / (2f * g) : 0f);

        if (ballPos.Y <= targetY && ballVel.Y <= 0f)
            return 0f;

        if (setApexY <= targetY)
            return tApex;

        var pred = BallTrajectory.PredictLanding(ballPos, ballVel, targetY, g);
        return pred?.Time ?? tApex;
    }

    /// <summary>
    /// Evaluates attacker jump takeoff and pre-takeoff JumpLoad crouch timing
    /// by comparing jump time-to-peak against predicted ball arrival at contact height.
    /// </summary>
    public static JumpTimingDecision EvaluateAttackerJump(
        Vec3 ballPos,
        Vec3 ballVel,
        float horizDistMeters,
        float maxHorizTriggerMeters,
        PhysicalProfile attackerProfile,
        float sampledTimingErrorSec,
        float gravity,
        RigConfig? rigConfig = null,
        float approachMomentum01 = 0.75f)
    {
        float g = MathF.Max(0.01f, gravity);
        float tPeak = ComputeEffectiveJumpVelocity(attackerProfile, approachMomentum01, g) / g;
        float strikeApexY = ComputeAttackerStrikeApexY(attackerProfile, rigConfig, approachMomentum01);
        float setApexY = ballPos.Y + (ballVel.Y > 0f ? (ballVel.Y * ballVel.Y) / (2f * g) : 0f);
        float targetY = MathF.Min(strikeApexY, setApexY);
        float tBall = PredictBallTimeToHeight(ballPos, ballVel, targetY, g);

        float effectiveTargetTime = tPeak - sampledTimingErrorSec;
        bool inHoriz = horizDistMeters <= maxHorizTriggerMeters;
        bool shouldJump = inHoriz
            && ballPos.Y >= 1.50f
            && tBall <= MathF.Max(0.04f, effectiveTargetTime);
        bool shouldLoad = !shouldJump
            && horizDistMeters <= maxHorizTriggerMeters + 0.75f
            && ballPos.Y >= 1.75f
            && tBall <= effectiveTargetTime + attackerProfile.JumpLoadLeadSec;

        return new JumpTimingDecision(shouldJump, shouldLoad, tBall, tPeak, targetY);
    }

    /// <summary>
    /// Evaluates blocker jump takeoff and crouch-load timing using hybrid Read/Commit physics:
    /// Commit launches early on quick cues; Read synchronizes to ball arrival plus spike flight time to the net wall.
    /// </summary>
    public static JumpTimingDecision EvaluateBlockerJump(
        Vec3 ballPos,
        Vec3 ballVel,
        Vec3 perceivedAttackSpot,
        float blockerX,
        float maxLateralReachMeters,
        PhysicalProfile blockerProfile,
        BlockOrder blockOrder,
        bool isAttackerAirborne,
        float sampledTimingErrorSec,
        CourtSpec court,
        BlockTuning? blockTuning = null,
        float expectedSpikeSpeed = 0f,
        StatScalingConfig? scaling = null,
        float approachMomentum01 = 0f)
    {
        if (blockOrder == BlockOrder.StayBack)
            return new JumpTimingDecision(false, false, 99f, 0f, 0f);

        float g = MathF.Max(0.01f, court.Gravity);
        float tPeak = ComputeEffectiveJumpVelocity(blockerProfile, approachMomentum01, g) / g;
        float blockerMaxReach = blockerProfile.StandingReach + ComputeEffectiveJumpHeight(blockerProfile, approachMomentum01);
        float setApexY = ballPos.Y + (ballVel.Y > 0f ? (ballVel.Y * ballVel.Y) / (2f * g) : 0f);
        float targetY = MathF.Max(
            court.NetHeight + court.BallRadius,
            MathF.Min(blockerMaxReach, setApexY));
        float tBall = PredictBallTimeToHeight(ballPos, ballVel, targetY, g);
        bool lateralOk = MathF.Abs(blockerX - perceivedAttackSpot.X) <= maxLateralReachMeters;

        if (blockOrder == BlockOrder.Commit)
        {
            float commitTargetTime = tPeak + 0.14f - sampledTimingErrorSec;
            bool commitJump = lateralOk
                && ballPos.Y > 1.85f
                && (tBall <= commitTargetTime || isAttackerAirborne);
            bool commitLoad = !commitJump
                && lateralOk
                && ballPos.Y > 1.85f
                && tBall <= commitTargetTime + blockerProfile.JumpLoadLeadSec;
            return new JumpTimingDecision(commitJump, commitLoad, tBall, tPeak, targetY);
        }

        // Read block: wait for both set arrival and expected spike travel from attack spot to net wall.
        float tToNet = ComputeFlightToNetSec(perceivedAttackSpot, court, blockTuning, expectedSpikeSpeed, scaling);
        float tNetArrival = tBall + tToNet;
        float effectiveTargetTime = tPeak - sampledTimingErrorSec;
        bool readJump = lateralOk
            && ballPos.Y > 1.80f
            && (tNetArrival <= MathF.Max(0.04f, effectiveTargetTime)
                || (isAttackerAirborne && tNetArrival <= effectiveTargetTime + 0.08f));
        bool readLoad = !readJump
            && lateralOk
            && ballPos.Y > 1.80f
            && tNetArrival <= effectiveTargetTime + blockerProfile.JumpLoadLeadSec;

        return new JumpTimingDecision(readJump, readLoad, tNetArrival, tPeak, targetY);
    }
}
