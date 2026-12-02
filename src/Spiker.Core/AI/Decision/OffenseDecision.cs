using System.Text;
using Spiker.Core.AI.Movement;
using Spiker.Core.AI.Perception;
using Spiker.Core.Animation;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Decision;

/// <summary>
/// Structured output emitted immediately after Touch 1 (Pass/Dig) when selecting the Setter,
/// calling the synchronized team offense, and dispatching attacker approach/decoy runs.
/// </summary>
public readonly record struct PostPassOffenseOutput(
    int SetterIndex,
    SynchronizedOffensePlan Plan,
    int DecoyPlayerIndex,
    IReadOnlyList<AgentIntent> Intents,
    DecisionTrace Trace);

/// <summary>
/// Structured output emitted at Touch 2 (Setter contact), covering either an emergent
/// front-row Setter Dump or a 6-tier Tempo Set with read delay, timing error, and coverage intents.
/// </summary>
public readonly record struct SetPhaseDecisionOutput(
    bool IsSetterDump,
    SetterDumpDecision? DumpDecision,
    ShotResult? DumpShot,
    float DumpDeceptionDelaySec,
    TempoSetPlan? SetPlan,
    float SetReadDelaySec,
    float AttackerTimingErrorSec,
    Vec3 TargetContactSpot,
    Vec3 InterceptSpot,
    IReadOnlyList<AgentIntent> Intents,
    DecisionTrace Trace,
    bool IsFreeBall = false,
    ShotResult? FreeBallShot = null,
    int SelectedAttackerIndex = -1);

/// <summary>
/// Structured output emitted at Touch 3 (Attack contact), capturing the solved spike/tool/tip/free-ball shot,
/// tactical classification flags, HUD callout tag, rationale, and full Minimax trace.
/// </summary>
public readonly record struct AttackStrikeOutput(
    ShotResult Shot,
    bool IsEmergencySave,
    bool IsTool,
    bool IsTip,
    string HitTag,
    string Rationale,
    DecisionTrace Trace);

/// <summary>
/// Layer 3 tactical decision module governing the 3-stage offensive pipeline:
/// Post-Pass Offense Planning, Touch-2 Set/Dump Execution, and Touch-3 Attack Strike Policy.
/// </summary>
public static class OffenseDecision
{
    /// <summary>
    /// Selects the Touch-2 Setter, evaluates the synchronized team offense plan across the 6-tier
    /// Tempo Ladder, and dispatches Layer 2 approach runway and decoy movement intents.
    /// </summary>
    public static PostPassOffenseOutput DecidePostPassOffense(
        CourtSnapshot snapshot,
        int passerIndex,
        Vec3 setSpot,
        bool inSystem,
        CourtSpec court,
        Random rng,
        MatchTuning? matchTuning = null,
        TempoLadderTuning? tempoTuning = null)
    {
        var mCfg = matchTuning ?? MatchTuning.Default;
        var tCfg = tempoTuning ?? TempoLadderTuning.Default;
        var trace = new DecisionTrace("OFFENSE_PLAN", snapshot.ActiveSide);

        trace.Add(
            AiLayer.L0_Perception,
            "PassQuality",
            $"{(inSystem ? "IN-SYSTEM" : "OUT-OF-SYSTEM")} pass -> SetSpot=({setSpot.X:0.00}, {setSpot.Z:0.00}), Passer=#{passerIndex}");

        int count = snapshot.ActiveAgents.Count;
        var positions = new Vec3[count];
        for (int i = 0; i < count; i++)
            positions[i] = snapshot.ActiveAgents[i].Position;

        bool IsFrontRow(int idx) => idx >= 0 && idx < count && snapshot.ActiveAgents[idx].IsFrontRow;

        int setterIndex = RallyBrain.PickSetter(
            team: snapshot.ActiveTeam,
            positions: positions,
            passerIndex: passerIndex,
            court: court,
            tuning: mCfg,
            isFrontRow: IsFrontRow);

        var plan = RallyBrain.PlanSynchronizedOffense(
            team: snapshot.ActiveTeam,
            setterIndex: setterIndex,
            setterPos: setSpot,
            inSystem: inSystem,
            court: court,
            rng: rng,
            tuning: mCfg,
            tempoTuning: tCfg,
            isFrontRow: IsFrontRow);

        var bundle = ApproachPlanner.BuildApproachIntents(
            side: snapshot.ActiveSide,
            team: snapshot.ActiveTeam,
            offensePlan: plan,
            teamAgents: snapshot.ActiveAgents,
            inSystem: inSystem);

        var intents = new List<AgentIntent>(bundle.Intents.Count + 1);
        bool setterHasIntent = false;
        for (int i = 0; i < bundle.Intents.Count; i++)
        {
            if (bundle.Intents[i].PlayerIndex == setterIndex)
                setterHasIntent = true;
            intents.Add(bundle.Intents[i]);
        }

        if (!setterHasIntent && setterIndex >= 0 && setterIndex < count)
        {
            intents.Add(new AgentIntent(
                PlayerIndex: setterIndex,
                Side: snapshot.ActiveSide,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: setSpot with { Y = 0f }));
        }

        string setterName = setterIndex >= 0 && setterIndex < count
            ? snapshot.ActiveAgents[setterIndex].LiveDef.Name
            : $"#{setterIndex}";
        string primaryName = plan.PrimaryAttackerIndex >= 0 && plan.PrimaryAttackerIndex < count
            ? snapshot.ActiveAgents[plan.PrimaryAttackerIndex].LiveDef.Name
            : $"#{plan.PrimaryAttackerIndex}";

        trace.Add(
            AiLayer.L3_Decision,
            "OffenseCall",
            $"Setter={setterName} -> Primary={primaryName} | {plan.PrimaryTempo} (Zone={plan.QuickZone}, {plan.SetDirection})");
        trace.Add(AiLayer.L2_Movement, "Approaches", bundle.MovementSummary);

        return new PostPassOffenseOutput(
            SetterIndex: setterIndex,
            Plan: plan,
            DecoyPlayerIndex: bundle.DecoyPlayerIndex,
            Intents: intents,
            Trace: trace);
    }

    /// <summary>
    /// Evaluates Touch-2 execution: tests for an emergent front-row Setter Dump first;
    /// otherwise solves the planned Tempo Set trajectory, attacker strike-apex intercept,
    /// per-set jump timing error, defender read delay, and teammate block-coverage intents.
    /// </summary>
    public static SetPhaseDecisionOutput DecideSetExecution(
        CourtSnapshot snapshot,
        int setterIndex,
        int attackerIndex,
        int decoyIndex,
        AttackTempo plannedTempo,
        QuickZone plannedZone,
        SetDirection plannedDir,
        SynchronizedOffensePlan? offensePlan,
        bool inSystem,
        CourtSpec court,
        Random rng,
        MatchTuning? matchTuning = null,
        TempoLadderTuning? tempoTuning = null,
        DumpToolTuning? dumpTuning = null,
        BlockTuning? blockTuning = null,
        RigConfig? rigConfig = null,
        StatScalingConfig? scaling = null,
        HumanOffenseOverride? humanOverride = null)
    {
        var mCfg = matchTuning ?? MatchTuning.Default;
        var tCfg = tempoTuning ?? TempoLadderTuning.Default;
        var dCfg = dumpTuning ?? DumpToolTuning.Default;
        var bCfg = blockTuning ?? BlockTuning.Default;
        var rCfg = rigConfig ?? RigConfig.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;

        var trace = new DecisionTrace("SET_EXECUTION", snapshot.ActiveSide);
        int safeSetterIdx = System.Math.Clamp(setterIndex, 0, snapshot.ActiveAgents.Count - 1);
        int safeAttackerIdx = System.Math.Clamp(attackerIndex, 0, snapshot.ActiveAgents.Count - 1);
        bool humanPickedAttacker = humanOverride.HasValue
            && humanOverride.Value.PreferredAttackerIndex.HasValue
            && humanOverride.Value.PreferredAttackerIndex.Value >= 0
            && humanOverride.Value.PreferredAttackerIndex.Value < snapshot.ActiveAgents.Count
            && humanOverride.Value.PreferredAttackerIndex.Value != safeSetterIdx;
        if (humanPickedAttacker)
        {
            safeAttackerIdx = humanOverride!.Value.PreferredAttackerIndex!.Value;
            var picked = snapshot.ActiveAgents[safeAttackerIdx];
            if (!picked.IsFrontRow)
                plannedTempo = AttackTempo.BackRowPipe;
            else if (picked.LiveDef.Role == Role.MiddleBlocker)
                plannedTempo = AttackTempo.FirstQuick;
            else if (plannedTempo is AttackTempo.MinusTempo or AttackTempo.FirstQuick or AttackTempo.Slide or AttackTempo.BackRowPipe)
                plannedTempo = AttackTempo.ThirdHigh;
        }
        var setterAgent = snapshot.ActiveAgents[safeSetterIdx];
        var attackerAgent = snapshot.ActiveAgents[safeAttackerIdx];

        var oppBlockerPositions = new List<Vec3>(snapshot.DefendingAgents.Count);
        for (int i = 0; i < snapshot.DefendingAgents.Count; i++)
        {
            if (snapshot.DefendingAgents[i].IsFrontRow)
                oppBlockerPositions.Add(snapshot.DefendingAgents[i].Position);
        }

        trace.Add(
            AiLayer.L0_Perception,
            "SetContext",
            $"Setter={setterAgent.LiveDef.Name} ({(setterAgent.IsFrontRow ? "Front" : "Back")}) {(inSystem ? "In-System" : "Out-of-System")} | {oppBlockerPositions.Count} front blocker(s) | BallY={snapshot.BallPosition.Y:0.00}m");

        SetterDumpDecision dumpDecision;
        if (humanOverride.HasValue && humanOverride.Value.ForceSetterDump)
        {
            float oppSign = -(int)snapshot.ActiveSide;
            var dumpTarget = new Vec3(-setterAgent.Position.X * 0.5f, 0f, oppSign * court.AttackLineDistance * 0.72f);
            dumpDecision = new SetterDumpDecision(true, dumpTarget, 1.0f, "HUMAN SETTER DUMP");
        }
        else if (humanPickedAttacker)
        {
            dumpDecision = new SetterDumpDecision(false, Vec3.Zero, 0f, "HUMAN SPIKER CALL");
        }
        else
        {
            dumpDecision = RallyBrain.EvaluateSetterDump(
                attackingTeam: snapshot.ActiveTeam,
                setterIndex: safeSetterIdx,
                setterPos: setterAgent.Position,
                setterIsFrontRow: setterAgent.IsFrontRow,
                inSystem: inSystem,
                ballPos: snapshot.BallPosition,
                oppBlockerPositions: oppBlockerPositions,
                court: court,
                rng: rng,
                dumpTuning: dCfg);
        }

        if (dumpDecision.ShouldDump)
        {
            var dumpShot = RallyBrain.ComputeSetterDumpShot(
                setter: setterAgent.LiveDef,
                ballPos: snapshot.BallPosition,
                targetSpot: dumpDecision.TargetSpot,
                court: court,
                rng: rng,
                dumpTuning: dCfg,
                tuning: mCfg);

            float deceptionDelay = PerceptionLayer.ComputeSetterDumpDeception(
                setterAgent,
                snapshot.DefendingAgents,
                sCfg);

            var dumpIntents = new[]
            {
                new AgentIntent(
                    PlayerIndex: safeSetterIdx,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.Hold,
                    TargetSpot: setterAgent.Position with { Y = 0f },
                    CalloutTag: "DUMP!")
            };

            trace.Add(
                AiLayer.L3_Decision,
                "SetterDump",
                $"SETTER DUMP ({dumpDecision.Reason}) -> ({dumpDecision.TargetSpot.X:0.00}, {dumpDecision.TargetSpot.Z:0.00}), Clearance={dumpDecision.BlockerClearanceMeters:0.00}m, Freeze={deceptionDelay:0.00}s");
            trace.Add(
                AiLayer.L2_Movement,
                "DumpRelease",
                $"Touch-2 dump velocity={dumpShot.ActualVelocity.Length():0.0}m/s");

            return new SetPhaseDecisionOutput(
                IsSetterDump: true,
                DumpDecision: dumpDecision,
                DumpShot: dumpShot,
                DumpDeceptionDelaySec: deceptionDelay,
                SetPlan: null,
                SetReadDelaySec: 0f,
                AttackerTimingErrorSec: 0f,
                TargetContactSpot: dumpDecision.TargetSpot,
                InterceptSpot: dumpDecision.TargetSpot with { Y = 0f },
                Intents: dumpIntents,
                Trace: trace);
        }

        int selectedAttackerIdx = safeAttackerIdx;
        AttackTempo effectiveTempo = plannedTempo;
        float? contactHeightOverride = null;

        float setterLiveWit = setterAgent.LiveDef.Stats.Wit;
        bool positiveWitRead = setterLiveWit >= sCfg.SetterWitPositiveThreshold;

        static float EstimateExpectedApproachMomentum(AgentSnapshot cand, Vec3? targetSpotXZ = null)
        {
            if (targetSpotXZ.HasValue)
            {
                float rdx = targetSpotXZ.Value.X - cand.Position.X;
                float rdz = targetSpotXZ.Value.Z - cand.Position.Z;
                float runwayDist = MathF.Sqrt(rdx * rdx + rdz * rdz);
                float runwayCap = System.Math.Clamp(runwayDist / 3.0f, 0f, 0.72f);
                return MathF.Max(cand.CurrentApproachMomentum01, runwayCap);
            }
            return MathF.Max(cand.CurrentApproachMomentum01, cand.IsFrontRow ? 0.55f : 0.65f);
        }

        static (bool Viable, float StrikeApexY, float Score) EvalSpiker(
            AgentSnapshot cand,
            CourtSpec c,
            StatScalingConfig sc,
            Vec3? targetSpotXZ = null)
        {
            var rig = cand.RigConfig ?? RigConfig.FromBodyProfile(cand.LiveDef.EffectiveBody, sc);
            float mom = EstimateExpectedApproachMomentum(cand, targetSpotXZ);
            float apexY = JumpController.ComputeStrikeApexY(cand.Profile, rig, mom);
            float clearance = apexY - (c.NetHeight + c.BallRadius);
            bool viable = clearance >= sc.SetterAttackerMinClearanceOverNetMeters
                && cand.LiveDef.Stats.StaminaRatio >= sc.SetterAttackerMinStaminaRatio
                && cand.RecoveryRemainingSec <= 0.15f;
            float score = clearance + cand.LiveDef.Stats.StaminaRatio * 0.5f + (cand.IsFrontRow ? 0.25f : 0f);
            return (viable, apexY, score);
        }

        var plannedSpotHint = ResolvePlannedAttackSpotXZ(
            snapshot, setterAgent, safeAttackerIdx, attackerAgent, effectiveTempo, plannedZone, offensePlan, court);
        var plannedEval = EvalSpiker(attackerAgent, court, sCfg, plannedSpotHint);
        if (positiveWitRead && !humanPickedAttacker)
        {
            if (!plannedEval.Viable)
            {
                int bestIdx = -1;
                float bestScore = float.NegativeInfinity;
                for (int i = 0; i < snapshot.ActiveAgents.Count; i++)
                {
                    if (i == safeSetterIdx || i == safeAttackerIdx)
                        continue;
                    var ev = EvalSpiker(snapshot.ActiveAgents[i], court, sCfg);
                    if (ev.Viable && ev.Score > bestScore)
                    {
                        bestScore = ev.Score;
                        bestIdx = i;
                    }
                }

                if (bestIdx >= 0)
                {
                    selectedAttackerIdx = bestIdx;
                    attackerAgent = snapshot.ActiveAgents[bestIdx];
                    if (!attackerAgent.IsFrontRow)
                        effectiveTempo = AttackTempo.BackRowPipe;
                    else if (effectiveTempo is AttackTempo.MinusTempo or AttackTempo.FirstQuick or AttackTempo.Slide
                        && attackerAgent.LiveDef.Role != Role.MiddleBlocker)
                        effectiveTempo = AttackTempo.ThirdHigh;

                    trace.Add(
                        AiLayer.L3_Decision,
                        "SetterWitRead",
                        $"WIT+ SWITCH (Wit={setterLiveWit:0}) -> {attackerAgent.LiveDef.Name} ({effectiveTempo}) because planned spiker unavailable");
                }
                else if (setterAgent.IsFrontRow && MathF.Abs(snapshot.BallPosition.Z) <= court.AttackLineDistance)
                {
                    float oppSign = snapshot.ActiveSide == CourtSide.TeamA ? 1f : -1f;
                    var dumpTarget = new Vec3(-setterAgent.Position.X * 0.5f, 0f, oppSign * court.AttackLineDistance * 0.72f);
                    var forcedDump = new SetterDumpDecision(true, dumpTarget, 1.0f, "WIT+ DUMP fallback (no viable spiker)");
                    var dumpShot = RallyBrain.ComputeSetterDumpShot(
                        setter: setterAgent.LiveDef,
                        ballPos: snapshot.BallPosition,
                        targetSpot: dumpTarget,
                        court: court,
                        rng: rng,
                        dumpTuning: dCfg,
                        tuning: mCfg);
                    float deceptionDelay = PerceptionLayer.ComputeSetterDumpDeception(setterAgent, snapshot.DefendingAgents, sCfg);
                    trace.Add(
                        AiLayer.L3_Decision,
                        "SetterWitRead",
                        $"WIT+ DUMP fallback (Wit={setterLiveWit:0}): no viable spiker -> dump to ({dumpTarget.X:0.00}, {dumpTarget.Z:0.00})");

                    return new SetPhaseDecisionOutput(
                        IsSetterDump: true,
                        DumpDecision: forcedDump,
                        DumpShot: dumpShot,
                        DumpDeceptionDelaySec: deceptionDelay,
                        SetPlan: null,
                        SetReadDelaySec: 0f,
                        AttackerTimingErrorSec: 0f,
                        TargetContactSpot: dumpTarget,
                        InterceptSpot: dumpTarget,
                        Intents: new[]
                        {
                            new AgentIntent(
                                PlayerIndex: safeSetterIdx,
                                Side: snapshot.ActiveSide,
                                Kind: AgentIntentKind.Hold,
                                TargetSpot: setterAgent.Position with { Y = 0f },
                                CalloutTag: "DUMP!")
                        },
                        Trace: trace,
                        SelectedAttackerIndex: safeSetterIdx);
                }
                else
                {
                    var freeShot = RallyBrain.ComputeFreeBall(setterAgent.LiveDef, snapshot.BallPosition, snapshot.ActiveSide, court, rng, mCfg);
                    trace.Add(
                        AiLayer.L3_Decision,
                        "SetterWitRead",
                        $"WIT+ FREEBALL fallback (Wit={setterLiveWit:0}): no viable spiker -> safe freeball over net");

                    return new SetPhaseDecisionOutput(
                        IsSetterDump: false,
                        DumpDecision: dumpDecision,
                        DumpShot: null,
                        DumpDeceptionDelaySec: 0f,
                        SetPlan: null,
                        SetReadDelaySec: 0f,
                        AttackerTimingErrorSec: 0f,
                        TargetContactSpot: freeShot.AimPoint,
                        InterceptSpot: freeShot.AimPoint with { Y = 0f },
                        Intents: new[]
                        {
                            new AgentIntent(
                                PlayerIndex: safeSetterIdx,
                                Side: snapshot.ActiveSide,
                                Kind: AgentIntentKind.Hold,
                                TargetSpot: setterAgent.Position with { Y = 0f },
                                CalloutTag: "FREE!")
                        },
                        Trace: trace,
                        IsFreeBall: true,
                        FreeBallShot: freeShot,
                        SelectedAttackerIndex: safeSetterIdx);
                }
            }
        }
        else
        {
            // Negative Wit path: misreads tired spiker's jump height toward fresh stats and sticks with planned target.
            var atkRig = attackerAgent.RigConfig ?? RigConfig.FromBodyProfile(attackerAgent.LiveDef.EffectiveBody, sCfg);
            var freshProf = (attackerAgent.LiveDef.Stats with { StaminaRatio = 1.0f }).ToPhysicalProfile(sCfg, attackerAgent.LiveDef.EffectiveBody);
            float expectedMom = EstimateExpectedApproachMomentum(attackerAgent, plannedSpotHint);
            float freshApexY = JumpController.ComputeStrikeApexY(freshProf, atkRig, expectedMom);
            float witDeficit01 = System.Math.Clamp(
                (sCfg.SetterWitPositiveThreshold - setterLiveWit) / MathF.Max(1f, sCfg.SetterWitPositiveThreshold - PlayerStats.MinStat),
                0f, 1f);
            float perceivedApexY = plannedEval.StrikeApexY
                + (freshApexY - plannedEval.StrikeApexY) * (sCfg.SetterFatigueReadErrorScale * witDeficit01);
            contactHeightOverride = perceivedApexY - court.BallRadius;

            if (!plannedEval.Viable || freshApexY - plannedEval.StrikeApexY > 0.02f)
            {
                trace.Add(
                    AiLayer.L3_Decision,
                    "SetterWitRead",
                    $"WIT- MISREAD (Wit={setterLiveWit:0}): forced set to {attackerAgent.LiveDef.Name} at {perceivedApexY:0.00}m vs live {plannedEval.StrikeApexY:0.00}m");
            }
        }

        var attackerRig = attackerAgent.RigConfig ?? RigConfig.FromBodyProfile(attackerAgent.LiveDef.EffectiveBody, sCfg);

        Vec3 attackSpotXZ = ResolvePlannedAttackSpotXZ(
            snapshot,
            setterAgent,
            selectedAttackerIdx,
            attackerAgent,
            effectiveTempo,
            plannedZone,
            selectedAttackerIdx == safeAttackerIdx ? offensePlan : null,
            court);
        float attackerExpectedMom = EstimateExpectedApproachMomentum(attackerAgent, attackSpotXZ);

        var setPlan = RallyBrain.ComputeTempoSet(
            setter: setterAgent.LiveDef,
            attacker: attackerAgent.LiveDef,
            ballPos: snapshot.BallPosition,
            attackSpotXZ: attackSpotXZ,
            tempo: effectiveTempo,
            zone: plannedZone,
            direction: plannedDir,
            court: court,
            rng: rng,
            tuning: mCfg,
            tempoTuning: tCfg,
            attackerRigConfig: attackerRig,
            scaling: sCfg,
            expectedApproachMomentum01: attackerExpectedMom,
            contactHeightOverride: contactHeightOverride);

        float g = MathF.Max(0.01f, court.Gravity);
        Vec3 actualVel = setPlan.Shot.ActualVelocity;
        float setApexY = snapshot.BallPosition.Y + (actualVel.Y > 0f ? (actualVel.Y * actualVel.Y) / (2f * g) : 0f);
        float strikeApexY = JumpController.ComputeStrikeApexY(attackerAgent.Profile, attackerRig, attackerExpectedMom);
        float comfortableStrikeY = MathF.Max(court.BallRadius * 2f, strikeApexY - court.BallRadius - sCfg.SetterStrikeComfortMarginMeters);
        float targetContactY = System.Math.Min(comfortableStrikeY, setApexY);

        var landingPred = BallTrajectory.PredictLanding(snapshot.BallPosition, actualVel, targetContactY, g);
        Vec3 targetContactSpot;
        if (landingPred.HasValue)
        {
            targetContactSpot = landingPred.Value.Position;
        }
        else
        {
            float tApex = MathF.Max(0f, actualVel.Y / g);
            targetContactSpot = BallTrajectory.PredictPosition(snapshot.BallPosition, actualVel, tApex, g);
        }

        var interceptSpot = new Vec3(targetContactSpot.X, 0f, targetContactSpot.Z);
        float timingErrorSec = JumpController.SampleSetTimingError(attackerAgent.LiveDef.Stats, effectiveTempo, rng, sCfg);
        float setReadDelaySec = PerceptionLayer.ComputeSetReadDelay(setterAgent, snapshot.DefendingAgents, sCfg);

        var coverageMap = BlockBrain.PlanCoverage(
            attackingTeam: snapshot.ActiveTeam,
            attackerIndex: selectedAttackerIdx,
            attackSpot: interceptSpot,
            court: court,
            tuning: bCfg);

        var intents = new List<AgentIntent>(coverageMap.Count + 1)
        {
            new(
                PlayerIndex: selectedAttackerIdx,
                Side: snapshot.ActiveSide,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: interceptSpot,
                IsCurvedApproach: effectiveTempo == AttackTempo.Slide)
        };

        foreach (var kvp in coverageMap)
        {
            intents.Add(new AgentIntent(
                PlayerIndex: kvp.Key,
                Side: snapshot.ActiveSide,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: kvp.Value with { Y = 0f }));
        }

        string decoyNote = decoyIndex >= 0 && decoyIndex < snapshot.ActiveAgents.Count
            ? $", Decoy={snapshot.ActiveAgents[decoyIndex].LiveDef.Name}"
            : "";

        trace.Add(
            AiLayer.L3_Decision,
            "TempoSet",
            $"{effectiveTempo} (Zone={plannedZone}, {plannedDir}) -> {attackerAgent.LiveDef.Name}{decoyNote} | Flight={setPlan.EstimatedFlightSec:0.00}s, ReadDelay={setReadDelaySec:0.00}s");
        trace.Add(
            AiLayer.L2_Movement,
            "InterceptAndCoverage",
            $"TargetY={targetContactY:0.00}m (StrikeApex={strikeApexY:0.00}m, SetApex={setApexY:0.00}m), TimingErr={timingErrorSec:+0.000;-0.000;0.000}s, Coverage={coverageMap.Count}");

        return new SetPhaseDecisionOutput(
            IsSetterDump: false,
            DumpDecision: dumpDecision,
            DumpShot: null,
            DumpDeceptionDelaySec: 0f,
            SetPlan: setPlan,
            SetReadDelaySec: setReadDelaySec,
            AttackerTimingErrorSec: timingErrorSec,
            TargetContactSpot: targetContactSpot,
            InterceptSpot: interceptSpot,
            Intents: intents,
            Trace: trace,
            SelectedAttackerIndex: selectedAttackerIdx);
    }

    /// <summary>
    /// Evaluates Touch-3 attack strike selection: handles low-ball emergency free-ball saves,
    /// otherwise runs <see cref="RallyBrain.EvaluateAttackPolicy"/> (Minimax over Cross/Line/Tip/Tool),
    /// scales outgoing velocity by the attacker's kinetic <see cref="AgentSnapshot.TakeoffMomentum01"/>,
    /// and logs top-2 policy candidates and EV scores into the trace.
    /// </summary>
    public static AttackStrikeOutput DecideAttackStrike(
        CourtSnapshot snapshot,
        int attackerIndex,
        AttackTempo plannedTempo,
        QuickZone plannedZone,
        bool lastAttackWasBackSet,
        IReadOnlyList<int> assignedBlockers,
        CourtSpec court,
        Random rng,
        MatchTuning? matchTuning = null,
        BlockTuning? blockTuning = null,
        DumpToolTuning? dumpTuning = null,
        HumanOffenseOverride? humanOverride = null)
    {
        var mCfg = matchTuning ?? MatchTuning.Default;
        var bCfg = blockTuning ?? BlockTuning.Default;
        var dCfg = dumpTuning ?? DumpToolTuning.Default;
        var cCfg = ContactPhysicsTuning.Default;

        var trace = new DecisionTrace("ATTACK_STRIKE", snapshot.ActiveSide);
        var attacker = snapshot.ActiveAgents[System.Math.Clamp(attackerIndex, 0, snapshot.ActiveAgents.Count - 1)];
        Vec3 ballPos = snapshot.BallPosition;

        var blockerPositions = new List<Vec3>(snapshot.DefendingAgents.Count);
        if (assignedBlockers != null && assignedBlockers.Count > 0)
        {
            for (int i = 0; i < assignedBlockers.Count; i++)
            {
                int bIdx = assignedBlockers[i];
                if (bIdx >= 0 && bIdx < snapshot.DefendingAgents.Count)
                    blockerPositions.Add(snapshot.DefendingAgents[bIdx].Position);
            }
        }
        else
        {
            for (int i = 0; i < snapshot.DefendingAgents.Count; i++)
            {
                if (snapshot.DefendingAgents[i].IsBlocking)
                    blockerPositions.Add(snapshot.DefendingAgents[i].Position);
            }
        }

        trace.Add(
            AiLayer.L0_Perception,
            "BlockRead",
            $"Attacker={attacker.LiveDef.Name} @ Y={ballPos.Y:0.00}m | {blockerPositions.Count} blocker(s) | Tempo={plannedTempo}");

        if (ballPos.Y < cCfg.EmergencyFreeBallHeightMeters)
        {
            var freeShot = RallyBrain.ComputeFreeBall(
                player: attacker.LiveDef,
                ballPos: ballPos,
                sendingSide: snapshot.ActiveSide,
                court: court,
                rng: rng,
                tuning: mCfg);

            trace.Add(
                AiLayer.L3_Decision,
                "EmergencySave",
                $"Low contact Y={ballPos.Y:0.00}m < {cCfg.EmergencyFreeBallHeightMeters:0.00}m -> Emergency Free Ball");
            trace.Add(
                AiLayer.L2_Movement,
                "Momentum",
                $"TakeoffMomentum01={attacker.TakeoffMomentum01:0.00} (Emergency Save)");

            return new AttackStrikeOutput(
                Shot: freeShot,
                IsEmergencySave: true,
                IsTool: false,
                IsTip: false,
                HitTag: "FREE BALL",
                Rationale: "EMERGENCY SAVE",
                Trace: trace);
        }

        var policy = RallyBrain.EvaluateAttackPolicy(
            attacker: attacker.LiveDef,
            contactPos: ballPos,
            attackingSide: snapshot.ActiveSide,
            blockerPositions: blockerPositions,
            court: court,
            rng: rng,
            allowTool: snapshot.ActiveOrders.SpikeAim == SpikeAimOrder.Auto,
            blockTuning: bCfg,
            dumpTuning: dCfg);

        bool hasHumanSpikeSpot = humanOverride.HasValue && humanOverride.Value.PreferredSpikeSpotXZ.HasValue;
        bool coachOverride = snapshot.ActiveOrders.SpikeAim != SpikeAimOrder.Auto;
        SpikeAimOrder effectiveAim = coachOverride ? snapshot.ActiveOrders.SpikeAim : policy.ChosenAction.Aim;
        ToolAimDecision? toolAim = (coachOverride || hasHumanSpikeSpot) ? null : policy.ChosenAction.ToolAim;
        bool isTool = toolAim.HasValue;
        bool isTip = !isTool && !hasHumanSpikeSpot && effectiveAim == SpikeAimOrder.Tip;

        string rationale = hasHumanSpikeSpot
            ? "HUMAN SPIKE TARGET"
            : ResolvePolicyRationale(policy, coachOverride, effectiveAim);
        string top2Summary = FormatTopCandidates(policy.RankedCandidates, maxCount: 2);
        float momentum01 = attacker.TakeoffMomentum01;

        ShotResult shot;
        if (isTool)
        {
            shot = RallyBrain.ComputeToolSpike(
                attacker: attacker.LiveDef,
                contactPos: ballPos,
                toolAim: toolAim!.Value,
                court: court,
                rng: rng,
                tuning: mCfg,
                approachMomentum01: momentum01);
        }
        else
        {
            var effectiveOrders = snapshot.ActiveOrders with { SpikeAim = effectiveAim };
            Vec3? customAim = hasHumanSpikeSpot
                ? HumanTacticalOverride.ClampToOpponentCourt(humanOverride!.Value.PreferredSpikeSpotXZ!.Value, snapshot.ActiveSide, court)
                : null;
            shot = RallyBrain.ComputeSpike(
                attacker: attacker.LiveDef,
                contactPos: ballPos,
                attackingSide: snapshot.ActiveSide,
                court: court,
                rng: rng,
                tuning: mCfg,
                orders: effectiveOrders,
                blockerPositions: blockerPositions,
                approachMomentum01: momentum01,
                customAimSpot: customAim);
        }

        string hitTag = BuildHitTag(isTool, isTip, plannedTempo, plannedZone, lastAttackWasBackSet, effectiveAim);

        trace.Add(
            AiLayer.L3_Decision,
            "AttackPolicy",
            $"Selected {hitTag} ({rationale}) | Top2: {top2Summary}");
        trace.Add(
            AiLayer.L2_Movement,
            "StrikeKinematics",
            $"TakeoffMomentum01={momentum01:0.00} -> Speed={shot.ActualVelocity.Length():0.0}m/s");

        return new AttackStrikeOutput(
            Shot: shot,
            IsEmergencySave: false,
            IsTool: isTool,
            IsTip: isTip,
            HitTag: hitTag,
            Rationale: rationale,
            Trace: trace);
    }

    private static Vec3 ResolvePlannedAttackSpotXZ(
        CourtSnapshot snapshot,
        AgentSnapshot setterAgent,
        int attackerIndex,
        AgentSnapshot attackerAgent,
        AttackTempo plannedTempo,
        QuickZone plannedZone,
        SynchronizedOffensePlan? offensePlan,
        CourtSpec court)
    {
        if (offensePlan.HasValue)
        {
            var approaches = offensePlan.Value.AllAttackerApproaches;
            for (int i = 0; i < approaches.Count; i++)
            {
                if (approaches[i].PlayerIndex == attackerIndex && approaches[i].Waypoints.Count > 0)
                    return approaches[i].Waypoints[approaches[i].Waypoints.Count - 1];
            }
        }

        if (plannedTempo is AttackTempo.MinusTempo or AttackTempo.FirstQuick)
            return Formations.QuickZoneSpot(snapshot.ActiveSide, plannedZone, setterAgent.Position, court);

        if (plannedTempo == AttackTempo.Slide)
        {
            var slideWps = Formations.SlideWaypoints(snapshot.ActiveSide, setterAgent.Position, court);
            return slideWps[slideWps.Count - 1];
        }

        return Formations.AttackSpot(snapshot.ActiveTeam, attackerIndex, court, attackerAgent.IsFrontRow);
    }

    private static string ResolvePolicyRationale(
        PolicyDecision<RallyBrain.AttackPolicyOption> policy,
        bool coachOverride,
        SpikeAimOrder effectiveAim)
    {
        if (coachOverride)
            return $"ORDER {effectiveAim.ToString().ToUpperInvariant()}";

        for (int i = 0; i < policy.RankedCandidates.Count; i++)
        {
            if (policy.RankedCandidates[i].Action.Equals(policy.ChosenAction))
                return policy.RankedCandidates[i].Rationale;
        }

        return policy.RankedCandidates.Count > 0
            ? policy.RankedCandidates[0].Rationale
            : effectiveAim.ToString().ToUpperInvariant();
    }

    private static string FormatTopCandidates(
        IReadOnlyList<ActionCandidate<RallyBrain.AttackPolicyOption>> ranked,
        int maxCount)
    {
        if (ranked.Count == 0)
            return "none";

        int limit = System.Math.Min(maxCount, ranked.Count);
        var sb = new StringBuilder();
        for (int i = 0; i < limit; i++)
        {
            if (i > 0)
                sb.Append(", ");
            var c = ranked[i];
            sb.Append($"{c.Rationale} EV={c.ExpectedValue:0.00} (Eff={c.EffectiveScore:0.00})");
        }
        return sb.ToString();
    }

    private static string BuildHitTag(
        bool isTool,
        bool isTip,
        AttackTempo tempo,
        QuickZone zone,
        bool lastAttackWasBackSet,
        SpikeAimOrder aim)
    {
        if (isTool) return "TOOL!";
        if (isTip) return "TIP!";
        if (tempo == AttackTempo.MinusTempo) return "MINUS!";
        if (tempo == AttackTempo.Slide) return "SLIDE!";
        if (tempo == AttackTempo.BackRowPipe) return "PIPE!";
        if (tempo == AttackTempo.FirstQuick) return $"QUICK {zone}!";
        if (lastAttackWasBackSet) return "BACK-SET!";
        return aim == SpikeAimOrder.Line ? "LINE SPIKE" : "CROSS SPIKE";
    }
}
