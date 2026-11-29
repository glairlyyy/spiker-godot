using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Movement;

/// <summary>
/// Bundled Layer 2 approach runway intents, identified middle-blocker decoy index, and trace summary.
/// </summary>
public readonly record struct ApproachIntentBundle(
    IReadOnlyList<AgentIntent> Intents,
    int DecoyPlayerIndex,
    string MovementSummary);

/// <summary>
/// Layer 2 athletic approach and transition runway planner.
/// Translates high-level offensive formations into multi-waypoint curved Slide, Wide-Arc outside-court,
/// Quick A/B/C, Back-Row Pipe, and base transition movement intents.
/// </summary>
public static class ApproachPlanner
{
    /// <summary>
    /// Converts a synchronized team offense plan into concrete <see cref="AgentIntentKind.FollowWaypoints"/> intents
    /// with curved-approach flags, callout tags, decoy identification, and a concise movement trace summary.
    /// </summary>
    public static ApproachIntentBundle BuildApproachIntents(
        CourtSide side,
        TeamDef team,
        SynchronizedOffensePlan offensePlan,
        IReadOnlyList<AgentSnapshot> teamAgents,
        bool inSystem)
    {
        var approaches = offensePlan.AllAttackerApproaches;
        if (approaches == null || approaches.Count == 0)
            return new ApproachIntentBundle(Array.Empty<AgentIntent>(), -1, "No approaches (0 runners)");

        var intents = new List<AgentIntent>(approaches.Count);
        int decoyPlayerIdx = -1;
        bool hasWideArc = false;
        bool hasSlide = false;
        bool hasMinus = false;
        bool hasQuick = false;
        bool hasPipe = false;

        for (int i = 0; i < approaches.Count; i++)
        {
            var approach = approaches[i];
            if (approach.PlayerIndex < 0 || approach.PlayerIndex >= team.Roster.Count)
                continue;

            bool hasAgent = TryFindAgent(teamAgents, approach.PlayerIndex, out var agent);
            bool isFrontRow = hasAgent && agent.IsFrontRow;
            var waypoints = approach.Waypoints;
            Vec3 targetSpot = waypoints != null && waypoints.Count > 0
                ? waypoints[waypoints.Count - 1]
                : (hasAgent ? agent.Position : Vec3.Zero);

            bool isCurvedApproach = approach.Tempo == AttackTempo.Slide;
            string calloutTag;

            if (approach.IsPrimary)
            {
                calloutTag = ResolvePrimaryCalloutTag(approach);
            }
            else
            {
                bool isMbDecoy = inSystem
                    && isFrontRow
                    && team.Roster[approach.PlayerIndex].Role == Role.MiddleBlocker;
                if (isMbDecoy)
                {
                    if (decoyPlayerIdx < 0)
                        decoyPlayerIdx = approach.PlayerIndex;
                    calloutTag = "DECOY!";
                }
                else
                {
                    calloutTag = "SYNC!";
                }
            }

            if (isCurvedApproach)
                hasSlide = true;
            else if (approach.Tempo == AttackTempo.MinusTempo)
                hasMinus = true;
            else if (approach.Tempo == AttackTempo.FirstQuick)
                hasQuick = true;
            else if (approach.Tempo == AttackTempo.BackRowPipe)
                hasPipe = true;

            if (!isCurvedApproach
                && waypoints != null
                && waypoints.Count >= 2
                && MathF.Abs(waypoints[0].X) > MathF.Abs(targetSpot.X) + 0.05f)
            {
                hasWideArc = true;
            }

            intents.Add(new AgentIntent(
                PlayerIndex: approach.PlayerIndex,
                Side: side,
                Kind: AgentIntentKind.FollowWaypoints,
                TargetSpot: targetSpot,
                Waypoints: waypoints,
                ApplyReactionDelay: false,
                ExtraReactionDelaySec: 0f,
                IsCurvedApproach: isCurvedApproach,
                ForwardImpulse: 0f,
                CalloutTag: calloutTag,
                CalloutDurationSec: 1.0f));
        }

        string pattern = BuildPatternSummary(hasWideArc, hasSlide, hasMinus, hasQuick, hasPipe);
        string runnerWord = intents.Count == 1 ? "runner" : "runners";
        string decoyPart = decoyPlayerIdx >= 0 ? $", decoy=#{decoyPlayerIdx}" : "";
        string summary = $"{pattern} sync ({intents.Count} {runnerWord}{decoyPart})";

        return new ApproachIntentBundle(intents, decoyPlayerIdx, summary);
    }

    /// <summary>
    /// Computes an outside-court wide-arc approach start spot scaled by the athlete's
    /// <see cref="PhysicalProfile.WideArcApproachWidthRatio"/> so wing attackers build kinetic momentum on a diagonal sprint in.
    /// </summary>
    public static Vec3 ComputeWideArcRunwayStart(
        Vec3 takeoffSpot,
        CourtSide side,
        CourtSpec court,
        PhysicalProfile profile,
        FormationConfig? config = null) =>
        Formations.WideArcApproachStartSpot(
            takeoffSpot,
            side,
            court,
            profile.WideArcApproachWidthRatio,
            config);

    /// <summary>
    /// Emits grounded <see cref="AgentIntentKind.MoveTo"/> transition intents returning every roster player
    /// to their 2-Front / 2-Back base slot for <paramref name="rotationStep"/>.
    /// </summary>
    public static IReadOnlyList<AgentIntent> BuildBaseTransitionIntents(
        TeamDef team,
        CourtSpec court,
        int rotationStep,
        FormationConfig? config = null)
    {
        var basePositions = Formations.GetBasePositions(team, court, rotationStep, config);
        var intents = new List<AgentIntent>(basePositions.Length);

        for (int i = 0; i < basePositions.Length; i++)
        {
            intents.Add(new AgentIntent(
                PlayerIndex: i,
                Side: team.Side,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: basePositions[i],
                Waypoints: null,
                ApplyReactionDelay: false,
                ExtraReactionDelaySec: 0f,
                IsCurvedApproach: false,
                ForwardImpulse: 0f,
                CalloutTag: "",
                CalloutDurationSec: 1.0f));
        }

        return intents;
    }

    private static string ResolvePrimaryCalloutTag(AttackerApproachPlan approach)
    {
        if (approach.Tempo == AttackTempo.MinusTempo)
            return "MINUS!";
        if (approach.Tempo == AttackTempo.Slide)
            return "SLIDE!";
        if (approach.Tempo == AttackTempo.FirstQuick)
            return $"QUICK {approach.Zone}";
        if (approach.Tempo == AttackTempo.BackRowPipe)
            return "PIPE!";
        if (approach.Direction == SetDirection.BackSet)
            return "BACK-SET";
        return "SYNC!";
    }

    private static string BuildPatternSummary(
        bool hasWideArc,
        bool hasSlide,
        bool hasMinus,
        bool hasQuick,
        bool hasPipe)
    {
        var parts = new List<string>(5);
        if (hasWideArc) parts.Add("WideArc");
        if (hasSlide) parts.Add("Slide");
        if (hasMinus) parts.Add("Minus");
        if (hasQuick) parts.Add("Quick");
        if (hasPipe) parts.Add("Pipe");

        return parts.Count > 0 ? string.Join('+', parts) : "Approach";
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
