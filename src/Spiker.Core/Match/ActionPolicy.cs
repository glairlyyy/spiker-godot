using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Centralized tuning for the Minimax / Policy-Head decision layer.
/// </summary>
public sealed record PolicyConfig(
    float TieEpsilon = 0.045f,
    float MaxWitEvalNoise = 0.16f,
    float MinWitEvalNoise = 0.025f,
    float MaxPolicyWit = 99f,
    float MinPolicyWit = 25f
)
{
    public static readonly PolicyConfig Default = new();
}

/// <summary>
/// Single scored candidate in a mapped action policy array.
/// </summary>
public readonly record struct ActionCandidate<TAction>(
    TAction Action,
    float ExecutionProb,
    float OpponentCounterProb,
    float ExpectedValue,
    float EffectiveScore,
    string Rationale
);

/// <summary>
/// Final output of <see cref="ActionPolicy.Select{TAction}"/> containing the chosen action
/// and the full descending-ranked candidate table for telemetry and AI Sight inspection.
/// </summary>
public readonly record struct PolicyDecision<TAction>(
    TAction ChosenAction,
    float ChosenScore,
    bool WasTieBreak,
    IReadOnlyList<ActionCandidate<TAction>> RankedCandidates
);

/// <summary>
/// Unified Minimax / Policy-Head selector over a mapped array of candidate actions.
/// Each action evaluates its real-field ExecutionProb (0..1) and OpponentCounterProb (0..1),
/// producing ExpectedValue = ExecutionProb * (1 - OpponentCounterProb) + Wit-scaled perception noise,
/// then sorts descending and picks the head (or picks uniformly at random among ties within TieEpsilon).
/// </summary>
public static class ActionPolicy
{
    /// <summary>
    /// Computes the raw Minimax expected success ratio in [0..1]:
    /// P(clean execution) * (1 - P(opponent blocks/digs/counters)).
    /// </summary>
    public static float ComputeExpectedValue(float executionProb, float opponentCounterProb)
    {
        float pExec = System.Math.Clamp(executionProb, 0f, 1f);
        float pCounter = System.Math.Clamp(opponentCounterProb, 0f, 1f);
        return pExec * (1f - pCounter);
    }

    /// <summary>
    /// Builds a scored <see cref="ActionCandidate{TAction}"/> with Wit-scaled evaluation noise
    /// (high-Wit players see true expected values sharply; low-Wit players have wider estimation variance).
    /// </summary>
    public static ActionCandidate<TAction> Evaluate<TAction>(
        TAction action,
        float executionProb,
        float opponentCounterProb,
        float decisionMakerWit,
        Random? rng,
        string rationale = "",
        PolicyConfig? config = null,
        float utilityMultiplier = 1f)
    {
        var cfg = config ?? PolicyConfig.Default;
        float pExec = System.Math.Clamp(executionProb, 0f, 1f);
        float pCounter = System.Math.Clamp(opponentCounterProb, 0f, 1f);
        float ev = ComputeExpectedValue(pExec, pCounter) * MathF.Max(0f, utilityMultiplier);

        float witNorm = System.Math.Clamp(
            (PlayerStats.ClampStat(decisionMakerWit) - cfg.MinPolicyWit) / MathF.Max(1f, cfg.MaxPolicyWit - cfg.MinPolicyWit),
            0f, 1f);
        float noiseAmp = cfg.MaxWitEvalNoise - (cfg.MaxWitEvalNoise - cfg.MinWitEvalNoise) * witNorm;
        float noise = rng != null ? ((float)(rng.NextDouble() * 2.0 - 1.0) * noiseAmp) : 0f;
        float effective = System.Math.Clamp(ev + noise, 0f, 1.5f);

        return new ActionCandidate<TAction>(
            Action: action,
            ExecutionProb: pExec,
            OpponentCounterProb: pCounter,
            ExpectedValue: ev,
            EffectiveScore: effective,
            Rationale: rationale
        );
    }

    /// <summary>
    /// Sorts the mapped candidate array descending by <see cref="ActionCandidate{TAction}.EffectiveScore"/>,
    /// picks the head, or selects uniformly at random among all top candidates within <see cref="PolicyConfig.TieEpsilon"/>.
    /// </summary>
    public static PolicyDecision<TAction> Select<TAction>(
        IReadOnlyList<ActionCandidate<TAction>> candidates,
        Random? rng = null,
        PolicyConfig? config = null)
    {
        if (candidates == null || candidates.Count == 0)
            throw new ArgumentException("ActionPolicy.Select requires at least one candidate action.", nameof(candidates));

        var cfg = config ?? PolicyConfig.Default;
        var ranked = new List<ActionCandidate<TAction>>(candidates);
        ranked.Sort((a, b) => b.EffectiveScore.CompareTo(a.EffectiveScore));

        float topScore = ranked[0].EffectiveScore;
        int tieCount = 1;
        for (int i = 1; i < ranked.Count; i++)
        {
            if (topScore - ranked[i].EffectiveScore <= cfg.TieEpsilon)
                tieCount++;
            else
                break;
        }

        int chosenIdx = (tieCount > 1 && rng != null) ? rng.Next(tieCount) : 0;
        var chosen = ranked[chosenIdx];
        return new PolicyDecision<TAction>(
            ChosenAction: chosen.Action,
            ChosenScore: chosen.EffectiveScore,
            WasTieBreak: tieCount > 1,
            RankedCandidates: ranked
        );
    }
}
