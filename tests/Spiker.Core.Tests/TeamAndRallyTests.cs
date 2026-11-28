using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class TeamAndRallyTests
{
    [Fact]
    public void TeamDef_AcceptsAllThreeFlexComps_AndRejectsMissingCoreRole()
    {
        var balanced = TeamPresets.CreateMedium(CourtSide.TeamA, TeamComp.Balanced);
        var towers = TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.TwinTowers);
        var twinSet = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.TwinSetter);

        Assert.Equal(TeamComp.Balanced, balanced.Comp);
        Assert.Equal(TeamComp.TwinTowers, towers.Comp);
        Assert.Equal(TeamComp.TwinSetter, twinSet.Comp);

        // Missing MiddleBlocker should throw
        var badStats = new PlayerStats(60, 60, 60, 60, 60);
        Assert.Throws<ArgumentException>(() => new TeamDef("Bad", CourtSide.TeamA, new[]
        {
            new PlayerDef("1", "S", Role.Setter, badStats),
            new PlayerDef("2", "W1", Role.WingSpiker, badStats),
            new PlayerDef("3", "W2", Role.WingSpiker, badStats),
            new PlayerDef("4", "W3", Role.WingSpiker, badStats)
        }));
    }

    [Fact]
    public void TwinSetter_PicksSecondSetterWhenFirstSetterPasses()
    {
        var team = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.TwinSetter);
        var positions = Formations.GetBasePositions(team, CourtSpec.Default4v4);

        // Index 0 is S1, index 3 is S2
        int chosenSetter = RallyBrain.PickSetter(team, positions, passerIndex: 0);
        Assert.Equal(3, chosenSetter);
        Assert.Equal(Role.Setter, team.Roster[chosenSetter].Role);
    }

    [Fact]
    public void PickAttackerAndTempo_OutOfSystemAlwaysForcesThirdHigh()
    {
        var team = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.Balanced);
        var rng = new Random(123);

        for (int i = 0; i < 40; i++)
        {
            var (_, tempo) = RallyBrain.PickAttackerAndTempo(team, setterIndex: 0, inSystem: false, rng);
            Assert.Equal(AttackTempo.ThirdHigh, tempo);
        }
    }

    [Fact]
    public void PickAttackerAndTempo_HighTeamCanRunFirstQuick_MediumTeamCannot()
    {
        var med = TeamPresets.CreateMedium(CourtSide.TeamA, TeamComp.Balanced);
        var high = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.Balanced);
        var rngMed = new Random(7);
        var rngHigh = new Random(7);

        int medQuicks = 0;
        int highQuicks = 0;
        for (int i = 0; i < 100; i++)
        {
            if (RallyBrain.PickAttackerAndTempo(med, 0, inSystem: true, rngMed).Tempo == AttackTempo.FirstQuick)
                medQuicks++;
            if (RallyBrain.PickAttackerAndTempo(high, 0, inSystem: true, rngHigh).Tempo == AttackTempo.FirstQuick)
                highQuicks++;
        }

        Assert.Equal(0, medQuicks);
        Assert.True(highQuicks > 15, $"Expected High team to run 1st-tempo quicks, got {highQuicks}");
    }

    [Fact]
    public void Formations_KeepAllPlayersInsideOwnHalf()
    {
        var court = CourtSpec.Default4v4;
        foreach (TeamComp comp in Enum.GetValues<TeamComp>())
        {
            var posA = Formations.GetBasePositions(TeamPresets.CreateMedium(CourtSide.TeamA, comp), court);
            var posB = Formations.GetBasePositions(TeamPresets.CreateMedium(CourtSide.TeamB, comp), court);

            Assert.All(posA, p => Assert.True(p.Z < 0f && court.IsInBounds(p)));
            Assert.All(posB, p => Assert.True(p.Z > 0f && court.IsInBounds(p)));
        }
    }
}
