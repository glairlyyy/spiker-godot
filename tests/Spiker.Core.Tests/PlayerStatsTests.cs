using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class PlayerStatsTests
{
    [Fact]
    public void HigherBodyStats_ProduceBetterPhysicalProfile()
    {
        var rookie = new PlayerStats(Strength: 35, Agility: 35, Endurance: 35, Flexibility: 35, Wit: 35).ToPhysicalProfile();
        var elite = new PlayerStats(Strength: 95, Agility: 95, Endurance: 95, Flexibility: 95, Wit: 95).ToPhysicalProfile();

        Assert.True(elite.MaxRunSpeed > rookie.MaxRunSpeed);
        Assert.True(elite.JumpHeight > rookie.JumpHeight);
        Assert.True(elite.MaxSpikeSpeed > rookie.MaxSpikeSpeed);
        Assert.True(elite.ErrorConeDeg < rookie.ErrorConeDeg);
        Assert.True(elite.ReactionDelaySec < rookie.ReactionDelaySec);
        Assert.True(elite.DiveReach > rookie.DiveReach);
        Assert.True(elite.MaxStamina > rookie.MaxStamina);
    }

    [Fact]
    public void LowFlexibility_CapsHighStrengthSwingAndJump()
    {
        var stiff = new PlayerStats(Strength: 95, Agility: 70, Endurance: 70, Flexibility: 35, Wit: 70).ToPhysicalProfile();
        var supple = new PlayerStats(Strength: 95, Agility: 70, Endurance: 70, Flexibility: 85, Wit: 70).ToPhysicalProfile();

        Assert.True(stiff.SwingFactor < supple.SwingFactor);
        Assert.True(stiff.LoadDepthFactor < supple.LoadDepthFactor);
        Assert.True(stiff.MaxSpikeSpeed < supple.MaxSpikeSpeed);
        Assert.True(stiff.JumpHeight < supple.JumpHeight);
    }

    [Fact]
    public void LowStamina_DegradesSpeedJumpAndWidensErrorCone()
    {
        var fresh = new PlayerStats(80, 80, 80, 80, 80, StaminaRatio: 1.0f).ToPhysicalProfile();
        var tired = new PlayerStats(80, 80, 80, 80, 80, StaminaRatio: 0.05f).ToPhysicalProfile();

        Assert.True(tired.MaxRunSpeed < fresh.MaxRunSpeed);
        Assert.True(tired.JumpHeight < fresh.JumpHeight);
        Assert.True(tired.ErrorConeDeg > fresh.ErrorConeDeg);
    }

    [Fact]
    public void QuickRejump_OnlyUnlockedByFreshHighAgilityAndFlexibilityPlayers()
    {
        var med = new PlayerStats(62, 62, 60, 60, 60, StaminaRatio: 1.0f).ToPhysicalProfile();
        var eliteFresh = new PlayerStats(84, 88, 82, 82, 80, StaminaRatio: 1.0f).ToPhysicalProfile();
        var eliteTired = new PlayerStats(84, 88, 82, 82, 80, StaminaRatio: 0.25f).ToPhysicalProfile();

        Assert.False(med.CanQuickRejump);
        Assert.True(med.LandingRecoverySec >= 0.55f, $"Expected Med landing recovery >= 0.55s, got {med.LandingRecoverySec:F2}s");

        Assert.True(eliteFresh.CanQuickRejump);
        Assert.True(eliteFresh.LandingRecoverySec >= 0.50f, $"Normal jumps always enforce full LandingRecoverySec, got {eliteFresh.LandingRecoverySec:F2}s");
        Assert.True(eliteFresh.ReflexRejumpRecoverySec <= 0.16f, $"Expected Elite faked-only ReflexRejumpRecoverySec <= 0.16s, got {eliteFresh.ReflexRejumpRecoverySec:F2}s");
        Assert.True(eliteFresh.ReflexRejumpHeightScale > med.RejumpHeightScale);

        Assert.False(eliteTired.CanQuickRejump);
        Assert.True(eliteTired.LandingRecoverySec > eliteFresh.LandingRecoverySec);
    }
}
