using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Normalized court ratios (0..1 of HalfWidth / HalfLength) for dynamic, resolution-independent 4v4 formations.
/// Resizing CourtSpec automatically scales every player spot without hardcoded meter offsets.
/// </summary>
public sealed record FormationConfig(
    float FrontDepthRatio = 0.23f,
    float MidDepthRatio = 0.52f,
    float BackDepthRatio = 0.70f,
    float WingWidthRatio = 0.62f,
    float SecondaryWingWidthRatio = 0.40f,
    float SetterZoneXRatio = 0.18f,
    float SetterZoneDepthRatio = 0.145f,
    float MiddleOffsetXRatio = 0.14f,
    float TwinMiddleWidthRatio = 0.28f,
    float AttackWingWidthRatio = 0.78f,
    float AttackTakeoffDepthRatio = 0.11f,
    float WingTakeoffExtraDepthRatio = 0.025f,
    float TwinSetterBackXRatio = 0.35f,
    float TwinTowersSetterXRatio = 0.45f,
    float TwinTowersSetterDepthRatio = 0.39f
)
{
    public static readonly FormationConfig Default = new();
}

/// <summary>
/// Dynamically computes court positions for any 4v4 TeamDef (regardless of roster order or court size)
/// using normalized FormationConfig ratios and role ordinals instead of hardcoded indices or meter literals.
/// </summary>
public static class Formations
{
    /// <summary>
    /// Computes the 0-based ordinal of a player among teammates sharing the same Role.
    /// Eliminates hardcoded roster index checks.
    /// </summary>
    public static int RoleOrdinal(TeamDef team, int playerIndex)
    {
        var role = team.Roster[playerIndex].Role;
        int ordinal = 0;
        for (int i = 0; i < playerIndex; i++)
        {
            if (team.Roster[i].Role == role)
                ordinal++;
        }
        return ordinal;
    }

    /// <summary>
    /// Base defensive/receive positions for all 4 players in roster order, scaled dynamically to <paramref name="court"/>.
    /// </summary>
    public static Vec3[] GetBasePositions(TeamDef team, CourtSpec court, FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)team.Side; // -1 for TeamA, +1 for TeamB
        float hw = court.HalfWidth;
        float hl = court.HalfLength;

        var result = new Vec3[team.Roster.Count];
        for (int i = 0; i < team.Roster.Count; i++)
        {
            var role = team.Roster[i].Role;
            int ord = RoleOrdinal(team, i);
            result[i] = ComputeRoleBasePosition(team.Comp, role, ord, s, hw, hl, cfg);
        }
        return result;
    }

    private static Vec3 ComputeRoleBasePosition(
        TeamComp comp,
        Role role,
        int ordinal,
        float sideSign,
        float hw,
        float hl,
        FormationConfig cfg)
    {
        return (comp, role, ordinal) switch
        {
            // Balanced (S + MB + 2 WS)
            (TeamComp.Balanced, Role.Setter, _) =>
                new Vec3(sideSign * -hw * cfg.TwinSetterBackXRatio, 0f, sideSign * hl * cfg.FrontDepthRatio),
            (TeamComp.Balanced, Role.MiddleBlocker, _) =>
                new Vec3(0f, 0f, sideSign * hl * (cfg.FrontDepthRatio + 0.05f)),
            (TeamComp.Balanced, Role.WingSpiker, 0) =>
                new Vec3(sideSign * hw * cfg.WingWidthRatio, 0f, sideSign * hl * cfg.MidDepthRatio),
            (TeamComp.Balanced, Role.WingSpiker, _) =>
                new Vec3(sideSign * -hw * cfg.SecondaryWingWidthRatio, 0f, sideSign * hl * cfg.BackDepthRatio),

            // TwinTowers (S + 2 MB + WS)
            (TeamComp.TwinTowers, Role.Setter, _) =>
                new Vec3(sideSign * -hw * cfg.TwinTowersSetterXRatio, 0f, sideSign * hl * cfg.TwinTowersSetterDepthRatio),
            (TeamComp.TwinTowers, Role.MiddleBlocker, 0) =>
                new Vec3(sideSign * hw * cfg.TwinMiddleWidthRatio, 0f, sideSign * hl * cfg.FrontDepthRatio),
            (TeamComp.TwinTowers, Role.MiddleBlocker, _) =>
                new Vec3(sideSign * -hw * cfg.TwinMiddleWidthRatio, 0f, sideSign * hl * cfg.FrontDepthRatio),
            (TeamComp.TwinTowers, Role.WingSpiker, _) =>
                new Vec3(0f, 0f, sideSign * hl * cfg.BackDepthRatio),

            // TwinSetter (2 S + MB + WS)
            (TeamComp.TwinSetter, Role.Setter, 0) =>
                new Vec3(sideSign * -hw * cfg.TwinSetterBackXRatio, 0f, sideSign * hl * cfg.FrontDepthRatio),
            (TeamComp.TwinSetter, Role.Setter, _) =>
                new Vec3(sideSign * hw * cfg.TwinSetterBackXRatio, 0f, sideSign * hl * cfg.BackDepthRatio),
            (TeamComp.TwinSetter, Role.MiddleBlocker, _) =>
                new Vec3(0f, 0f, sideSign * hl * (cfg.FrontDepthRatio + 0.04f)),
            (TeamComp.TwinSetter, Role.WingSpiker, _) =>
                new Vec3(sideSign * hw * cfg.WingWidthRatio, 0f, sideSign * hl * cfg.MidDepthRatio),

            _ => new Vec3(0f, 0f, sideSign * hl * cfg.MidDepthRatio)
        };
    }

    /// <summary>
    /// Ideal Setter target zone near the net for an In-System pass.
    /// </summary>
    public static Vec3 SetterTargetZone(CourtSide side, CourtSpec court, FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)side;
        return new Vec3(s * -court.HalfWidth * cfg.SetterZoneXRatio, 0f, s * court.HalfLength * cfg.SetterZoneDepthRatio);
    }

    /// <summary>
    /// Dynamic attack takeoff spot near the net resolved by Role and RoleOrdinal (no hardcoded roster indices).
    /// </summary>
    public static Vec3 AttackSpot(TeamDef team, int playerIndex, CourtSpec court, FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)team.Side;
        float hw = court.HalfWidth;
        float hl = court.HalfLength;
        var role = team.Roster[playerIndex].Role;
        int ord = RoleOrdinal(team, playerIndex);

        float baseTakeoffZ = s * hl * cfg.AttackTakeoffDepthRatio;

        return role switch
        {
            Role.MiddleBlocker => new Vec3(
                (ord == 0 ? 1f : -1f) * s * hw * cfg.MiddleOffsetXRatio,
                0f,
                baseTakeoffZ),
            Role.WingSpiker => new Vec3(
                (ord == 0 ? 1f : -1f) * s * hw * cfg.AttackWingWidthRatio,
                0f,
                baseTakeoffZ + s * hl * cfg.WingTakeoffExtraDepthRatio),
            _ => new Vec3(
                s * -hw * (cfg.SetterZoneXRatio * 1.5f),
                0f,
                baseTakeoffZ)
        };
    }
}
