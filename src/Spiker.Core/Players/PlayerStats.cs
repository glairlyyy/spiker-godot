namespace Spiker.Core.Players;

public enum Role
{
    Setter,
    MiddleBlocker,
    WingSpiker
}

/// <summary>
/// Single-layer 5 Body Stats (25–99) + 2 Match Bars (Stamina, Morale).
/// Drives 3D volleyball physics directly without legacy Power/Def/Speed/Jump indirection.
/// </summary>
public readonly record struct PlayerStats(
    float Strength,
    float Agility,
    float Endurance,
    float Flexibility,
    float Wit,
    float StaminaRatio = 1.0f, // 0..1 current stamina fraction
    float Morale = 0.5f        // 0..1 (0.5 = neutral, 1.0 = fired up / Zone)
)
{
    public const float MinStat = 25f;
    public const float MaxStat = 99f;

    public static float ClampStat(float value) => System.Math.Clamp(value, MinStat, MaxStat);

    public PlayerStats Clamped() => new(
        ClampStat(Strength),
        ClampStat(Agility),
        ClampStat(Endurance),
        ClampStat(Flexibility),
        ClampStat(Wit),
        System.Math.Clamp(StaminaRatio, 0f, 1f),
        System.Math.Clamp(Morale, 0f, 1f)
    );

    /// <summary>
    /// Swing range (0.55–1.0): full arm swing requires Flexibility >= 0.85 * Strength.
    /// Prevents pure-Strength "stiff muscle" builds from hitting max spike speed without Flexibility.
    /// </summary>
    public float SwingFactor => Strength > 0f
        ? System.Math.Clamp(Flexibility / (0.85f * Strength), 0.55f, 1.0f)
        : 1.0f;

    /// <summary>
    /// Jump load depth (0.60–1.0): deep explosive crouch requires Flexibility >= 0.80 * Strength.
    /// </summary>
    public float LoadDepthFactor => Strength > 0f
        ? System.Math.Clamp(Flexibility / (0.80f * Strength), 0.60f, 1.0f)
        : 1.0f;

    /// <summary>
    /// Max stamina pool driven by Endurance (95..140).
    /// </summary>
    public float MaxStamina => 80f + 0.6f * ClampStat(Endurance);

    /// <summary>
    /// Converts the 5 Body Stats + Stamina/Morale directly into real-world 3D physical capabilities.
    /// </summary>
    public PhysicalProfile ToPhysicalProfile()
    {
        var s = Clamped();

        // Fatigue: full output above 40% stamina, degrades smoothly down to 0.78x at 0% stamina.
        float freshFactor = System.Math.Clamp(s.StaminaRatio / 0.40f, 0f, 1f);
        float fatigueScale = 0.78f + 0.22f * freshFactor;
        float fatigueErrorMult = 1.0f + 0.65f * (1f - freshFactor);

        // Morale nudge: subtle ±6% focus/explosiveness swing (0.5 = 1.0x)
        float moraleScale = 1.0f + (s.Morale - 0.5f) * 0.12f;

        static float Norm(float v) => (v - MinStat) / (MaxStat - MinStat);

        float strN = Norm(s.Strength);
        float agiN = Norm(s.Agility);
        float endN = Norm(s.Endurance);
        float flexN = Norm(s.Flexibility);
        float witN = Norm(s.Wit);

        float swing = s.SwingFactor;
        float depth = s.LoadDepthFactor;

        // Movement: Agility primary, Endurance supports sustained top pace
        float maxRunSpeed = (4.2f + 2.2f * agiN + 0.4f * endN) * fatigueScale * moraleScale;
        float acceleration = (14.0f + 10.0f * agiN) * fatigueScale;

        // Jump: Strength (gated by Flexibility load depth) + Agility springiness
        float jumpPower = (0.70f * strN * depth) + (0.30f * agiN);
        float jumpHeight = (0.50f + 0.65f * jumpPower) * fatigueScale * moraleScale;
        float standingReach = 2.15f;

        // Spike & Serve speed: Strength (gated by Flexibility swing range) + Agility whip
        float strikePower = (0.78f * strN * swing) + (0.22f * agiN);
        float maxSpikeSpeed = (15.0f + 13.0f * strikePower) * fatigueScale * moraleScale;
        float maxServeSpeed = (13.0f + 11.0f * strikePower) * fatigueScale * moraleScale;

        // Touch precision & Dive: Flexibility + Agility control Error Cone & reach
        float controlN = 0.65f * flexN + 0.35f * agiN;
        float errorConeDeg = (11.0f - 8.5f * controlN) * fatigueErrorMult;
        float diveReach = (1.10f + 0.55f * flexN + 0.30f * agiN) * fatigueScale;

        // Block stiffness: Strength holds against heavy spikes, Endurance prevents arm collapse
        float blockStiffness = 0.45f + 0.35f * strN + 0.15f * endN;

        // Reaction delay: Wit governs how fast the player reads the setter/ball trajectory
        float reactionDelaySec = 0.32f - 0.22f * witN;

        // Landing absorption & quick second jump: only fresh high-Agility + high-Flexibility athletes can quick re-jump!
        float springN = 0.55f * agiN + 0.30f * flexN + 0.15f * endN;
        bool canQuickRejump = s.Agility >= 80f && s.Flexibility >= 76f && s.StaminaRatio >= 0.45f;
        float landingRecoverySec = canQuickRejump
            ? (0.34f - 0.12f * springN)
            : (0.84f - 0.30f * springN) * (1f + 0.35f * (1f - freshFactor));
        float rejumpHeightScale = canQuickRejump
            ? (0.78f + 0.14f * springN)
            : 0.70f;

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
            ReactionDelaySec: reactionDelaySec,
            MaxStamina: s.MaxStamina,
            SwingFactor: swing,
            LoadDepthFactor: depth,
            LandingRecoverySec: landingRecoverySec,
            CanQuickRejump: canQuickRejump,
            RejumpHeightScale: rejumpHeightScale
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
    float ReactionDelaySec,
    float MaxStamina,
    float SwingFactor,
    float LoadDepthFactor,
    float LandingRecoverySec = 0.60f,
    bool CanQuickRejump = false,
    float RejumpHeightScale = 0.72f
)
{
    public float MaxReachHeight => StandingReach + JumpHeight;

    /// <summary>
    /// Initial vertical velocity (m/s) required to reach JumpHeight under gravity.
    /// </summary>
    public float JumpVelocity(float gravity = 9.81f) => MathF.Sqrt(2f * gravity * JumpHeight);
}
