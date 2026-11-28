namespace Spiker.Core.Players;

/// <summary>
/// Trained proficiency (0.0..1.0) in real volleyball techniques.
/// Techniques are NOT skill buttons — Habits govern how willingly AI attempts them and how tight their Error Cone is.
/// </summary>
public readonly record struct PlayerHabits(
    float Quick = 0.15f,
    float Pipe = 0.15f,
    float JumpServe = 0.15f,
    float Tip = 0.20f,
    float Tool = 0.15f
)
{
    public static readonly PlayerHabits Raw = new(0.10f, 0.10f, 0.10f, 0.15f, 0.10f);
    public static readonly PlayerHabits Medium = new(0.22f, 0.25f, 0.30f, 0.35f, 0.25f);
    public static readonly PlayerHabits High = new(0.82f, 0.80f, 0.85f, 0.78f, 0.75f);

    /// <summary>
    /// Converts a 0..1 technique habit into an Error Cone multiplier:
    /// Raw (0.0) -> 1.35x wider cone; Mastered (1.0) -> 0.85x tighter cone.
    /// </summary>
    public static float ErrorConeMultiplier(float proficiency)
    {
        float p = System.Math.Clamp(proficiency, 0f, 1f);
        return 1.35f - 0.50f * p;
    }
}
