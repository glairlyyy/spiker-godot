using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Movement;

/// <summary>
/// Bundled Layer 2 jump takeoff and crouch-load intents for the active attacker and assigned blockers.
/// </summary>
public readonly record struct JumpControlResult(
    AgentIntent? AttackerIntent,
    IReadOnlyList<AgentIntent> BlockerIntents,
    string MovementSummary);

/// <summary>
/// Layer 2 Time-to-Apex jump controller for attackers and blockers.
/// Evaluates kinetic approach momentum, Read/Commit blocker cues, faked-only double-jump readiness,
/// and emits pure <see cref="AgentIntent"/> commands alongside a concise movement trace summary.
/// </summary>
public static class JumpController
{
    /// <summary>
    /// Samples a single signed per-set jump timing error (seconds) driven by live Wit, stamina fatigue, and attack tempo.
    /// </summary>
    public static float SampleSetTimingError(
        PlayerStats liveStats,
        AttackTempo tempo,
        Random rng,
        StatScalingConfig? scaling = null) =>
        JumpTiming.SampleTimingErrorSec(liveStats, tempo, rng, scaling);

    /// <summary>
    /// Computes the world-space Y height of the attacker's striking hand at peak jump
    /// from momentum-scaled effective jump height and articulated rig FK.
    /// </summary>
    public static float ComputeStrikeApexY(
        PhysicalProfile profile,
        RigConfig? rigConfig = null,
        float approachMomentum01 = 0.75f) =>
        JumpTiming.ComputeAttackerStrikeApexY(profile, rigConfig, approachMomentum01);

    /// <summary>
    /// Evaluates simultaneous attacker and blocker Time-to-Apex jump and crouch-load decisions
    /// from the live <see cref="CourtSnapshot"/> and tactical assignments.
    /// </summary>
    public static JumpControlResult EvaluateAttackAndBlockJumps(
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
        int decoyPlayerIndex,
        CourtSpec court,
        TempoLadderTuning? tempoTuning = null,
        BlockTuning? blockTuning = null,
        RigConfig? rigConfig = null,
        StatScalingConfig? scaling = null)
    {
        var tCfg = tempoTuning ?? TempoLadderTuning.Default;
        var bCfg = blockTuning ?? BlockTuning.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        var tempoProfile = tCfg.GetProfile(plannedTempo);

        bool hasAttacker = TryFindAgent(snapshot.ActiveAgents, attackerIndex, out var attacker);
        AgentSnapshot decoy = default;
        bool hasDecoy = decoyPlayerIndex >= 0 && TryFindAgent(snapshot.ActiveAgents, decoyPlayerIndex, out decoy);

        AgentIntent? attackerIntent = null;
        if (hasAttacker
            && plannedTempo != AttackTempo.MinusTempo
            && attacker.CanJump
            && !wasMinusTempoWhiff)
        {
            float dx = snapshot.BallPosition.X - attacker.Position.X;
            float dz = snapshot.BallPosition.Z - attacker.Position.Z;
            float horizDistMeters = MathF.Sqrt(dx * dx + dz * dz);
            float maxHorizTriggerMeters = court.HalfWidth * tempoProfile.JumpTriggerHorizRatio;

            var attackerRig = attacker.RigConfig ?? rigConfig ?? RigConfig.FromBodyProfile(attacker.LiveDef.EffectiveBody, sCfg);
            var atkDecision = JumpTiming.EvaluateAttackerJump(
                ballPos: snapshot.BallPosition,
                ballVel: snapshot.BallVelocity,
                horizDistMeters: horizDistMeters,
                maxHorizTriggerMeters: maxHorizTriggerMeters,
                attackerProfile: attacker.Profile,
                sampledTimingErrorSec: attackerTimingErrorSec,
                gravity: court.Gravity,
                rigConfig: attackerRig,
                approachMomentum01: attacker.CurrentApproachMomentum01);

            if (atkDecision.ShouldJump)
            {
                float forwardImpulse = plannedTempo == AttackTempo.BackRowPipe
                    ? attacker.Profile.PipeBroadJumpImpulse
                    : 0f;
                attackerIntent = new AgentIntent(
                    PlayerIndex: attacker.RosterIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.JumpAttack,
                    TargetSpot: new Vec3(snapshot.BallPosition.X, atkDecision.TargetContactY, snapshot.BallPosition.Z),
                    Waypoints: null,
                    ApplyReactionDelay: false,
                    ExtraReactionDelaySec: 0f,
                    IsCurvedApproach: plannedTempo == AttackTempo.Slide,
                    ForwardImpulse: forwardImpulse,
                    CalloutTag: "",
                    CalloutDurationSec: 1.0f);
            }
            else if (atkDecision.ShouldLoadCrouch)
            {
                attackerIntent = new AgentIntent(
                    PlayerIndex: attacker.RosterIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.JumpLoad,
                    TargetSpot: new Vec3(snapshot.BallPosition.X, atkDecision.TargetContactY, snapshot.BallPosition.Z),
                    Waypoints: null,
                    ApplyReactionDelay: false,
                    ExtraReactionDelaySec: 0f,
                    IsCurvedApproach: plannedTempo == AttackTempo.Slide,
                    ForwardImpulse: 0f,
                    CalloutTag: "",
                    CalloutDurationSec: 1.0f);
            }
        }

        var blockerIntents = new List<AgentIntent>(assignedBlockers?.Count ?? 0);
        int jumpBlockCount = 0;
        int loadBlockCount = 0;
        int doubleJumpCount = 0;

        if (assignedBlockers != null && assignedBlockers.Count > 0)
        {
            CourtSide defendingSide = snapshot.DefendingTeam.Side;
            bool isPrimaryAttackerAirborne = hasAttacker && !attacker.IsGrounded;
            bool isDecoyAirborne = hasDecoy && !decoy.IsGrounded;
            float maxLateralReachMeters = ContactPhysicsTuning.Default.BlockTriggerHorizMeters;
            float expectedSpikeSpeed = hasAttacker
                ? attacker.Profile.MaxSpikeSpeed * MatchTuning.Default.SpikeSpeedUsageRatio
                : 0f;

            for (int i = 0; i < assignedBlockers.Count; i++)
            {
                int blockerIdx = assignedBlockers[i];
                if (!TryFindAgent(snapshot.DefendingAgents, blockerIdx, out var blocker))
                    continue;
                if (!blocker.CanJump || blocker.IsReacting)
                    continue;

                BlockOrder blockerOrder = blocker.LiveDef.Role == Role.MiddleBlocker
                    ? snapshot.DefendingOrders.MiddleBlock
                    : BlockOrder.Read;

                bool commitPreRead = blockerOrder == BlockOrder.Commit && !hasReadLiveSetBall;
                Vec3 trackSpot = commitPreRead && committedBlockX.HasValue
                    ? perceivedAttackSpot with { X = committedBlockX.Value }
                    : perceivedAttackSpot;
                bool cueAirborne = commitPreRead
                    ? (isPrimaryAttackerAirborne || isDecoyAirborne)
                    : isPrimaryAttackerAirborne;

                float errSec = blockerTimingErrors != null
                    && blockerTimingErrors.TryGetValue(blocker.RosterIndex, out float sampledErr)
                    ? sampledErr
                    : 0f;

                var blkDecision = JumpTiming.EvaluateBlockerJump(
                    ballPos: snapshot.BallPosition,
                    ballVel: snapshot.BallVelocity,
                    perceivedAttackSpot: trackSpot,
                    blockerX: blocker.Position.X,
                    maxLateralReachMeters: maxLateralReachMeters,
                    blockerProfile: blocker.Profile,
                    blockOrder: blockerOrder,
                    isAttackerAirborne: cueAirborne,
                    sampledTimingErrorSec: errSec,
                    court: court,
                    blockTuning: bCfg,
                    expectedSpikeSpeed: expectedSpikeSpeed,
                    scaling: sCfg);

                if (blkDecision.ShouldJump)
                {
                    bool isDoubleJump = blocker.CanDoubleJumpNow;
                    blockerIntents.Add(new AgentIntent(
                        PlayerIndex: blocker.RosterIndex,
                        Side: defendingSide,
                        Kind: AgentIntentKind.JumpBlock,
                        TargetSpot: new Vec3(trackSpot.X, blkDecision.TargetContactY, blocker.Position.Z),
                        Waypoints: null,
                        ApplyReactionDelay: false,
                        ExtraReactionDelaySec: 0f,
                        IsCurvedApproach: false,
                        ForwardImpulse: 0f,
                        CalloutTag: isDoubleJump ? "DOUBLE JUMP!" : "",
                        CalloutDurationSec: 1.0f));
                    jumpBlockCount++;
                    if (isDoubleJump)
                        doubleJumpCount++;
                }
                else if (blkDecision.ShouldLoadCrouch)
                {
                    blockerIntents.Add(new AgentIntent(
                        PlayerIndex: blocker.RosterIndex,
                        Side: defendingSide,
                        Kind: AgentIntentKind.JumpLoad,
                        TargetSpot: new Vec3(trackSpot.X, blkDecision.TargetContactY, blocker.Position.Z),
                        Waypoints: null,
                        ApplyReactionDelay: false,
                        ExtraReactionDelaySec: 0f,
                        IsCurvedApproach: false,
                        ForwardImpulse: 0f,
                        CalloutTag: "",
                        CalloutDurationSec: 1.0f));
                    loadBlockCount++;
                }
            }
        }

        string summary = FormatMovementSummary(
            hasAttacker,
            attacker,
            attackerIntent,
            plannedTempo,
            wasMinusTempoWhiff,
            jumpBlockCount,
            loadBlockCount,
            doubleJumpCount);

        return new JumpControlResult(attackerIntent, blockerIntents, summary);
    }

    private static string FormatMovementSummary(
        bool hasAttacker,
        AgentSnapshot attacker,
        AgentIntent? attackerIntent,
        AttackTempo plannedTempo,
        bool wasMinusTempoWhiff,
        int jumpBlockCount,
        int loadBlockCount,
        int doubleJumpCount)
    {
        string atkPart;
        if (!hasAttacker)
        {
            atkPart = "Atk none";
        }
        else
        {
            int momPct = (int)MathF.Round(System.Math.Clamp(attacker.CurrentApproachMomentum01, 0f, 1f) * 100f);
            string atkAction = attackerIntent.HasValue
                ? attackerIntent.Value.Kind.ToString()
                : (wasMinusTempoWhiff ? "Whiff" : (plannedTempo == AttackTempo.MinusTempo ? "MinusAir" : "Hold"));
            atkPart = $"Atk mom={momPct}% {atkAction}";
        }

        string blkPart;
        if (jumpBlockCount > 0 && loadBlockCount > 0)
        {
            string dbl = doubleJumpCount > 0 ? $" ({doubleJumpCount} DOUBLE!)" : "";
            blkPart = $"Blk: {jumpBlockCount} JumpBlock{dbl}, {loadBlockCount} JumpLoad";
        }
        else if (jumpBlockCount > 0)
        {
            string dbl = doubleJumpCount > 0 ? $" ({doubleJumpCount} DOUBLE!)" : "";
            blkPart = $"Blk: {jumpBlockCount} JumpBlock{dbl}";
        }
        else if (loadBlockCount > 0)
        {
            blkPart = $"Blk: {loadBlockCount} JumpLoad";
        }
        else
        {
            blkPart = "Blk: Hold";
        }

        return $"{atkPart} | {blkPart}";
    }

    private static bool TryFindAgent(
        IReadOnlyList<AgentSnapshot>? agents,
        int rosterIndex,
        out AgentSnapshot agent)
    {
        if (agents != null && rosterIndex >= 0)
        {
            if (rosterIndex < agents.Count && agents[rosterIndex].RosterIndex == rosterIndex)
            {
                agent = agents[rosterIndex];
                return true;
            }

            for (int i = 0; i < agents.Count; i++)
            {
                if (agents[i].RosterIndex == rosterIndex)
                {
                    agent = agents[i];
                    return true;
                }
            }
        }

        agent = default;
        return false;
    }
}
