using Spiker.Core.Court;

namespace Spiker.Core.Players;

/// <summary>
/// A single player on a 4v4 roster.
/// </summary>
public sealed record PlayerDef(
    string Id,
    string Name,
    Role Role,
    PlayerStats Stats
);

/// <summary>
/// 4v4 team composition archetype determined by the 4th Flex slot (S, MB, or WS).
/// </summary>
public enum TeamComp
{
    Balanced,    // S + MB + 2 WS
    TwinTowers,  // S + 2 MB + WS
    TwinSetter   // 2 S + MB + WS
}

/// <summary>
/// A 4-player team (3 core roles: S, MB, WS + 1 Flex role).
/// </summary>
public sealed class TeamDef
{
    public string Name { get; }
    public CourtSide Side { get; }
    public IReadOnlyList<PlayerDef> Roster { get; }
    public TeamComp Comp { get; }

    public TeamDef(string name, CourtSide side, IReadOnlyList<PlayerDef> roster)
    {
        if (roster.Count != 4)
            throw new ArgumentException("A 4v4 team must have exactly 4 players.", nameof(roster));

        int setters = roster.Count(p => p.Role == Role.Setter);
        int middles = roster.Count(p => p.Role == Role.MiddleBlocker);
        int wings = roster.Count(p => p.Role == Role.WingSpiker);

        if (setters < 1 || middles < 1 || wings < 1)
            throw new ArgumentException("A 4v4 team must include at least 1 Setter, 1 MiddleBlocker, and 1 WingSpiker.", nameof(roster));

        Name = name;
        Side = side;
        Roster = roster;
        Comp = setters == 2 ? TeamComp.TwinSetter
             : middles == 2 ? TeamComp.TwinTowers
             : TeamComp.Balanced;
    }
}

/// <summary>
/// Ready-to-play M2 test teams (Medium ~62, High ~88) supporting all 3 Flex compositions.
/// </summary>
public static class TeamPresets
{
    public static TeamDef CreateMedium(CourtSide side, TeamComp comp = TeamComp.Balanced, string? name = null) =>
        BuildTeam(name ?? $"MED ({comp})", side, comp, baseStat: 60f);

    public static TeamDef CreateHigh(CourtSide side, TeamComp comp = TeamComp.Balanced, string? name = null) =>
        BuildTeam(name ?? $"HIGH ({comp})", side, comp, baseStat: 86f);

    private static TeamDef BuildTeam(string name, CourtSide side, TeamComp comp, float baseStat)
    {
        string prefix = side == CourtSide.TeamA ? "A" : "B";

        // Place duplicate roles at opposite rotation slots (0 and 2) so they NEVER occupy Front Row together:
        // Balanced:   [WS1, S1,  WS2, MB1] -> always 1 WS in Front Row
        // TwinTowers: [MB1, S1,  MB2, WS1] -> always 1 MB in Front Row
        // TwinSetter: [S1,  MB1, S2,  WS1] -> always 1 S in Back Row (sets) & 1 S in Front Row (attack/dump)
        var roster = comp switch
        {
            TeamComp.TwinTowers => new List<PlayerDef>
            {
                MakePlayer($"{prefix}_MB1", "MB1", Role.MiddleBlocker, baseStat),
                MakePlayer($"{prefix}_S1", "S1", Role.Setter, baseStat),
                MakePlayer($"{prefix}_MB2", "MB2", Role.MiddleBlocker, baseStat),
                MakePlayer($"{prefix}_WS1", "WS1", Role.WingSpiker, baseStat)
            },
            TeamComp.TwinSetter => new List<PlayerDef>
            {
                MakePlayer($"{prefix}_S1", "S1", Role.Setter, baseStat),
                MakePlayer($"{prefix}_MB1", "MB1", Role.MiddleBlocker, baseStat),
                MakePlayer($"{prefix}_S2", "S2", Role.Setter, baseStat),
                MakePlayer($"{prefix}_WS1", "WS1", Role.WingSpiker, baseStat)
            },
            _ => new List<PlayerDef>
            {
                MakePlayer($"{prefix}_WS1", "WS1", Role.WingSpiker, baseStat),
                MakePlayer($"{prefix}_S1", "S1", Role.Setter, baseStat),
                MakePlayer($"{prefix}_WS2", "WS2", Role.WingSpiker, baseStat),
                MakePlayer($"{prefix}_MB1", "MB1", Role.MiddleBlocker, baseStat)
            }
        };

        return new TeamDef(name, side, roster);
    }

    private static PlayerDef MakePlayer(string id, string label, Role role, float b)
    {
        // Role biases on top of the 5 Body Stats (clamped 25–99)
        PlayerStats stats = role switch
        {
            Role.Setter => new PlayerStats(
                Strength: b - 6, Agility: b + 6, Endurance: b + 2, Flexibility: b + 6, Wit: b + 8),
            Role.MiddleBlocker => new PlayerStats(
                Strength: b + 7, Agility: b - 2, Endurance: b + 3, Flexibility: b + 2, Wit: b + 2),
            _ => new PlayerStats(
                Strength: b + 8, Agility: b + 4, Endurance: b, Flexibility: b + 4, Wit: b)
        };
        return new PlayerDef(id, label, role, stats.Clamped());
    }
}
