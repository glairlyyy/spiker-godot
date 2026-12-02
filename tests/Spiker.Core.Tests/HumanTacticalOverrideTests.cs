using System;
using System.Collections.Generic;
using Spiker.Core.AI;
using Spiker.Core.AI.Decision;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public sealed class HumanTacticalOverrideTests
{
    private static (TeamDef teamA, TeamDef teamB, List<AgentSnapshot> agentsA, List<AgentSnapshot> agentsB) BuildMatchContext(CourtSpec court)
    {
        var teamA = TeamPresets.CreateHigh(CourtSide.TeamA);
        var teamB = TeamPresets.CreateHigh(CourtSide.TeamB);
        var baseA = Formations.GetBasePositions(teamA, court, 0);
        var baseB = Formations.GetBasePositions(teamB, court, 0);

        var agentsA = new List<AgentSnapshot>(teamA.Roster.Count);
        var agentsB = new List<AgentSnapshot>(teamB.Roster.Count);
        for (int i = 0; i < teamA.Roster.Count; i++)
        {
            var da = teamA.Roster[i];
            bool aFront = da.Role == Role.MiddleBlocker || i == 0;
            agentsA.Add(new AgentSnapshot(
                i, da, da.Stats.ToPhysicalProfile(body: da.EffectiveBody),
                baseA[i], Vec3.Zero, true, aFront, false, false, 0f, 0.5f, 0.5f, true, false,
                RigConfig.FromBodyProfile(da.EffectiveBody)));

            var db = teamB.Roster[i];
            bool bFront = db.Role == Role.MiddleBlocker || i == 0;
            agentsB.Add(new AgentSnapshot(
                i, db, db.Stats.ToPhysicalProfile(body: db.EffectiveBody),
                baseB[i], Vec3.Zero, true, bFront, false, false, 0f, 0.5f, 0.5f, true, false,
                RigConfig.FromBodyProfile(db.EffectiveBody)));
        }

        return (teamA, teamB, agentsA, agentsB);
    }

    [Fact]
    public void ServeOverride_TargetsClampedOpponentSpot_AndRespectsForceJumpServe()
    {
        var court = CourtSpec.Default4v4;
        var (teamA, teamB, agentsA, agentsB) = BuildMatchContext(court);
        var orchestrator = new AiMatchOrchestrator(court);

        var snap = new CourtSnapshot(
            CourtSide.TeamA, new Vec3(0f, 1.5f, -court.HalfLength), Vec3.Zero,
            teamA, teamB, agentsA, agentsB, TeamOrders.Default, TeamOrders.Default,
            CourtSide.TeamA, false, 0);

        // Click far out-of-bounds right/deep -> should clamp cleanly inside Team B court
        var rawClick = new Vec3(9.0f, 0f, 14.0f);
        var serveOut = orchestrator.DecideServe(snap, 0, new Random(11), new HumanServeOverride(rawClick, ForceJumpServe: false));

        Assert.False(serveOut.IsJumpServe);
        Assert.Equal("HUMAN TARGET", serveOut.Target.Rationale);
        Assert.True(serveOut.Shot.AimPoint.X > 0f && serveOut.Shot.AimPoint.X < court.HalfWidth);
        Assert.True(serveOut.Shot.AimPoint.Z > 0f && serveOut.Shot.AimPoint.Z < court.HalfLength);
        Assert.True(serveOut.Shot.ActualVelocity.Z > 0f);
    }

    [Fact]
    public void OffenseOverride_SelectsPreferredSpiker_Dump_AndCustomSpikeSpot()
    {
        var court = CourtSpec.Default4v4;
        var (teamA, teamB, agentsA, agentsB) = BuildMatchContext(court);
        var orchestrator = new AiMatchOrchestrator(court);

        int setterIdx = -1, chosenSpikerIdx = -1, otherSpikerIdx = -1;
        for (int i = 0; i < teamA.Roster.Count; i++)
        {
            if (teamA.Roster[i].Role == Role.Setter && setterIdx < 0) setterIdx = i;
            else if (teamA.Roster[i].Role == Role.WingSpiker && chosenSpikerIdx < 0) chosenSpikerIdx = i;
            else if (teamA.Roster[i].Role != Role.Setter) otherSpikerIdx = i;
        }

        var setSnap = new CourtSnapshot(
            CourtSide.TeamA, new Vec3(0.6f, 2.2f, -0.8f), new Vec3(0f, -1f, 0f),
            teamA, teamB, agentsA, agentsB, TeamOrders.Default, TeamOrders.Default,
            CourtSide.TeamA, false, 2);

        // 1. Preferred attacker override
        var setOut = orchestrator.DecideSetExecution(
            setSnap, setterIdx, otherSpikerIdx, -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet, null, true, new Random(7),
            new HumanOffenseOverride(PreferredAttackerIndex: chosenSpikerIdx));
        Assert.False(setOut.IsSetterDump);
        Assert.Equal(chosenSpikerIdx, setOut.SelectedAttackerIndex);

        // 2. Forced setter dump override
        var dumpOut = orchestrator.DecideSetExecution(
            setSnap, setterIdx, otherSpikerIdx, -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet, null, true, new Random(7),
            new HumanOffenseOverride(ForceSetterDump: true));
        Assert.True(dumpOut.IsSetterDump);
        Assert.True(dumpOut.DumpShot.HasValue);

        // 3. Custom spike landing spot override
        var atkSnap = setSnap with { BallPosition = new Vec3(-2.0f, 2.9f, -0.7f) };
        var desiredSpot = new Vec3(2.2f, 0f, 5.2f);
        var strikeOut = orchestrator.DecideAttackStrike(
            atkSnap, chosenSpikerIdx, AttackTempo.ThirdHigh, QuickZone.A, false, Array.Empty<int>(), new Random(7),
            new HumanOffenseOverride(PreferredSpikeSpotXZ: desiredSpot));

        Assert.Equal("HUMAN SPIKE TARGET", strikeOut.Rationale);
        Assert.Equal(desiredSpot.X, strikeOut.Shot.AimPoint.X, precision: 2);
        Assert.Equal(desiredSpot.Z, strikeOut.Shot.AimPoint.Z, precision: 2);
    }

    [Fact]
    public void BlockOverride_EnforcesReadVsCommitOnChosenOpponent()
    {
        var court = CourtSpec.Default4v4;
        var (teamA, teamB, agentsA, agentsB) = BuildMatchContext(court);
        var orchestrator = new AiMatchOrchestrator(court);

        // Team B attacking, Team A defending
        var defSnap = new CourtSnapshot(
            CourtSide.TeamB, new Vec3(0.5f, 2.1f, 0.8f), new Vec3(0f, -1f, 0f),
            teamB, teamA, agentsB, agentsA, TeamOrders.Default, TeamOrders.Default,
            CourtSide.TeamB, false, 1);

        var readOut = orchestrator.DecidePreSetCommit(defSnap, 1, -1, new HumanBlockOverride(BlockOrder.Read));
        Assert.Empty(readOut.AssignedBlockers);

        var commitOut = orchestrator.DecidePreSetCommit(defSnap, 1, -1, new HumanBlockOverride(BlockOrder.Commit, CommitTargetAttackerIndex: 0));
        Assert.NotEmpty(commitOut.AssignedBlockers);
        Assert.Equal(agentsB[0].Position.X, commitOut.PerceivedAttackSpot.X, precision: 2);
    }
}
