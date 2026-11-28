using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class MatchStateTests
{
    [Fact]
    public void SetWin_RequiresPointsToWinAndMinLead()
    {
        var teamA = TeamPresets.CreateMedium(CourtSide.TeamA);
        var teamB = TeamPresets.CreateMedium(CourtSide.TeamB);
        var state = new MatchState(teamA, teamB, rules: new MatchRulesConfig(PointsToWin: 15, MinLead: 2));

        // 14 - 14 deuce
        for (int i = 0; i < 14; i++)
        {
            state.RecordPoint(CourtSide.TeamA);
            state.RecordPoint(CourtSide.TeamB);
        }
        Assert.Null(state.Winner);

        // 15 - 14 -> still not a win (lead is 1 < 2)
        state.RecordPoint(CourtSide.TeamA);
        Assert.Null(state.Winner);

        // 16 - 14 -> TeamA wins!
        state.RecordPoint(CourtSide.TeamA);
        Assert.Equal(CourtSide.TeamA, state.Winner);
    }

    [Fact]
    public void HigherEndurance_RetainsHigherStaminaRatioUnderIdenticalDrain()
    {
        var lowEnd = new PlayerDef("L", "Low", Role.WingSpiker, new PlayerStats(70, 70, Endurance: 35, 70, 70));
        var highEnd = new PlayerDef("H", "High", Role.WingSpiker, new PlayerStats(70, 70, Endurance: 95, 70, 70));

        var stLow = new PlayerMatchState(lowEnd);
        var stHigh = new PlayerMatchState(highEnd);

        for (int i = 0; i < 8; i++)
        {
            stLow.DrainStamina(5f);
            stHigh.DrainStamina(5f);
        }

        Assert.True(stHigh.StaminaRatio > stLow.StaminaRatio);
    }

    [Fact]
    public void Orders_TipIsSofterThanCrossSpike_AndJumpServeIsFlatterThanFloat()
    {
        var court = CourtSpec.Default4v4;
        var hitter = TeamPresets.CreateHigh(CourtSide.TeamA).Roster[2];
        var contact = new Vec3(-2.6f, 3.0f, -0.8f);

        var crossShot = RallyBrain.ComputeSpike(hitter, contact, CourtSide.TeamA, court, new Random(1), orders: new TeamOrders(SpikeAim: SpikeAimOrder.Cross));
        var tipShot = RallyBrain.ComputeSpike(hitter, contact, CourtSide.TeamA, court, new Random(1), orders: new TeamOrders(SpikeAim: SpikeAimOrder.Tip));
        Assert.True(tipShot.ActualVelocity.Length() < crossShot.ActualVelocity.Length());

        var floatShot = RallyBrain.ComputeServe(hitter, CourtSide.TeamA, court, new Random(2), orders: new TeamOrders(Serve: ServeOrder.Float));
        var jumpShot = RallyBrain.ComputeServe(hitter, CourtSide.TeamA, court, new Random(2), orders: new TeamOrders(Serve: ServeOrder.Jump));
        Assert.True(jumpShot.ActualVelocity.Length() > floatShot.ActualVelocity.Length());
    }
}
