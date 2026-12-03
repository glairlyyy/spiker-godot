using System.Text;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI;

/// <summary>
/// Strict one-way layer identifier for the 4-layer KILL LINE AI architecture.
/// </summary>
public enum AiLayer
{
    L0_Perception = 0,
    L1_Foundation = 1,
    L2_Movement = 2,
    L3_Decision = 3
}

/// <summary>
/// Single recorded decision or control step emitted by an AI layer for live HUD inspection and unit tests.
/// </summary>
public readonly record struct TraceStep(AiLayer Layer, string Stage, string Summary);

/// <summary>
/// Structured per-rally / per-phase AI trace log capturing reasoning from L3 Decision down through L0 Perception.
/// </summary>
public sealed class DecisionTrace
{
    private readonly List<TraceStep> _steps = new();

    public string Phase { get; }
    public CourtSide ActingSide { get; }
    public IReadOnlyList<TraceStep> Steps => _steps;

    public DecisionTrace(string phase, CourtSide actingSide)
    {
        Phase = phase;
        ActingSide = actingSide;
    }

    /// <summary>
    /// Appends a trace entry for the specified AI layer and stage.
    /// </summary>
    public void Add(AiLayer layer, string stage, string summary) =>
        _steps.Add(new TraceStep(layer, stage, summary));

    /// <summary>
    /// Formats a single-line summary such as <c>[SERVE/TeamB] L3:WEAK [Topspin] | L2:JumpServe</c>.
    /// </summary>
    public string ToCompactLine()
    {
        if (_steps.Count == 0)
            return $"[{Phase}/{ActingSide}]";

        var sb = new StringBuilder();
        sb.Append('[').Append(Phase).Append('/').Append(ActingSide).Append("] ");
        for (int i = 0; i < _steps.Count; i++)
        {
            if (i > 0)
                sb.Append(" | ");

            var step = _steps[i];
            sb.Append(FormatLayerTag(step.Layer)).Append(':');
            sb.Append(string.IsNullOrWhiteSpace(step.Summary) ? step.Stage : step.Summary);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Formats a multiline report with a phase header followed by indented per-step lines.
    /// </summary>
    public string ToMultilineReport()
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(Phase).Append('/').Append(ActingSide).Append(']');
        for (int i = 0; i < _steps.Count; i++)
        {
            var step = _steps[i];
            sb.Append('\n')
                .Append("  [")
                .Append(FormatLayerTag(step.Layer))
                .Append("] ")
                .Append(step.Stage)
                .Append(": ")
                .Append(step.Summary);
        }

        return sb.ToString();
    }

    private static string FormatLayerTag(AiLayer layer) => layer switch
    {
        AiLayer.L0_Perception => "L0",
        AiLayer.L1_Foundation => "L1",
        AiLayer.L2_Movement => "L2",
        AiLayer.L3_Decision => "L3",
        _ => "L?"
    };
}

/// <summary>
/// Immutable physical and tactical state snapshot of a single on-court player agent.
/// </summary>
public readonly record struct AgentSnapshot(
    int RosterIndex,
    PlayerDef LiveDef,
    PhysicalProfile Profile,
    Vec3 Position,
    Vec3 Velocity,
    bool IsGrounded,
    bool IsFrontRow,
    bool IsBlocking,
    bool IsReacting,
    float RecoveryRemainingSec,
    float CurrentApproachMomentum01,
    float TakeoffMomentum01,
    bool CanJump,
    bool CanDoubleJumpNow,
    RigConfig? RigConfig = null)
{
    public RigConfig EffectiveRigConfig => RigConfig ?? RigConfig.FromBodyProfile(LiveDef.EffectiveBody);
}

/// <summary>
/// Immutable read-only snapshot of the live court state supplied to pure AI layers.
/// </summary>
public readonly record struct CourtSnapshot(
    CourtSide ActiveSide,
    Vec3 BallPosition,
    Vec3 BallVelocity,
    TeamDef ActiveTeam,
    TeamDef DefendingTeam,
    IReadOnlyList<AgentSnapshot> ActiveAgents,
    IReadOnlyList<AgentSnapshot> DefendingAgents,
    TeamOrders ActiveOrders,
    TeamOrders DefendingOrders,
    CourtSide LastTouchSide,
    bool IsServeFlight,
    int TouchCount);

/// <summary>
/// High-level action intent emitted by Movement/Decision layers for Godot agent execution.
/// </summary>
public enum AgentIntentKind
{
    Hold = 0,
    MoveTo = 1,
    FollowWaypoints = 2,
    JumpAttack = 3,
    JumpBlock = 4,
    JumpLoad = 5,
    Swing = 6,
    Dive = 7
}

/// <summary>
/// Immutable command emitted by AI layers describing what a specific player agent should execute.
/// </summary>
public readonly record struct AgentIntent(
    int PlayerIndex,
    CourtSide Side,
    AgentIntentKind Kind,
    Vec3 TargetSpot,
    IReadOnlyList<Vec3>? Waypoints = null,
    bool ApplyReactionDelay = false,
    float ExtraReactionDelaySec = 0f,
    bool IsCurvedApproach = false,
    float ForwardImpulse = 0f,
    string CalloutTag = "",
    float CalloutDurationSec = 1.0f);

/// <summary>
/// Output of a single Layer 1 grounded locomotion step including accelerated velocity, clamped position, and footwork gait.
/// </summary>
public readonly record struct FoundationMotionResult(
    Vec3 DesiredVelocity,
    Vec3 ClampedNextPosition,
    FootworkDecision Footwork);
