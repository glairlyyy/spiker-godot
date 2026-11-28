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
        var court = CourtSpec.Default4v4;
        var team = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.TwinSetter);
        var positions = Formations.GetBasePositions(team, court);

        // S1 is at index 0; PickSetter should pick S2 (the other Setter)
        int chosenSetter = RallyBrain.PickSetter(team, positions, passerIndex: 0, court);
        Assert.NotEqual(0, chosenSetter);
        Assert.Equal(Role.Setter, team.Roster[chosenSetter].Role);
    }

    [Fact]
    public void PickAttackerAndTempo_OutOfSystemAlwaysForcesThirdHigh()
    {
        var team = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.Balanced);
        int setterIdx = team.Roster.ToList().FindIndex(p => p.Role == Role.Setter);
        var rng = new Random(123);

        for (int i = 0; i < 40; i++)
        {
            var (_, tempo) = RallyBrain.PickAttackerAndTempo(team, setterIdx, inSystem: false, rng);
            Assert.Equal(AttackTempo.ThirdHigh, tempo);
        }
    }

    [Fact]
    public void PickAttackerAndTempo_HighTeamCanRunFirstQuick_MediumTeamCannot()
    {
        var med = TeamPresets.CreateMedium(CourtSide.TeamA, TeamComp.Balanced);
        var high = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.Balanced);
        int medSetter = med.Roster.ToList().FindIndex(p => p.Role == Role.Setter);
        int highSetter = high.Roster.ToList().FindIndex(p => p.Role == Role.Setter);
        var rngMed = new Random(7);
        var rngHigh = new Random(7);

        int medQuicks = 0;
        int highQuicks = 0;
        for (int i = 0; i < 100; i++)
        {
            if (RallyBrain.PickAttackerAndTempo(med, medSetter, inSystem: true, rngMed).Tempo == AttackTempo.FirstQuick)
                medQuicks++;
            if (RallyBrain.PickAttackerAndTempo(high, highSetter, inSystem: true, rngHigh).Tempo == AttackTempo.FirstQuick)
                highQuicks++;
        }

        Assert.Equal(0, medQuicks);
        Assert.True(highQuicks > 15, $"Expected High team to run 1st-tempo quicks, got {highQuicks}");
    }

    [Fact]
    public void Formations_ScaleDynamicallyAcrossDifferentCourtSizes()
    {
        var courts = new[]
        {
            new CourtSpec(Width: 6f, Length: 12f),
            CourtSpec.Default4v4,
            new CourtSpec(Width: 9f, Length: 18f)
        };

        foreach (var court in courts)
        {
            foreach (TeamComp comp in Enum.GetValues<TeamComp>())
            {
                var teamA = TeamPresets.CreateMedium(CourtSide.TeamA, comp);
                var teamB = TeamPresets.CreateMedium(CourtSide.TeamB, comp);
                var posA = Formations.GetBasePositions(teamA, court);
                var posB = Formations.GetBasePositions(teamB, court);

                Assert.All(posA, p => Assert.True(p.Z < 0f && court.IsInBounds(p)));
                Assert.All(posB, p => Assert.True(p.Z > 0f && court.IsInBounds(p)));

                for (int i = 0; i < 4; i++)
                {
                    Assert.True(court.IsInBounds(Formations.AttackSpot(teamA, i, court)));
                    Assert.True(court.IsInBounds(Formations.AttackSpot(teamB, i, court)));
                }
            }
        }
    }
}
