using Spiker.Core.AI;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.AI.Perception;

/// <summary>
/// Snapshot of each receiving teammate's noisy ball landing estimate and the team's next perception sample interval.
/// </summary>
public readonly record struct ReceivePerceptionFrame(
    IReadOnlyList<Vec3?> PerceivedSpots,
    float MaxTeamWit,
    float NextSampleIntervalSec);

/// <summary>
/// Layer 0 (Perception): pure real-input ball estimation, Wit-vs-Wit read delays, and live blocker sight.
/// Strictly one-way: never peeks at hidden set targets and never imports Foundation, Movement, or Decision layers.
/// </summary>
public static class PerceptionLayer
{
    /// <summary>
    /// Samples the live incoming ball from each active agent's Wit-scaled perspective under standard gravity.
    /// </summary>
    public static ReceivePerceptionFrame SampleIncomingBall(
        CourtSnapshot snapshot,
        float targetY,
        CourtSpec court,
        Random rng,
        PerceptionConfig? config = null)
    {
        var agents = snapshot.ActiveAgents;
        int count = agents.Count;
        if (count == 0)
        {
            float fallbackWit = PlayerStats.MinStat;
            return new ReceivePerceptionFrame(
                Array.Empty<Vec3?>(),
                fallbackWit,
                PlayerPerception.SampleInterval(fallbackWit, config));
        }

        var spots = new Vec3?[count];
        float maxTeamWit = float.MinValue;

        for (int i = 0; i < count; i++)
        {
            float wit = agents[i].LiveDef.Stats.Wit;
            if (wit > maxTeamWit)
                maxTeamWit = wit;

            var estimate = PlayerPerception.EstimateBallLanding(
                snapshot.BallPosition,
                snapshot.BallVelocity,
                targetY,
                court.Gravity,
                wit,
                rng,
                config);

            spots[i] = estimate?.EstimatedSpot;
        }

        float nextInterval = PlayerPerception.SampleInterval(maxTeamWit, config);
        return new ReceivePerceptionFrame(spots, maxTeamWit, nextInterval);
    }

    /// <summary>
    /// Estimates where the incoming ball will strike the floor (<c>Y = 0</c>) for an in/out leave check.
    /// </summary>
    public static PerceivedBallEstimate? EstimateFloorLandingForLeaveCheck(
        CourtSnapshot snapshot,
        float receiverWit,
        CourtSpec court,
        Random rng,
        PerceptionConfig? config = null)
    {
        return PlayerPerception.EstimateBallLanding(
            snapshot.BallPosition,
            snapshot.BallVelocity,
            targetY: 0f,
            court.Gravity,
            receiverWit,
            rng,
            config);
    }

    /// <summary>
    /// Computes how long defending front-row blockers take to read the setter's release direction,
    /// pitting the setter's live Wit against the defending front row's live Wit and stamina fatigue.
    /// </summary>
    public static float ComputeSetReadDelay(
        AgentSnapshot setter,
        IReadOnlyList<AgentSnapshot> defendingAgents,
        StatScalingConfig? scaling = null)
    {
        if (defendingAgents == null || defendingAgents.Count == 0)
            return PlayerPerception.ComputeSetReadDelaySec(setter.LiveDef.Stats, Array.Empty<PlayerStats>(), scaling);

        var frontStats = new List<PlayerStats>(defendingAgents.Count);
        for (int i = 0; i < defendingAgents.Count; i++)
        {
            if (defendingAgents[i].IsFrontRow)
                frontStats.Add(defendingAgents[i].LiveDef.Stats);
        }

        if (frontStats.Count == 0)
        {
            for (int i = 0; i < defendingAgents.Count; i++)
                frontStats.Add(defendingAgents[i].LiveDef.Stats);
        }

        return PlayerPerception.ComputeSetReadDelaySec(setter.LiveDef.Stats, frontStats, scaling);
    }

    /// <summary>
    /// Computes how long the defending team is frozen by a deceptive setter dump,
    /// pitting the setter's live Wit against the defending team's live Wit and stamina fatigue.
    /// </summary>
    public static float ComputeSetterDumpDeception(
        AgentSnapshot setter,
        IReadOnlyList<AgentSnapshot> defendingAgents,
        StatScalingConfig? scaling = null)
    {
        if (defendingAgents == null || defendingAgents.Count == 0)
            return PlayerPerception.ComputeSetterDumpDeceptionSec(setter.LiveDef.Stats, Array.Empty<PlayerStats>(), scaling);

        var defStats = new PlayerStats[defendingAgents.Count];
        for (int i = 0; i < defendingAgents.Count; i++)
            defStats[i] = defendingAgents[i].LiveDef.Stats;

        return PlayerPerception.ComputeSetterDumpDeceptionSec(setter.LiveDef.Stats, defStats, scaling);
    }

    /// <summary>
    /// Samples live blocker sight for the defending side strictly from observable opponent approach runs
    /// and post-set ball velocity without peeking at hidden set targets.
    /// </summary>
    public static BlockerSightPlan SampleBlockerSight(
        CourtSnapshot snapshot,
        IReadOnlyList<Vec3> approachingOppFrontPositions,
        bool ballReleasedBySetter,
        float? committedX,
        CourtSpec court,
        BlockTuning? blockTuning = null,
        PerceptionConfig? perceptionConfig = null,
        StatScalingConfig? scaling = null)
    {
        var defTeam = snapshot.DefendingTeam;
        var defAgents = snapshot.DefendingAgents;
        int rosterCount = defTeam.Roster.Count;

        var liveRoster = new PlayerDef[rosterCount];
        var defPositions = new Vec3[rosterCount];
        var frontRowFlags = new bool[rosterCount];

        for (int i = 0; i < rosterCount; i++)
        {
            liveRoster[i] = defTeam.Roster[i];
            defPositions[i] = Vec3.Zero;
            frontRowFlags[i] = true;
        }

        for (int i = 0; i < defAgents.Count; i++)
        {
            var agent = defAgents[i];
            int idx = agent.RosterIndex >= 0 && agent.RosterIndex < rosterCount ? agent.RosterIndex : i;
            if (idx < 0 || idx >= rosterCount)
                continue;

            liveRoster[idx] = agent.LiveDef;
            defPositions[idx] = agent.Position;
            frontRowFlags[idx] = agent.IsFrontRow;
        }

        TeamDef liveDefTeam = defTeam;
        if (rosterCount == 4)
        {
            int setters = 0;
            int middles = 0;
            int wings = 0;
            for (int i = 0; i < rosterCount; i++)
            {
                switch (liveRoster[i].Role)
                {
                    case Role.Setter: setters++; break;
                    case Role.MiddleBlocker: middles++; break;
                    case Role.WingSpiker: wings++; break;
                }
            }

            if (setters >= 1 && middles >= 1 && wings >= 1)
                liveDefTeam = new TeamDef(defTeam.Name, defTeam.Side, liveRoster);
        }

        return PlayerPerception.EvaluateBlockerSight(
            defTeam: liveDefTeam,
            defPositions: defPositions,
            observedBallPos: snapshot.BallPosition,
            observedBallVel: snapshot.BallVelocity,
            approachingOppFrontPositions: approachingOppFrontPositions,
            court: court,
            mbOrder: snapshot.DefendingOrders.MiddleBlock,
            ballReleasedBySetter: ballReleasedBySetter,
            committedX: committedX,
            blockTuning: blockTuning,
            perceptionConfig: perceptionConfig,
            isFrontRow: idx => idx >= 0 && idx < frontRowFlags.Length && frontRowFlags[idx],
            scaling: scaling);
    }
}
