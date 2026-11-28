namespace Spiker.Core.Players;

public enum Role
{
    Setter,
    MiddleBlocker,
    WingSpiker
}

/// <summary>
/// Core RPG stats matching Spite &amp; Spike (25–99 scale, stamina 0–100, wit 0.5–1.5 or 25–99 normalized).
/// </summary>
public readonly record struct PlayerStats(
    float Power,
    float Def,
    float Speed,
    float Jump,
    float Wit,
    float Stamina = 100f
)
{
    public const float MinStat = 25f;
    public const float MaxStat = 99f;

    public static float ClampStat(float value) => System.Math.Clamp(value, MinStat, MaxStat);

    public PlayerStats Clamped() => new(
        ClampStat(Power),
        ClampStat(Def),
        ClampStat(Speed),
        ClampStat(Jump),
        ClampStat(Wit),
        System.Math.Clamp(Stamina, 0f, 100f)
    );

    /// <summary>
    /// Converts RPG stats + current stamina into real physical capabilities (meters, m/s, degrees, seconds).
    /// </summary>
    public PhysicalProfile ToPhysicalProfile()
    {
        var s = Clamped();

        // Fatigue factor: full performance above 40 stamina, scales smoothly down to 0.78 at 0 stamina.
        float staminaRatio = System.Math.Clamp(s.Stamina / 40f, 0f, 1f);
        float fatigueScale = 0.78f + 0.22f * staminaRatio;
        float fatigueErrorMult = 1.0f + 0.65f * (1f - staminaRatio);

        static float Norm(float v) => (v - MinStat) / (MaxStat - MinStat);

        float speedN = Norm(s.Speed);
        float jumpN = Norm(s.Jump);
        float powerN = Norm(s.Power);
        float defN = Norm(s.Def);
        float witN = Norm(s.Wit);

        // Standing reach ~2.15m; jump adds 0.50m (stat 25) up to 1.15m (stat 99) -> max contact 2.65m..3.30m
        float maxRunSpeed = (4.2f + 2.6f * speedN) * fatigueScale;          // 4.2..6.8 m/s
        float acceleration = (14.0f + 10.0f * speedN) * fatigueScale;       // 14..24 m/s^2
        float jumpHeight = (0.50f + 0.65f * jumpN) * fatigueScale;          // 0.50..1.15 m
        float standingReach = 2.15f;
        float maxSpikeSpeed = (15.0f + 13.0f * powerN) * fatigueScale;      // 15..28 m/s (~54..100 km/h)
        float maxServeSpeed = (13.0f + 11.0f * powerN) * fatigueScale;      // 13..24 m/s
        float errorConeDeg = (11.0f - 8.5f * defN) * fatigueErrorMult;      // 2.5 deg (elite) .. 11 deg (raw)
        float diveReach = (1.10f + 0.85f * defN) * fatigueScale;            // 1.10..1.95 m
        float blockStiffness = 0.45f + 0.50f * defN;                        // 0.45..0.95 restitution/hold
        float reactionDelaySec = 0.32f - 0.22f * witN;                      // 0.10s (genius) .. 0.32s (slow)

        return new PhysicalProfile(
            MaxRunSpeed: maxRunSpeed,
            Acceleration: acceleration,
            JumpHeight: jumpHeight,
            StandingReach: standingReach,
            MaxSpikeSpeed: maxSpikeSpeed,
            MaxServeSpeed: maxServeSpeed,
            ErrorConeDeg: errorConeDeg,
            DiveReach: diveReach,
            BlockStiffness: blockStiffness,
            ReactionDelaySec: reactionDelaySec
        );
    }
}

/// <summary>
/// Derived real-world physical metrics used by the 3D match simulation.
/// </summary>
public readonly record struct PhysicalProfile(
    float MaxRunSpeed,
    float Acceleration,
    float JumpHeight,
    float StandingReach,
    float MaxSpikeSpeed,
    float MaxServeSpeed,
    float ErrorConeDeg,
    float DiveReach,
    float BlockStiffness,
    float ReactionDelaySec
)
{
    public float MaxReachHeight => StandingReach + JumpHeight;

    /// <summary>
    /// Initial vertical velocity (m/s) required to reach JumpHeight under gravity.
    /// </summary>
    public float JumpVelocity(float gravity = 9.81f) => MathF.Sqrt(2f * gravity * JumpHeight);
}
