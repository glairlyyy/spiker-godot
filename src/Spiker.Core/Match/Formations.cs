using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Normalized court ratios (0..1 of HalfWidth / HalfLength) for dynamic 4v4 formations and 2-Front/2-Back rotation slots.
/// </summary>
public sealed record FormationConfig(
    float FrontDepthRatio = 0.22f,
    float BackDepthRatio = 0.66f,
    float FrontSlotWidthRatio = 0.48f,
    float BackSlotWidthRatio = 0.56f,
    float SetterZoneXRatio = 0.18f,
    float SetterZoneDepthRatio = 0.145f,
    float MiddleOffsetXRatio = 0.14f,
    float AttackWingWidthRatio = 0.78f,
    float AttackTakeoffDepthRatio = 0.11f,
    float WingTakeoffExtraDepthRatio = 0.025f,
    float PipeTakeoffBehindLineMarginRatio = 0.06f,
    float QuickAZoneOffsetRatio = 0.16f,
    float QuickBZoneOffsetRatio = 0.42f,
    float QuickCZoneOffsetRatio = 0.24f,
    float SlideStartOffsetRatio = 0.08f,
    float SlideApexOffsetRatio = 0.34f,
    float SlideFinishWidthRatio = 0.72f,
    float ApproachStartExtraDepthRatio = 0.16f
)
{
    public static readonly FormationConfig Default = new();
}

/// <summary>
/// Dynamically computes court positions for any 4v4 TeamDef using 2-Front/2-Back rotation slots
/// and normalized FormationConfig ratios (zero hardcoded meter literals or roster indices).
/// </summary>
public static class Formations
{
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
    /// Base 2-Front / 2-Back positions for all 4 players based on current <paramref name="rotationStep"/> (0..3).
    /// Slot 0 = Front-Left, Slot 1 = Front-Right, Slot 2 = Back-Right (Server), Slot 3 = Back-Left.
    /// </summary>
    public static Vec3[] GetBasePositions(TeamDef team, CourtSpec court, int rotationStep = 0, FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)team.Side; // -1 for TeamA, +1 for TeamB
        float hw = court.HalfWidth;
        float hl = court.HalfLength;

        var result = new Vec3[team.Roster.Count];
        for (int i = 0; i < team.Roster.Count; i++)
        {
            int slot = ((i + rotationStep) % 4 + 4) % 4;
            result[i] = slot switch
            {
                0 => new Vec3(s * hw * cfg.FrontSlotWidthRatio, 0f, s * hl * cfg.FrontDepthRatio),   // Front-Left
                1 => new Vec3(s * -hw * cfg.FrontSlotWidthRatio, 0f, s * hl * cfg.FrontDepthRatio),  // Front-Right
                2 => new Vec3(s * -hw * cfg.BackSlotWidthRatio, 0f, s * hl * cfg.BackDepthRatio),    // Back-Right (Server)
                _ => new Vec3(s * hw * cfg.BackSlotWidthRatio, 0f, s * hl * cfg.BackDepthRatio)      // Back-Left
            };
        }
        return result;
    }

    public static Vec3 SetterTargetZone(CourtSide side, CourtSpec court, FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)side;
        return new Vec3(s * -court.HalfWidth * cfg.SetterZoneXRatio, 0f, s * court.HalfLength * cfg.SetterZoneDepthRatio);
    }

    /// <summary>
    /// Legal FIVB serving position strictly behind the endline on the server's Back-Right side.
    /// </summary>
    public static Vec3 ServeSpot(CourtSide side, CourtSpec court, FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)side;
        float x = s * -court.HalfWidth * (cfg.BackSlotWidthRatio * 0.65f);
        float z = s * (court.HalfLength + court.BallRadius * 4.5f);
        return new Vec3(x, 0f, z);
    }

    /// <summary>
    /// Dynamic attack takeoff spot: Front-Row attacks near the net; Back-Row attacks behind the 3m Attack Line (Pipe!).
    /// </summary>
    public static Vec3 AttackSpot(
        TeamDef team,
        int playerIndex,
        CourtSpec court,
        bool isFrontRow = true,
        FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)team.Side;
        float hw = court.HalfWidth;
        float hl = court.HalfLength;
        var role = team.Roster[playerIndex].Role;
        int ord = RoleOrdinal(team, playerIndex);

        if (!isFrontRow)
        {
            // Legal FIVB Back-Row Pipe takeoff strictly behind the 3m Attack Line
            float pipeZ = s * (court.AttackLineDistance + hl * cfg.PipeTakeoffBehindLineMarginRatio);
            float pipeX = role == Role.MiddleBlocker ? 0f : (ord == 0 ? 1f : -1f) * s * hw * 0.25f;
            return new Vec3(pipeX, 0f, pipeZ);
        }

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

    /// <summary>
    /// Computes setter-relative Quick A (tight front), B (gap front), or C (behind setter) takeoff spot.
    /// </summary>
    public static Vec3 QuickZoneSpot(
        CourtSide side,
        QuickZone zone,
        Vec3 setterPos,
        CourtSpec court,
        FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)side;
        float hw = court.HalfWidth;
        float hl = court.HalfLength;

        // Setter faces toward the left-front wing (+s in X); behind setter is toward the right antenna (-s in X).
        float rawX = zone switch
        {
            QuickZone.A => setterPos.X + s * hw * cfg.QuickAZoneOffsetRatio,
            QuickZone.B => setterPos.X + s * hw * cfg.QuickBZoneOffsetRatio,
            QuickZone.C => setterPos.X - s * hw * cfg.QuickCZoneOffsetRatio,
            _ => setterPos.X + s * hw * cfg.QuickAZoneOffsetRatio
        };

        float clampedX = System.Math.Clamp(rawX, -hw * 0.84f, hw * 0.84f);
        float z = s * hl * cfg.AttackTakeoffDepthRatio;
        return new Vec3(clampedX, 0f, z);
    }

    /// <summary>
    /// Computes a 3-waypoint curved Slide approach path for a front-row Middle Blocker running behind the setter
    /// toward the opposite right-side antenna.
    /// </summary>
    public static IReadOnlyList<Vec3> SlideWaypoints(
        CourtSide side,
        Vec3 setterPos,
        CourtSpec court,
        FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)side;
        float hw = court.HalfWidth;
        float hl = court.HalfLength;

        float startX = System.Math.Clamp(setterPos.X + s * hw * cfg.SlideStartOffsetRatio, -hw * 0.84f, hw * 0.84f);
        float midX = System.Math.Clamp(setterPos.X - s * hw * cfg.SlideApexOffsetRatio, -hw * 0.84f, hw * 0.84f);
        float endX = System.Math.Clamp(-s * hw * cfg.SlideFinishWidthRatio, -hw * 0.86f, hw * 0.86f);

        float startZ = s * hl * (cfg.AttackTakeoffDepthRatio + cfg.ApproachStartExtraDepthRatio);
        float midZ = s * hl * (cfg.AttackTakeoffDepthRatio + cfg.ApproachStartExtraDepthRatio * 0.48f);
        float endZ = s * hl * cfg.AttackTakeoffDepthRatio;

        return new[]
        {
            new Vec3(startX, 0f, startZ),
            new Vec3(midX, 0f, midZ),
            new Vec3(endX, 0f, endZ)
        };
    }

    /// <summary>
    /// Steps back from a takeoff spot along court depth so attackers run a real synchronized approach during Setting.
    /// </summary>
    public static Vec3 ApproachStartSpot(
        Vec3 takeoffSpot,
        CourtSide side,
        CourtSpec court,
        FormationConfig? config = null)
    {
        var cfg = config ?? FormationConfig.Default;
        float s = (int)side;
        float stepBackZ = takeoffSpot.Z + s * court.HalfLength * cfg.ApproachStartExtraDepthRatio;
        float clampedZ = s < 0f
            ? System.Math.Clamp(stepBackZ, -court.HalfLength * 0.92f, -court.HalfLength * 0.14f)
            : System.Math.Clamp(stepBackZ, court.HalfLength * 0.14f, court.HalfLength * 0.92f);
        return new Vec3(takeoffSpot.X, 0f, clampedZ);
    }

    /// <summary>
    /// Computes a wide-arc approach start spot for wing attackers, flaring outside the sideline
    /// (scaled by WideArcApproachWidthRatio) so they build full kinetic runway speed on a diagonal sprint in.
    /// Center/Pipe approaches retain their natural court-lane runway.
    /// </summary>
    public static Vec3 WideArcApproachStartSpot(
        Vec3 takeoffSpot,
        CourtSide side,
        CourtSpec court,
        float wideWidthRatio,
        FormationConfig? config = null)
    {
        var baseStart = ApproachStartSpot(takeoffSpot, side, court, config);
        if (MathF.Abs(takeoffSpot.X) >= court.HalfWidth * 0.45f)
        {
            float wingSign = takeoffSpot.X >= 0f ? 1f : -1f;
            float flareX = wingSign * court.HalfWidth * System.Math.Clamp(wideWidthRatio, 1.02f, 1.32f);
            return new Vec3(flareX, 0f, baseStart.Z);
        }

        return baseStart;
    }
}
