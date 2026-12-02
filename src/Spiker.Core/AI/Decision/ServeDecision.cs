using Spiker.Core.AI.Movement;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;

namespace Spiker.Core.AI.Decision;

/// <summary>
/// Structured output of Layer 3 Serve phase decision-making, combining target placement,
/// ballistic serve shot, launch apex kinematics, HUD callout tag, and full decision trace.
/// </summary>
public readonly record struct ServeDecisionOutput(
    ServeTargetDecision Target,
    ShotResult Shot,
    bool IsJumpServe,
    Vec3 LaunchPosition,
    string CalloutTag,
    DecisionTrace Trace);

/// <summary>
/// Layer 3 tactical decision module for the Serve phase: reads the opposing receiver formation,
/// selects target strategy via <see cref="RallyBrain.ChooseServeTarget"/>, resolves Jump vs Float
/// launch height via <see cref="JumpController"/>, and solves the final ballistic shot.
/// </summary>
public static class ServeDecision
{
    /// <summary>
    /// Evaluates the serving player's target selection, serve type (Jump vs Float/Short),
    /// launch position, and outgoing serve trajectory from a read-only <see cref="CourtSnapshot"/>.
    /// </summary>
    public static ServeDecisionOutput DecideServe(
        CourtSnapshot snapshot,
        int serverIndex,
        CourtSpec court,
        Random rng,
        MatchTuning? matchTuning = null,
        ServeTargetTuning? serveTuning = null,
        RigConfig? rigConfig = null,
        HumanServeOverride? humanOverride = null)
    {
        var mCfg = matchTuning ?? MatchTuning.Default;
        var sCfg = serveTuning ?? ServeTargetTuning.Default;
        var rCfg = rigConfig ?? RigConfig.Default;

        int safeIdx = System.Math.Clamp(serverIndex, 0, snapshot.ActiveAgents.Count - 1);
        var serverAgent = snapshot.ActiveAgents[safeIdx];
        var serverDef = serverAgent.LiveDef;
        var serverProf = serverAgent.Profile;

        var receiverPositions = new Vec3[snapshot.DefendingAgents.Count];
        for (int i = 0; i < snapshot.DefendingAgents.Count; i++)
            receiverPositions[i] = snapshot.DefendingAgents[i].Position;

        var trace = new DecisionTrace("SERVE", snapshot.ActiveSide);
        trace.Add(
            AiLayer.L0_Perception,
            "Formation",
            $"Scanned {receiverPositions.Length} receiver(s) on {snapshot.DefendingTeam.Side} (Order={snapshot.ActiveOrders.ServeTarget})");

        ServeTargetDecision target;
        if (humanOverride.HasValue)
        {
            var clamped = HumanTacticalOverride.ClampToOpponentCourt(humanOverride.Value.TargetSpotXZ, snapshot.ActiveSide, court);
            target = new ServeTargetDecision(ServeTargetKind.Balanced, clamped, -1, -1, "HUMAN TARGET");
        }
        else
        {
            target = RallyBrain.ChooseServeTarget(
                server: serverDef,
                servingSide: snapshot.ActiveSide,
                receivingTeam: snapshot.DefendingTeam,
                receiverPositions: receiverPositions,
                court: court,
                rng: rng,
                order: snapshot.ActiveOrders.ServeTarget,
                serveTuning: sCfg);
        }

        bool isShortTactical = !humanOverride.HasValue && target.Kind == ServeTargetKind.Short;
        bool isJumpServe = humanOverride.HasValue && humanOverride.Value.ForceJumpServe.HasValue
            ? humanOverride.Value.ForceJumpServe.Value
            : (!isShortTactical && snapshot.ActiveOrders.Serve switch
            {
                ServeOrder.Jump => true,
                ServeOrder.Float => false,
                _ => serverDef.Stats.Strength >= mCfg.JumpServeMinStrength
            });

        var defaultSpot = Formations.ServeSpot(snapshot.ActiveSide, court);
        bool hasValidServeSpot = MathF.Abs(serverAgent.Position.Z) >= court.HalfLength * 0.5f;
        float launchX = hasValidServeSpot ? serverAgent.Position.X : defaultSpot.X;
        float launchZ = hasValidServeSpot ? serverAgent.Position.Z : defaultSpot.Z;
        var serverRig = serverAgent.RigConfig ?? rigConfig ?? RigConfig.FromBodyProfile(serverDef.EffectiveBody);
        float launchY = isJumpServe
            ? MathF.Max(serverProf.StandingReach, JumpController.ComputeStrikeApexY(serverProf, serverRig, approachMomentum01: 0.85f))
            : serverProf.StandingReach;
        var launchPos = new Vec3(launchX, launchY, launchZ);

        var effectiveOrders = humanOverride.HasValue && humanOverride.Value.ForceJumpServe.HasValue
            ? snapshot.ActiveOrders with { Serve = isJumpServe ? ServeOrder.Jump : ServeOrder.Float }
            : snapshot.ActiveOrders;
        var shot = RallyBrain.ComputeServe(
            server: serverDef,
            servingSide: snapshot.ActiveSide,
            court: court,
            rng: rng,
            tuning: mCfg,
            orders: effectiveOrders,
            fromPos: launchPos,
            targetDecision: target,
            serveTuning: sCfg);

        string targetKindTag = target.Kind.ToString().ToUpperInvariant();
        string serveStyle = isJumpServe ? "Jump" : "Float";
        float speed = shot.ActualVelocity.Length();

        trace.Add(
            AiLayer.L3_Decision,
            "Target",
            $"{targetKindTag} ({target.Rationale}) | {serveStyle} @ {speed:0.0}m/s");

        trace.Add(
            AiLayer.L2_Movement,
            "Launch",
            isJumpServe
                ? $"Jump serve takeoff apex Y={launchPos.Y:0.00}m (Standing={serverProf.StandingReach:0.00}m)"
                : $"Standing serve release Y={launchPos.Y:0.00}m");

        string calloutTag = target.Kind switch
        {
            ServeTargetKind.Seam => "SEAM SERVE",
            ServeTargetKind.Weak => "WEAK SERVE",
            ServeTargetKind.Short => "SHORT SERVE",
            _ => isJumpServe ? "JUMP SERVE" : "FLOAT SERVE"
        };

        return new ServeDecisionOutput(
            Target: target,
            Shot: shot,
            IsJumpServe: isJumpServe,
            LaunchPosition: launchPos,
            CalloutTag: calloutTag,
            Trace: trace);
    }
}
