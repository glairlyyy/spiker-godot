using System.Text.Json;
using System.Text.Json.Serialization;

namespace Spiker.Core.Players;

/// <summary>
/// Centralized, JSON-serializable stat-to-physics scaling configuration for KILL LINE.
/// Tune balance in <c>godot/config/balance.json</c> without modifying simulation logic.
/// </summary>
public sealed record StatScalingConfig(
    // Fatigue & Morale
    float FatigueThreshold = 0.40f,
    float FatigueMinScale = 0.78f,
    float FatigueMaxErrorMult = 0.65f,
    float MoralePhysicalSwing = 0.12f,
    float MoraleErrorConeSwing = 0.24f,

    // Movement / Jump / Strike / Control / Block / Reaction
    float RunSpeedBase = 4.2f,
    float RunSpeedAgiSpan = 2.2f,
    float RunSpeedEndSpan = 0.4f,
    float AccelBase = 14.0f,
    float AccelAgiSpan = 10.0f,
    float JumpHeightBase = 0.50f,
    float JumpHeightPowerSpan = 0.65f,
    float JumpStrengthWeight = 0.70f,
    float JumpAgilityWeight = 0.30f,
    float DefaultStandingReach = 2.15f,
    float SpikeSpeedBase = 15.0f,
    float SpikeSpeedPowerSpan = 13.0f,
    float ServeSpeedBase = 13.0f,
    float ServeSpeedPowerSpan = 11.0f,
    float StrikeStrengthWeight = 0.78f,
    float StrikeAgilityWeight = 0.22f,
    float ErrorConeBaseDeg = 11.0f,
    float ErrorConeControlSpanDeg = 8.5f,
    float ControlFlexWeight = 0.65f,
    float ControlAgiWeight = 0.35f,
    float DiveReachBase = 1.10f,
    float DiveReachFlexSpan = 0.55f,
    float DiveReachAgiSpan = 0.30f,
    float BlockStiffnessBase = 0.45f,
    float BlockStiffnessStrSpan = 0.35f,
    float BlockStiffnessEndSpan = 0.15f,
    float ReactionDelayBaseSec = 0.32f,
    float ReactionDelayWitSpanSec = 0.22f,
    float ReactionFatiguePenaltyScale = 0.25f,

    // Landing & Faked-Only DOUBLE JUMP!
    float QuickRejumpMinAgility = 80f,
    float QuickRejumpMinFlexibility = 76f,
    float QuickRejumpMinStaminaRatio = 0.45f,
    float NormalLandingRecoveryBaseSec = 0.84f,
    float NormalLandingRecoverySpringSpanSec = 0.30f,
    float LandingFatiguePenaltyScale = 0.35f,
    float ReflexRejumpRecoveryBaseSec = 0.14f,
    float ReflexRejumpRecoverySpringSpanSec = 0.04f,
    float ReflexRejumpHeightBase = 0.82f,
    float ReflexRejumpHeightSpringSpan = 0.08f,
    float ReflexRejumpStaminaCostMult = 1.50f,

    // Rig & Recovery Durations
    float BlockSpreadBaseSec = 0.24f,
    float BlockSpreadSpanSec = 0.13f,
    float SwingStrikeBaseSec = 0.18f,
    float SwingStrikeSpanSec = 0.085f,
    float SwingWindupBaseSec = 0.22f,
    float SwingWindupSpanSec = 0.09f,
    float SwingFollowBaseSec = 0.24f,
    float SwingFollowSpanSec = 0.09f,
    float DiveExtendBaseSec = 0.26f,
    float DiveExtendSpanSec = 0.10f,
    float DiveRecoveryBaseSec = 0.72f,
    float DiveRecoverySpanSec = 0.34f,
    float JumpLoadLeadBaseSec = 0.19f,
    float JumpLoadLeadSpanSec = 0.06f,
    float RigFatigueDurationPenaltyScale = 0.28f,

    // Ball Aerodynamics Scales
    float TopspinMinScale = 0.55f,
    float TopspinMaxScale = 1.20f,
    float FloatWobbleMinScale = 0.50f,
    float FloatWobbleMaxScale = 1.25f,

    // Block Press & Hand Zones
    float BlockPressTiltMinDeg = 28f,
    float BlockPressTiltMaxDeg = 50f,
    float ToolEdgeZoneBaseRatio = 0.18f,
    float ToolEdgeZoneSpanRatio = 0.08f,
    float SoftTouchTopZoneBaseRatio = 0.13f,
    float SoftTouchTopZoneSpanRatio = 0.08f,

    // Pipe Broad Jump
    float PipeBroadJumpBaseImpulse = 1.65f,
    float PipeBroadJumpSpanImpulse = 1.35f,

    // Endurance Stamina Economy
    float StaminaRecoveryMinScale = 0.75f,
    float StaminaRecoveryMaxScale = 1.45f,
    float StaminaDrainMaxScale = 1.22f,
    float StaminaDrainMinScale = 0.74f,

    // Jump Timing Error & Spike Speed Reference
    float JumpTimingMaxErrorSec = 0.14f,
    float JumpTimingMinErrorSec = 0.018f,
    float JumpTimingFatigueErrorMult = 0.75f,
    float JumpTimingFastTempoErrorMult = 1.35f,
    float JumpTimingExpectedSpikeSpeedBase = 21.0f,

    // Mental / Perception Contests (Wit-vs-Wit & Commit Fake)
    float SetReadBaseDelaySec = 0.065f,
    float SetReadWitDeltaScaleSec = 0.065f,
    float SetReadMinDelaySec = 0.025f,
    float SetReadMaxDelaySec = 0.15f,
    float SetReadFatiguePenaltySec = 0.035f,
    float SetterDumpBaseDeceptionSec = 0.21f,
    float SetterDumpWitDeltaScaleSec = 0.12f,
    float SetterDumpMinDeceptionSec = 0.09f,
    float SetterDumpMaxDeceptionSec = 0.36f,
    float SetterDumpFatiguePenaltySec = 0.05f,
    float CommitFakeBasePenaltySec = 0.48f,
    float CommitFakeSpanPenaltySec = 0.28f,
    float CommitFakeMinPenaltySec = 0.18f,
    float CommitFakeMaxPenaltySec = 0.62f,
    float CommitFakeFatiguePenaltyScale = 0.30f,

    // Footwork, Wide-Arc Runway & Kinetic Approach Momentum
    float BackpedalSpeedBaseRatio = 0.70f,
    float BackpedalSpeedSpanRatio = 0.18f,
    float SideShuffleSpeedBaseRatio = 0.76f,
    float SideShuffleSpeedSpanRatio = 0.16f,
    float TurnSprintDistanceThresholdRatio = 0.52f,
    float StandingJumpBaseRatio = 0.82f,
    float StandingJumpStrengthSpanRatio = 0.06f,
    float ApproachJumpBonusBaseRatio = 0.14f,
    float ApproachJumpBonusSpanRatio = 0.10f,
    float FrontRowAirCarryScale = 0.42f,
    float StandingSpikeSpeedBaseRatio = 0.85f,
    float StandingSpikeSpeedSpanRatio = 0.04f,
    float ApproachSpikeBonusBaseRatio = 0.13f,
    float ApproachSpikeBonusSpanRatio = 0.08f,
    float WideArcApproachBaseWidthRatio = 1.08f,
    float WideArcApproachAgilitySpanRatio = 0.17f,

    // Anthropometry & Per-Player Rig Scaling
    float ReferenceHeightMeters = 1.80f,
    float SlimBuildWidthScale = 0.90f,
    float AthleticBuildWidthScale = 1.00f,
    float PowerBuildWidthScale = 1.12f,
    float StandingReachArmExtensionRatio = 0.94f,

    // Setter Positive/Negative Wit Read
    float SetterWitPositiveThreshold = 68f,
    float SetterAttackerMinClearanceOverNetMeters = 0.08f,
    float SetterAttackerMinStaminaRatio = 0.25f,
    float SetterFatigueReadErrorScale = 0.75f,
    float SetterStrikeComfortMarginMeters = 0.14f,

    // Action Recovery: Soft vs Hard Receive & Landing Impact Lockout
    float SoftReceiveRecoveryBaseSec = 0.22f,
    float SoftReceiveRecoverySpanSec = 0.08f,
    float HardReceiveRecoveryBaseSec = 0.48f,
    float HardReceiveRecoverySpanSec = 0.16f,
    float HardReceiveSpeedMinMps = 10.0f,
    float HardReceiveSpeedMaxMps = 22.0f,
    float LandingActionLockoutFraction = 0.55f,

    // Natural Movement, Gait Hysteresis, Waypoint Rounding, Split-Step & Animation Polish
    float DecelBase = 18.0f,
    float DecelAgiSpan = 12.0f,
    float TurnRateBaseRadPerSec = 6.5f,
    float TurnRateAgiSpanRadPerSec = 6.0f,
    float BodyTrackRatio = 0.55f,
    float BodyTrackMaxDeltaRad = 0.65f,
    float BlockBodyTrackRatio = 0.35f,
    float BlockBodyTrackMaxDeltaRad = 0.20f,
    float GaitForwardDotThreshold = 0.45f,
    float GaitHysteresisMargin = 0.12f,
    float MovePoseEnterSpeedMps = 0.45f,
    float MovePoseExitSpeedMps = 0.22f,
    float WaypointLookaheadSec = 0.24f,
    float SplitStepHopHeightMeters = 0.10f,
    float SplitStepBaseErrorSec = 0.14f,
    float SplitStepMinErrorSec = 0.015f,
    float SplitStepPenaltyScale = 0.85f,
    float WalkSpeedRatio = 0.34f,
    float BetweenRallyTimeoutSec = 3.2f,
    float BetweenRallyArriveDistMeters = 0.28f,
    float StrideLengthLegRatio = 1.65f,
    float AccelLeanForwardRadPerMps2 = 0.016f,
    float AccelLeanSideRadPerMps2 = 0.014f,
    float AccelLeanMaxRad = 0.22f,
    float IdleBreathFreqRad = 2.2f,
    float IdleBreathAmp = 0.022f,
    float IdleSwayAmp = 0.025f,

    // Pillar A: Human Tactical Play-Caller Slow-Mo Windows
    float TacticalSlowMoScale = 0.03f,
    float TacticalCallWindowRealSec = 20.0f
)
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// Parameterless constructor used by <see cref="JsonSerializer"/> to avoid parameterized constructor limits
    /// while preserving all default values for omitted JSON keys.
    /// </summary>
    [JsonConstructor]
    public StatScalingConfig() : this(FatigueThreshold: 0.40f)
    {
    }

    public static readonly StatScalingConfig Default = new();

    /// <summary>
    /// Loads a <see cref="StatScalingConfig"/> from a JSON file on disk, returning <see cref="Default"/>
    /// if the file does not exist or fails to parse.
    /// </summary>
    public static StatScalingConfig LoadFromJsonFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return Default;

        try
        {
            return FromJson(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return Default;
        }
        catch (IOException)
        {
            return Default;
        }
        catch (UnauthorizedAccessException)
        {
            return Default;
        }
    }

    /// <summary>
    /// Deserializes a <see cref="StatScalingConfig"/> from JSON, returning <see cref="Default"/>
    /// when <paramref name="json"/> is null or whitespace.
    /// </summary>
    public static StatScalingConfig FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Default;

        return JsonSerializer.Deserialize<StatScalingConfig>(json, ReadOptions) ?? Default;
    }

    /// <summary>
    /// Serializes this configuration to pretty-printed JSON.
    /// </summary>
    public string ToJson() => JsonSerializer.Serialize(this, WriteOptions);
}
