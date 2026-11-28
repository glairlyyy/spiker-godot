using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Computes court home positions (meters) for any 4v4 TeamComp on either side of the net.
/// TeamA plays on Z &lt; 0, TeamB plays on Z &gt; 0.
/// </summary>
public static class Formations
{
    /// <summary>
    /// Base defensive/receive positions for the 4 players in roster order.
    /// </summary>
    public static Vec3[] GetBasePositions(TeamDef team, CourtSpec court)
    {
        float s = (int)team.Side; // -1 for TeamA, +1 for TeamB
        float frontZ = s * 1.85f;
        float midZ = s * 4.20f;
        float backZ = s * 5.60f;
        float wingX = court.HalfWidth * 0.62f; // ~2.48m

        return team.Comp switch
        {
            // S (front-right), MB (front-center), WS1 (left-mid), WS2 (right-back)
            TeamComp.Balanced => new[]
            {
                new Vec3(s * -1.4f, 0f, frontZ),
                new Vec3(0f, 0f, frontZ + s * 0.4f),
                new Vec3(s * wingX, 0f, midZ),
                new Vec3(s * -wingX * 0.65f, 0f, backZ)
            },
            // S (front-right), MB1 (front-left), WS1 (back-center), MB2 (front-right-center)
            TeamComp.TwinTowers => new[]
            {
                new Vec3(s * -1.8f, 0f, midZ * 0.75f),
                new Vec3(s * 1.1f, 0f, frontZ),
                new Vec3(0f, 0f, backZ),
                new Vec3(s * -1.1f, 0f, frontZ)
            },
            // S1 (front-right), MB (front-center), WS1 (left-mid), S2 (back-left)
            TeamComp.TwinSetter => new[]
            {
                new Vec3(s * -1.5f, 0f, frontZ),
                new Vec3(0f, 0f, frontZ + s * 0.3f),
                new Vec3(s * wingX, 0f, midZ),
                new Vec3(s * 1.4f, 0f, backZ)
            },
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    /// <summary>
    /// Ideal Setter target zone near the net for an In-System pass.
    /// </summary>
    public static Vec3 SetterTargetZone(CourtSide side)
    {
        float s = (int)side;
        return new Vec3(s * -0.7f, 0f, s * 1.15f);
    }

    /// <summary>
    /// Attack approach / takeoff spot near the net for a given role &amp; roster index.
    /// </summary>
    public static Vec3 AttackSpot(TeamDef team, int playerIndex, CourtSpec court)
    {
        float s = (int)team.Side;
        var p = team.Roster[playerIndex];
        float netOffset = s * 0.85f;

        if (p.Role == Role.MiddleBlocker)
        {
            float x = playerIndex == 1 ? s * 0.45f : s * -0.75f;
            return new Vec3(x, 0f, netOffset);
        }

        if (p.Role == Role.WingSpiker)
        {
            // Left wing vs Right wing
            float x = playerIndex == 2 ? s * (court.HalfWidth - 0.85f) : s * -(court.HalfWidth - 0.85f);
            return new Vec3(x, 0f, netOffset + s * 0.2f);
        }

        // Setter emergency attack / dump
        return new Vec3(s * -1.2f, 0f, netOffset);
    }
}
