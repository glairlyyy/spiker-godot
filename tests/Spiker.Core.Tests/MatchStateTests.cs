using Spiker.Core.Ball;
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

    [Fact]
    public void ComputeServe_IdealVelocityAlwaysClearsNetForFloatAndJump()
    {
        var court = CourtSpec.Default4v4;
        var med = TeamPresets.CreateMedium(CourtSide.TeamA).Roster[0];
        var high = TeamPresets.CreateHigh(CourtSide.TeamA).Roster[0];
        var spot = Formations.ServeSpot(CourtSide.TeamA, court);
        var rng = new Random(77);

        foreach (var server in new[] { med, high })
        {
            foreach (var order in new[] { ServeOrder.Float, ServeOrder.Jump })
            {
                var from = new Vec3(spot.X, order == ServeOrder.Jump ? 2.95f : 2.15f, spot.Z);
                for (int i = 0; i < 25; i++)
                {
                    var shot = RallyBrain.ComputeServe(server, CourtSide.TeamA, court, rng, orders: new TeamOrders(Serve: order), fromPos: from);
                    Assert.Equal(order == ServeOrder.Jump ? BallFlightMode.Topspin : BallFlightMode.Float, shot.FlightMode);
                    float effG = court.Gravity + shot.ExtraDownwardAccel;
                    float tNet = -from.Z / shot.IdealVelocity.Z;
                    Assert.True(tNet > 0f);
                    float yAtNet = from.Y + shot.IdealVelocity.Y * tNet - 0.5f * effG * tNet * tNet;
                    Assert.True(yAtNet >= court.NetHeight + 0.35f,
                        $"{server.Name} {order} ideal serve hit net: yAtNet={yAtNet:F2}m");
                }
            }
        }
    }

    [Fact]
    public void DeterminePointWinner_HandlesInBoundsShankOutAndBlockOutCorrectly()
    {
        // Landed IN on TeamB -> TeamA wins
        Assert.Equal(CourtSide.TeamA, MatchState.DeterminePointWinner(isInBounds: true, CourtSide.TeamB, CourtSide.TeamA));
        // TeamB shanked their own pass OUT -> TeamA wins (opposite of lastTouchSide TeamB)
        Assert.Equal(CourtSide.TeamA, MatchState.DeterminePointWinner(isInBounds: false, CourtSide.TeamB, CourtSide.TeamB));
        // TeamA spiked, TeamB blocked it OUT (Tool/Block-Out, lastTouch = TeamB) -> TeamA wins!
        Assert.Equal(CourtSide.TeamA, MatchState.DeterminePointWinner(isInBounds: false, CourtSide.TeamB, CourtSide.TeamB));
        // TeamA served OUT cleanly (lastTouch = TeamA) -> TeamB wins!
        Assert.Equal(CourtSide.TeamB, MatchState.DeterminePointWinner(isInBounds: false, CourtSide.TeamB, CourtSide.TeamA));
    }

    [Fact]
    public void ShouldLeaveOutBall_HighWitLeavesClearOutBalls_NeverLeavesInBalls()
    {
        var court = CourtSpec.Default4v4;
        // Clearly inside -> never leave
        Assert.False(RallyBrain.ShouldLeaveOutBall(new Vec3(1f, 0.1f, 5f), court, receiverWit: 95f));
        // 0.5m outside endline -> High Wit (90) leaves it, Low Wit (35) still chases it
        var halfMeterOut = new Vec3(0f, 0.1f, court.HalfLength + court.BallRadius + 0.50f);
        Assert.True(RallyBrain.ShouldLeaveOutBall(halfMeterOut, court, receiverWit: 90f));
        Assert.False(RallyBrain.ShouldLeaveOutBall(halfMeterOut, court, receiverWit: 35f));
    }
}
