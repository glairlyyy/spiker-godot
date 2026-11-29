using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class ActionPolicyTests
{
    [Fact]
    public void Select_PicksHeadOnClearWinner_AndRandomizesUniformlyOnTie()
    {
        var clear = new[]
        {
            new ActionCandidate<string>("Low", 0.4f, 0.5f, 0.20f, 0.20f, ""),
            new ActionCandidate<string>("Best", 0.9f, 0.1f, 0.81f, 0.81f, ""),
            new ActionCandidate<string>("Mid", 0.7f, 0.3f, 0.49f, 0.49f, "")
        };
        var pick = ActionPolicy.Select(clear, new Random(1));
        Assert.Equal("Best", pick.ChosenAction);
        Assert.False(pick.WasTieBreak);
        Assert.Equal("Best", pick.RankedCandidates[0].Action);
        Assert.Equal("Mid", pick.RankedCandidates[1].Action);
        Assert.Equal("Low", pick.RankedCandidates[2].Action);

        // Exact tie between A and B -> should pick both across seeds
        var tied = new[]
        {
            new ActionCandidate<string>("A", 0.8f, 0.25f, 0.60f, 0.60f, ""),
            new ActionCandidate<string>("B", 0.8f, 0.25f, 0.60f, 0.60f, ""),
            new ActionCandidate<string>("C", 0.5f, 0.60f, 0.20f, 0.20f, "")
        };
        int countA = 0, countB = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            var res = ActionPolicy.Select(tied, new Random(seed));
            Assert.True(res.WasTieBreak);
            Assert.NotEqual("C", res.ChosenAction);
            if (res.ChosenAction == "A") countA++;
            else if (res.ChosenAction == "B") countB++;
        }
        Assert.True(countA > 20 && countB > 20, $"Expected balanced random tie-break, got A={countA}, B={countB}");
    }

    [Fact]
    public void EvaluateAttackPolicy_PrefersOpenLaneOverTool_AndUsesToolAgainstSealedDoubleBlock()
    {
        var court = CourtSpec.Default4v4;
        var highWing = new PlayerDef("w", "Ace", Role.WingSpiker, new PlayerStats(88, 86, 84, 84, 90), PlayerHabits.High);
        var contactPos = new Vec3(-2.6f, 3.0f, -0.9f);

        // 1 blocker on Line -> Cross is wide open and must dominate over Tool
        var singleLineBlock = new[] { new Vec3(-2.7f, 0f, 0.44f) };
        int openCrossOrLine = 0, toolVsSingle = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            var dec = RallyBrain.EvaluateAttackPolicy(highWing, contactPos, CourtSide.TeamA, singleLineBlock, court, new Random(seed));
            if (dec.ChosenAction.ToolAim.HasValue) toolVsSingle++;
            else if (dec.ChosenAction.Aim == SpikeAimOrder.Cross) openCrossOrLine++;
        }
        Assert.True(openCrossOrLine > 85, $"Expected open Cross to dominate single Line block, got {openCrossOrLine}/100");
        Assert.True(toolVsSingle < 5, $"Expected Tool NOT to spam against single open block, got {toolVsSingle}/100");

        // Sealed double block (both Line & Cross sealed) -> Tool/Tip emerge cleanly
        var sealedDouble = new[] { new Vec3(-2.65f, 0f, 0.44f), new Vec3(-1.85f, 0f, 0.44f) };
        int toolOrTip = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            var dec = RallyBrain.EvaluateAttackPolicy(highWing, contactPos, CourtSide.TeamA, sealedDouble, court, new Random(seed));
            if (dec.ChosenAction.ToolAim.HasValue || dec.ChosenAction.Aim == SpikeAimOrder.Tip)
                toolOrTip++;
        }
        Assert.True(toolOrTip > 60, $"Expected Tool or Tip to win against sealed double block, got {toolOrTip}/100");
    }

    [Fact]
    public void ComputeToolSpike_LandsInBoundsIfUntouchedByBlocker()
    {
        var court = CourtSpec.Default4v4;
        var highWing = new PlayerDef("w", "Ace", Role.WingSpiker, new PlayerStats(88, 86, 84, 86, 90), PlayerHabits.High);
        var contactPos = new Vec3(-2.6f, 3.0f, -0.9f);
        var sealedDouble = new[] { new Vec3(-2.65f, 0f, 0.44f), new Vec3(-1.85f, 0f, 0.44f) };

        ToolAimDecision? toolAim = null;
        for (int seed = 0; seed < 100 && toolAim == null; seed++)
            toolAim = RallyBrain.ChooseToolAim(highWing, contactPos, CourtSide.TeamA, sealedDouble, court, new Random(seed));

        Assert.NotNull(toolAim);
        Assert.True(court.IsInBounds(toolAim.Value.FloorAimPoint), $"Tool fallback floor aim should stay in bounds, got {toolAim.Value.FloorAimPoint}");

        var shot = RallyBrain.ComputeToolSpike(highWing, contactPos, toolAim.Value, court, new Random(7));
        float effG = court.Gravity + shot.ExtraDownwardAccel;
        var idealLanding = Spiker.Core.Ball.BallTrajectory.PredictLanding(contactPos, shot.IdealVelocity, court.BallRadius, effG);
        Assert.NotNull(idealLanding);
        Assert.True(court.IsInBounds(idealLanding.Value.Position), $"Ideal Tool trajectory should land IN BOUNDS if untouched, got {idealLanding.Value.Position}");
    }

    [Fact]
    public void ComputePass_ScalesErrorWithIncomingBallSpeedAndDive()
    {
        var court = CourtSpec.Default4v4;
        var passer = TeamPresets.CreateHigh(CourtSide.TeamA).Roster[2];
        var ballPos = new Vec3(-1.5f, 1.0f, -5.5f);

        float avgEasyErr = 0f, avgHardDiveErr = 0f;
        const int trials = 80;
        for (int seed = 0; seed < trials; seed++)
        {
            var easy = RallyBrain.ComputePass(passer, ballPos, CourtSide.TeamA, court, new Random(seed), incomingSpeed: 8f, wasDiving: false);
            var hard = RallyBrain.ComputePass(passer, ballPos, CourtSide.TeamA, court, new Random(seed), incomingSpeed: 22f, wasDiving: true);
            avgEasyErr += Vec3.Distance(easy.IdealVelocity, easy.ActualVelocity);
            avgHardDiveErr += Vec3.Distance(hard.IdealVelocity, hard.ActualVelocity);
        }

        Assert.True(avgHardDiveErr > avgEasyErr * 2.5f, $"Expected hard dive pass error ({avgHardDiveErr / trials:F2}) >> easy pass error ({avgEasyErr / trials:F2})");
    }

    [Fact]
    public void ChooseServeTarget_SeamPrefersBackRowPassersOverFrontRow()
    {
        var court = CourtSpec.Default4v4;
        var server = TeamPresets.CreateHigh(CourtSide.TeamA).Roster[0];
        var recvTeam = TeamPresets.CreateHigh(CourtSide.TeamB);
        var basePos = Formations.GetBasePositions(recvTeam, court, rotationStep: 0);

        var seam = RallyBrain.ChooseServeTarget(server, CourtSide.TeamA, recvTeam, basePos, court, new Random(3), ServeTargetOrder.Seam);
        Assert.Equal(ServeTargetKind.Seam, seam.Kind);
        Assert.True(seam.AimPoint.Z > court.AttackLineDistance, $"Back-row Seam serve should target behind 3m line (Z>{court.AttackLineDistance}), got Z={seam.AimPoint.Z:F2}");
    }

    [Fact]
    public void HighTierJumpServesAndSpikes_ReliablyClearPhysicalNetTape()
    {
        var court = CourtSpec.Default4v4;
        var highTeam = TeamPresets.CreateHigh(CourtSide.TeamA);
        var server = highTeam.Roster.First(p => p.Role == Role.WingSpiker);
        var fromServe = Formations.ServeSpot(CourtSide.TeamA, court) with { Y = server.Stats.ToPhysicalProfile().MaxReachHeight - 0.15f };
        var fromSpike = new Vec3(-2.4f, 2.95f, -1.1f);
        float physicalTop = court.NetHeight + court.BallRadius;

        int serveCleared = 0, spikeCleared = 0;
        const int trials = 200;
        for (int seed = 0; seed < trials; seed++)
        {
            var srv = RallyBrain.ComputeServe(server, CourtSide.TeamA, court, new Random(seed), orders: new TeamOrders(Serve: ServeOrder.Jump), fromPos: fromServe);
            float tNetSrv = -fromServe.Z / srv.ActualVelocity.Z;
            float yNetSrv = fromServe.Y + srv.ActualVelocity.Y * tNetSrv - 0.5f * (court.Gravity + srv.ExtraDownwardAccel) * tNetSrv * tNetSrv;
            if (yNetSrv > physicalTop) serveCleared++;

            var spk = RallyBrain.ComputeSpike(server, fromSpike, CourtSide.TeamA, court, new Random(seed));
            float tNetSpk = -fromSpike.Z / spk.ActualVelocity.Z;
            float yNetSpk = fromSpike.Y + spk.ActualVelocity.Y * tNetSpk - 0.5f * (court.Gravity + spk.ExtraDownwardAccel) * tNetSpk * tNetSpk;
            if (yNetSpk > physicalTop) spikeCleared++;
        }

        Assert.True(serveCleared >= 186, $"Expected >=93% High Jump Serves to clear physical net tape ({physicalTop:F3}m), got {serveCleared}/{trials}");
        Assert.True(spikeCleared >= 190, $"Expected >=95% High Spikes to clear physical net tape ({physicalTop:F3}m), got {spikeCleared}/{trials}");
    }
}
