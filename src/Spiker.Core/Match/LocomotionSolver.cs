using System;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Pro volleyball footwork gait selected relative to the player's court and ball facing direction.
/// </summary>
public enum MovementGait
{
    Idle = 0,
    ForwardRun = 1,
    SideShuffleLeft = 2,
    SideShuffleRight = 3,
    Backpedal = 4,
    Walk = 5
}

/// <summary>
/// Solved pro volleyball footwork decision including gait, target facing yaw, speed multiplier,
/// anatomical head look-at angles, and whether the player is in turn-and-sprint mode.
/// </summary>
public readonly record struct FootworkDecision(
    MovementGait Gait,
    float TargetFacingYawRad,
    float SpeedMultiplier,
    float HeadLookYawRad,
    float HeadLookPitchRad,
    bool IsTurnAndSprint);

/// <summary>
/// Pure C# 3-mode pro volleyball footwork and head look-at solver.
/// Keeps players chest-open to the live ball and net using forward run, side-shuffle, and backpedal gaits,
/// switching to turn-and-sprint only on long emergency retreats or curved approaches.
/// </summary>
public static class LocomotionSolver
{
    /// <summary>
    /// Evaluates the optimal footwork gait, body facing yaw, movement speed multiplier, and head look-at angles.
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
        var cfg = scaling ?? StatScalingConfig.Default;
        var rig = rigConfig ?? RigConfig.Default;
        float netYaw = side == CourtSide.TeamA ? 0f : MathF.PI;

        float bdx = ballPos.X - agentPos.X;
        float bdz = ballPos.Z - agentPos.Z;
        float bHoriz = MathF.Sqrt(bdx * bdx + bdz * bdz);
        float ballYaw = bHoriz > 0.05f ? MathF.Atan2(bdx, bdz) : netYaw;

        float mLen = MathF.Sqrt(desiredMoveDir.X * desiredMoveDir.X + desiredMoveDir.Z * desiredMoveDir.Z);
        float mx = mLen > 1e-4f ? desiredMoveDir.X / mLen : 0f;
        float mz = mLen > 1e-4f ? desiredMoveDir.Z / mLen : 0f;

        bool movingAwayFromNet = mLen > 0.05f && (mz * (int)side > 0.35f);
        bool turnAndSprint = !isBlocking
            && !isWalking
            && mLen > 0.05f
            && (isCurvedApproach || (distToTarget > court.HalfLength * cfg.TurnSprintDistanceThresholdRatio && movingAwayFromNet));

        float targetFacingYaw;
        if (isWalking && mLen > 0.05f)
        {
            targetFacingYaw = MathF.Atan2(mx, mz);
        }
        else if (turnAndSprint)
        {
            targetFacingYaw = MathF.Atan2(mx, mz);
        }
        else
        {
            float maxDelta = isBlocking ? cfg.BlockBodyTrackMaxDeltaRad : cfg.BodyTrackMaxDeltaRad;
            float bodyTrackRatio = isBlocking ? cfg.BlockBodyTrackRatio : cfg.BodyTrackRatio;
            float deltaBall = WrapAngle(ballYaw - netYaw);
            float clampedDelta = System.Math.Clamp(deltaBall * bodyTrackRatio, -maxDelta, maxDelta);
            targetFacingYaw = WrapAngle(netYaw + clampedDelta);
        }

        MovementGait gait;
        float speedMult;
        if (mLen <= 0.05f)
        {
            gait = MovementGait.Idle;
            speedMult = 1.0f;
        }
        else if (isWalking)
        {
            gait = MovementGait.Walk;
            speedMult = cfg.WalkSpeedRatio;
        }
        else if (turnAndSprint)
        {
            gait = MovementGait.ForwardRun;
            speedMult = 1.0f;
        }
        else
        {
            // Right-handed Y-up (+Z forward at yaw = 0, +X left at yaw = 0).
            float fwdX = MathF.Sin(targetFacingYaw);
            float fwdZ = MathF.Cos(targetFacingYaw);
            float leftX = MathF.Cos(targetFacingYaw);
            float leftZ = -MathF.Sin(targetFacingYaw);

            float fwdDot = mx * fwdX + mz * fwdZ;
            float leftDot = mx * leftX + mz * leftZ;

            float thresh = cfg.GaitForwardDotThreshold;
            float hyst = cfg.GaitHysteresisMargin;
            float fwdEnter = previousGait == MovementGait.ForwardRun
                ? thresh - hyst
                : (previousGait is MovementGait.SideShuffleLeft or MovementGait.SideShuffleRight ? thresh + hyst : thresh);
            float backEnter = previousGait == MovementGait.Backpedal
                ? -(thresh - hyst)
                : (previousGait is MovementGait.SideShuffleLeft or MovementGait.SideShuffleRight ? -(thresh + hyst) : -thresh);

            if (fwdDot >= fwdEnter)
            {
                gait = MovementGait.ForwardRun;
                speedMult = 1.0f;
            }
            else if (fwdDot <= backEnter)
            {
                gait = MovementGait.Backpedal;
                speedMult = profile.BackpedalSpeedRatio;
            }
            else
            {
                if (previousGait == MovementGait.SideShuffleLeft && leftDot >= -hyst)
                    gait = MovementGait.SideShuffleLeft;
                else if (previousGait == MovementGait.SideShuffleRight && leftDot <= hyst)
                    gait = MovementGait.SideShuffleRight;
                else
                    gait = leftDot >= 0f ? MovementGait.SideShuffleLeft : MovementGait.SideShuffleRight;
                speedMult = profile.SideShuffleSpeedRatio;
            }
        }

        float eyeY = agentPos.Y + rig.HipsHeightMeters + rig.TorsoLengthMeters + rig.HeadRadiusMeters;
        float headYaw = System.Math.Clamp(WrapAngle(ballYaw - targetFacingYaw), -0.95f, 0.95f);
        float headPitch = System.Math.Clamp(-MathF.Atan2(ballPos.Y - eyeY, MathF.Max(0.25f, bHoriz)), -0.85f, 0.45f);

        return new FootworkDecision(
            Gait: gait,
            TargetFacingYawRad: targetFacingYaw,
            SpeedMultiplier: speedMult,
            HeadLookYawRad: headYaw,
            HeadLookPitchRad: headPitch,
            IsTurnAndSprint: turnAndSprint);
    }

    /// <summary>
    /// Normalizes an angle in radians to the range [-PI, PI].
    /// </summary>
    public static float WrapAngle(float a)
    {
        return MathF.IEEERemainder(a, 2f * MathF.PI);
    }
}
