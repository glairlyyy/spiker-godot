using Spiker.Core.AI;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Foundation;

/// <summary>
/// Centralized tuning parameters for Layer 1 grounded locomotion, teammate avoidance, body separation, and net clamping.
/// </summary>
public sealed record FoundationConfig(
    float MinTeammateSpacingMeters = 1.15f,
    float HardBodySpacingMeters = 0.64f,
    float SidestepAvoidRadiusMeters = 1.35f,
    float NetClearanceMeters = 0.35f,
    float ArriveStopDistMeters = 0.06f,
    float NearTargetDistMeters = 0.18f)
{
    public static readonly FoundationConfig Default = new();
}

/// <summary>
/// Pure split-step hop physics and Wit-driven landing timing stagger relative to opponent contact.
/// </summary>
public readonly record struct SplitStepPlan(
    float HopVelocityY,
    float FlightDurationSec,
    float TimingErrorSec,
    float PostLandReactionDelaySec);

/// <summary>
/// Layer 1 (Foundation Control): low-level locomotion primitives including 3-mode footwork evaluation,
/// arrive/seek velocity control, tangential teammate sidestep avoidance, hard shoulder-to-shoulder non-overlap,
/// net boundary clamping, and Wit-timed split-step computation. Strictly one-way: never imports Movement or Decision layers.
/// </summary>
public static class FoundationControl
{
    /// <summary>
    /// Computes deterministic Wit-timed split-step hop kinematics and post-landing reaction stagger.
    /// High Wit lands synchronized with opponent contact (near-zero stagger); low Wit lands slightly early/late.
    /// </summary>
    public static SplitStepPlan ComputeSplitStep(
        PlayerStats liveStats,
        float gravity,
        int seed,
        StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        float g = MathF.Max(0.1f, gravity);
        float hopVelY = MathF.Sqrt(2f * g * MathF.Max(0.01f, cfg.SplitStepHopHeightMeters));
        float flightDur = 2f * hopVelY / g;

        float wit = PlayerStats.ClampStat(liveStats.Wit);
        float witN = (wit - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
        float maxErr = cfg.SplitStepBaseErrorSec - (cfg.SplitStepBaseErrorSec - cfg.SplitStepMinErrorSec) * witN;

        // Deterministic hash in [-1, 1] per player/rally so defenders never stagger identically
        unchecked
        {
            uint h = (uint)seed * 2654435761u;
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            float unit01 = (h & 0xFFFFu) / 65535f;
            float signedUnit = unit01 * 2f - 1f;
            float timingErr = signedUnit * maxErr;
            float postLandDelay = MathF.Abs(timingErr) * cfg.SplitStepPenaltyScale;
            return new SplitStepPlan(hopVelY, flightDur, timingErr, postLandDelay);
        }
    }

    /// <summary>
    /// Evaluates the optimal 3-mode volleyball footwork gait, body facing yaw, speed multiplier, and head look-at angles.
    /// </summary>
    public static FootworkDecision EvaluateFootwork(
        Vec3 agentPos,
        Vec3 desiredMoveDir,
        float distToTarget,
        Vec3 ballPos,
        CourtSide side,
        bool isBlocking,
        bool isCurvedApproach,
        CourtSpec court,
        PhysicalProfile profile,
        StatScalingConfig? scaling = null,
        MovementGait previousGait = MovementGait.Idle,
        RigConfig? rigConfig = null,
        bool isWalking = false)
    {
        return LocomotionSolver.EvaluateFootwork(
            agentPos,
            desiredMoveDir,
            distToTarget,
            ballPos,
            side,
            isBlocking,
            isCurvedApproach,
            court,
            profile,
            scaling,
            previousGait,
            rigConfig,
            isWalking);
    }

    /// <summary>
    /// Computes predictive tangential sidestep and smooth radial personal-space steering to keep teammates
    /// from colliding or jittering near shared court zones.
    /// </summary>
    public static Vec3 ComputeTeammateSeparation(
        Vec3 agentPos,
        int rosterIndex,
        CourtSide side,
        Vec3 desiredVel,
        bool isNearTarget,
        bool isBlocking,
        PhysicalProfile profile,
        IReadOnlyList<(int RosterIndex, Vec3 Position)> teammates,
        FoundationConfig? config = null)
    {
        if (isBlocking || teammates == null || teammates.Count == 0)
            return Vec3.Zero;

        var cfg = config ?? FoundationConfig.Default;
        var steer = Vec3.Zero;

        for (int i = 0; i < teammates.Count; i++)
        {
            var (mateIndex, matePos) = teammates[i];
            if (mateIndex == rosterIndex)
                continue;

            float diffX = agentPos.X - matePos.X;
            float diffZ = agentPos.Z - matePos.Z;
            float d = MathF.Sqrt(diffX * diffX + diffZ * diffZ);
            if (d >= cfg.SidestepAvoidRadiusMeters)
                continue;

            var normal = d > 0.001f
                ? new Vec3(diffX / d, 0f, diffZ / d)
                : new Vec3(rosterIndex < mateIndex ? -1f : 1f, 0f, 0f);

            // 1. Predictive tangential sidestep when walking toward a teammate (avoids head-on chest bumps at the net)
            float closingSpeed = Vec3.Dot(desiredVel, -normal);
            if (closingSpeed > 0.25f && cfg.SidestepAvoidRadiusMeters > 1e-4f)
            {
                float avoidFactor = (cfg.SidestepAvoidRadiusMeters - d) / cfg.SidestepAvoidRadiusMeters;
                var tangent = new Vec3(-normal.Z, 0f, normal.X);
                // Deterministic pass-side choice: step away from the net if both are near the net, else split by RosterIndex
                float awayFromNetZ = (int)side; // -1 for TeamA, +1 for TeamB
                float sideSign = MathF.Abs(tangent.Z) > 0.25f
                    ? (tangent.Z * awayFromNetZ >= 0f ? 1f : -1f)
                    : (rosterIndex < mateIndex ? 1f : -1f);
                steer += tangent * (sideSign * avoidFactor * MathF.Min(profile.MaxRunSpeed * 0.85f, closingSpeed * 1.15f));
            }

            // 2. Smooth radial personal space (damped once safely outside HardBodySpacing while idle so players don't jitter)
            float radialLimit = isNearTarget ? cfg.HardBodySpacingMeters * 1.25f : cfg.MinTeammateSpacingMeters;
            if (d < radialLimit && radialLimit > 1e-4f)
            {
                float strength = (radialLimit - d) / radialLimit;
                float weight = isNearTarget ? 0.45f : 0.65f;
                steer += normal * (strength * profile.MaxRunSpeed * weight);
            }
        }

        return steer;
    }

    /// <summary>
    /// Enforces hard shoulder-to-shoulder non-overlap against teammates at matching height and clamps the
    /// candidate position behind the team's net clearance boundary.
    /// </summary>
    public static Vec3 ResolveBodyOverlapAndNetClamp(
        Vec3 candidatePos,
        int rosterIndex,
        CourtSide side,
        IReadOnlyList<(int RosterIndex, Vec3 Position)> teammates,
        FoundationConfig? config = null)
    {
        var cfg = config ?? FoundationConfig.Default;
        float posX = candidatePos.X;
        float posY = candidatePos.Y;
        float posZ = candidatePos.Z;

        if (teammates != null)
        {
            for (int i = 0; i < teammates.Count; i++)
            {
                var (mateIndex, matePos) = teammates[i];
                if (mateIndex == rosterIndex)
                    continue;
                if (MathF.Abs(posY - matePos.Y) > 1.25f)
                    continue;

                float dx = posX - matePos.X;
                float dz = posZ - matePos.Z;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                if (d < cfg.HardBodySpacingMeters)
                {
                    float nx = d > 0.001f ? dx / d : (rosterIndex < mateIndex ? -1f : 1f);
                    float nz = d > 0.001f ? dz / d : 0f;
                    float push = (cfg.HardBodySpacingMeters - d) * 0.52f;
                    posX += nx * push;
                    posZ += nz * push;
                }
            }
        }

        float minNetClearance = cfg.NetClearanceMeters;
        if (side == CourtSide.TeamA && posZ > -minNetClearance)
            posZ = -minNetClearance;
        else if (side == CourtSide.TeamB && posZ < minNetClearance)
            posZ = minNetClearance;

        return new Vec3(posX, posY, posZ);
    }

    /// <summary>
    /// Executes one pure grounded locomotion step: evaluates footwork gait with hysteresis, rounds waypoint corners,
    /// computes arrive/seek velocity with separate acceleration/deceleration and teammate sidestep separation,
    /// integrates position, and applies hard body non-overlap and net clearance clamping.
    /// </summary>
    public static FoundationMotionResult StepGroundedMotion(
        Vec3 agentPos,
        Vec3 currentVel,
        Vec3 targetPos,
        bool hasMoreWaypoints,
        Vec3 ballPos,
        int rosterIndex,
        CourtSide side,
        bool isBlocking,
        bool isCurvedApproach,
        float dt,
        CourtSpec court,
        PhysicalProfile profile,
        IReadOnlyList<(int RosterIndex, Vec3 Position)> teammates,
        StatScalingConfig? scaling = null,
        FoundationConfig? foundationConfig = null,
        Vec3? nextWaypoint = null,
        MovementGait previousGait = MovementGait.Idle,
        RigConfig? rigConfig = null,
        bool isWalking = false)
    {
        var cfg = foundationConfig ?? FoundationConfig.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        float dx = targetPos.X - agentPos.X;
        float dz = targetPos.Z - agentPos.Z;
        float dist = MathF.Sqrt(dx * dx + dz * dz);

        var moveDir = dist > cfg.ArriveStopDistMeters
            ? new Vec3(dx / dist, 0f, dz / dist)
            : Vec3.Zero;

        // Smooth waypoint corner rounding: bend steering smoothly toward the next segment within lookahead distance
        if (hasMoreWaypoints && nextWaypoint.HasValue && dist > cfg.ArriveStopDistMeters)
        {
            float currentSpeed = MathF.Sqrt(currentVel.X * currentVel.X + currentVel.Z * currentVel.Z);
            float lookaheadDist = MathF.Max(cfg.NearTargetDistMeters, currentSpeed * sCfg.WaypointLookaheadSec);
            if (dist < lookaheadDist && lookaheadDist > 1e-4f)
            {
                float ndx = nextWaypoint.Value.X - targetPos.X;
                float ndz = nextWaypoint.Value.Z - targetPos.Z;
                float nLen = MathF.Sqrt(ndx * ndx + ndz * ndz);
                if (nLen > 0.05f)
                {
                    var nextDir = new Vec3(ndx / nLen, 0f, ndz / nLen);
                    float blend = (1f - dist / lookaheadDist) * 0.65f;
                    var blended = moveDir * (1f - blend) + nextDir * blend;
                    float bLen = blended.Length();
                    if (bLen > 1e-4f)
                        moveDir = blended * (1f / bLen);
                }
            }
        }

        var footwork = EvaluateFootwork(
            agentPos,
            moveDir,
            dist,
            ballPos,
            side,
            isBlocking,
            isCurvedApproach,
            court,
            profile,
            scaling,
            previousGait,
            rigConfig,
            isWalking);

        var desiredVel = Vec3.Zero;
        if (dist > cfg.ArriveStopDistMeters)
        {
            float maxGaitSpeed = profile.MaxRunSpeed * footwork.SpeedMultiplier;
            float brakeDecel = MathF.Max(0.1f, profile.Deceleration);
            float targetSpeed = hasMoreWaypoints
                ? maxGaitSpeed
                : MathF.Min(maxGaitSpeed, MathF.Sqrt(2f * brakeDecel * dist));
            desiredVel = moveDir * targetSpeed;
        }

        if (!isBlocking && teammates != null && teammates.Count > 0)
        {
            desiredVel += ComputeTeammateSeparation(
                agentPos,
                rosterIndex,
                side,
                desiredVel,
                isNearTarget: dist <= cfg.NearTargetDistMeters,
                isBlocking: isBlocking,
                profile: profile,
                teammates: teammates,
                config: cfg);
        }

        float safeDt = MathF.Max(0f, dt);
        var currentHoriz = new Vec3(currentVel.X, 0f, currentVel.Z);
        float curSpeedSq = currentHoriz.LengthSquared();
        float desSpeedSq = desiredVel.LengthSquared();
        bool isBraking = desSpeedSq < curSpeedSq || Vec3.Dot(desiredVel - currentHoriz, currentHoriz) < 0f;
        float rate = isBraking ? profile.Deceleration : profile.Acceleration;
        float maxVelDelta = rate * safeDt;
        var nextHoriz = MoveToward(currentHoriz, desiredVel, maxVelDelta);

        var candidatePos = new Vec3(
            agentPos.X + nextHoriz.X * safeDt,
            agentPos.Y,
            agentPos.Z + nextHoriz.Z * safeDt);

        var clampedNextPos = ResolveBodyOverlapAndNetClamp(
            candidatePos,
            rosterIndex,
            side,
            teammates ?? Array.Empty<(int, Vec3)>(),
            cfg);

        return new FoundationMotionResult(
            DesiredVelocity: nextHoriz,
            ClampedNextPosition: clampedNextPos,
            Footwork: footwork);
    }

    private static Vec3 MoveToward(Vec3 current, Vec3 target, float maxDelta)
    {
        var delta = target - current;
        float dist = delta.Length();
        if (dist <= maxDelta || dist <= 1e-6f)
            return target;

        return current + delta * (maxDelta / dist);
    }
}
