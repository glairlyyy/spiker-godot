using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class PlayerStatsTests
{
    [Fact]
    public void HigherStats_ProduceBetterPhysicalProfile()
    {
        var rookie = new PlayerStats(Power: 35, Def: 35, Speed: 35, Jump: 35, Wit: 35).ToPhysicalProfile();
        var elite = new PlayerStats(Power: 95, Def: 95, Speed: 95, Jump: 95, Wit: 95).ToPhysicalProfile();

        Assert.True(elite.MaxRunSpeed > rookie.MaxRunSpeed);
        Assert.True(elite.JumpHeight > rookie.JumpHeight);
        Assert.True(elite.MaxSpikeSpeed > rookie.MaxSpikeSpeed);
        Assert.True(elite.ErrorConeDeg < rookie.ErrorConeDeg);
        Assert.True(elite.ReactionDelaySec < rookie.ReactionDelaySec);
        Assert.True(elite.DiveReach > rookie.DiveReach);
    }

    [Fact]
    public void LowStamina_DegradesSpeedJumpAndWidensErrorCone()
    {
        var fresh = new PlayerStats(80, 80, 80, 80, 80, Stamina: 100f).ToPhysicalProfile();
        var tired = new PlayerStats(80, 80, 80, 80, 80, Stamina: 5f).ToPhysicalProfile();

        Assert.True(tired.MaxRunSpeed < fresh.MaxRunSpeed);
        Assert.True(tired.JumpHeight < fresh.JumpHeight);
        Assert.True(tired.ErrorConeDeg > fresh.ErrorConeDeg);
    }
}
