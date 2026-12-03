using Spiker.Core.AI.Perception;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;

namespace Spiker.Core.AI.Decision;

/// <summary>
/// Structured output of Layer 3 Receive tracking decisions, including primary/secondary claimers,
/// OUT-ball leave judgment, seam contention state, concrete movement intents, and trace telemetry.
/// </summary>
public readonly record struct ReceiveDecisionOutput(
    int PrimaryIndex,
    int SecondaryIndex,
    bool LeftAsOut,
    bool IsSeamContested,
    bool PrimaryCalledMine,
    Vec3? PrimarySpot,
    Vec3? SecondarySpot,
    IReadOnlyList<AgentIntent> Intents,
    float NextSampleIntervalSec,
    DecisionTrace Trace);

/// <summary>
/// Layer 3 tactical decision module for the Receive / Dig tracking phase:
/// samples incoming ball trajectories via <see cref="PerceptionLayer"/>, resolves "MINE!" vs "SEAM?"
/// coordination via <see cref="PlayerPerception"/>, checks OUT-ball leave thresholds, and emits
/// concrete <see cref="AgentIntent"/>s for active chasers and released teammates.
/// </summary>
public static class ReceiveDecision
{
    /// <summary>
    /// Evaluates incoming ball perception, receiver claim/seam coordination, OUT-ball leave logic,
    /// and movement intents for the receiving team.
    /// </summary>
    public static ReceiveDecisionOutput DecideReceiveTracking(
        CourtSnapshot snapshot,
        CourtSpec court,
        Random rng,
        int previousPrimaryIndex,
        int previousSecondaryIndex,
        int rotationStep,
        PerceptionConfig? perceptionConfig = null,
        MatchTuning? matchTuning = null)
    {
        var pCfg = perceptionConfig ?? PerceptionConfig.Default;
        var mCfg = matchTuning ?? MatchTuning.Default;
        var trace = new DecisionTrace("RECEIVE", snapshot.ActiveSide);

        float avgHipsY = RigConfig.Default.HipsHeightMeters;
        if (snapshot.ActiveAgents.Count > 0)
        {
            float sum = 0f;
            for (int i = 0; i < snapshot.ActiveAgents.Count; i++)
                sum += snapshot.ActiveAgents[i].EffectiveRigConfig.HipsHeightMeters;
            avgHipsY = sum / snapshot.ActiveAgents.Count;
        }
        float receiveTargetY = snapshot.BallPosition.Y > avgHipsY
            ? avgHipsY
            : court.BallRadius;

        var frame = PerceptionLayer.SampleIncomingBall(snapshot, receiveTargetY, court, rng, pCfg);

        int validSamples = 0;
        Vec3? fallbackSpot = null;
        for (int i = 0; i < frame.PerceivedSpots.Count; i++)
        {
            if (frame.PerceivedSpots[i].HasValue)
            {
                validSamples++;
                fallbackSpot ??= frame.PerceivedSpots[i];
            }
        }

        trace.Add(
            AiLayer.L0_Perception,
            "BallSample",
            $"Sampled {validSamples}/{snapshot.ActiveAgents.Count} receiver(s) @ Y={receiveTargetY:0.00}m (MaxWit={frame.MaxTeamWit:0}, Next={frame.NextSampleIntervalSec:0.00}s)");

        int agentCount = snapshot.ActiveAgents.Count;
        var positions = new Vec3[agentCount];
        var recoveries = new float[agentCount];
        for (int i = 0; i < agentCount; i++)
        {
            positions[i] = snapshot.ActiveAgents[i].Position;
            recoveries[i] = snapshot.ActiveAgents[i].RecoveryRemainingSec;
        }

        var coord = PlayerPerception.ResolveReceiverCoordination(
            team: snapshot.ActiveTeam,
            playerPositions: positions,
            perceivedSpots: frame.PerceivedSpots,
            recoveryRemainingSec: recoveries,
            config: pCfg,
            soleSetterReceivePenaltySec: mCfg.SoleSetterReceivePenaltySec);

        if (coord.PrimaryIndex < 0 || coord.PrimaryIndex >= agentCount || !fallbackSpot.HasValue)
        {
            trace.Add(AiLayer.L3_Decision, "Coordination", "No playable landing estimate; holding formation");
            trace.Add(AiLayer.L1_Foundation, "Intents", "Emitted 0 movement intents");
            return new ReceiveDecisionOutput(
                PrimaryIndex: -1,
                SecondaryIndex: -1,
                LeftAsOut: false,
                IsSeamContested: false,
                PrimaryCalledMine: false,
                PrimarySpot: null,
                SecondarySpot: null,
                Intents: Array.Empty<AgentIntent>(),
                NextSampleIntervalSec: frame.NextSampleIntervalSec,
                Trace: trace);
        }

        var primaryAgent = snapshot.ActiveAgents[coord.PrimaryIndex];
        var floorEstimate = PerceptionLayer.EstimateFloorLandingForLeaveCheck(
            snapshot,
            primaryAgent.LiveDef.Stats.Wit,
            court,
            rng,
            pCfg);

        bool leftAsOut = floorEstimate.HasValue
            && RallyBrain.ShouldLeaveOutBall(
                floorEstimate.Value.EstimatedSpot,
                court,
                primaryAgent.LiveDef.Stats.Wit,
                mCfg);

        if (leftAsOut)
        {
            var outSpot = floorEstimate!.Value.EstimatedSpot;
            var outIntents = new List<AgentIntent>(2)
            {
                new(
                    PlayerIndex: coord.PrimaryIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.Hold,
                    TargetSpot: primaryAgent.Position with { Y = 0f },
                    CalloutTag: "OUT!")
            };

            if (previousSecondaryIndex >= 0 && previousSecondaryIndex < agentCount && previousSecondaryIndex != coord.PrimaryIndex)
            {
                var baseSpots = Formations.GetBasePositions(snapshot.ActiveTeam, court, rotationStep);
                outIntents.Add(new AgentIntent(
                    PlayerIndex: previousSecondaryIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.MoveTo,
                    TargetSpot: baseSpots[previousSecondaryIndex] with { Y = 0f }));
            }

            trace.Add(
                AiLayer.L3_Decision,
                "LeaveOut",
                $"LEAVE OUT! {primaryAgent.LiveDef.Name} reads floor landing ({outSpot.X:0.00}, {outSpot.Z:0.00}) out of bounds");
            trace.Add(
                AiLayer.L1_Foundation,
                "Intents",
                $"Emitted {outIntents.Count} intent(s): primary HOLD (OUT!)");

            return new ReceiveDecisionOutput(
                PrimaryIndex: coord.PrimaryIndex,
                SecondaryIndex: -1,
                LeftAsOut: true,
                IsSeamContested: false,
                PrimaryCalledMine: false,
                PrimarySpot: outSpot,
                SecondarySpot: null,
                Intents: outIntents,
                NextSampleIntervalSec: frame.NextSampleIntervalSec,
                Trace: trace);
        }

        Vec3 primarySpot = (coord.PrimaryIndex < frame.PerceivedSpots.Count && frame.PerceivedSpots[coord.PrimaryIndex].HasValue)
            ? frame.PerceivedSpots[coord.PrimaryIndex]!.Value
            : fallbackSpot.Value;

        Vec3? secondarySpot = (coord.IsSeamContested && coord.SecondaryIndex >= 0 && coord.SecondaryIndex < agentCount)
            ? (coord.SecondaryIndex < frame.PerceivedSpots.Count && frame.PerceivedSpots[coord.SecondaryIndex].HasValue
                ? frame.PerceivedSpots[coord.SecondaryIndex]!.Value
                : fallbackSpot.Value)
            : null;

        var intents = new List<AgentIntent>(3);
        bool primaryChanged = coord.PrimaryIndex != previousPrimaryIndex;
        string primaryTag = coord.IsSeamContested
            ? "SEAM?"
            : (coord.PrimaryCalledMine && primaryChanged ? "MINE!" : "");

        intents.Add(new AgentIntent(
            PlayerIndex: coord.PrimaryIndex,
            Side: snapshot.ActiveSide,
            Kind: AgentIntentKind.MoveTo,
            TargetSpot: primarySpot with { Y = 0f },
            ApplyReactionDelay: primaryChanged,
            CalloutTag: primaryTag));

        if (coord.IsSeamContested && coord.SecondaryIndex >= 0 && secondarySpot.HasValue)
        {
            bool secondaryChanged = coord.SecondaryIndex != previousSecondaryIndex;
            intents.Add(new AgentIntent(
                PlayerIndex: coord.SecondaryIndex,
                Side: snapshot.ActiveSide,
                Kind: AgentIntentKind.MoveTo,
                TargetSpot: secondarySpot.Value with { Y = 0f },
                ApplyReactionDelay: secondaryChanged,
                CalloutTag: "SEAM?"));
        }

        var basePositions = Formations.GetBasePositions(snapshot.ActiveTeam, court, rotationStep);

        // If the primary receiver crossed into another teammate's formation zone (e.g., WS1 taking a serve aimed at S1),
        // have that displaced zone owner slide over to cover the primary receiver's vacated base zone.
        int coverSwapIndex = -1;
        if (basePositions.Length == agentCount)
        {
            int zoneOwnerIdx = coord.PrimaryIndex;
            float bestZoneDistSq = float.MaxValue;
            for (int i = 0; i < agentCount; i++)
            {
                float zdx = basePositions[i].X - primarySpot.X;
                float zdz = basePositions[i].Z - primarySpot.Z;
                float dSq = zdx * zdx + zdz * zdz;
                if (dSq < bestZoneDistSq)
                {
                    bestZoneDistSq = dSq;
                    zoneOwnerIdx = i;
                }
            }

            bool ownerAvailable = zoneOwnerIdx != coord.PrimaryIndex
                && (!coord.IsSeamContested || zoneOwnerIdx != coord.SecondaryIndex)
                && recoveries[zoneOwnerIdx] <= 0f
                && snapshot.ActiveAgents[zoneOwnerIdx].IsGrounded;

            if (ownerAvailable)
            {
                coverSwapIndex = zoneOwnerIdx;
                intents.Add(new AgentIntent(
                    PlayerIndex: coverSwapIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.MoveTo,
                    TargetSpot: basePositions[coord.PrimaryIndex] with { Y = 0f },
                    ApplyReactionDelay: primaryChanged));
            }
        }

        // Release previously assigned secondary (or superseded primary) back to base formation
        bool releasePrevSecondary = previousSecondaryIndex >= 0
            && previousSecondaryIndex < agentCount
            && previousSecondaryIndex != coord.PrimaryIndex
            && previousSecondaryIndex != coord.SecondaryIndex
            && previousSecondaryIndex != coverSwapIndex;
        bool releasePrevPrimary = previousPrimaryIndex >= 0
            && previousPrimaryIndex < agentCount
            && previousPrimaryIndex != coord.PrimaryIndex
            && previousPrimaryIndex != coord.SecondaryIndex
            && previousPrimaryIndex != coverSwapIndex;

        if (releasePrevSecondary || releasePrevPrimary)
        {
            if (releasePrevSecondary)
            {
                intents.Add(new AgentIntent(
                    PlayerIndex: previousSecondaryIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.MoveTo,
                    TargetSpot: basePositions[previousSecondaryIndex] with { Y = 0f }));
            }

            if (releasePrevPrimary && previousPrimaryIndex != previousSecondaryIndex)
            {
                intents.Add(new AgentIntent(
                    PlayerIndex: previousPrimaryIndex,
                    Side: snapshot.ActiveSide,
                    Kind: AgentIntentKind.MoveTo,
                    TargetSpot: basePositions[previousPrimaryIndex] with { Y = 0f }));
            }
        }

        string decisionSummary = coord.IsSeamContested && coord.SecondaryIndex >= 0
            ? $"SEAM? Contested: {primaryAgent.LiveDef.Name} & {snapshot.ActiveAgents[coord.SecondaryIndex].LiveDef.Name}"
            : $"Primary={primaryAgent.LiveDef.Name} ({(coord.PrimaryCalledMine ? "MINE!" : "TRACK")}) -> ({primarySpot.X:0.00}, {primarySpot.Z:0.00})";
        trace.Add(AiLayer.L3_Decision, "Coordination", decisionSummary);
        trace.Add(
            AiLayer.L1_Foundation,
            "Intents",
            $"Emitted {intents.Count} receive intent(s) (ReleasedSecondary={releasePrevSecondary}, CoverSwap={coverSwapIndex})");

        return new ReceiveDecisionOutput(
            PrimaryIndex: coord.PrimaryIndex,
            SecondaryIndex: coord.SecondaryIndex,
            LeftAsOut: false,
            IsSeamContested: coord.IsSeamContested,
            PrimaryCalledMine: coord.PrimaryCalledMine,
            PrimarySpot: primarySpot,
            SecondarySpot: secondarySpot,
            Intents: intents,
            NextSampleIntervalSec: frame.NextSampleIntervalSec,
            Trace: trace);
    }
}
