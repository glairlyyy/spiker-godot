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
    public float StaminaRecoveryScale { get; }
    public float StaminaDrainScale { get; }

    public float StaminaRatio => MaxStamina > 0f ? System.Math.Clamp(CurrentStamina / MaxStamina, 0f, 1f) : 1f;

    public PlayerMatchState(PlayerDef def, StatScalingConfig? scaling = null)
    {
        Def = def;
        MaxStamina = def.Stats.MaxStamina;
        CurrentStamina = MaxStamina;
        Morale = def.Stats.Morale;
        var profile = def.Stats.ToPhysicalProfile(scaling);
        StaminaRecoveryScale = profile.StaminaRecoveryScale;
        StaminaDrainScale = profile.StaminaDrainScale;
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

    public void DrainActionStamina(float baseCost) => DrainStamina(baseCost * StaminaDrainScale);

    public void RecoverStamina(float amount)
    {
        CurrentStamina = System.Math.Clamp(CurrentStamina + amount, 0f, MaxStamina);
    }

    public void RecoverRallyStamina(float baseRecovery) => RecoverStamina(baseRecovery * StaminaRecoveryScale);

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
    public StatScalingConfig Scaling { get; }
    public int ScoreA { get; private set; }
    public int ScoreB { get; private set; }
    public int RotationA { get; private set; }
    public int RotationB { get; private set; }
    public CourtSide ServingSide { get; private set; }
    public CourtSide? Winner { get; private set; }

    public IReadOnlyList<PlayerMatchState> PlayersA { get; }
    public IReadOnlyList<PlayerMatchState> PlayersB { get; }

    public MatchState(
        TeamDef teamA,
        TeamDef teamB,
        CourtSide initialServer = CourtSide.TeamA,
        MatchRulesConfig? rules = null,
        StaminaTuning? stamina = null,
        StatScalingConfig? scaling = null)
    {
        Rules = rules ?? MatchRulesConfig.Default;
        Stamina = stamina ?? StaminaTuning.Default;
        Scaling = scaling ?? StatScalingConfig.Default;
        ServingSide = initialServer;
        PlayersA = teamA.Roster.Select(p => new PlayerMatchState(p, Scaling)).ToList();
        PlayersB = teamB.Roster.Select(p => new PlayerMatchState(p, Scaling)).ToList();
    }

    public IReadOnlyList<PlayerMatchState> PlayersOf(CourtSide side) =>
        side == CourtSide.TeamA ? PlayersA : PlayersB;

    public int RotationOf(CourtSide side) => side == CourtSide.TeamA ? RotationA : RotationB;

    /// <summary>
    /// Returns the 0..3 rotation slot for <paramref name="rosterIndex"/>:
    /// 0 = Front-Left, 1 = Front-Right, 2 = Back-Right (Server), 3 = Back-Left.
    /// </summary>
    public int SlotOf(CourtSide side, int rosterIndex)
    {
        int rot = RotationOf(side);
        return ((rosterIndex + rot) % 4 + 4) % 4;
    }

    /// <summary>
    /// Slots 0 and 1 are Front Row (eligible to block and spike at the net).
    /// Slots 2 and 3 are Back Row (cannot block; must jump behind the 3m line to Pipe).
    /// </summary>
    public bool IsFrontRow(CourtSide side, int rosterIndex) => SlotOf(side, rosterIndex) < 2;

    /// <summary>
    /// Returns the roster index currently in Slot 2 (Back-Right serving position).
    /// </summary>
    public int CurrentServerIndex(CourtSide side)
    {
        for (int i = 0; i < 4; i++)
        {
            if (SlotOf(side, i) == 2)
                return i;
        }
        return 0;
    }

    public void RecordPoint(CourtSide pointWinner)
    {
        if (Winner.HasValue) return;

        bool isSideOut = pointWinner != ServingSide;
        if (pointWinner == CourtSide.TeamA) ScoreA++;
        else ScoreB++;

        // FIVB rule: team rotates clockwise by 1 slot ONLY when winning the serve back (Side-out).
        if (isSideOut)
        {
            if (pointWinner == CourtSide.TeamA) RotationA = (RotationA + 1) % 4;
            else RotationB = (RotationB + 1) % 4;
        }

        ServingSide = pointWinner;

        foreach (var p in PlayersA)
        {
            p.AddMorale(pointWinner == CourtSide.TeamA ? Stamina.MoralePointWin : Stamina.MoralePointLoss);
            p.RecoverRallyStamina(Stamina.RallyRecovery);
        }
        foreach (var p in PlayersB)
        {
            p.AddMorale(pointWinner == CourtSide.TeamB ? Stamina.MoralePointWin : Stamina.MoralePointLoss);
            p.RecoverRallyStamina(Stamina.RallyRecovery);
        }

        CheckWinner();
    }

    /// <summary>
    /// FIVB scoring rule:
    /// - If the ball lands IN on <paramref name="landedSide"/>, the opposite side wins.
    /// - If the ball lands OUT, the side that did NOT touch it last (<paramref name="lastTouchSide"/>) wins.
    /// Correctly handles shanked passes, out serves, and Block-Out (Tool) deflections.
    /// </summary>
    public static CourtSide DeterminePointWinner(bool isInBounds, CourtSide landedSide, CourtSide lastTouchSide)
    {
        if (isInBounds)
            return landedSide == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;

        return lastTouchSide == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;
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
