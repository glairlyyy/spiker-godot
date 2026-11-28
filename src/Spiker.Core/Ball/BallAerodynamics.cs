namespace Spiker.Core.Ball;

public enum BallFlightMode
{
    Standard, // Passes, sets, tips, free balls (pure gravity)
    Topspin,  // Jump serves & heavy spikes (downward Magnus dip)
    Float     // Float serves (zero spin + lateral mid-air aerodynamic wobble)
}

/// <summary>
/// Data-driven aerodynamic constants for Topspin Magnus drop and Float Serve lateral wobble.
/// </summary>
public sealed record AerodynamicsConfig(
    float JumpServeMagnusDrop = 3.2f,
    float SpikeMagnusDrop = 4.2f,
    float FloatWobbleAccel = 2.6f,
    float FloatWobbleFrequencyRad = 6.2f
)
{
    public static readonly AerodynamicsConfig Default = new();

    public float EffectiveGravity(float baseGravity, BallFlightMode mode, bool isSpike = false) =>
        mode == BallFlightMode.Topspin
            ? baseGravity + (isSpike ? SpikeMagnusDrop : JumpServeMagnusDrop)
            : baseGravity;

    public float ExtraDownwardAccel(BallFlightMode mode, bool isSpike = false) =>
        mode == BallFlightMode.Topspin
            ? (isSpike ? SpikeMagnusDrop : JumpServeMagnusDrop)
            : 0f;
}
