using Spiker.Core.AI.Movement;
using Spiker.Core.AI.Perception;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Decision;

/// <summary>
/// Structured output of Layer 3 Blocking and Funnel Defense decisions, including live sight read,
/// funnel plan, assigned blockers, per-blocker jump timing errors, concrete intents, and trace telemetry.
/// </summary>
public readonly record struct BlockDecisionOutput(
    BlockerSightPlan SightPlan,
    FunnelDefensePlan? FunnelPlan,
    IReadOnlyList<int> AssignedBlockers,
    Dictionary<int, float> BlockerTimingErrors,
    Vec3 PerceivedAttackSpot,
    IReadOnlyList<AgentIntent> Intents,
    float? CommittedBlockX,
    DecisionTrace Trace);

/// <summary>
/// Layer 3 tactical decision module for Net Blocking and Backcourt Funnel Defense:
/// handles pre-set Commit-MB cue reads and post-set Read/Funnel adjustments while preserving
/// decoy fake-out penalties and sampling per-blocker jump timing errors.
/// </summary>
public static class BlockDecision
{
    /// <summary>
    /// Evaluates pre-set blocker cues strictly from visible approaching front-row opponents
    /// (allowing Commit MBs to lock onto middle approaches or bite on MB decoys).
    /// </summary>
    public static BlockDecisionOutput DecidePreSetCommit(
        CourtSnapshot snapshot,
        int attackerIndex,
        int decoyIndex,
        CourtSpec court,
        BlockTuning? blockTuning = null,
        PerceptionConfig? perceptionConfig = null,
        StatScalingConfig? scaling = null,
        HumanBlockOverride? humanOverride = null)
    {
        var bCfg = blockTuning ?? BlockTuning.Default;
        var pCfg = perceptionConfig ?? PerceptionConfig.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        var trace = new DecisionTrace("BLOCK_COMMIT", snapshot.DefendingTeam.Side);

        var effectiveSnapshot = humanOverride.HasValue
            ? snapshot with { DefendingOrders = snapshot.DefendingOrders with { MiddleBlock = humanOverride.Value.Order } }
            : snapshot;

        var approachingFront = new List<Vec3>(effectiveSnapshot.ActiveAgents.Count);
        if (humanOverride.HasValue
            && humanOverride.Value.Order == BlockOrder.Commit
            && humanOverride.Value.CommitTargetAttackerIndex.HasValue
            && humanOverride.Value.CommitTargetAttackerIndex.Value >= 0
            && humanOverride.Value.CommitTargetAttackerIndex.Value < effectiveSnapshot.ActiveAgents.Count)
        {
            approachingFront.Add(effectiveSnapshot.ActiveAgents[humanOverride.Value.CommitTargetAttackerIndex.Value].Position);
        }
        else
        {
            for (int i = 0; i < effectiveSnapshot.ActiveAgents.Count; i++)
            {
                var agent = effectiveSnapshot.ActiveAgents[i];
                if (!agent.IsFrontRow) continue;
                if (i == attackerIndex || i == decoyIndex || agent.LiveDef.Role != Role.Setter)
                    approachingFront.Add(agent.Position);
            }
        }

        trace.Add(
            AiLayer.L0_Perception,
            "ApproachCues",
            $"Observed {approachingFront.Count} approaching front-row opponent(s) | MB Order={effectiveSnapshot.DefendingOrders.MiddleBlock}{(humanOverride.HasValue ? " (HUMAN)" : "")}");

        var sightPlan = PerceptionLayer.SampleBlockerSight(
            snapshot: effectiveSnapshot,
            approachingOppFrontPositions: approachingFront,
            ballReleasedBySetter: false,
            committedX: null,
            court: court,
            blockTuning: bCfg,
            perceptionConfig: pCfg,
            scaling: sCfg);

        var assigned = new List<int>(sightPlan.Assignments.Count);
        var intents = new List<AgentIntent>(sightPlan.Assignments.Count);
        float? committedX = sightPlan.Assignments.Count > 0 ? sightPlan.PerceivedAttackX : null;

        for (int i = 0; i < sightPlan.Assignments.Count; i++)
        {
            var ba = sightPlan.Assignments[i];
            assigned.Add(ba.PlayerIndex);
            intents.Add(new AgentIntent(
                PlayerIndex: ba.PlayerIndex,
                Side: snapshot.DefendingTeam.Side,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: ba.TargetSpot with { Y = 0f },
                ApplyReactionDelay: ba.ApplyReactionDelay,
                ExtraReactionDelaySec: ba.ExtraReactionDelaySec,
                CalloutTag: "COMMIT"));
        }

        var perceivedSpot = new Vec3(sightPlan.PerceivedAttackX, pCfg.MinSetSightHeightMeters, 0f);

        trace.Add(
            AiLayer.L3_Decision,
            "CommitLock",
            committedX.HasValue
                ? $"Commit MB locked on X={committedX.Value:0.00}m ({assigned.Count} blocker(s))"
                : $"No pre-set commit ({snapshot.DefendingOrders.MiddleBlock} mode — reading setter release)");
        trace.Add(
            AiLayer.L2_Movement,
            "CommitMove",
            $"Emitted {intents.Count} pre-set blocker MoveTo intent(s)");

        return new BlockDecisionOutput(
            SightPlan: sightPlan,
            FunnelPlan: null,
            AssignedBlockers: assigned,
            BlockerTimingErrors: new Dictionary<int, float>(),
            PerceivedAttackSpot: perceivedSpot,
            Intents: intents,
            CommittedBlockX: committedX,
            Trace: trace);
    }

    /// <summary>
    /// Evaluates post-set live ball velocity for defending blockers, pairs the read lane with
    /// <see cref="BlockBrain.PlanFunnelDefense"/>, preserves Commit decoy fake-out penalties,
    /// samples per-blocker jump timing errors, and emits MoveTo intents for blockers and diggers.
    /// </summary>
    public static BlockDecisionOutput DecidePostSetReadAndFunnel(
        CourtSnapshot snapshot,
        AttackTempo plannedTempo,
        float? committedBlockX,
        CourtSpec court,
        Random rng,
        BlockTuning? blockTuning = null,
        FunnelTuning? funnelTuning = null,
        PerceptionConfig? perceptionConfig = null,
        StatScalingConfig? scaling = null)
    {
        var bCfg = blockTuning ?? BlockTuning.Default;
        var fCfg = funnelTuning ?? FunnelTuning.Default;
        var pCfg = perceptionConfig ?? PerceptionConfig.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        var trace = new DecisionTrace("BLOCK_READ", snapshot.DefendingTeam.Side);

        var sightPlan = PerceptionLayer.SampleBlockerSight(
            snapshot: snapshot,
            approachingOppFrontPositions: Array.Empty<Vec3>(),
            ballReleasedBySetter: true,
            committedX: committedBlockX,
            court: court,
            blockTuning: bCfg,
            perceptionConfig: pCfg,
            scaling: sCfg);

        var perceivedSpot = new Vec3(sightPlan.PerceivedAttackX, pCfg.MinSetSightHeightMeters, 0f);
        string commitInfo = committedBlockX.HasValue ? $" (CommittedX={committedBlockX.Value:0.00}m)" : "";
        trace.Add(
            AiLayer.L0_Perception,
            "LiveSetSight",
            $"Read post-set ball -> PerceivedX={sightPlan.PerceivedAttackX:0.00}m{commitInfo}");

        int defCount = snapshot.DefendingAgents.Count;
        var defPositions = new Vec3[defCount];
        for (int i = 0; i < defCount; i++)
            defPositions[i] = snapshot.DefendingAgents[i].Position;

        bool IsDefFrontRow(int idx) => idx >= 0 && idx < defCount && snapshot.DefendingAgents[idx].IsFrontRow;

        var rawFunnel = BlockBrain.PlanFunnelDefense(
            defendingTeam: snapshot.DefendingTeam,
            positions: defPositions,
            attackSpot: perceivedSpot,
            court: court,
            mbOrder: snapshot.DefendingOrders.MiddleBlock,
            funnelOrder: snapshot.DefendingOrders.BlockFunnel,
            rng: rng,
            blockTuning: bCfg,
            funnelTuning: fCfg,
            isFrontRow: IsDefFrontRow);

        // Preserve Commit decoy fake-out penalties and stat-scaled reaction delays from sightPlan
        var sightByPlayer = new Dictionary<int, BlockAssignment>(sightPlan.Assignments.Count);
        for (int i = 0; i < sightPlan.Assignments.Count; i++)
            sightByPlayer[sightPlan.Assignments[i].PlayerIndex] = sightPlan.Assignments[i];

        float maxBlockX = court.HalfWidth * 0.90f;
        var mergedBlocks = new List<BlockAssignment>(rawFunnel.BlockerAssignments.Count);
        for (int i = 0; i < rawFunnel.BlockerAssignments.Count; i++)
        {
            var ba = rawFunnel.BlockerAssignments[i];
            if (sightByPlayer.TryGetValue(ba.PlayerIndex, out var sightBa))
            {
                bool fakedBySight = sightPlan.WasFakedOut && sightBa.ExtraReactionDelaySec > 0f;
                float effectiveShift = fakedBySight
                    ? rawFunnel.Decision.BlockShiftMeters * fCfg.FunnelCommitFakeShiftScale
                    : rawFunnel.Decision.BlockShiftMeters;
                float targetX = fakedBySight
                    ? System.Math.Clamp(sightBa.TargetSpot.X + effectiveShift, -maxBlockX, maxBlockX)
                    : ba.TargetSpot.X;

                mergedBlocks.Add(ba with
                {
                    TargetSpot = new Vec3(targetX, ba.TargetSpot.Y, ba.TargetSpot.Z),
                    ApplyReactionDelay = sightBa.ApplyReactionDelay,
                    ExtraReactionDelaySec = sightBa.ExtraReactionDelaySec
                });
            }
            else
            {
                mergedBlocks.Add(ba);
            }
        }

        var funnelPlan = rawFunnel with { BlockerAssignments = mergedBlocks };

        var assigned = new List<int>(mergedBlocks.Count);
        var timingErrors = new Dictionary<int, float>(mergedBlocks.Count);
        var intents = new List<AgentIntent>(mergedBlocks.Count + funnelPlan.BackcourtDiggers.Count);

        for (int i = 0; i < mergedBlocks.Count; i++)
        {
            var ba = mergedBlocks[i];
            assigned.Add(ba.PlayerIndex);

            if (ba.PlayerIndex >= 0 && ba.PlayerIndex < defCount)
            {
                timingErrors[ba.PlayerIndex] = JumpController.SampleSetTimingError(
                    snapshot.DefendingAgents[ba.PlayerIndex].LiveDef.Stats,
                    plannedTempo,
                    rng,
                    sCfg);
            }

            string callout = (sightPlan.WasFakedOut && ba.PlayerIndex == sightPlan.FakedBlockerIndex)
                ? "FAKED!"
                : (i == 0 ? funnelPlan.Decision.CalloutTag : "");

            intents.Add(new AgentIntent(
                PlayerIndex: ba.PlayerIndex,
                Side: snapshot.DefendingTeam.Side,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: ba.TargetSpot with { Y = 0f },
                ApplyReactionDelay: ba.ApplyReactionDelay,
                ExtraReactionDelaySec: ba.ExtraReactionDelaySec,
                CalloutTag: callout));
        }

        for (int i = 0; i < funnelPlan.BackcourtDiggers.Count; i++)
        {
            var digger = funnelPlan.BackcourtDiggers[i];
            intents.Add(new AgentIntent(
                PlayerIndex: digger.PlayerIndex,
                Side: snapshot.DefendingTeam.Side,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: digger.TargetSpot with { Y = 0f },
                ApplyReactionDelay: digger.ApplyReactionDelay,
                CalloutTag: digger.LaneRole));
        }

        string fakePrefix = sightPlan.WasFakedOut
            ? $"FAKED OUT (#{sightPlan.FakedBlockerIndex}) | "
            : "";

        trace.Add(
            AiLayer.L3_Decision,
            "FunnelDefense",
            $"{fakePrefix}FunnelMode={funnelPlan.Decision.Mode} (Shift={funnelPlan.Decision.BlockShiftMeters:+0.00;-0.00;0.00}m) | {assigned.Count} blocker(s), {funnelPlan.BackcourtDiggers.Count} digger(s)");
        trace.Add(
            AiLayer.L2_Movement,
            "BlockAndDigSetup",
            $"Sampled {timingErrors.Count} blocker timing error(s) for {plannedTempo}; emitted {intents.Count} MoveTo intent(s)");

        return new BlockDecisionOutput(
            SightPlan: sightPlan,
            FunnelPlan: funnelPlan,
            AssignedBlockers: assigned,
            BlockerTimingErrors: timingErrors,
            PerceivedAttackSpot: perceivedSpot,
            Intents: intents,
            CommittedBlockX: committedBlockX,
            Trace: trace);
    }
}
