using System;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Animation;

/// <summary>
/// Pure C# procedural pose and forward-kinematics hitbox anchor solver.
/// Uses right-handed Y-up coordinates (+Z forward, +Y up, +X left).
/// </summary>
public static class RigPoseSolver
{
    private const float DegToRad = MathF.PI / 180f;

    /// <summary>
    /// Computes the stride cycle phase increment (radians) synchronized to real ground speed and leg length
    /// so foot swing cadence matches travel velocity without foot-sliding.
    /// </summary>
    public static float ComputeStridePhaseDelta(
        float horizontalSpeedMps,
        float dt,
        RigConfig? config = null,
        StatScalingConfig? scaling = null)
    {
        var cfg = config ?? RigConfig.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        float legLen = cfg.ThighLengthMeters + cfg.ShinLengthMeters;
        float strideLen = MathF.Max(0.40f, legLen * sCfg.StrideLengthLegRatio);
        return (2f * MathF.PI * MathF.Max(0f, horizontalSpeedMps) / strideLen) * MathF.Max(0f, dt);
    }

    /// <summary>
    /// Transforms a character-local position into world coordinates around <paramref name="agentWorldPos"/>
    /// rotated by <paramref name="facingYawRad"/> around +Y.
    /// </summary>
    public static Vec3 LocalToWorld(Vec3 localPos, Vec3 agentWorldPos, float facingYawRad)
    {
        float c = MathF.Cos(facingYawRad);
        float s = MathF.Sin(facingYawRad);
        return new Vec3(
            agentWorldPos.X + localPos.X * c + localPos.Z * s,
            agentWorldPos.Y + localPos.Y,
            agentWorldPos.Z - localPos.X * s + localPos.Z * c);
    }

    private static float ComputeSwingPeakReachFraction(float swingF)
    {
        return 0.86f + 0.14f * ((swingF - 0.55f) / 0.45f);
    }

    /// <summary>
    /// Computes the character-local Y height of the striking hand at swing contact apex (t = 0.5),
    /// derived strictly from RigConfig limb geometry and SwingFactor (zero hardcoded height offsets).
    /// </summary>
    public static float ComputeStrikeHandApexLocalY(float swingFactor, RigConfig? config = null)
    {
        var cfg = config ?? RigConfig.Default;
        float swingF = System.Math.Clamp(swingFactor, 0.55f, 1.0f);
        float shY = cfg.HipsHeightMeters + cfg.TorsoLengthMeters;
        float armLen = cfg.UpperArmLengthMeters + cfg.ForearmLengthMeters + cfg.HandLengthMeters;
        float reachFrac = ComputeSwingPeakReachFraction(swingF);
        return shY + armLen * reachFrac;
    }

    /// <summary>
    /// Solves joint rotations and local-space hitbox anchors for the requested player action.
    /// </summary>
    public static PlayerRigPose Solve(RigPoseInput input, RigConfig? config = null)
    {
        var cfg = config ?? RigConfig.Default;
        var sCfg = input.Scaling ?? StatScalingConfig.Default;
        float swingF = System.Math.Clamp(input.SwingFactor, 0.55f, 1.0f);
        float loadF = System.Math.Clamp(input.LoadDepthFactor, 0.60f, 1.0f);
        float elapsed = System.Math.Max(0f, input.ActionElapsedSec);
        bool isRight = input.IsRightHanded;

        float hipsY = cfg.HipsHeightMeters;
        float hipsX = 0f;
        float hipsYRot = 0f;
        float hipsZ = 0f;

        float torsoX = 0f;
        float torsoY = 0f;
        float torsoZ = 0f;

        float headX = 0f;
        float headY = 0f;
        float headZ = 0f;

        float leftShoulderX = 0f;
        float leftShoulderY = 0f;
        float leftShoulderZ = 0f;
        float leftElbowX = 0f;

        float rightShoulderX = 0f;
        float rightShoulderY = 0f;
        float rightShoulderZ = 0f;
        float rightElbowX = 0f;

        float leftHipX = 0f;
        float leftKneeX = 0f;
        float rightHipX = 0f;
        float rightKneeX = 0f;

        float blockSpread = 0f;
        float swingProgress = 0f;
        float swingPhaseT = 0f;
        float diveExt = 0f;

        switch (input.Action)
        {
            case PlayerPoseAction.Idle:
            {
                float breath = MathF.Sin(input.TotalTimeSec * sCfg.IdleBreathFreqRad + input.IdlePhaseOffsetRad) * sCfg.IdleBreathAmp;
                float sway = MathF.Sin(input.TotalTimeSec * sCfg.IdleBreathFreqRad * 0.5f + input.IdlePhaseOffsetRad) * sCfg.IdleSwayAmp;
                hipsY = cfg.HipsHeightMeters - 0.14f + breath * 0.45f;
                hipsZ = sway * 0.4f;
                torsoX = 0.56f - breath;
                torsoZ = sway;
                leftHipX = -0.40f;
                rightHipX = -0.40f;
                leftKneeX = 0.64f;
                rightKneeX = 0.64f;
                leftShoulderX = -0.42f;
                rightShoulderX = -0.42f;
                leftShoulderZ = -0.06f;
                rightShoulderZ = 0.06f;
                leftElbowX = -0.16f;
                rightElbowX = -0.16f;
                break;
            }

            case PlayerPoseAction.RelaxedIdle:
            {
                float breath = MathF.Sin(input.TotalTimeSec * sCfg.IdleBreathFreqRad + input.IdlePhaseOffsetRad) * sCfg.IdleBreathAmp;
                float sway = MathF.Sin(input.TotalTimeSec * sCfg.IdleBreathFreqRad * 0.5f + input.IdlePhaseOffsetRad) * sCfg.IdleSwayAmp;
                hipsY = cfg.HipsHeightMeters - 0.03f + breath * 0.35f;
                hipsZ = sway * 0.5f;
                torsoX = 0.08f - breath * 0.7f;
                torsoZ = sway * 1.1f;
                leftHipX = -0.08f;
                rightHipX = -0.08f;
                leftKneeX = 0.15f;
                rightKneeX = 0.15f;
                leftShoulderX = -0.06f;
                rightShoulderX = -0.06f;
                leftShoulderZ = -0.08f;
                rightShoulderZ = 0.08f;
                leftElbowX = -0.12f;
                rightElbowX = -0.12f;
                break;
            }

            case PlayerPoseAction.Run:
            {
                float speedFrac = System.Math.Clamp(input.HorizontalSpeed / cfg.MinMaxRunSpeedRef, 0f, 1.2f);
                float s = MathF.Sin(input.MoveCyclePhase);
                float stanceBob = -MathF.Abs(MathF.Cos(input.MoveCyclePhase)) * 0.05f * speedFrac;
                hipsY = cfg.HipsHeightMeters - 0.07f + stanceBob;
                leftHipX = -0.15f - s * 0.68f * speedFrac;
                rightHipX = -0.15f + s * 0.68f * speedFrac;
                leftKneeX = 0.25f + MathF.Max(0f, s) * 0.85f * speedFrac;
                rightKneeX = 0.25f + MathF.Max(0f, -s) * 0.85f * speedFrac;
                leftShoulderX = -0.25f + s * 0.65f * speedFrac;
                rightShoulderX = -0.25f - s * 0.65f * speedFrac;
                leftElbowX = -0.85f;
                rightElbowX = -0.85f;
                torsoX = 0.15f + 0.18f * speedFrac;
                break;
            }

            case PlayerPoseAction.JumpLoad:
            {
                float crouch = 0.14f + 0.20f * loadF;
                hipsY = cfg.HipsHeightMeters - crouch;
                torsoX = 0.28f + 0.22f * loadF;
                leftShoulderX = 0.65f + 0.45f * loadF;
                rightShoulderX = 0.65f + 0.45f * loadF;
                leftElbowX = -0.25f;
                rightElbowX = -0.25f;
                leftHipX = -0.55f - 0.40f * loadF;
                rightHipX = -0.55f - 0.40f * loadF;
                leftKneeX = 0.95f + 0.55f * loadF;
                rightKneeX = 0.95f + 0.55f * loadF;
                break;
            }

            case PlayerPoseAction.Airborne:
            {
                hipsY = cfg.HipsHeightMeters;
                leftHipX = -0.25f;
                rightHipX = -0.25f;
                leftKneeX = 0.55f;
                rightKneeX = 0.55f;
                leftShoulderX = -2.2f;
                rightShoulderX = -2.2f;
                leftElbowX = -0.35f;
                rightElbowX = -0.35f;
                break;
            }

            case PlayerPoseAction.SpikeWindup:
            {
                float dur = System.Math.Max(0.001f, input.SwingWindupDurationSec > 0f ? input.SwingWindupDurationSec : cfg.SwingWindupDurationSec);
                float t = System.Math.Clamp(elapsed / dur, 0f, 1f);
                float sideSign = isRight ? -1f : 1f;

                torsoX = -(0.12f + 0.22f * swingF) * t;
                torsoY = sideSign * (0.35f + 0.35f * swingF) * t;

                float hitShoulderX = -2.25f - 0.55f * swingF * t;
                float hitShoulderZ = sideSign * (0.28f + 0.30f * swingF * t);
                float hitElbowX = -1.25f * swingF * t;

                float guideShoulderX = -2.35f;
                float guideElbowX = -0.20f;

                if (isRight)
                {
                    rightShoulderX = hitShoulderX;
                    rightShoulderZ = hitShoulderZ;
                    rightElbowX = hitElbowX;
                    leftShoulderX = guideShoulderX;
                    leftElbowX = guideElbowX;
                }
                else
                {
                    leftShoulderX = hitShoulderX;
                    leftShoulderZ = hitShoulderZ;
                    leftElbowX = hitElbowX;
                    rightShoulderX = guideShoulderX;
                    rightElbowX = guideElbowX;
                }

                leftHipX = -0.15f;
                rightHipX = -0.15f;
                leftKneeX = 0.85f * t;
                rightKneeX = 0.85f * t;
                break;
            }

            case PlayerPoseAction.SpikeSwing:
            {
                float dur = System.Math.Max(0.001f, input.SwingStrikeDurationSec > 0f ? input.SwingStrikeDurationSec : cfg.SwingStrikeDurationSec);
                float t = System.Math.Clamp(elapsed / dur, 0f, 1f);
                float sideSign = isRight ? -1f : 1f;
                swingProgress = t;
                swingPhaseT = t;

                torsoX = -0.25f * (1f - t) + 0.26f * t;
                torsoY = sideSign * (0.55f * (1f - t) - 0.25f * t);

                float hitShoulderX = t <= 0.45f
                    ? -2.75f + (-3.05f - (-2.75f)) * (t / 0.45f)
                    : -3.05f + (-1.15f - (-3.05f)) * ((t - 0.45f) / 0.55f);
                float hitElbowX = t < 0.5f
                    ? -0.08f - 0.90f * (1f - 2f * t)
                    : -0.08f - 0.37f * (2f * t - 1f);

                float guideShoulderX = -0.75f;
                float guideElbowX = -1.35f;

                if (isRight)
                {
                    rightShoulderX = hitShoulderX;
                    rightElbowX = hitElbowX;
                    leftShoulderX = guideShoulderX;
                    leftElbowX = guideElbowX;
                }
                else
                {
                    leftShoulderX = hitShoulderX;
                    leftElbowX = hitElbowX;
                    rightShoulderX = guideShoulderX;
                    rightElbowX = guideElbowX;
                }

                leftHipX = -0.15f;
                rightHipX = -0.15f;
                leftKneeX = 0.45f;
                rightKneeX = 0.45f;
                break;
            }

            case PlayerPoseAction.SpikeFollowThrough:
            {
                float dur = System.Math.Max(0.001f, input.SwingFollowDurationSec > 0f ? input.SwingFollowDurationSec : cfg.SwingFollowDurationSec);
                float t = System.Math.Clamp(elapsed / dur, 0f, 1f);
                float sideSign = isRight ? -1f : 1f;
                swingProgress = 1f;

                torsoX = 0.22f + 0.16f * t;
                torsoY = sideSign * (-0.30f * t);

                float hitShoulderX = -0.95f + 1.35f * t;
                float hitShoulderZ = -sideSign * 0.32f * t;
                float hitElbowX = -0.35f;

                float guideShoulderX = -0.15f;
                float guideElbowX = -1.25f;

                if (isRight)
                {
                    rightShoulderX = hitShoulderX;
                    rightShoulderZ = hitShoulderZ;
                    rightElbowX = hitElbowX;
                    leftShoulderX = guideShoulderX;
                    leftElbowX = guideElbowX;
                }
                else
                {
                    leftShoulderX = hitShoulderX;
                    leftShoulderZ = hitShoulderZ;
                    leftElbowX = hitElbowX;
                    rightShoulderX = guideShoulderX;
                    rightElbowX = guideElbowX;
                }

                leftHipX = -0.18f;
                rightHipX = -0.18f;
                leftKneeX = 0.40f;
                rightKneeX = 0.40f;
                break;
            }

            case PlayerPoseAction.BlockReach:
            {
                float dur = System.Math.Max(0.001f, input.BlockSpreadDurationSec > 0f ? input.BlockSpreadDurationSec : cfg.BlockSpreadDurationSec);
                float p = System.Math.Clamp(elapsed / dur, 0f, 1f);
                float spread = 1f - (1f - p) * (1f - p);
                blockSpread = spread;

                float pressTiltRad = input.BlockPressTiltDeg * DegToRad * 0.45f;
                float shoulderX = -1.75f - 1.32f * spread + pressTiltRad;

                leftShoulderX = shoulderX;
                rightShoulderX = shoulderX;
                leftShoulderZ = 0.18f * spread;
                rightShoulderZ = -0.18f * spread;
                leftElbowX = -0.18f * (1f - spread);
                rightElbowX = -0.18f * (1f - spread);
                torsoX = 0.12f * spread;
                leftHipX = -0.08f;
                rightHipX = 0.08f;
                leftKneeX = 0.16f;
                rightKneeX = 0.16f;
                break;
            }

            case PlayerPoseAction.PassPlatform:
            {
                hipsY = cfg.HipsHeightMeters - 0.17f;
                torsoX = 0.52f;
                leftShoulderX = -1.12f;
                rightShoulderX = -1.12f;
                leftShoulderZ = -0.26f;
                rightShoulderZ = 0.26f;
                leftElbowX = -0.05f;
                rightElbowX = -0.05f;
                leftHipX = -0.48f;
                rightHipX = -0.48f;
                leftKneeX = 0.82f;
                rightKneeX = 0.82f;
                break;
            }

            case PlayerPoseAction.SetHands:
            {
                hipsY = cfg.HipsHeightMeters - 0.08f;
                torsoX = 0.06f;
                leftShoulderX = -1.25f;
                rightShoulderX = -1.25f;
                leftElbowX = -1.45f;
                rightElbowX = -1.45f;
                leftShoulderZ = -0.22f;
                rightShoulderZ = 0.22f;
                leftHipX = -0.24f;
                rightHipX = -0.24f;
                leftKneeX = 0.45f;
                rightKneeX = 0.45f;
                break;
            }

            case PlayerPoseAction.DiveReach:
            {
                float dur = System.Math.Max(0.001f, input.DiveExtendDurationSec > 0f ? input.DiveExtendDurationSec : cfg.DiveExtendDurationSec);
                float d = System.Math.Clamp(elapsed / dur, 0f, 1f);
                float ext = 1f - (1f - d) * (1f - d);
                diveExt = ext;

                hipsY = cfg.HipsHeightMeters * (1f - 0.62f * ext);
                hipsX = 1.18f * ext;
                leftShoulderX = -2.83f * ext - 0.45f * (1f - ext);
                rightShoulderX = -2.83f * ext - 0.45f * (1f - ext);
                leftShoulderZ = -0.10f * ext;
                rightShoulderZ = 0.10f * ext;
                leftElbowX = -0.05f;
                rightElbowX = -0.05f;
                leftHipX = 0.35f * ext;
                rightHipX = 0.35f * ext;
                leftKneeX = 0.30f * ext;
                rightKneeX = 0.30f * ext;
                break;
            }

            case PlayerPoseAction.Backpedal:
            {
                float speedFrac = System.Math.Clamp(input.HorizontalSpeed / cfg.MinMaxRunSpeedRef, 0f, 1.15f);
                float s = -MathF.Sin(input.MoveCyclePhase);
                hipsY = cfg.HipsHeightMeters - 0.11f;
                torsoX = 0.22f + 0.10f * speedFrac;
                leftHipX = -0.25f - s * 0.48f * speedFrac;
                rightHipX = -0.25f + s * 0.48f * speedFrac;
                leftKneeX = 0.42f + MathF.Max(0f, -s) * 0.55f * speedFrac;
                rightKneeX = 0.42f + MathF.Max(0f, s) * 0.55f * speedFrac;
                leftShoulderX = -0.58f + s * 0.28f * speedFrac;
                rightShoulderX = -0.58f - s * 0.28f * speedFrac;
                leftElbowX = -0.95f;
                rightElbowX = -0.95f;
                break;
            }

            case PlayerPoseAction.SideShuffleLeft:
            case PlayerPoseAction.SideShuffleRight:
            {
                float speedFrac = System.Math.Clamp(input.HorizontalSpeed / cfg.MinMaxRunSpeedRef, 0f, 1.0f);
                float s = MathF.Sin(input.MoveCyclePhase);
                float dir = input.Action == PlayerPoseAction.SideShuffleLeft ? 1f : -1f;
                hipsY = cfg.HipsHeightMeters - 0.16f;
                torsoX = 0.28f;
                torsoZ = -dir * 0.08f * speedFrac;
                leftHipX = -0.42f - s * 0.28f * speedFrac;
                rightHipX = -0.42f + s * 0.28f * speedFrac;
                leftKneeX = 0.70f + MathF.Max(0f, s) * 0.25f * speedFrac;
                rightKneeX = 0.70f + MathF.Max(0f, -s) * 0.25f * speedFrac;
                leftShoulderX = -0.82f;
                rightShoulderX = -0.82f;
                leftShoulderZ = -0.18f;
                rightShoulderZ = 0.18f;
                leftElbowX = -0.55f;
                rightElbowX = -0.55f;
                break;
            }

            case PlayerPoseAction.Walk:
            {
                float walkScale = System.Math.Clamp(input.HorizontalSpeed / MathF.Max(0.5f, cfg.MinMaxRunSpeedRef * sCfg.WalkSpeedRatio), 0f, 1.15f);
                float s = MathF.Sin(input.MoveCyclePhase);
                float bob = MathF.Abs(MathF.Cos(input.MoveCyclePhase)) * 0.018f * walkScale;
                hipsY = cfg.HipsHeightMeters - 0.02f + bob;
                torsoX = 0.06f;
                leftHipX = -0.05f - s * 0.34f * walkScale;
                rightHipX = -0.05f + s * 0.34f * walkScale;
                leftKneeX = 0.12f + MathF.Max(0f, s) * 0.36f * walkScale;
                rightKneeX = 0.12f + MathF.Max(0f, -s) * 0.36f * walkScale;
                leftShoulderX = -0.06f + s * 0.24f * walkScale;
                rightShoulderX = -0.06f - s * 0.24f * walkScale;
                leftShoulderZ = -0.06f;
                rightShoulderZ = 0.06f;
                leftElbowX = -0.18f;
                rightElbowX = -0.18f;
                break;
            }

            case PlayerPoseAction.SplitStep:
            {
                hipsY = cfg.HipsHeightMeters - 0.14f;
                torsoX = 0.38f;
                leftHipX = -0.44f;
                rightHipX = -0.44f;
                leftKneeX = 0.72f;
                rightKneeX = 0.72f;
                leftShoulderX = -0.42f;
                rightShoulderX = -0.42f;
                leftShoulderZ = -0.16f;
                rightShoulderZ = 0.16f;
                leftElbowX = -0.45f;
                rightElbowX = -0.45f;
                break;
            }
        }

        // Physical acceleration lean / lateral banking during grounded locomotion
        if (input.Action is PlayerPoseAction.Run or PlayerPoseAction.Walk or PlayerPoseAction.Backpedal
            or PlayerPoseAction.SideShuffleLeft or PlayerPoseAction.SideShuffleRight)
        {
            float fwdLean = System.Math.Clamp(input.LocalForwardAccel * sCfg.AccelLeanForwardRadPerMps2, -sCfg.AccelLeanMaxRad, sCfg.AccelLeanMaxRad);
            float sideLean = System.Math.Clamp(-input.LocalLeftAccel * sCfg.AccelLeanSideRadPerMps2, -sCfg.AccelLeanMaxRad, sCfg.AccelLeanMaxRad);
            torsoX += fwdLean;
            torsoZ += sideLean;
        }

        // Clamped anatomical head look-at (+Z forward, +Y up, +X left):
        // negative headX pitches chin up toward high balls; positive headY turns head left.
        float headScale = input.Action == PlayerPoseAction.DiveReach ? 0.35f : 1.0f;
        headY = System.Math.Clamp(input.HeadLookYawRad, -0.95f, 0.95f) * headScale;
        headX = System.Math.Clamp(input.HeadLookPitchRad, -0.85f, 0.45f) * headScale;

        // Forward-kinematics shoulder anchor in character-local space.
        float spinePitch = hipsX + torsoX;
        float shY = hipsY + cfg.TorsoLengthMeters * MathF.Cos(spinePitch);
        float shZ = cfg.TorsoLengthMeters * MathF.Sin(spinePitch);
        float armLen = cfg.UpperArmLengthMeters + cfg.ForearmLengthMeters + cfg.HandLengthMeters;

        Vec3 leftBlockHand;
        Vec3 rightBlockHand;
        if (input.Action == PlayerPoseAction.BlockReach)
        {
            float baseHalfW = cfg.ShoulderHalfWidthMeters * 0.75f;
            float halfW = baseHalfW + (cfg.BlockFullSpreadHalfWidthMeters - baseHalfW) * blockSpread;
            float blockY = shY + armLen * (0.45f + 0.52f * blockSpread);
            float blockZ = shZ + 0.16f + 0.14f * blockSpread;
            leftBlockHand = new Vec3(halfW, blockY, blockZ);
            rightBlockHand = new Vec3(-halfW, blockY, blockZ);
        }
        else
        {
            leftBlockHand = new Vec3(cfg.ShoulderHalfWidthMeters, shY + 0.35f, shZ + 0.15f);
            rightBlockHand = new Vec3(-cfg.ShoulderHalfWidthMeters, shY + 0.35f, shZ + 0.15f);
        }

        float hitX = (isRight ? -1f : 1f) * cfg.ShoulderHalfWidthMeters;
        float peakSwingReachFrac = ComputeSwingPeakReachFraction(swingF);
        Vec3 strikeHand = input.Action switch
        {
            PlayerPoseAction.SpikeSwing => new Vec3(
                hitX,
                shY + armLen * (0.78f + (peakSwingReachFrac - 0.78f) * MathF.Sin(swingPhaseT * MathF.PI)),
                shZ + 0.15f + 0.42f * swingPhaseT),
            PlayerPoseAction.SpikeWindup => new Vec3(
                hitX,
                shY + armLen * 0.62f,
                shZ - 0.25f * swingF),
            _ => new Vec3(
                hitX,
                shY + armLen * 0.85f,
                shZ + 0.18f)
        };

        Vec3 passPlatform;
        if (input.Action == PlayerPoseAction.DiveReach)
        {
            float maxArmReach = shZ + armLen + 0.28f;
            float reachZ = System.Math.Min(input.DiveReachMeters, maxArmReach) * (0.45f + 0.55f * diveExt);
            float reachY = System.Math.Max(0.22f, hipsY + 0.12f);
            passPlatform = new Vec3(0f, reachY, reachZ);
        }
        else
        {
            passPlatform = new Vec3(0f, System.Math.Max(0.55f, shY - 0.28f), shZ + 0.48f);
        }

        var setHands = new Vec3(0f, shY + 0.44f, shZ + 0.22f);
        float effectiveBlockReachHeight = System.Math.Max(leftBlockHand.Y, rightBlockHand.Y) + cfg.BlockHandHeightMeters * 0.5f;
        float effectiveDiveReachDist = passPlatform.Z;

        return new PlayerRigPose(
            HipsOffset: new Vec3(0f, hipsY, 0f),
            HipsEulerRad: new Vec3(hipsX, hipsYRot, hipsZ),
            TorsoEulerRad: new Vec3(torsoX, torsoY, torsoZ),
            HeadEulerRad: new Vec3(headX, headY, headZ),
            LeftShoulderEulerRad: new Vec3(leftShoulderX, leftShoulderY, leftShoulderZ),
            LeftElbowEulerRad: new Vec3(leftElbowX, 0f, 0f),
            RightShoulderEulerRad: new Vec3(rightShoulderX, rightShoulderY, rightShoulderZ),
            RightElbowEulerRad: new Vec3(rightElbowX, 0f, 0f),
            LeftHipEulerRad: new Vec3(leftHipX, 0f, 0f),
            LeftKneeEulerRad: new Vec3(leftKneeX, 0f, 0f),
            RightHipEulerRad: new Vec3(rightHipX, 0f, 0f),
            RightKneeEulerRad: new Vec3(rightKneeX, 0f, 0f),
            BlockSpreadProgress: blockSpread,
            SwingProgress: swingProgress,
            LeftBlockHandLocalPos: leftBlockHand,
            RightBlockHandLocalPos: rightBlockHand,
            StrikeHandLocalPos: strikeHand,
            PassPlatformLocalPos: passPlatform,
            SetHandsLocalPos: setHands,
            EffectiveBlockReachHeight: effectiveBlockReachHeight,
            EffectiveDiveReachDist: effectiveDiveReachDist);
    }

    /// <summary>
    /// Evaluates real commit-to-swing, active swinging-hand contact, and mid-air WHIFF! for any airborne attacker.
    /// Once the attacker commits their arm swing, contact succeeds ONLY if the ball physically passes inside the
    /// active swinging hand radius; if the swing completes without intersecting the ball, a real mid-air WHIFF occurs.
    /// </summary>
    public static AirborneSwingEval EvaluateAirborneSwing(
        Vec3 strikeHandWorldPos,
        Vec3 ballPos,
        Vec3 ballVel,
        Vec3 attackerWorldPos,
        float currentReachHeight,
        bool isAirborne,
        bool hasCommittedSwing,
        bool isSwingActive,
        bool swingFinishedWithoutHit,
        float tempoHitWindowHorizMeters,
        float maxContactVelY,
        RigConfig? config = null)
    {
        var cfg = config ?? RigConfig.Default;
        float dx = ballPos.X - attackerWorldPos.X;
        float dz = ballPos.Z - attackerWorldPos.Z;
        float horizDist = MathF.Sqrt(dx * dx + dz * dz);
        float handDist = Vec3.Distance(strikeHandWorldPos, ballPos);

        // 1. Mid-air WHIFF: attacker committed their swing and finished the strike arc without touching the ball
        if (hasCommittedSwing && swingFinishedWithoutHit)
        {
            string reason = ballPos.Y > currentReachHeight + cfg.SwingCommitVertMarginMeters
                ? "SWUNG UNDER BALL"
                : horizDist > tempoHitWindowHorizMeters
                    ? "SET OUT OF REACH"
                    : "TIMING MISS";
            return new AirborneSwingEval(
                ShouldCommitSwing: false,
                IsHandContact: false,
                IsMidAirWhiff: true,
                HandBallDistanceMeters: handDist,
                Reason: reason);
        }

        // 2. Active swing contact: ball must physically intersect the swinging hand hitbox!
        if (isSwingActive)
        {
            float effectiveHandRadius = MathF.Min(cfg.SpikeHandHitRadiusMeters * cfg.SwingHandContactRadiusScale, MathF.Max(0.55f, tempoHitWindowHorizMeters));
            bool hit = handDist <= effectiveHandRadius
                && ballPos.Y >= 1.0f
                && ballPos.Y <= currentReachHeight + 0.24f;
            return new AirborneSwingEval(
                ShouldCommitSwing: false,
                IsHandContact: hit,
                IsMidAirWhiff: false,
                HandBallDistanceMeters: handDist,
                Reason: hit ? "CLEAN HAND CONTACT" : "SWINGING");
        }

        // 3. Commit-to-swing trigger when airborne and ball enters the striking envelope
        if (isAirborne && !hasCommittedSwing)
        {
            bool commit = horizDist <= cfg.SwingCommitHorizMaxMeters
                && ballPos.Y >= 1.25f
                && ballVel.Y <= maxContactVelY
                && (handDist <= cfg.SpikeHandHitRadiusMeters * 1.65f
                    || ballPos.Y <= currentReachHeight + cfg.SwingCommitVertMarginMeters);

            if (commit)
            {
                // Immediate contact check if ball is already squarely on the strike hand at commit moment
                float effectiveHandRadius = MathF.Min(cfg.SpikeHandHitRadiusMeters * cfg.SwingHandContactRadiusScale, MathF.Max(0.55f, tempoHitWindowHorizMeters));
                bool instantHit = handDist <= effectiveHandRadius
                    && ballPos.Y <= currentReachHeight + 0.22f;
                return new AirborneSwingEval(
                    ShouldCommitSwing: true,
                    IsHandContact: instantHit,
                    IsMidAirWhiff: false,
                    HandBallDistanceMeters: handDist,
                    Reason: instantHit ? "INSTANT CONTACT" : "COMMIT SWING");
            }
        }

        return new AirborneSwingEval(false, false, false, handDist, "TRACKING");
    }
}
