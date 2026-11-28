using Spiker.Core.Court;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Data-driven scoring rules for a volleyball set.
/// </summary>
public sealed record MatchRulesConfig(
    int PointsToWin = 15,
    int MinLead = 2
)
{
    public static readonly MatchRulesConfig Default = new();
}

/// <summary>
/// Data-driven stamina drain, recovery, and morale deltas during a match.
/// </summary>
public sealed record StaminaTuning(
    float JumpCost = 5.0f,
    float HitCost = 3.5f,
    float SprintCostPerSec = 2.0f,
    float RallyRecovery = 5.5f,
    float MoralePointWin = 0.06f,
    float MoralePointLoss = -0.05f,
    float MoraleBlockBoost = 0.12f
)
{
    public static readonly StaminaTuning Default = new();
}

/// <summary>
/// Live per-player match resource state (2 Match Bars: Stamina + Morale).
/// </summary>
public sealed class PlayerMatchState
{
    public PlayerDef Def { get; }
    public float MaxStamina { get; }
    public float CurrentStamina { get; private set; }
    public float Morale { get; private set; }

    public float StaminaRatio => MaxStamina > 0f ? System.Math.Clamp(CurrentStamina / MaxStamina, 0f, 1f) : 1f;

    public PlayerMatchState(PlayerDef def)
    {
        Def = def;
        MaxStamina = def.Stats.MaxStamina;
        CurrentStamina = MaxStamina;
        Morale = def.Stats.Morale;
    }

    public PlayerStats LiveStats => Def.Stats with
    {
        StaminaRatio = StaminaRatio,
        Morale = Morale
    };

    public void DrainStamina(float amount)
    {
        CurrentStamina = System.Math.Clamp(CurrentStamina - amount, 0f, MaxStamina);
    }

    public void RecoverStamina(float amount)
    {
        CurrentStamina = System.Math.Clamp(CurrentStamina + amount, 0f, MaxStamina);
    }

    public void AddMorale(float delta)
    {
        Morale = System.Math.Clamp(Morale + delta, 0f, 1f);
    }
}

/// <summary>
/// Pure C# live match state owning set score, win detection, serving side, and all 8 players' Stamina/Morale bars.
/// </summary>
public sealed class MatchState
{
    public MatchRulesConfig Rules { get; }
    public StaminaTuning Stamina { get; }
    public int ScoreA { get; private set; }
    public int ScoreB { get; private set; }
    public CourtSide ServingSide { get; private set; }
    public CourtSide? Winner { get; private set; }

    public IReadOnlyList<PlayerMatchState> PlayersA { get; }
    public IReadOnlyList<PlayerMatchState> PlayersB { get; }

    public MatchState(
        TeamDef teamA,
        TeamDef teamB,
        CourtSide initialServer = CourtSide.TeamA,
        MatchRulesConfig? rules = null,
        StaminaTuning? stamina = null)
    {
        Rules = rules ?? MatchRulesConfig.Default;
        Stamina = stamina ?? StaminaTuning.Default;
        ServingSide = initialServer;
        PlayersA = teamA.Roster.Select(p => new PlayerMatchState(p)).ToList();
        PlayersB = teamB.Roster.Select(p => new PlayerMatchState(p)).ToList();
    }

    public IReadOnlyList<PlayerMatchState> PlayersOf(CourtSide side) =>
        side == CourtSide.TeamA ? PlayersA : PlayersB;

    public void RecordPoint(CourtSide pointWinner)
    {
        if (Winner.HasValue) return;

        if (pointWinner == CourtSide.TeamA) ScoreA++;
        else ScoreB++;

        ServingSide = pointWinner;

        foreach (var p in PlayersA)
        {
            p.AddMorale(pointWinner == CourtSide.TeamA ? Stamina.MoralePointWin : Stamina.MoralePointLoss);
            p.RecoverStamina(Stamina.RallyRecovery);
        }
        foreach (var p in PlayersB)
        {
            p.AddMorale(pointWinner == CourtSide.TeamB ? Stamina.MoralePointWin : Stamina.MoralePointLoss);
            p.RecoverStamina(Stamina.RallyRecovery);
        }

        CheckWinner();
    }

    public void RecordBlockMorale(CourtSide blockerSide, int playerIndex)
    {
        var list = PlayersOf(blockerSide);
        if (playerIndex >= 0 && playerIndex < list.Count)
            list[playerIndex].AddMorale(Stamina.MoraleBlockBoost);
    }

    private void CheckWinner()
    {
        if (ScoreA >= Rules.PointsToWin && ScoreA - ScoreB >= Rules.MinLead)
            Winner = CourtSide.TeamA;
        else if (ScoreB >= Rules.PointsToWin && ScoreB - ScoreA >= Rules.MinLead)
            Winner = CourtSide.TeamB;
    }
}
