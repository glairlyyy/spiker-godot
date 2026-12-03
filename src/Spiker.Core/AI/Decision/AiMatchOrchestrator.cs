using System.Text;
using Spiker.Core.AI.Movement;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Decision;

/// <summary>
/// Unified Layer 3 AI entry point coordinating Serve, Receive, Post-Pass Offense,
/// Pre-Set Block Commit, Touch-2 Set/Dump Execution, Post-Set Block Read/Funnel,
/// Airborne Jump Timing, and Touch-3 Attack Strikes, while recording recent
/// <see cref="DecisionTrace"/> entries for HUD inspection and deterministic debugging.
/// </summary>
public sealed class AiMatchOrchestrator
{
    private const int MaxRecentTraces = 8;
    private readonly List<DecisionTrace> _recentTraces = new(MaxRecentTraces);

    public CourtSpec Court { get; }
    public MatchTuning MatchTuning { get; }
    public BlockTuning BlockTuning { get; }
    public PerceptionConfig PerceptionConfig { get; }
    public TempoLadderTuning TempoTuning { get; }
    public FunnelTuning FunnelTuning { get; }
    public ServeTargetTuning ServeTargetTuning { get; }
    public DumpToolTuning DumpToolTuning { get; }
    public RigConfig RigConfig { get; }
    public StatScalingConfig StatScaling { get; set; }

    /// <summary>
    /// Most recent non-trivial <see cref="DecisionTrace"/> recorded across any rally phase.
    /// </summary>
    public DecisionTrace? LastTrace { get; private set; }

    /// <summary>
    /// Rolling buffer of up to 8 recent non-trivial <see cref="DecisionTrace"/> records.
    /// </summary>
    public IReadOnlyList<DecisionTrace> RecentTraces => _recentTraces;

    public AiMatchOrchestrator(
        CourtSpec? court = null,
        MatchTuning? matchTuning = null,
        BlockTuning? blockTuning = null,
        PerceptionConfig? perceptionConfig = null,
        TempoLadderTuning? tempoTuning = null,
        FunnelTuning? funnelTuning = null,
        ServeTargetTuning? serveTargetTuning = null,
        DumpToolTuning? dumpToolTuning = null,
        RigConfig? rigConfig = null,
        StatScalingConfig? statScaling = null)
    {
        Court = court ?? CourtSpec.Default4v4;
        MatchTuning = matchTuning ?? MatchTuning.Default;
        BlockTuning = blockTuning ?? BlockTuning.Default;
        PerceptionConfig = perceptionConfig ?? PerceptionConfig.Default;
        TempoTuning = tempoTuning ?? TempoLadderTuning.Default;
        FunnelTuning = funnelTuning ?? FunnelTuning.Default;
        ServeTargetTuning = serveTargetTuning ?? ServeTargetTuning.Default;
        DumpToolTuning = dumpToolTuning ?? DumpToolTuning.Default;
        RigConfig = rigConfig ?? RigConfig.Default;
        StatScaling = statScaling ?? StatScalingConfig.Default;
    }

    /// <summary>
    /// Clears all recorded traces (for example when starting a new match or resetting telemetry).
    /// </summary>
    public void ClearTraces()
    {
        _recentTraces.Clear();
        LastTrace = null;
    }

    /// <summary>
    /// Formats the most recent recorded decision traces into a concise multi-line report
    /// suitable for debug overlays, telemetry logs, and test diagnostics.
    /// </summary>
    public string FormatRecentTracesReport(int maxCount = 4)
    {
        if (_recentTraces.Count == 0 || maxCount <= 0)
            return string.Empty;

        int count = System.Math.Min(maxCount, _recentTraces.Count);
        int start = _recentTraces.Count - count;
        var sb = new StringBuilder();
        for (int i = start; i < _recentTraces.Count; i++)
        {
            if (i > start)
                sb.Append('\n');
            sb.Append(_recentTraces[i].ToCompactLine());
        }
        return sb.ToString();
    }

    /// <summary>
    /// Executes Layer 3 Serve targeting and ballistic launch calculation.
    /// </summary>
    public ServeDecisionOutput DecideServe(
        CourtSnapshot snapshot,
        int serverIndex,
        Random rng,
        HumanServeOverride? humanOverride = null)
    {
        var output = ServeDecision.DecideServe(
            snapshot,
            serverIndex,
            Court,
            rng,
            MatchTuning,
            ServeTargetTuning,
            RigConfig,
            humanOverride);
        RecordTrace(output.Trace);
        return output;
    }

    /// <summary>
    /// Executes Layer 3 Receive tracking, "MINE!"/"SEAM?" coordination, and OUT-ball leave checks.
    /// </summary>
    public ReceiveDecisionOutput DecideReceiveTracking(
        CourtSnapshot snapshot,
        Random rng,
        int previousPrimaryIndex,
        int previousSecondaryIndex,
        int rotationStep)
    {
        var output = ReceiveDecision.DecideReceiveTracking(
            snapshot,
            Court,
            rng,
            previousPrimaryIndex,
            previousSecondaryIndex,
            rotationStep,
            PerceptionConfig,
            MatchTuning);
        RecordTrace(output.Trace);
        return output;
    }

    /// <summary>
    /// Executes Layer 3 Post-Pass Offense planning and dispatches Layer 2 approach runway intents.
    /// </summary>
    public PostPassOffenseOutput DecidePostPassOffense(
        CourtSnapshot snapshot,
        int passerIndex,
        Vec3 setSpot,
        bool inSystem,
        Random rng)
    {
        var output = OffenseDecision.DecidePostPassOffense(
            snapshot,
            passerIndex,
            setSpot,
            inSystem,
            Court,
            rng,
            MatchTuning,
            TempoTuning);
        RecordTrace(output.Trace);
        return output;
    }

    /// <summary>
    /// Executes Layer 3 Pre-Set Commit-MB sight evaluation against visible front-row approaches.
    /// </summary>
    public BlockDecisionOutput DecidePreSetCommit(
        CourtSnapshot snapshot,
        int attackerIndex,
        int decoyIndex,
        HumanBlockOverride? humanOverride = null)
    {
        var output = BlockDecision.DecidePreSetCommit(
            snapshot,
            attackerIndex,
            decoyIndex,
            Court,
            BlockTuning,
            PerceptionConfig,
            StatScaling,
            humanOverride);
        RecordTrace(output.Trace);
        return output;
    }

    /// <summary>
    /// Executes Layer 3 Touch-2 Setter Dump vs Tempo Set decision, intercept solving, and coverage setup.
    /// </summary>
    public SetPhaseDecisionOutput DecideSetExecution(
        CourtSnapshot snapshot,
        int setterIndex,
        int attackerIndex,
        int decoyIndex,
        AttackTempo plannedTempo,
        QuickZone plannedZone,
        SetDirection plannedDir,
        SynchronizedOffensePlan? offensePlan,
        bool inSystem,
        Random rng,
        HumanOffenseOverride? humanOverride = null)
    {
        var output = OffenseDecision.DecideSetExecution(
            snapshot,
            setterIndex,
            attackerIndex,
            decoyIndex,
            plannedTempo,
            plannedZone,
            plannedDir,
            offensePlan,
            inSystem,
            Court,
            rng,
            MatchTuning,
            TempoTuning,
            DumpToolTuning,
            BlockTuning,
            RigConfig,
            StatScaling,
            humanOverride);
        RecordTrace(output.Trace);
        return output;
    }

    /// <summary>
    /// Executes Layer 3 Post-Set live ball sight read, Funnel Defense planning, and blocker timing sampling.
    /// </summary>
    public BlockDecisionOutput DecidePostSetReadAndFunnel(
        CourtSnapshot snapshot,
        AttackTempo plannedTempo,
        float? committedBlockX,
        Random rng)
    {
        var output = BlockDecision.DecidePostSetReadAndFunnel(
            snapshot,
            plannedTempo,
            committedBlockX,
            Court,
            rng,
            BlockTuning,
            FunnelTuning,
            PerceptionConfig,
            StatScaling);
        RecordTrace(output.Trace);
        return output;
    }

    /// <summary>
    /// Delegates per-frame attacker and blocker jump/crouch-load evaluation to Layer 2 <see cref="JumpController"/>,
    /// recording a decision trace whenever an actual attack or block takeoff fires.
    /// </summary>
    public JumpControlResult EvaluateJumpTiming(
        CourtSnapshot snapshot,
        int attackerIndex,
        AttackTempo plannedTempo,
        bool wasMinusTempoWhiff,
        float attackerTimingErrorSec,
        IReadOnlyList<int> assignedBlockers,
        IReadOnlyDictionary<int, float> blockerTimingErrors,
        Vec3 perceivedAttackSpot,
        float? committedBlockX,
        bool hasReadLiveSetBall,
        int decoyPlayerIndex)
    {
        var result = JumpController.EvaluateAttackAndBlockJumps(
            snapshot,
            attackerIndex,
            plannedTempo,
            wasMinusTempoWhiff,
            attackerTimingErrorSec,
            assignedBlockers,
            blockerTimingErrors,
            perceivedAttackSpot,
            committedBlockX,
            hasReadLiveSetBall,
            decoyPlayerIndex,
            Court,
            TempoTuning,
            BlockTuning,
            RigConfig,
            StatScaling);

        bool hasTakeoff = result.AttackerIntent is { Kind: AgentIntentKind.JumpAttack };
        if (!hasTakeoff)
        {
            for (int i = 0; i < result.BlockerIntents.Count; i++)
            {
                if (result.BlockerIntents[i].Kind == AgentIntentKind.JumpBlock)
                {
                    hasTakeoff = true;
                    break;
                }
            }
        }

        if (hasTakeoff && !string.IsNullOrWhiteSpace(result.MovementSummary))
        {
            var trace = new DecisionTrace("JUMP_TIMING", snapshot.ActiveSide);
            trace.Add(AiLayer.L2_Movement, "JumpTakeoff", result.MovementSummary);
            RecordTrace(trace);
        }

        return result;
    }

    /// <summary>
    /// Executes Layer 3 Touch-3 Attack Strike policy (Cross/Line/Tip/Tool/Emergency Save).
    /// </summary>
    public AttackStrikeOutput DecideAttackStrike(
        CourtSnapshot snapshot,
        int attackerIndex,
        AttackTempo plannedTempo,
        QuickZone plannedZone,
        bool lastAttackWasBackSet,
        IReadOnlyList<int> assignedBlockers,
        Random rng,
        HumanOffenseOverride? humanOverride = null)
    {
        var output = OffenseDecision.DecideAttackStrike(
            snapshot,
            attackerIndex,
            plannedTempo,
            plannedZone,
            lastAttackWasBackSet,
            assignedBlockers,
            Court,
            rng,
            MatchTuning,
            BlockTuning,
            DumpToolTuning,
            humanOverride);
        RecordTrace(output.Trace);
        return output;
    }

    private void RecordTrace(DecisionTrace? trace)
    {
        if (trace == null || trace.Steps.Count == 0)
            return;

        LastTrace = trace;
        _recentTraces.Add(trace);
        while (_recentTraces.Count > MaxRecentTraces)
            _recentTraces.RemoveAt(0);
    }
}
