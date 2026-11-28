namespace Spiker.Core.Match;

public enum ServeOrder
{
    Auto,
    Float,
    Jump
}

public enum SpikeAimOrder
{
    Auto,
    Cross,
    Line,
    Tip
}

/// <summary>
/// Team-level tactical Role Orders applied during a match.
/// </summary>
public sealed record TeamOrders(
    ServeOrder Serve = ServeOrder.Auto,
    SpikeAimOrder SpikeAim = SpikeAimOrder.Auto,
    BlockOrder MiddleBlock = BlockOrder.Read
)
{
    public static readonly TeamOrders Default = new();
}
