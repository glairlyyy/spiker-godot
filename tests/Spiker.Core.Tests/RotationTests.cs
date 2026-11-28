using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class RotationTests
{
    [Fact]
    public void OppositePairSeeding_DuplicateRolesNeverShareFrontRowAcrossAll4Rotations()
    {
        foreach (TeamComp comp in Enum.GetValues<TeamComp>())
        {
            var teamA = TeamPresets.CreateHigh(CourtSide.TeamA, comp);
            var teamB = TeamPresets.CreateHigh(CourtSide.TeamB, comp);
            var state = new MatchState(teamA, teamB, CourtSide.TeamB);

            Role dupRole = comp switch
            {
                TeamComp.TwinTowers => Role.MiddleBlocker,
                TeamComp.TwinSetter => Role.Setter,
                _ => Role.WingSpiker
            };

            // Check all 4 rotations via Side-outs
            for (int rot = 0; rot < 4; rot++)
            {
                int frontDupCount = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (state.IsFrontRow(CourtSide.TeamA, i) && teamA.Roster[i].Role == dupRole)
                        frontDupCount++;
                }
                Assert.Equal(1, frontDupCount);

                // Force a side-out back to TeamB then back to TeamA to advance TeamA rotation by 1
                state.RecordPoint(CourtSide.TeamA); // side-out -> TeamA rotates + serves
                state.RecordPoint(CourtSide.TeamB); // side-out -> TeamB serves
            }
        }
    }

    [Fact]
    public void SideOutOnly_DoesNotRotateWhenServingTeamScores()
    {
        var teamA = TeamPresets.CreateMedium(CourtSide.TeamA);
        var teamB = TeamPresets.CreateMedium(CourtSide.TeamB);
        var state = new MatchState(teamA, teamB, initialServer: CourtSide.TeamA);

        state.RecordPoint(CourtSide.TeamA); // Serving team wins -> NO rotation
        Assert.Equal(0, state.RotationA);
        Assert.Equal(0, state.RotationB);

        state.RecordPoint(CourtSide.TeamB); // Side-out -> TeamB rotates!
        Assert.Equal(0, state.RotationA);
        Assert.Equal(1, state.RotationB);
    }

    [Fact]
    public void BackRowPlayer_CannotBlockAndAttacksBehind3mLine()
    {
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced);
        var state = new MatchState(TeamPresets.CreateHigh(CourtSide.TeamA), team);
        var positions = Formations.GetBasePositions(team, court, state.RotationB);

        var blocks = BlockBrain.PlanBlocks(
            team, positions, new Vec3(0f, 2.8f, -0.8f), court, BlockOrder.Read, isCommitPhase: false,
            isFrontRow: idx => state.IsFrontRow(CourtSide.TeamB, idx));

        Assert.All(blocks, b => Assert.True(state.IsFrontRow(CourtSide.TeamB, b.PlayerIndex)));

        // Verify Back-Row attack spot is strictly behind 3m attack line
        int backIdx = Enumerable.Range(0, 4).First(i => !state.IsFrontRow(CourtSide.TeamB, i));
        var pipeSpot = Formations.AttackSpot(team, backIdx, court, isFrontRow: false);
        Assert.True(pipeSpot.Z > court.AttackLineDistance);
    }

    [Fact]
    public void DiveRecovery_CausesHealthyTeammateToCoverNextBall()
    {
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.Balanced);
        var positions = Formations.GetBasePositions(team, court, 0);
        var ballSpot = positions[2]; // Right on top of player 2

        // Without recovery, player 2 takes it
        Assert.Equal(2, RallyBrain.PickReceiver(team, positions, ballSpot));

        // With player 2 diving/recovering (1.5s), a healthy teammate covers!
        var recovery = new float[] { 0f, 0f, 1.5f, 0f };
        int coverIdx = RallyBrain.PickReceiver(team, positions, ballSpot, recoveryRemainingSec: recovery);
        Assert.NotEqual(2, coverIdx);
    }

    [Fact]
    public void ComputeSpike_BackRowPipeIdealVelocityAlwaysClearsNet()
    {
        var court = CourtSpec.Default4v4;
        var hitter = TeamPresets.CreateHigh(CourtSide.TeamA).Roster[0];
        var pipeContact = new Vec3(0.4f, 2.85f, -(court.AttackLineDistance + 0.45f));
        var rng = new Random(99);

        for (int i = 0; i < 30; i++)
        {
            var shot = RallyBrain.ComputeSpike(hitter, pipeContact, CourtSide.TeamA, court, rng);
            float effG = court.Gravity + shot.ExtraDownwardAccel;
            float tNet = -pipeContact.Z / shot.IdealVelocity.Z;
            Assert.True(tNet > 0f);
            float yAtNet = pipeContact.Y + shot.IdealVelocity.Y * tNet - 0.5f * effG * tNet * tNet;
            Assert.True(yAtNet > court.NetHeight + court.BallRadius, $"Pipe ideal trajectory hit net: yAtNet={yAtNet:F2}m <= {court.NetHeight:F2}m");
        }
    }
}
