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

public enum BlockFunnelOrder
{
    Auto,
    Neutral,
    TakeCross,
    TakeLine
}

public enum ServeTargetOrder
{
    Auto,
    Balanced,
    Seam,
    Weak,
    Short
}

/// <summary>
/// Team-level tactical Role Orders applied during a match.
/// </summary>
public sealed record TeamOrders(
    ServeOrder Serve = ServeOrder.Auto,
    SpikeAimOrder SpikeAim = SpikeAimOrder.Auto,
    BlockOrder MiddleBlock = BlockOrder.Read,
    BlockFunnelOrder BlockFunnel = BlockFunnelOrder.Auto,
    ServeTargetOrder ServeTarget = ServeTargetOrder.Auto
)
{
    public static readonly TeamOrders Default = new();
}
