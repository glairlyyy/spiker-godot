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

    public float EffectiveGravity(float baseGravity, BallFlightMode mode, bool isSpike = false, float topspinScale = 1.0f) =>
        baseGravity + ExtraDownwardAccel(mode, isSpike, topspinScale);

    public float ExtraDownwardAccel(BallFlightMode mode, bool isSpike = false, float topspinScale = 1.0f) =>
        mode == BallFlightMode.Topspin
            ? (isSpike ? SpikeMagnusDrop : JumpServeMagnusDrop) * System.Math.Max(0f, topspinScale)
            : 0f;

    public float EffectiveFloatWobbleAccel(BallFlightMode mode, float floatWobbleScale = 1.0f) =>
        mode == BallFlightMode.Float
            ? FloatWobbleAccel * System.Math.Max(0f, floatWobbleScale)
            : 0f;
}
