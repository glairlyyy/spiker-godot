using Spiker.Core.Animation;

namespace Spiker.Core.Players;

public enum Role
{
    Setter,
    MiddleBlocker,
    WingSpiker
}

/// <summary>
/// Single-layer 5 Body Stats (25–99) + 2 Match Bars (Stamina, Morale).
/// Drives 3D volleyball physics directly without legacy Power/Def/Speed/Jump indirection.
/// </summary>
public readonly record struct PlayerStats(
    float Strength,
    float Agility,
    float Endurance,
    float Flexibility,
    float Wit,
    float StaminaRatio = 1.0f, // 0..1 current stamina fraction
    float Morale = 0.5f        // 0..1 (0.5 = neutral, 1.0 = fired up / Zone)
)
{
    public const float MinStat = 25f;
    public const float MaxStat = 99f;

    public static float ClampStat(float value) => System.Math.Clamp(value, MinStat, MaxStat);

    public PlayerStats Clamped() => new(
        ClampStat(Strength),
        ClampStat(Agility),
        ClampStat(Endurance),
        ClampStat(Flexibility),
        ClampStat(Wit),
        System.Math.Clamp(StaminaRatio, 0f, 1f),
        System.Math.Clamp(Morale, 0f, 1f)
    );

    /// <summary>
    /// Swing range (0.55–1.0): full arm swing requires Flexibility >= 0.85 * Strength.
    /// Prevents pure-Strength "stiff muscle" builds from hitting max spike speed without Flexibility.
    /// </summary>
    public float SwingFactor => Strength > 0f
        ? System.Math.Clamp(Flexibility / (0.85f * Strength), 0.55f, 1.0f)
        : 1.0f;

    /// <summary>
    /// Jump load depth (0.60–1.0): deep explosive crouch requires Flexibility >= 0.80 * Strength.
    /// </summary>
    public float LoadDepthFactor => Strength > 0f
        ? System.Math.Clamp(Flexibility / (0.80f * Strength), 0.60f, 1.0f)
        : 1.0f;

    /// <summary>
    /// Max stamina pool driven by Endurance (95..140).
    /// </summary>
    public float MaxStamina => 80f + 0.6f * ClampStat(Endurance);

    /// <summary>
    /// Converts the 5 Body Stats + Stamina/Morale directly into real-world 3D physical capabilities.
    /// </summary>
    public PhysicalProfile ToPhysicalProfile(StatScalingConfig? scaling = null, BodyProfile? body = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var s = Clamped();

        // Fatigue: full output above FatigueThreshold, degrades smoothly down to FatigueMinScale at 0% stamina.
        float freshFactor = cfg.FatigueThreshold > 0f
            ? System.Math.Clamp(s.StaminaRatio / cfg.FatigueThreshold, 0f, 1f)
            : 1f;
        float fatigueScale = cfg.FatigueMinScale + (1f - cfg.FatigueMinScale) * freshFactor;
        float fatigueErrorMult = 1.0f + cfg.FatigueMaxErrorMult * (1f - freshFactor);

        // Morale nudge: subtle focus/explosiveness and precision swing (0.5 = 1.0x)
        float moraleScale = 1.0f + (s.Morale - 0.5f) * cfg.MoralePhysicalSwing;
        float moraleErrorMult = 1.0f - (s.Morale - 0.5f) * cfg.MoraleErrorConeSwing;

        static float Norm(float v) => (v - MinStat) / (MaxStat - MinStat);

        float strN = Norm(s.Strength);
        float agiN = Norm(s.Agility);
        float endN = Norm(s.Endurance);
        float flexN = Norm(s.Flexibility);
        float witN = Norm(s.Wit);

        float swing = s.SwingFactor;
        float depth = s.LoadDepthFactor;
        float swingN = System.Math.Clamp((swing - 0.55f) / 0.45f, 0f, 1f);
        float depthN = System.Math.Clamp((depth - 0.60f) / 0.40f, 0f, 1f);

        // Movement: Agility primary, Endurance supports sustained top pace
        float maxRunSpeed = (cfg.RunSpeedBase + cfg.RunSpeedAgiSpan * agiN + cfg.RunSpeedEndSpan * endN) * fatigueScale * moraleScale;
        float acceleration = (cfg.AccelBase + cfg.AccelAgiSpan * agiN) * fatigueScale;
        float deceleration = (cfg.DecelBase + cfg.DecelAgiSpan * agiN) * fatigueScale;
        float turnRateRadPerSec = (cfg.TurnRateBaseRadPerSec + cfg.TurnRateAgiSpanRadPerSec * agiN) * fatigueScale;

        // Jump: Strength (gated by Flexibility load depth) + Agility springiness
        float jumpPower = (cfg.JumpStrengthWeight * strN * depth) + (cfg.JumpAgilityWeight * agiN);
        float jumpHeight = (cfg.JumpHeightBase + cfg.JumpHeightPowerSpan * jumpPower) * fatigueScale * moraleScale;
        float standingReach = body.HasValue
            ? RigConfig.FromBodyProfile(body.Value, cfg).ComputeStandingReach(cfg)
            : RigConfig.Default.ComputeStandingReach(cfg);

        // Spike & Serve speed: Strength (gated by Flexibility swing range) + Agility whip
        float strikePower = (cfg.StrikeStrengthWeight * strN * swing) + (cfg.StrikeAgilityWeight * agiN);
        float maxSpikeSpeed = (cfg.SpikeSpeedBase + cfg.SpikeSpeedPowerSpan * strikePower) * fatigueScale * moraleScale;
        float maxServeSpeed = (cfg.ServeSpeedBase + cfg.ServeSpeedPowerSpan * strikePower) * fatigueScale * moraleScale;

        // Touch precision & Dive: Flexibility + Agility control Error Cone & reach
        float controlN = cfg.ControlFlexWeight * flexN + cfg.ControlAgiWeight * agiN;
        float errorConeDeg = (cfg.ErrorConeBaseDeg - cfg.ErrorConeControlSpanDeg * controlN) * fatigueErrorMult * moraleErrorMult;
        float diveReach = (cfg.DiveReachBase + cfg.DiveReachFlexSpan * flexN + cfg.DiveReachAgiSpan * agiN) * fatigueScale;

        // Block stiffness: Strength holds against heavy spikes, Endurance prevents arm collapse
        float blockStiffness = (cfg.BlockStiffnessBase + cfg.BlockStiffnessStrSpan * strN + cfg.BlockStiffnessEndSpan * endN) * fatigueScale;

        // Reaction delay: Wit governs how fast the player reads the setter/ball trajectory
        float reactionDelaySec = (cfg.ReactionDelayBaseSec - cfg.ReactionDelayWitSpanSec * witN)
            * (1f + cfg.ReactionFatiguePenaltyScale * (1f - freshFactor));

        // Landing absorption & faked-only DOUBLE JUMP!:
        // Normal jumps ALWAYS enforce full LandingRecoverySec even for Elites (prevents cheesy pogo-jumping).
        float springN = 0.55f * agiN + 0.30f * flexN + 0.15f * endN;
        bool canQuickRejump = s.Agility >= cfg.QuickRejumpMinAgility
            && s.Flexibility >= cfg.QuickRejumpMinFlexibility
            && s.StaminaRatio >= cfg.QuickRejumpMinStaminaRatio;
        float landingRecoverySec = (cfg.NormalLandingRecoveryBaseSec - cfg.NormalLandingRecoverySpringSpanSec * springN)
            * (1f + cfg.LandingFatiguePenaltyScale * (1f - freshFactor));
        float reflexRejumpRecoverySec = cfg.ReflexRejumpRecoveryBaseSec - cfg.ReflexRejumpRecoverySpringSpanSec * springN;
        float reflexRejumpHeightScale = cfg.ReflexRejumpHeightBase + cfg.ReflexRejumpHeightSpringSpan * springN;
        float rejumpHeightScale = canQuickRejump ? reflexRejumpHeightScale : 0.70f;

        // Rig limb speeds & recovery durations
        float fatigueDurMult = 1f + cfg.RigFatigueDurationPenaltyScale * (1f - freshFactor);
        float blockSpreadDurationSec = (cfg.BlockSpreadBaseSec - cfg.BlockSpreadSpanSec * (0.60f * agiN + 0.40f * strN)) * fatigueDurMult;
        float swingStrikeDurationSec = (cfg.SwingStrikeBaseSec - cfg.SwingStrikeSpanSec * (0.65f * agiN + 0.35f * swingN)) * fatigueDurMult;
        float swingWindupDurationSec = (cfg.SwingWindupBaseSec - cfg.SwingWindupSpanSec * (0.60f * agiN + 0.40f * flexN)) * fatigueDurMult;
        float swingFollowDurationSec = (cfg.SwingFollowBaseSec - cfg.SwingFollowSpanSec * (0.60f * agiN + 0.40f * flexN)) * fatigueDurMult;
        float diveExtendDurationSec = (cfg.DiveExtendBaseSec - cfg.DiveExtendSpanSec * (0.55f * agiN + 0.45f * flexN)) * fatigueDurMult;
        float diveRecoverySec = (cfg.DiveRecoveryBaseSec - cfg.DiveRecoverySpanSec * (0.50f * agiN + 0.50f * flexN)) * fatigueDurMult;
        float softReceiveRecoverySec = (cfg.SoftReceiveRecoveryBaseSec - cfg.SoftReceiveRecoverySpanSec * (0.50f * agiN + 0.50f * flexN)) * fatigueDurMult;
        float hardReceiveRecoverySec = (cfg.HardReceiveRecoveryBaseSec - cfg.HardReceiveRecoverySpanSec * (0.50f * agiN + 0.50f * flexN)) * fatigueDurMult;
        float jumpLoadLeadSec = (cfg.JumpLoadLeadBaseSec - cfg.JumpLoadLeadSpanSec * (0.65f * agiN + 0.35f * (1f - depthN))) * fatigueDurMult;

        // Block press tilt & hand zone control
        float blockPressTiltDeg = (cfg.BlockPressTiltMinDeg + (cfg.BlockPressTiltMaxDeg - cfg.BlockPressTiltMinDeg) * (0.60f * strN + 0.40f * flexN)) * fatigueScale;
        float blockControlN = (0.55f * witN + 0.45f * flexN) * fatigueScale;
        float toolEdgeZoneRatio = System.Math.Clamp(cfg.ToolEdgeZoneBaseRatio - cfg.ToolEdgeZoneSpanRatio * blockControlN, 0.08f, 0.22f);
        float softTouchTopZoneRatio = System.Math.Clamp(cfg.SoftTouchTopZoneBaseRatio + cfg.SoftTouchTopZoneSpanRatio * blockControlN, 0.10f, 0.25f);

        // Pipe broad jump & ball aerodynamics
        float pipeBroadJumpImpulse = (cfg.PipeBroadJumpBaseImpulse + cfg.PipeBroadJumpSpanImpulse * (0.50f * strN * depth + 0.50f * agiN)) * fatigueScale;
        float topspinScale = (cfg.TopspinMinScale + (cfg.TopspinMaxScale - cfg.TopspinMinScale) * (0.65f * strN + 0.35f * swingN)) * fatigueScale;
        float floatWobbleScale = (cfg.FloatWobbleMinScale + (cfg.FloatWobbleMaxScale - cfg.FloatWobbleMinScale) * (0.60f * flexN + 0.40f * witN)) * fatigueScale;

        // Endurance stamina economy
        float staminaRecoveryScale = cfg.StaminaRecoveryMinScale + (cfg.StaminaRecoveryMaxScale - cfg.StaminaRecoveryMinScale) * endN;
        float staminaDrainScale = cfg.StaminaDrainMaxScale - (cfg.StaminaDrainMaxScale - cfg.StaminaDrainMinScale) * endN;

        // Footwork, wide-arc runway & kinetic approach momentum
        float footworkN = 0.60f * agiN + 0.40f * flexN;
        float backpedalSpeedRatio = System.Math.Clamp((cfg.BackpedalSpeedBaseRatio + cfg.BackpedalSpeedSpanRatio * footworkN) * fatigueScale, 0.55f, 0.95f);
        float sideShuffleSpeedRatio = System.Math.Clamp((cfg.SideShuffleSpeedBaseRatio + cfg.SideShuffleSpeedSpanRatio * footworkN) * fatigueScale, 0.60f, 0.96f);
        float standingJumpRatio = cfg.StandingJumpBaseRatio + cfg.StandingJumpStrengthSpanRatio * strN;
        float approachJumpBonusRatio = (cfg.ApproachJumpBonusBaseRatio + cfg.ApproachJumpBonusSpanRatio * (0.55f * agiN + 0.45f * depthN)) * fatigueScale;
        float standingSpikeSpeedRatio = cfg.StandingSpikeSpeedBaseRatio + cfg.StandingSpikeSpeedSpanRatio * strN;
        float approachSpikeBonusRatio = (cfg.ApproachSpikeBonusBaseRatio + cfg.ApproachSpikeBonusSpanRatio * (0.45f * strN + 0.30f * swingN + 0.25f * agiN)) * fatigueScale;
        float wideArcApproachWidthRatio = cfg.WideArcApproachBaseWidthRatio + cfg.WideArcApproachAgilitySpanRatio * agiN * fatigueScale;

        return new PhysicalProfile(
            MaxRunSpeed: maxRunSpeed,
            Acceleration: acceleration,
            JumpHeight: jumpHeight,
            StandingReach: standingReach,
            MaxSpikeSpeed: maxSpikeSpeed,
            MaxServeSpeed: maxServeSpeed,
            ErrorConeDeg: errorConeDeg,
            DiveReach: diveReach,
            BlockStiffness: blockStiffness,
            ReactionDelaySec: reactionDelaySec,
            MaxStamina: s.MaxStamina,
            SwingFactor: swing,
            LoadDepthFactor: depth,
            LandingRecoverySec: landingRecoverySec,
            CanQuickRejump: canQuickRejump,
            RejumpHeightScale: rejumpHeightScale,
            ReflexRejumpRecoverySec: reflexRejumpRecoverySec,
            ReflexRejumpHeightScale: reflexRejumpHeightScale,
            ReflexRejumpStaminaCostMult: cfg.ReflexRejumpStaminaCostMult,
            BlockSpreadDurationSec: blockSpreadDurationSec,
            SwingStrikeDurationSec: swingStrikeDurationSec,
            SwingWindupDurationSec: swingWindupDurationSec,
            SwingFollowDurationSec: swingFollowDurationSec,
            DiveExtendDurationSec: diveExtendDurationSec,
            DiveRecoverySec: diveRecoverySec,
            JumpLoadLeadSec: jumpLoadLeadSec,
            BlockPressTiltDeg: blockPressTiltDeg,
            ToolEdgeZoneRatio: toolEdgeZoneRatio,
            SoftTouchTopZoneRatio: softTouchTopZoneRatio,
            PipeBroadJumpImpulse: pipeBroadJumpImpulse,
            TopspinScale: topspinScale,
            FloatWobbleScale: floatWobbleScale,
            StaminaRecoveryScale: staminaRecoveryScale,
            StaminaDrainScale: staminaDrainScale,
            BackpedalSpeedRatio: backpedalSpeedRatio,
            SideShuffleSpeedRatio: sideShuffleSpeedRatio,
            StandingJumpRatio: standingJumpRatio,
            ApproachJumpBonusRatio: approachJumpBonusRatio,
            StandingSpikeSpeedRatio: standingSpikeSpeedRatio,
            ApproachSpikeBonusRatio: approachSpikeBonusRatio,
            WideArcApproachWidthRatio: wideArcApproachWidthRatio,
            SoftReceiveRecoverySec: softReceiveRecoverySec,
            HardReceiveRecoverySec: hardReceiveRecoverySec,
            Deceleration: deceleration,
            TurnRateRadPerSec: turnRateRadPerSec
        );
    }
}

/// <summary>
/// Derived real-world physical metrics used by the 3D match simulation.
/// </summary>
public readonly record struct PhysicalProfile(
    float MaxRunSpeed,
    float Acceleration,
    float JumpHeight,
    float StandingReach,
    float MaxSpikeSpeed,
    float MaxServeSpeed,
    float ErrorConeDeg,
    float DiveReach,
    float BlockStiffness,
    float ReactionDelaySec,
    float MaxStamina,
    float SwingFactor,
    float LoadDepthFactor,
    float LandingRecoverySec = 0.60f,
    bool CanQuickRejump = false,
    float RejumpHeightScale = 0.72f,
    float ReflexRejumpRecoverySec = 0.12f,
    float ReflexRejumpHeightScale = 0.86f,
    float ReflexRejumpStaminaCostMult = 1.50f,
    float BlockSpreadDurationSec = 0.18f,
    float SwingStrikeDurationSec = 0.14f,
    float SwingWindupDurationSec = 0.18f,
    float SwingFollowDurationSec = 0.20f,
    float DiveExtendDurationSec = 0.22f,
    float DiveRecoverySec = 0.55f,
    float JumpLoadLeadSec = 0.16f,
    float BlockPressTiltDeg = 42f,
    float ToolEdgeZoneRatio = 0.14f,
    float SoftTouchTopZoneRatio = 0.17f,
    float PipeBroadJumpImpulse = 2.40f,
    float TopspinScale = 1.0f,
    float FloatWobbleScale = 1.0f,
    float StaminaRecoveryScale = 1.0f,
    float StaminaDrainScale = 1.0f,
    float BackpedalSpeedRatio = 0.78f,
    float SideShuffleSpeedRatio = 0.84f,
    float StandingJumpRatio = 0.85f,
    float ApproachJumpBonusRatio = 0.18f,
    float StandingSpikeSpeedRatio = 0.87f,
    float ApproachSpikeBonusRatio = 0.16f,
    float WideArcApproachWidthRatio = 1.15f,
    float SoftReceiveRecoverySec = 0.18f,
    float HardReceiveRecoverySec = 0.40f,
    float Deceleration = 22.0f,
    float TurnRateRadPerSec = 9.5f
)
{
    public float MaxReachHeight => StandingReach + JumpHeight;

    /// <summary>
    /// Initial vertical velocity (m/s) required to reach JumpHeight under gravity.
    /// </summary>
    public float JumpVelocity(float gravity = 9.81f) => MathF.Sqrt(2f * gravity * JumpHeight);

    /// <summary>
    /// Computes post-receive action recovery delay interpolated smoothly between Soft Receive
    /// (slow freeball/float) and Hard Receive (heavy spike dig) based on incoming ball speed.
    /// </summary>
    public float ComputeReceiveRecoverySec(float incomingSpeedMps, StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        float span = MathF.Max(0.1f, cfg.HardReceiveSpeedMaxMps - cfg.HardReceiveSpeedMinMps);
        float hard01 = System.Math.Clamp((incomingSpeedMps - cfg.HardReceiveSpeedMinMps) / span, 0f, 1f);
        return SoftReceiveRecoverySec + (HardReceiveRecoverySec - SoftReceiveRecoverySec) * hard01;
    }
}
