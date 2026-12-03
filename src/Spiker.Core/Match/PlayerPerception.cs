using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Centralized, data-driven tuning for real-input AI ball perception, seam communication ("MINE!"),
/// MB decoy runs, and Read/Commit live-sight blocker evaluation.
/// </summary>
public sealed record PerceptionConfig(
    float MinSampleIntervalSec = 0.08f,
    float MaxSampleIntervalSec = 0.22f,
    float BaseNoiseMetersPerDistance = 0.055f,
    float HighWitNoiseFloorScale = 0.20f,
    float SeamContentionMarginMeters = 0.90f,
    float HighWitSeamResolutionFactor = 0.68f,
    float MineCallDelayMinSec = 0.05f,
    float MineCallDelayMaxSec = 0.22f,
    float DecoyApproachChance = 0.75f,
    float CommitFakeLaneDiffRatio = 0.28f,
    float MinSetSightHeightMeters = 2.65f,
    float MinBallSpeedForSightRead = 1.2f
)
{
    public static readonly PerceptionConfig Default = new();
}

public readonly record struct PerceivedBallEstimate(
    Vec3 EstimatedSpot,
    float EstimatedTime,
    float NoiseRadiusMeters
);

public readonly record struct ReceiverCoordinationResult(
    int PrimaryIndex,
    int SecondaryIndex,
    bool IsSeamContested,
    bool PrimaryCalledMine,
    float CallDelaySec
);

public readonly record struct BlockerSightPlan(
    IReadOnlyList<BlockAssignment> Assignments,
    bool WasFakedOut,
    int FakedBlockerIndex,
    float PerceivedAttackX
);

/// <summary>
/// Pure C# real-input perception engine:
/// 1) Receivers sample live ball (pos, vel) at Wit-scaled cadence under standard gravity (no peeking at Magnus dip / Float wobble).
/// 2) Independent receiver coordination models "MINE!" calls and low-Wit Seam hesitation/double-chase.
/// 3) Blockers read real opponent approaches (Commit vs Decoy) and live post-set ball velocity (Read) without peeking at secret set targets.
/// </summary>
public static class PlayerPerception
{
    public static float SampleInterval(float wit, PerceptionConfig? config = null)
    {
        var cfg = config ?? PerceptionConfig.Default;
        float witNorm = NormalizeWit(wit);
        return cfg.MaxSampleIntervalSec - (cfg.MaxSampleIntervalSec - cfg.MinSampleIntervalSec) * witNorm;
    }

    /// <summary>
    /// Computes how long defending front-row blockers take to read the setter's release direction,
    /// pitting Setter.Wit against the defending blockers' live Wit and Stamina fatigue.
    /// </summary>
    public static float ComputeSetReadDelaySec(
        PlayerStats setterLiveStats,
        IReadOnlyList<PlayerStats> defendingFrontLiveStats,
        StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var setter = setterLiveStats.Clamped();
        float setterWitN = NormalizeWit(setter.Wit);
        (float defWitN, float avgDefFatigue) = AverageDefenderWitAndFatigue(defendingFrontLiveStats, cfg);
        float witDelta = setterWitN - defWitN;
        float delay = cfg.SetReadBaseDelaySec
            + witDelta * cfg.SetReadWitDeltaScaleSec
            + avgDefFatigue * cfg.SetReadFatiguePenaltySec;
        return System.Math.Clamp(delay, cfg.SetReadMinDelaySec, cfg.SetReadMaxDelaySec);
    }

    /// <summary>
    /// Computes how long the defending team is frozen by a deceptive Touch-2 Setter Dump,
    /// pitting Setter.Wit against the defending team's live Wit and Stamina fatigue.
    /// </summary>
    public static float ComputeSetterDumpDeceptionSec(
        PlayerStats setterLiveStats,
        IReadOnlyList<PlayerStats> defendingTeamLiveStats,
        StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var setter = setterLiveStats.Clamped();
        float setterWitN = NormalizeWit(setter.Wit);
        (float defWitN, float avgDefFatigue) = AverageDefenderWitAndFatigue(defendingTeamLiveStats, cfg);
        float witDelta = setterWitN - defWitN;
        float deception = cfg.SetterDumpBaseDeceptionSec
            + witDelta * cfg.SetterDumpWitDeltaScaleSec
            + avgDefFatigue * cfg.SetterDumpFatiguePenaltySec;
        return System.Math.Clamp(deception, cfg.SetterDumpMinDeceptionSec, cfg.SetterDumpMaxDeceptionSec);
    }

    /// <summary>
    /// Estimates where the ball will cross <paramref name="targetY"/> strictly from live (pos, vel)
    /// under standard gravity (ignoring hidden Topspin Magnus dip and Float wobble) plus distance-scaled Wit noise.
    /// </summary>
    public static PerceivedBallEstimate? EstimateBallLanding(
        Vec3 ballPos,
        Vec3 ballVel,
        float targetY,
        float standardGravity,
        float wit,
        Random rng,
        PerceptionConfig? config = null)
    {
        var cfg = config ?? PerceptionConfig.Default;
        var pred = BallTrajectory.PredictLanding(ballPos, ballVel, targetY, standardGravity);
        if (!pred.HasValue)
            return null;

        Vec3 rawSpot = pred.Value.Position;
        float dx0 = rawSpot.X - ballPos.X;
        float dz0 = rawSpot.Z - ballPos.Z;
        float horizDist = MathF.Sqrt(dx0 * dx0 + dz0 * dz0);

        float witNorm = NormalizeWit(wit);
        float witScale = cfg.HighWitNoiseFloorScale + (1f - cfg.HighWitNoiseFloorScale) * (1f - witNorm);
        float noiseRadius = horizDist * cfg.BaseNoiseMetersPerDistance * witScale;

        float angle = (float)(rng.NextDouble() * System.Math.PI * 2.0);
        // Slightly bell-shaped radial distribution so most reads sit inside the noise circle
        float radiusSample = (float)((rng.NextDouble() + rng.NextDouble()) * 0.5) * noiseRadius;
        float offX = MathF.Cos(angle) * radiusSample;
        float offZ = MathF.Sin(angle) * radiusSample;

        var perceived = new Vec3(rawSpot.X + offX, targetY, rawSpot.Z + offZ);
        return new PerceivedBallEstimate(perceived, pred.Value.Time, noiseRadius);
    }

    /// <summary>
    /// Resolves who claims the ball ("MINE!") based on each player's own perceived landing spot and ETA.
    /// When the ball drops in the Seam between two close teammates with low-to-medium Wit, both chase (Seam contention).
    /// </summary>
    public static ReceiverCoordinationResult ResolveReceiverCoordination(
        TeamDef team,
        IReadOnlyList<Vec3> playerPositions,
        IReadOnlyList<Vec3?> perceivedSpots,
        IReadOnlyList<float>? recoveryRemainingSec = null,
        PerceptionConfig? config = null,
        float soleSetterReceivePenaltySec = 0f)
    {
        var cfg = config ?? PerceptionConfig.Default;
        int n = team.Roster.Count;
        if (n == 0)
            return new ReceiverCoordinationResult(-1, -1, false, false, 0f);

        // Fallback shared spot if any individual player missed a sample
        Vec3? fallbackSpot = null;
        for (int i = 0; i < perceivedSpots.Count; i++)
        {
            if (perceivedSpots[i].HasValue)
            {
                fallbackSpot = perceivedSpots[i];
                break;
            }
        }

        if (!fallbackSpot.HasValue)
            return new ReceiverCoordinationResult(-1, -1, false, false, 0f);

        var candidates = new List<(int Index, float Eta, float Dist, float Wit)>(n);
        for (int i = 0; i < n; i++)
        {
            Vec3 spot = (i < perceivedSpots.Count && perceivedSpots[i].HasValue)
                ? perceivedSpots[i]!.Value
                : fallbackSpot.Value;

            var p = team.Roster[i];
            var prof = p.Stats.ToPhysicalProfile();
            float dx = spot.X - playerPositions[i].X;
            float dz = spot.Z - playerPositions[i].Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float recovery = (recoveryRemainingSec != null && i < recoveryRemainingSec.Count)
                ? recoveryRemainingSec[i]
                : 0f;
            float eta = recovery + prof.ReactionDelaySec + dist / prof.MaxRunSpeed;

            // Keep the sole Setter free for Touch 2 unless no teammate can reach Touch 1
            if (team.Comp != TeamComp.TwinSetter && p.Role == Role.Setter)
                eta += soleSetterReceivePenaltySec;

            candidates.Add((i, eta, dist, p.Stats.Wit));
        }

        candidates.Sort((a, b) =>
        {
            int etaCmp = a.Eta.CompareTo(b.Eta);
            return etaCmp != 0 ? etaCmp : b.Wit.CompareTo(a.Wit);
        });

        var primary = candidates[0];
        float primaryWitNorm = NormalizeWit(primary.Wit);
        float callDelay = cfg.MineCallDelayMaxSec - (cfg.MineCallDelayMaxSec - cfg.MineCallDelayMinSec) * primaryWitNorm;

        if (candidates.Count < 2)
            return new ReceiverCoordinationResult(primary.Index, -1, false, true, callDelay);

        var secondary = candidates[1];
        float avgWitNorm = NormalizeWit((primary.Wit + secondary.Wit) * 0.5f);
        float effectiveSeamMargin = cfg.SeamContentionMarginMeters * (1f - cfg.HighWitSeamResolutionFactor * avgWitNorm);
        float distGap = MathF.Abs(secondary.Dist - primary.Dist);
        float etaGap = MathF.Abs(secondary.Eta - primary.Eta);

        bool contested = distGap <= effectiveSeamMargin && etaGap <= 0.16f;
        return new ReceiverCoordinationResult(
            PrimaryIndex: primary.Index,
            SecondaryIndex: contested ? secondary.Index : -1,
            IsSeamContested: contested,
            PrimaryCalledMine: !contested,
            CallDelaySec: callDelay
        );
    }

    /// <summary>
    /// Evaluates blocker assignments purely from observable live inputs:
    /// - Before setter release: Commit MBs lock onto the closest center-approaching opponent front-row player (can be fooled by a Decoy!).
    /// - After setter release: Blockers predict the attack lane strictly from live ball (pos, vel); if a Commit MB bit on the wrong lane,
    ///   they suffer the real CommitFakePenaltySec and are flagged as WasFakedOut.
    /// </summary>
    public static BlockerSightPlan EvaluateBlockerSight(
        TeamDef defTeam,
        IReadOnlyList<Vec3> defPositions,
        Vec3? observedBallPos,
        Vec3? observedBallVel,
        IReadOnlyList<Vec3> approachingOppFrontPositions,
        CourtSpec court,
        BlockOrder mbOrder,
        bool ballReleasedBySetter,
        float? committedX,
        BlockTuning? blockTuning = null,
        PerceptionConfig? perceptionConfig = null,
        Func<int, bool>? isFrontRow = null,
        StatScalingConfig? scaling = null)
    {
        var bCfg = blockTuning ?? BlockTuning.Default;
        var pCfg = perceptionConfig ?? PerceptionConfig.Default;
        float s = (int)defTeam.Side;
        float blockZ = s * court.HalfLength * bCfg.BlockNetOffsetRatio;
        bool Front(int idx) => isFrontRow == null || isFrontRow(idx);

        // Phase A: Pre-set (watching opponent approach runs — no secret attacker knowledge!)
        if (!ballReleasedBySetter)
        {
            if (mbOrder != BlockOrder.Commit || approachingOppFrontPositions.Count == 0)
                return new BlockerSightPlan(Array.Empty<BlockAssignment>(), false, -1, 0f);

            // Commit MB locks onto whichever opposing front-row attacker is running closest to the middle lane
            Vec3 trackedCue = approachingOppFrontPositions[0];
            float bestCenterDist = MathF.Abs(trackedCue.X);
            for (int i = 1; i < approachingOppFrontPositions.Count; i++)
            {
                float d = MathF.Abs(approachingOppFrontPositions[i].X);
                if (d < bestCenterDist)
                {
                    bestCenterDist = d;
                    trackedCue = approachingOppFrontPositions[i];
                }
            }

            float commitTargetX = System.Math.Clamp(trackedCue.X, -court.HalfWidth * 0.80f, court.HalfWidth * 0.80f);
            var commitList = new List<BlockAssignment>();
            int mbOrd = 0;
            for (int i = 0; i < defTeam.Roster.Count; i++)
            {
                if (!Front(i) || defTeam.Roster[i].Role != Role.MiddleBlocker) continue;
                float seamShift = mbOrd == 0 ? 0f : (mbOrd % 2 == 1 ? bCfg.DoubleBlockSeamOffsetMeters : -bCfg.DoubleBlockSeamOffsetMeters);
                float x = System.Math.Clamp(commitTargetX + seamShift, -court.HalfWidth * 0.85f, court.HalfWidth * 0.85f);
                commitList.Add(new BlockAssignment(i, new Vec3(x, 0f, blockZ), ApplyReactionDelay: false));
                mbOrd++;
                if (commitList.Count >= bCfg.MaxBlockersPerAttack) break;
            }

            return new BlockerSightPlan(commitList, false, -1, commitTargetX);
        }

        // Phase B: Post-set (read strictly from live ball velocity after setter release)
        float perceivedAttackX = committedX ?? 0f;
        if (observedBallPos.HasValue && observedBallVel.HasValue && observedBallVel.Value.Length() >= pCfg.MinBallSpeedForSightRead)
        {
            var pos = observedBallPos.Value;
            var vel = observedBallVel.Value;
            var pred = BallTrajectory.PredictLanding(pos, vel, pCfg.MinSetSightHeightMeters, court.Gravity);
            if (pred.HasValue)
            {
                perceivedAttackX = pred.Value.Position.X;
            }
            else
            {
                // Ball still climbing below MinSetSightHeightMeters: project to apex + short descent
                float tApex = MathF.Max(0.15f, vel.Y / court.Gravity);
                perceivedAttackX = pos.X + vel.X * (tApex + 0.10f);
            }
        }

        perceivedAttackX = System.Math.Clamp(perceivedAttackX, -court.HalfWidth * 0.88f, court.HalfWidth * 0.88f);
        var perceivedSpot = new Vec3(perceivedAttackX, pCfg.MinSetSightHeightMeters, 0f);

        bool wasFakedOut = mbOrder == BlockOrder.Commit
            && committedX.HasValue
            && MathF.Abs(perceivedAttackX - committedX.Value) >= court.HalfWidth * pCfg.CommitFakeLaneDiffRatio;

        var rawPlan = BlockBrain.PlanBlocks(
            defTeam,
            defPositions,
            perceivedSpot,
            court,
            mbOrder,
            isCommitPhase: false,
            tuning: bCfg,
            isFrontRow: isFrontRow,
            scaling: scaling);

        var finalPlan = new List<BlockAssignment>(rawPlan.Count);
        int fakedIdx = -1;
        foreach (var b in rawPlan)
        {
            bool isMb = defTeam.Roster[b.PlayerIndex].Role == Role.MiddleBlocker;
            if (isMb && mbOrder == BlockOrder.Commit)
            {
                if (wasFakedOut)
                {
                    if (fakedIdx < 0) fakedIdx = b.PlayerIndex;
                    float fakePenalty = BlockBrain.ResolveCommitFakePenaltySec(
                        defTeam.Roster[b.PlayerIndex].Stats,
                        blockTuning,
                        scaling);
                    finalPlan.Add(b with
                    {
                        ApplyReactionDelay = true,
                        ExtraReactionDelaySec = fakePenalty
                    });
                }
                else
                {
                    // Commit guessed the real lane correctly -> zero penalty!
                    finalPlan.Add(b with
                    {
                        ApplyReactionDelay = false,
                        ExtraReactionDelaySec = 0f
                    });
                }
            }
            else
            {
                finalPlan.Add(b);
            }
        }

        return new BlockerSightPlan(finalPlan, wasFakedOut, fakedIdx, perceivedAttackX);
    }

    private static (float AvgWitNorm, float AvgFatigue) AverageDefenderWitAndFatigue(
        IReadOnlyList<PlayerStats>? defenders,
        StatScalingConfig cfg)
    {
        if (defenders == null || defenders.Count == 0)
            return (0.5f, 0f);

        float sumWitN = 0f;
        float sumFatigue = 0f;
        float threshold = MathF.Max(0.01f, cfg.FatigueThreshold);
        for (int i = 0; i < defenders.Count; i++)
        {
            var s = defenders[i].Clamped();
            sumWitN += NormalizeWit(s.Wit);
            float fresh = System.Math.Clamp(s.StaminaRatio / threshold, 0f, 1f);
            sumFatigue += 1f - fresh;
        }
        float invCount = 1f / defenders.Count;
        return (sumWitN * invCount, sumFatigue * invCount);
    }

    private static float NormalizeWit(float wit) =>
        System.Math.Clamp((wit - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat), 0f, 1f);
}
