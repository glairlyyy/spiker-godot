using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Animation;

/// <summary>
/// High-level volleyball animation states consumed by <see cref="RigPoseSolver"/>.
/// </summary>
public enum PlayerPoseAction
{
    Idle,
    Run,
    JumpLoad,
    Airborne,
    SpikeWindup,
    SpikeSwing,
    SpikeFollowThrough,
    BlockReach,
    PassPlatform,
    SetHands,
    DiveReach,
    Backpedal,
    SideShuffleLeft,
    SideShuffleRight,
    Walk,
    SplitStep,
    RelaxedIdle
}

/// <summary>
/// Anthropometric dimensions, hitbox sizes, and phase durations for procedural rig solving.
/// </summary>
public sealed record RigConfig(
    float HipsHeightMeters = 0.94f,
    float TorsoLengthMeters = 0.50f,
    float HeadRadiusMeters = 0.145f,
    float ShoulderHalfWidthMeters = 0.21f,
    float HipHalfWidthMeters = 0.11f,
    float UpperArmLengthMeters = 0.30f,
    float ForearmLengthMeters = 0.28f,
    float HandLengthMeters = 0.17f,
    float ThighLengthMeters = 0.44f,
    float ShinLengthMeters = 0.44f,
    float BlockHandWidthMeters = 0.34f,
    float BlockHandHeightMeters = 0.48f,
    float BlockHandThicknessMeters = 0.13f,
    float BlockFullSpreadHalfWidthMeters = 0.24f,
    float BlockSpreadDurationSec = 0.18f,
    float SpikeHandHitRadiusMeters = 0.56f,
    float PassPlatformHitRadiusMeters = 0.62f,
    float SetHandsHitRadiusMeters = 0.58f,
    float DiveExtendDurationSec = 0.22f,
    float SwingWindupDurationSec = 0.18f,
    float SwingStrikeDurationSec = 0.14f,
    float SwingFollowDurationSec = 0.20f,
    float RunStrideFreqRad = 11.5f,
    float MinMaxRunSpeedRef = 6.5f,
    float SwingCommitHorizMaxMeters = 1.45f,
    float SwingCommitVertMarginMeters = 0.38f,
    float SwingHandContactRadiusScale = 1.18f)
{
    public static readonly RigConfig Default = new();

    /// <summary>
    /// Derives real per-player limb lengths, shoulder/hip frame widths, and block hand spread
    /// from <see cref="BodyProfile"/> relative to <see cref="StatScalingConfig.ReferenceHeightMeters"/>.
    /// </summary>
    public static RigConfig FromBodyProfile(BodyProfile body, StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var b = body.Clamped();
        float hScale = b.HeightMeters / MathF.Max(1.0f, cfg.ReferenceHeightMeters);
        float armScale = hScale * b.WingspanRatio;
        float widthScale = hScale * b.Build switch
        {
            BodyBuild.Slim => cfg.SlimBuildWidthScale,
            BodyBuild.Power => cfg.PowerBuildWidthScale,
            _ => cfg.AthleticBuildWidthScale
        };
        var d = Default;
        return d with
        {
            HipsHeightMeters = d.HipsHeightMeters * hScale,
            TorsoLengthMeters = d.TorsoLengthMeters * hScale,
            HeadRadiusMeters = d.HeadRadiusMeters * (0.5f + 0.5f * hScale),
            ShoulderHalfWidthMeters = d.ShoulderHalfWidthMeters * widthScale,
            HipHalfWidthMeters = d.HipHalfWidthMeters * widthScale,
            UpperArmLengthMeters = d.UpperArmLengthMeters * armScale,
            ForearmLengthMeters = d.ForearmLengthMeters * armScale,
            HandLengthMeters = d.HandLengthMeters * armScale,
            ThighLengthMeters = d.ThighLengthMeters * hScale,
            ShinLengthMeters = d.ShinLengthMeters * hScale,
            BlockHandWidthMeters = d.BlockHandWidthMeters * armScale,
            BlockHandHeightMeters = d.BlockHandHeightMeters * armScale,
            BlockFullSpreadHalfWidthMeters = d.BlockFullSpreadHalfWidthMeters * MathF.Max(widthScale, armScale)
        };
    }

    /// <summary>
    /// Overhead standing reach derived strictly from articulated rig limb geometry (zero hardcoded height).
    /// </summary>
    public float ComputeStandingReach(StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        float armLen = UpperArmLengthMeters + ForearmLengthMeters + HandLengthMeters;
        return HipsHeightMeters + TorsoLengthMeters + armLen * cfg.StandingReachArmExtensionRatio;
    }
}

/// <summary>
/// Per-frame gameplay input driving procedural skeletal pose and hitbox anchor calculation.
/// </summary>
public readonly record struct RigPoseInput(
    PlayerPoseAction Action,
    float ActionElapsedSec,
    float MoveCyclePhase,
    float HorizontalSpeed,
    float VerticalVelocity,
    float FacingYawRad,
    float SwingFactor,
    float LoadDepthFactor,
    float DiveReachMeters,
    float BlockPressTiltDeg,
    bool IsRightHanded = true,
    float BlockSpreadDurationSec = 0f,
    float SwingStrikeDurationSec = 0f,
    float SwingWindupDurationSec = 0f,
    float SwingFollowDurationSec = 0f,
    float DiveExtendDurationSec = 0f,
    float HeadLookYawRad = 0f,
    float HeadLookPitchRad = 0f,
    float LocalForwardAccel = 0f,
    float LocalLeftAccel = 0f,
    float IdlePhaseOffsetRad = 0f,
    float TotalTimeSec = 0f,
    StatScalingConfig? Scaling = null);

/// <summary>
/// Solved local-space joint rotations, root offset, and forward-kinematics hitbox anchors.
/// </summary>
public readonly record struct PlayerRigPose(
    Vec3 HipsOffset,
    Vec3 HipsEulerRad,
    Vec3 TorsoEulerRad,
    Vec3 HeadEulerRad,
    Vec3 LeftShoulderEulerRad,
    Vec3 LeftElbowEulerRad,
    Vec3 RightShoulderEulerRad,
    Vec3 RightElbowEulerRad,
    Vec3 LeftHipEulerRad,
    Vec3 LeftKneeEulerRad,
    Vec3 RightHipEulerRad,
    Vec3 RightKneeEulerRad,
    float BlockSpreadProgress,
    float SwingProgress,
    Vec3 LeftBlockHandLocalPos,
    Vec3 RightBlockHandLocalPos,
    Vec3 StrikeHandLocalPos,
    Vec3 PassPlatformLocalPos,
    Vec3 SetHandsLocalPos,
    float EffectiveBlockReachHeight,
    float EffectiveDiveReachDist);

/// <summary>
/// Pure physics-based airborne spike swing commitment, real hand-ball contact, and mid-air WHIFF! evaluation.
/// </summary>
public readonly record struct AirborneSwingEval(
    bool ShouldCommitSwing,
    bool IsHandContact,
    bool IsMidAirWhiff,
    float HandBallDistanceMeters,
    string Reason);
