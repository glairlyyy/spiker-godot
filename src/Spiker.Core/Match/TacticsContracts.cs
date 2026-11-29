using Spiker.Core.Math;

namespace Spiker.Core.Match;

/// <summary>
/// Attack tempo tiers across the P1.8 full tempo ladder.
/// </summary>
public enum AttackTempo
{
    FirstQuick = 0,   // Fast 1st tempo (Front-Row MB, requires In-System + high stats)
    SecondShoot = 1,  // Medium-fast shoot to Front-Row wing
    ThirdHigh = 2,    // High safety ball (Out-of-System or raw stats)
    BackRowPipe = 3,  // Back-Row 3m attack (legal FIVB jump behind Attack Line)
    MinusTempo = 4,   // High-tier airborne pre-jump fast quick before Touch 2
    Slide = 5         // Curved MB approach behind Setter toward opposite antenna
}

/// <summary>
/// Setter-relative quick attack target zones (A tight front, B gap front, C behind setter).
/// </summary>
public enum QuickZone
{
    A = 0,
    B = 1,
    C = 2
}

/// <summary>
/// Set release direction relative to the setter's facing.
/// </summary>
public enum SetDirection
{
    FrontSet = 0,
    BackSet = 1
}

/// <summary>
/// Block funneling coverage lane commitment.
/// </summary>
public enum FunnelMode
{
    Neutral = 0,
    TakeCross = 1,
    TakeLine = 2
}

/// <summary>
/// Emergent tactical serve targeting intent.
/// </summary>
public enum ServeTargetKind
{
    Balanced = 0,
    Seam = 1,
    Weak = 2,
    Short = 3
}

/// <summary>
/// Centralized, data-driven trajectory and timing profile for a single <see cref="AttackTempo"/> tier.
/// Serializable with System.Text.Json for balance tuning without touching logic.
/// </summary>
public sealed record TempoProfile(
    AttackTempo Tempo = AttackTempo.ThirdHigh,
    bool UseFlightTimeSolve = false,
    float TargetFlightTimeSec = 1.15f,
    float ApexMarginMeters = 1.85f,
    float JumpLeadBeforeSetSec = -0.50f,
    float ApproachSpeedScale = 0.94f,
    float ErrorConeScale = 0.95f,
    float JumpTriggerHorizRatio = 0.32f,
    float HitWindowHorizMeters = 1.25f,
    float HitWindowVertMarginMeters = 0.24f
)
{
    public static readonly TempoProfile Default = new();
}

/// <summary>
/// Centralized, serializable tuning config for the 6-tier Tempo Ladder, Minus Tempo gates, and Slide triggers.
/// </summary>
public sealed record TempoLadderTuning(
    TempoProfile? MinusTempo = null,
    TempoProfile? FirstQuick = null,
    TempoProfile? Slide = null,
    TempoProfile? SecondShoot = null,
    TempoProfile? BackRowPipe = null,
    TempoProfile? ThirdHigh = null,
    float MinusMinSetterWit = 80f,
    float MinusMinQuickHabit = 0.70f,
    float MinusTempoCooldownSec = 0.10f,
    float StandardTempoCooldownSec = 0.22f,
    float PipeBroadJumpImpulse = 2.4f,
    float MinusWhiffMinSetErrorMeters = 0.45f,
    float MinusTargetFlightMinSec = 0.28f,
    float MinusTargetFlightMaxSec = 0.34f,
    float FirstQuickPickMinSetterWit = 72f,
    float FirstQuickPickMinMiddleAgility = 70f,
    float SlideMinSetterWit = 74f,
    float SlideMinQuickHabit = 0.50f,
    float ShootMinSetterWit = 65f,
    float PipeMinSetterWit = 70f,
    float BackSetMinSetterWit = 68f
)
{
    public static readonly TempoProfile DefaultMinusTempo = new(
        Tempo: AttackTempo.MinusTempo,
        UseFlightTimeSolve: true,
        TargetFlightTimeSec: 0.30f,
        ApexMarginMeters: 0.20f,
        JumpLeadBeforeSetSec: 0.22f,
        ApproachSpeedScale: 1.00f,
        ErrorConeScale: 2.35f,
        JumpTriggerHorizRatio: 0.42f,
        HitWindowHorizMeters: 0.58f,
        HitWindowVertMarginMeters: 0.14f
    );

    public static readonly TempoProfile DefaultFirstQuick = new(
        Tempo: AttackTempo.FirstQuick,
        UseFlightTimeSolve: true,
        TargetFlightTimeSec: 0.46f,
        ApexMarginMeters: 0.35f,
        JumpLeadBeforeSetSec: 0.05f,
        ApproachSpeedScale: 1.00f,
        ErrorConeScale: 1.00f,
        JumpTriggerHorizRatio: 0.38f,
        HitWindowHorizMeters: 1.10f,
        HitWindowVertMarginMeters: 0.18f
    );

    public static readonly TempoProfile DefaultSlide = new(
        Tempo: AttackTempo.Slide,
        UseFlightTimeSolve: true,
        TargetFlightTimeSec: 0.54f,
        ApexMarginMeters: 0.55f,
        JumpLeadBeforeSetSec: 0.02f,
        ApproachSpeedScale: 0.98f,
        ErrorConeScale: 1.02f,
        JumpTriggerHorizRatio: 0.36f,
        HitWindowHorizMeters: 1.12f,
        HitWindowVertMarginMeters: 0.20f
    );

    public static readonly TempoProfile DefaultSecondShoot = new(
        Tempo: AttackTempo.SecondShoot,
        UseFlightTimeSolve: false,
        TargetFlightTimeSec: 0.72f,
        ApexMarginMeters: 0.85f,
        JumpLeadBeforeSetSec: -0.18f,
        ApproachSpeedScale: 0.96f,
        ErrorConeScale: 0.98f,
        JumpTriggerHorizRatio: 0.34f,
        HitWindowHorizMeters: 1.18f,
        HitWindowVertMarginMeters: 0.20f
    );

    public static readonly TempoProfile DefaultBackRowPipe = new(
        Tempo: AttackTempo.BackRowPipe,
        UseFlightTimeSolve: false,
        TargetFlightTimeSec: 0.90f,
        ApexMarginMeters: 1.25f,
        JumpLeadBeforeSetSec: -0.32f,
        ApproachSpeedScale: 0.96f,
        ErrorConeScale: 0.96f,
        JumpTriggerHorizRatio: 0.33f,
        HitWindowHorizMeters: 1.20f,
        HitWindowVertMarginMeters: 0.22f
    );

    public static readonly TempoProfile DefaultThirdHigh = new(
        Tempo: AttackTempo.ThirdHigh,
        UseFlightTimeSolve: false,
        TargetFlightTimeSec: 1.15f,
        ApexMarginMeters: 1.85f,
        JumpLeadBeforeSetSec: -0.50f,
        ApproachSpeedScale: 0.94f,
        ErrorConeScale: 0.95f,
        JumpTriggerHorizRatio: 0.32f,
        HitWindowHorizMeters: 1.25f,
        HitWindowVertMarginMeters: 0.24f
    );

    public static readonly TempoLadderTuning Default = new(
        MinusTempo: DefaultMinusTempo,
        FirstQuick: DefaultFirstQuick,
        Slide: DefaultSlide,
        SecondShoot: DefaultSecondShoot,
        BackRowPipe: DefaultBackRowPipe,
        ThirdHigh: DefaultThirdHigh
    );

    /// <summary>
    /// Resolves the non-null <see cref="TempoProfile"/> for any <see cref="AttackTempo"/> enum value.
    /// </summary>
    public TempoProfile GetProfile(AttackTempo tempo) => tempo switch
    {
        AttackTempo.MinusTempo => MinusTempo ?? DefaultMinusTempo,
        AttackTempo.FirstQuick => FirstQuick ?? DefaultFirstQuick,
        AttackTempo.Slide => Slide ?? DefaultSlide,
        AttackTempo.SecondShoot => SecondShoot ?? DefaultSecondShoot,
        AttackTempo.BackRowPipe => BackRowPipe ?? DefaultBackRowPipe,
        AttackTempo.ThirdHigh => ThirdHigh ?? DefaultThirdHigh,
        _ => ThirdHigh ?? DefaultThirdHigh
    };
}

/// <summary>
/// Centralized, CourtSpec-normalized config for Block Funneling (TakeCross/TakeLine) and backcourt digger lanes.
/// </summary>
public sealed record FunnelTuning(
    float FunnelBlockShiftRatio = 0.10f,
    float FunnelMinBlockerWit = 62f,
    float DiggerOpenLaneDepthRatio = 0.62f,
    float DiggerOpenLaneLateralRatio = 0.56f,
    float DiggerTipCoverDepthRatio = 0.34f,
    float DiggerTipCoverLateralRatio = 0.38f,
    float FunnelLineLengthRatio = 0.85f,
    float FunnelWingThresholdRatio = 0.30f,
    float DiggerNeutralDepthRatio = 0.58f,
    float FunnelOverlayYOffsetMeters = 0.04f,
    float FunnelClosedConeSpreadRatio = 0.18f,
    float FunnelCommitFakeShiftScale = 0.50f
)
{
    public static readonly FunnelTuning Default = new();
}

/// <summary>
/// Centralized, CourtSpec-normalized config for emergent tactical serve targeting (Seam/Weak/Short).
/// </summary>
public sealed record ServeTargetTuning(
    float MinTacticalServeWit = 64f,
    float ShortServeDepthRatioOfAttackLine = 0.72f,
    float ShortServeMaxDepthRatioOfAttackLine = 0.90f,
    float ShortServeNetClearanceMeters = 0.62f,
    float WeakFlexibilityWeight = 0.65f,
    float WeakWitWeight = 0.35f,
    float SeamTargetMixRatio = 0.50f,
    float MinJumpServeHabitForTactical = 0.30f,
    float ShortServeMinWit = 72f,
    float SeamMinPairLateralSpanRatio = 0.12f,
    float SeamMaxPairLateralSpanRatio = 1.35f,
    float TacticalServeMarginWidthRatio = 0.14f,
    float DeepTargetDepthRatio = 0.80f
)
{
    public static readonly ServeTargetTuning Default = new();
}

/// <summary>
/// Centralized, CourtSpec-normalized config for Touch-2 Front-Row Setter Dump and intentional ToolEdge aiming.
/// </summary>
public sealed record DumpToolTuning(
    float SetterDumpMinWit = 76f,
    float SetterDumpMinBlockerClearanceMeters = 1.65f,
    float SetterDumpTargetDepthRatio = 0.26f,
    float SetterDumpNetClearanceMeters = 0.34f,
    float SetterDumpDeceptionDelaySec = 0.22f,
    float ToolAimMinHabit = 0.55f,
    float ToolAimMinWit = 68f,
    float ToolEdgeTargetFracOfHalfWidth = 0.84f,
    float SetterDumpMaxBallHeightMeters = 3.10f,
    float SetterDumpMaxTriggerChance = 0.38f,
    float ToolAimMaxTriggerChance = 0.32f,
    float ToolAimMaxBlockerApproachDistMeters = 1.65f,
    float ToolAimTargetDepthRatio = 0.78f,
    float SmartAimMinWit = 60f,
    float TipOpenWindowMinBlockerDistMeters = 1.75f,
    float TipHabitWeight = 0.45f
)
{
    public static readonly DumpToolTuning Default = new();
}

/// <summary>
/// Centralized physical contact, reach, spacing, dive recovery, and simulation timing thresholds
/// shared across Spiker.Core and engine adapters (zero inline magic numbers in controllers or agents).
/// </summary>
public sealed record ContactPhysicsTuning(
    float ReceiveMaxBallVelY = 1.5f,
    float ReceiveMaxBallHeightMeters = 1.85f,
    float ReceiveMinBallHeightMeters = 0.25f,
    float ReceiveReachScaleOfDiveReach = 0.72f,
    float DiveTriggerDistMeters = 0.75f,
    float PassPredictTargetHeightMeters = 2.0f,
    float SetMaxBallVelY = 2.0f,
    float SetMaxBallHeightMeters = 2.65f,
    float SetMinBallHeightMeters = 0.75f,
    float SetReachScaleOfDiveReach = 0.85f,
    float SetPredictOffsetBelowTargetMeters = 0.10f,
    float EmergencyFreeBallDepthRatio = 0.72f,
    float EmergencyFreeBallHeightMeters = 1.55f,
    float MinTeammateSpacingMeters = 1.15f,
    float SeparationSpeedScale = 0.65f,
    float DiveRecoveryBaseSec = 0.72f,
    float DiveRecoveryScale = 0.34f,
    float DiveRecoveryMinSec = 0.35f,
    float DiveRecoveryMaxSec = 0.75f,
    float NetClearanceMeters = 0.35f,
    float BlockTriggerHorizMeters = 1.85f,
    float AttackJumpTriggerHorizMeters = 1.45f,
    float AttackJumpMinBallHeightMeters = 2.15f,
    float AttackJumpMaxBallVertVel = 2.8f,
    float AttackContactHorizMeters = 1.15f,
    float AttackContactVertMarginMeters = 0.18f,
    float AttackContactMinBallHeightMeters = 1.0f,
    float AttackContactMaxBallVertVel = 1.2f,
    float TipSpeedThreshold = 11.5f,
    float SpikeTouchCooldownSec = 0.20f,
    float PassTouchCooldownSec = 0.22f,
    float SetTouchCooldownSec = 0.22f,
    float ServeTouchCooldownSec = 0.25f,
    float BlockDeflectionCooldownSec = 0.15f,
    float BlockReleaseClearanceMarginMeters = 0.04f,
    float PostSetBlockerReadDelaySec = 0.05f,
    float AutoNextServeDelaySec = 1.8f,
    float ReactionTargetMoveThresholdMeters = 0.65f,
    float ArrivalStopDeadbandMeters = 0.06f
)
{
    public static readonly ContactPhysicsTuning Default = new();
}

/// <summary>
/// Centralized morale bonus defaults for PlayRecognizer outcomes.
/// </summary>
public sealed record PlayRecognitionTuning(
    float ServiceAceMorale = 0.12f,
    float SeamAceMorale = 0.15f,
    float LetAceMorale = 0.14f,
    float MinusTempoKillMorale = 0.17f,
    float FirstTempoKillMorale = 0.14f,
    float SlideKillMorale = 0.15f,
    float PipeKillMorale = 0.14f,
    float SetterDumpKillMorale = 0.15f,
    float BackSetKillMorale = 0.12f,
    float TipKillMorale = 0.10f,
    float SpikeKillMorale = 0.08f,
    float StuffBlockKillMorale = 0.15f,
    float BlockOutToolMorale = 0.12f,
    float OpponentErrorMorale = 0f,
    float WhiffErrorMorale = 0f
)
{
    public static readonly PlayRecognitionTuning Default = new();
}

/// <summary>
/// Planned multi-waypoint approach path and jump-timing contract for an individual attacker.
/// </summary>
public readonly record struct AttackerApproachPlan(
    int PlayerIndex,
    AttackTempo Tempo,
    QuickZone Zone,
    SetDirection Direction,
    IReadOnlyList<Vec3> Waypoints,
    float JumpLeadBeforeSetSec,
    bool IsPrimary,
    bool IsDecoy
);

/// <summary>
/// Synchronized team offense plan emitted during Setting for all eligible attackers.
/// </summary>
public readonly record struct SynchronizedOffensePlan(
    int PrimaryAttackerIndex,
    AttackTempo PrimaryTempo,
    QuickZone QuickZone,
    SetDirection SetDirection,
    IReadOnlyList<AttackerApproachPlan> AllAttackerApproaches
);

/// <summary>
/// Solved set trajectory and airborne timing metadata for the chosen tempo.
/// </summary>
public readonly record struct TempoSetPlan(
    ShotResult Shot,
    Vec3 ContactTarget,
    float EstimatedFlightSec,
    float JumpLeadBeforeSetSec,
    AttackTempo Tempo,
    QuickZone Zone,
    SetDirection Direction
);

/// <summary>
/// Contact evaluation result for a Minus Tempo airborne swing (clean contact vs mid-air WHIFF!).
/// </summary>
public readonly record struct MinusTempoWhiffResult(
    bool IsWhiff,
    float MissDistanceMeters,
    string Reason
);

/// <summary>
/// Blocker funnel commitment and lateral net shift decision.
/// </summary>
public readonly record struct FunnelDecision(
    FunnelMode Mode,
    float BlockShiftMeters,
    bool IsWingAttack,
    string CalloutTag
);

/// <summary>
/// Backcourt defender lane assignment paired with the active block funnel.
/// </summary>
public readonly record struct DiggerAssignment(
    int PlayerIndex,
    Vec3 TargetSpot,
    string LaneRole,
    bool ApplyReactionDelay = false
);

/// <summary>
/// Pure Vec3 floor overlay geometry depicting closed block cone vs open digger lane for AI Sight [G].
/// </summary>
public readonly record struct FunnelOverlayGeometry(
    FunnelMode Mode,
    Vec3 AttackOrigin,
    Vec3 BlockedLaneStart,
    Vec3 BlockedLaneEnd,
    Vec3 BlockedSecondaryEnd,
    Vec3 OpenLaneStart,
    Vec3 OpenLaneEnd,
    Vec3 DiggerSpot
);

/// <summary>
/// Combined front-row block assignments, backcourt digger lanes, and floor sight geometry.
/// </summary>
public readonly record struct FunnelDefensePlan(
    FunnelDecision Decision,
    IReadOnlyList<BlockAssignment> BlockerAssignments,
    IReadOnlyList<DiggerAssignment> BackcourtDiggers,
    FunnelOverlayGeometry Overlay
);

/// <summary>
/// Emergent tactical serve target decision selecting Balanced, Seam, Weak, or Short placement.
/// </summary>
public readonly record struct ServeTargetDecision(
    ServeTargetKind Kind,
    Vec3 AimPoint,
    int PrimaryTargetIndex,
    int SecondaryTargetIndex,
    string Rationale
);

/// <summary>
/// Touch-2 front-row Setter Dump evaluation result and open-court landing spot.
/// </summary>
public readonly record struct SetterDumpDecision(
    bool ShouldDump,
    Vec3 TargetSpot,
    float BlockerClearanceMeters,
    string Reason
);

/// <summary>
/// Intentional outer hand-edge Tool aiming solution against a closed block.
/// </summary>
public readonly record struct ToolAimDecision(
    int TargetBlockerIndex,
    Vec3 HandEdgeTarget,
    Vec3 FloorAimPoint,
    float EdgeOffsetX,
    float OuterSideSign
);
