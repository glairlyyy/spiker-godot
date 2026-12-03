using Spiker.Core.Court;

namespace Spiker.Core.Players;

/// <summary>
/// Anthropometric frame archetype affecting shoulder/hip visual width and rig proportions.
/// </summary>
public enum BodyBuild
{
    Slim,
    Athletic,
    Power
}

/// <summary>
/// Basic stylized anime hair silhouettes for procedural/generic players.
/// </summary>
public enum HairStyle
{
    ShortSpiky,
    Messy,
    Bob,
    Ponytail,
    Swept
}

/// <summary>
/// Real-world physical anthropometry for a player (geometry-pure: never penalizes Body Stats).
/// </summary>
public readonly record struct BodyProfile(
    float HeightMeters = 1.80f,
    float WingspanRatio = 1.00f,
    BodyBuild Build = BodyBuild.Athletic,
    bool IsRightHanded = true)
{
    public static readonly BodyProfile Default = new();

    public BodyProfile Clamped() => new(
        HeightMeters: System.Math.Clamp(HeightMeters, 1.55f, 2.15f),
        WingspanRatio: System.Math.Clamp(WingspanRatio, 0.92f, 1.12f),
        Build: Build,
        IsRightHanded: IsRightHanded);
}

/// <summary>
/// Visual appearance metadata for procedural cel-shaded rigs or external .vrm/.glb models.
/// </summary>
public readonly record struct AppearanceProfile(
    HairStyle HairStyle = HairStyle.ShortSpiky,
    string HairColorHex = "#242736",
    string SkinToneHex = "#F2D9C2",
    int JerseyNumber = 1,
    string ModelPath = "")
{
    public static readonly AppearanceProfile Default = new();
}

/// <summary>
/// A single player on a 4v4 roster.
/// </summary>
public sealed record PlayerDef(
    string Id,
    string Name,
    Role Role,
    PlayerStats Stats,
    PlayerHabits Habits = default,
    BodyProfile? Body = null,
    AppearanceProfile? Appearance = null)
{
    public BodyProfile EffectiveBody => (Body ?? BodyProfile.Default).Clamped();
    public AppearanceProfile EffectiveAppearance => Appearance ?? AppearanceProfile.Default;
}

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
/// Ready-to-play test teams (Medium ~60, High ~86) supporting all 3 Flex compositions with corresponding PlayerHabits.
/// </summary>
public static class TeamPresets
{
    public static TeamDef CreateMedium(CourtSide side, TeamComp comp = TeamComp.Balanced, string? name = null) =>
        BuildTeam(name ?? $"MED ({comp})", side, comp, baseStat: 60f, PlayerHabits.Medium);

    public static TeamDef CreateHigh(CourtSide side, TeamComp comp = TeamComp.Balanced, string? name = null) =>
        BuildTeam(name ?? $"HIGH ({comp})", side, comp, baseStat: 86f, PlayerHabits.High);

    private static TeamDef BuildTeam(string name, CourtSide side, TeamComp comp, float baseStat, PlayerHabits habits)
    {
        string prefix = side == CourtSide.TeamA ? "A" : "B";

        // Place duplicate roles at opposite rotation slots (0 and 2) so they NEVER occupy Front Row together
        var roster = comp switch
        {
            TeamComp.TwinTowers => new List<PlayerDef>
            {
                MakePlayer($"{prefix}_MB1", "MB1", Role.MiddleBlocker, baseStat, habits, slotOrdinal: 0),
                MakePlayer($"{prefix}_S1", "S1", Role.Setter, baseStat, habits, slotOrdinal: 1),
                MakePlayer($"{prefix}_MB2", "MB2", Role.MiddleBlocker, baseStat, habits, slotOrdinal: 2),
                MakePlayer($"{prefix}_WS1", "WS1", Role.WingSpiker, baseStat, habits, slotOrdinal: 3)
            },
            TeamComp.TwinSetter => new List<PlayerDef>
            {
                MakePlayer($"{prefix}_S1", "S1", Role.Setter, baseStat, habits, slotOrdinal: 0),
                MakePlayer($"{prefix}_MB1", "MB1", Role.MiddleBlocker, baseStat, habits, slotOrdinal: 1),
                MakePlayer($"{prefix}_S2", "S2", Role.Setter, baseStat, habits, slotOrdinal: 2),
                MakePlayer($"{prefix}_WS1", "WS1", Role.WingSpiker, baseStat, habits, slotOrdinal: 3)
            },
            _ => new List<PlayerDef>
            {
                MakePlayer($"{prefix}_WS1", "WS1", Role.WingSpiker, baseStat, habits, slotOrdinal: 0),
                MakePlayer($"{prefix}_S1", "S1", Role.Setter, baseStat, habits, slotOrdinal: 1),
                MakePlayer($"{prefix}_WS2", "WS2", Role.WingSpiker, baseStat, habits, slotOrdinal: 2),
                MakePlayer($"{prefix}_MB1", "MB1", Role.MiddleBlocker, baseStat, habits, slotOrdinal: 3)
            }
        };

        return new TeamDef(name, side, roster);
    }

    private static PlayerDef MakePlayer(string id, string label, Role role, float b, PlayerHabits habits, int slotOrdinal)
    {
        PlayerStats stats = role switch
        {
            Role.Setter => new PlayerStats(
                Strength: b - 6, Agility: b + 6, Endurance: b + 2, Flexibility: b + 6, Wit: b + 8),
            Role.MiddleBlocker => new PlayerStats(
                Strength: b + 7, Agility: b - 2, Endurance: b + 3, Flexibility: b + 2, Wit: b + 2),
            _ => new PlayerStats(
                Strength: b + 8, Agility: b + 4, Endurance: b, Flexibility: b + 4, Wit: b)
        };

        BodyProfile body = (role, slotOrdinal) switch
        {
            (Role.MiddleBlocker, 0) => new BodyProfile(HeightMeters: 2.01f, WingspanRatio: 1.05f, Build: BodyBuild.Power, IsRightHanded: true),
            (Role.MiddleBlocker, _) => new BodyProfile(HeightMeters: 1.95f, WingspanRatio: 1.03f, Build: BodyBuild.Athletic, IsRightHanded: true),
            (Role.Setter, 0) => new BodyProfile(HeightMeters: 1.82f, WingspanRatio: 1.00f, Build: BodyBuild.Slim, IsRightHanded: true),
            (Role.Setter, _) => new BodyProfile(HeightMeters: 1.74f, WingspanRatio: 0.99f, Build: BodyBuild.Slim, IsRightHanded: false),
            (Role.WingSpiker, 2) => new BodyProfile(HeightMeters: 1.68f, WingspanRatio: 1.02f, Build: BodyBuild.Slim, IsRightHanded: false),
            _ => new BodyProfile(HeightMeters: 1.88f, WingspanRatio: 1.02f, Build: BodyBuild.Power, IsRightHanded: true)
        };

        AppearanceProfile appearance = (role, slotOrdinal) switch
        {
            (Role.MiddleBlocker, 0) => new AppearanceProfile(HairStyle.ShortSpiky, "#1C1E26", "#EBC8AE", JerseyNumber: 11),
            (Role.MiddleBlocker, _) => new AppearanceProfile(HairStyle.Swept, "#4A3728", "#F1D4BC", JerseyNumber: 7),
            (Role.Setter, 0) => new AppearanceProfile(HairStyle.Bob, "#1E2A45", "#F5DEC9", JerseyNumber: 9),
            (Role.Setter, _) => new AppearanceProfile(HairStyle.Ponytail, "#3B283C", "#F3D9C3", JerseyNumber: 2),
            (Role.WingSpiker, 2) => new AppearanceProfile(HairStyle.Messy, "#D96B27", "#F4D9C1", JerseyNumber: 10),
            _ => new AppearanceProfile(HairStyle.ShortSpiky, "#272A35", "#E8C3A7", JerseyNumber: 4)
        };

        return new PlayerDef(id, label, role, stats.Clamped(), habits, body, appearance);
    }
}
