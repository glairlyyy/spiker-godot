using Spiker.Core.Math;

namespace Spiker.Core.Court;

/// <summary>
/// Court side along the Z axis. Team A plays on Z &lt; 0, Team B plays on Z &gt; 0.
/// </summary>
public enum CourtSide
{
    TeamA = -1,
    TeamB = 1
}

/// <summary>
/// Physical dimensions of the 4v4 volleyball court (meters, Y-up).
/// X = width (-HalfWidth..+HalfWidth), Y = height (0 = floor), Z = length (-HalfLength..+HalfLength, 0 = net).
/// </summary>
public sealed record CourtSpec(
    float Width = 8.0f,
    float Length = 16.0f,
    float NetHeight = 2.35f,
    float NetBandHeight = 0.90f,
    float AttackLineDistance = 2.67f,
    float AntennaHeightAboveNet = 0.80f,
    float BallRadius = 0.105f,
    float Gravity = 9.81f
)
{
    public static readonly CourtSpec Default4v4 = new();

    public float HalfWidth => Width * 0.5f;
    public float HalfLength => Length * 0.5f;
    public float NetBottomY => NetHeight - NetBandHeight;

    /// <summary>
    /// FIVB rule: a ball touching any part of the boundary line is IN.
    /// We include BallRadius tolerance for line contact.
    /// </summary>
    public bool IsInBounds(Vec3 point)
    {
        float margin = BallRadius;
        return MathF.Abs(point.X) <= HalfWidth + margin
            && MathF.Abs(point.Z) <= HalfLength + margin;
    }

    /// <summary>
    /// Returns which side of the net the point lies on (Z &lt; 0 = TeamA, Z &gt;= 0 = TeamB).
    /// </summary>
    public CourtSide SideOf(Vec3 point) => point.Z < 0f ? CourtSide.TeamA : CourtSide.TeamB;

    /// <summary>
    /// Checks whether a ball crossing the net plane (Z = 0) passes cleanly between the two antennas.
    /// </summary>
    public bool IsBetweenAntennas(float xAtNet) => MathF.Abs(xAtNet) < HalfWidth - BallRadius * 0.5f;

    /// <summary>
    /// Returns the Z coordinate of the attack line for the given side.
    /// </summary>
    public float AttackLineZ(CourtSide side) => (int)side * AttackLineDistance;

    /// <summary>
    /// Returns the Z coordinate of the endline for the given side.
    /// </summary>
    public float EndLineZ(CourtSide side) => (int)side * HalfLength;
}
