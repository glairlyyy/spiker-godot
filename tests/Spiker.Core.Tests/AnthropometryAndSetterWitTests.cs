using System;
using System.Collections.Generic;
using System.IO;
using Spiker.Core.AI;
using Spiker.Core.AI.Decision;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class AnthropometryAndSetterWitTests
{
    private static AgentSnapshot MakeSnapshot(
        int index,
        PlayerDef def,
        Vec3 pos,
        bool isFrontRow,
        StatScalingConfig? scaling = null,
        float recoverySec = 0f)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var rig = RigConfig.FromBodyProfile(def.EffectiveBody, cfg);
        var prof = def.Stats.ToPhysicalProfile(cfg, def.EffectiveBody);
        return new AgentSnapshot(
            RosterIndex: index,
            LiveDef: def,
            Profile: prof,
            Position: pos,
            Velocity: Vec3.Zero,
            IsGrounded: true,
            IsFrontRow: isFrontRow,
            IsBlocking: false,
            IsReacting: false,
            RecoveryRemainingSec: recoverySec,
            CurrentApproachMomentum01: 0.85f,
            TakeoffMomentum01: 0.85f,
            CanJump: recoverySec <= 0f,
            CanDoubleJumpNow: false,
            RigConfig: rig);
    }

    [Fact]
    public void BodyProfile_ScalesStandingReachAndRigGeometry_WithoutAlteringJumpHeight()
    {
        var stats = new PlayerStats(80f, 80f, 80f, 80f, 80f);
        var shortBody = new BodyProfile(HeightMeters: 1.65f, WingspanRatio: 0.98f, Build: BodyBuild.Slim);
        var tallBody = new BodyProfile(HeightMeters: 2.02f, WingspanRatio: 1.06f, Build: BodyBuild.Power);

        var shortRig = RigConfig.FromBodyProfile(shortBody);
        var tallRig = RigConfig.FromBodyProfile(tallBody);
        var shortProf = stats.ToPhysicalProfile(body: shortBody);
        var tallProf = stats.ToPhysicalProfile(body: tallBody);

        // Geometry-pure: taller + longer wingspan raises standing reach, strike apex, and block width
        Assert.True(tallProf.StandingReach > shortProf.StandingReach + 0.45f);
        Assert.True(tallRig.BlockFullSpreadHalfWidthMeters > shortRig.BlockFullSpreadHalfWidthMeters);
        Assert.True(
            JumpTiming.ComputeAttackerStrikeApexY(tallProf, tallRig, 0.85f) >
            JumpTiming.ComputeAttackerStrikeApexY(shortProf, shortRig, 0.85f) + 0.45f);

        // Single-Layer Stats preserved: identical Body Stats produce identical vertical JumpHeight
        Assert.Equal(shortProf.JumpHeight, tallProf.JumpHeight, precision: 4);
    }

    [Fact]
    public void ComputeTempoSet_RespectsRealSpikerHeightAndLiveStats_WithoutFixedFloor()
    {
        var court = CourtSpec.Default4v4;
        var setter = new PlayerDef("s", "S", Role.Setter, new PlayerStats(75f, 82f, 80f, 85f, 90f));
        var shortLowSpiker = new PlayerDef(
            "ws_short", "ShortWS", Role.WingSpiker,
            new PlayerStats(35f, 38f, 50f, 45f, 50f, StaminaRatio: 0.25f),
            Body: new BodyProfile(HeightMeters: 1.62f, WingspanRatio: 0.96f, Build: BodyBuild.Slim));
        var tallAceSpiker = new PlayerDef(
            "ws_tall", "TallWS", Role.WingSpiker,
            new PlayerStats(90f, 88f, 86f, 88f, 82f, StaminaRatio: 1.0f),
            Body: new BodyProfile(HeightMeters: 2.02f, WingspanRatio: 1.05f, Build: BodyBuild.Power));

        var ballPos = new Vec3(0.8f, 2.2f, -0.6f);
        var spot = new Vec3(-2.6f, 0f, -0.8f);

        var shortSet = RallyBrain.ComputeTempoSet(setter, shortLowSpiker, ballPos, spot, AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet, court, new Random(7));
        var tallSet = RallyBrain.ComputeTempoSet(setter, tallAceSpiker, ballPos, spot, AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet, court, new Random(7));

        // Tall ace gets a dramatically higher contact target than a short fatigued spiker
        Assert.True(tallSet.ContactTarget.Y > shortSet.ContactTarget.Y + 0.85f);
        // Short fatigued spiker is NOT artificially clamped above NetHeight + 1.5*BallRadius
        Assert.True(shortSet.ContactTarget.Y < court.NetHeight + court.BallRadius * 1.5f);
    }

    [Fact]
    public void ShortWsWithShortRunway_GetsSetComfortablyInsideRealReach()
    {
        var court = CourtSpec.Default4v4;
        var setter = new PlayerDef("s", "S1", Role.Setter, new PlayerStats(72f, 82f, 80f, 84f, 88f), PlayerHabits.High);
        var shortWs = new PlayerDef(
            "ws_short", "WS2", Role.WingSpiker,
            new PlayerStats(70f, 66f, 62f, 66f, 62f),
            PlayerHabits.Medium,
            Body: new BodyProfile(HeightMeters: 1.68f, WingspanRatio: 1.02f, Build: BodyBuild.Slim, IsRightHanded: false));
        var mb = new PlayerDef("mb", "MB1", Role.MiddleBlocker, new PlayerStats(70f, 66f, 66f, 64f, 64f, StaminaRatio: 0.12f));
        var ws2 = new PlayerDef("ws2", "WS1", Role.WingSpiker, new PlayerStats(70f, 66f, 66f, 64f, 64f, StaminaRatio: 0.12f));

        var teamA = new TeamDef("A", CourtSide.TeamA, new[] { shortWs, setter, mb, ws2 });
        var teamB = TeamPresets.CreateMedium(CourtSide.TeamB);
        var atkSpot = Formations.AttackSpot(teamA, 0, court, isFrontRow: true);

        // Short WS is already close to the attack spot (only 0.4m runway, standing still -> 0 approach momentum)
        var activeAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, shortWs, new Vec3(atkSpot.X, 0f, atkSpot.Z - 0.4f), isFrontRow: true) with { CurrentApproachMomentum01 = 0f, TakeoffMomentum01 = 0f },
            MakeSnapshot(1, setter, new Vec3(0.8f, 0f, -0.7f), isFrontRow: false),
            MakeSnapshot(2, mb, new Vec3(0.0f, 0f, -1.5f), isFrontRow: true),
            MakeSnapshot(3, ws2, new Vec3(2.4f, 0f, -3.2f), isFrontRow: false)
        };
        var defAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, teamB.Roster[0], new Vec3(-2.2f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(1, teamB.Roster[1], new Vec3(0.6f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(2, teamB.Roster[2], new Vec3(2.0f, 0f, 3.6f), isFrontRow: false),
            MakeSnapshot(3, teamB.Roster[3], new Vec3(-1.5f, 0f, 3.6f), isFrontRow: false)
        };

        var snap = new CourtSnapshot(
            CourtSide.TeamA,
            new Vec3(0.8f, 2.2f, -0.7f),
            new Vec3(0f, -1f, 0f),
            teamA, teamB, activeAgents, defAgents,
            TeamOrders.Default, TeamOrders.Default,
            CourtSide.TeamA, IsServeFlight: false, TouchCount: 2);

        var decision = OffenseDecision.DecideSetExecution(
            snap, setterIndex: 1, attackerIndex: 0, decoyIndex: -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet,
            offensePlan: null, inSystem: true, court: court, rng: new Random(7));

        Assert.True(decision.SetPlan.HasValue);
        var shortRig = RigConfig.FromBodyProfile(shortWs.EffectiveBody);
        float standingStrikeApex = JumpTiming.ComputeAttackerStrikeApexY(shortWs.Stats.ToPhysicalProfile(body: shortWs.EffectiveBody), shortRig, approachMomentum01: 0f);
        Assert.True(decision.SetPlan.Value.ContactTarget.Y <= standingStrikeApex - court.BallRadius,
            $"Set height ({decision.SetPlan.Value.ContactTarget.Y:F2}m) should be comfortably inside short WS standing strike reach ({standingStrikeApex - court.BallRadius:F2}m).");
    }

    [Fact]
    public void HighWitSetter_SwitchesToViableTeammate_WhenPlannedSpikerIsExhausted()
    {
        var court = CourtSpec.Default4v4;
        var setter = new PlayerDef("s", "S1", Role.Setter, new PlayerStats(72f, 84f, 84f, 86f, 92f), PlayerHabits.High);
        var exhaustedWs = new PlayerDef(
            "ws1", "WS1", Role.WingSpiker,
            new PlayerStats(84f, 82f, 80f, 82f, 75f, StaminaRatio: 0.10f),
            PlayerHabits.High,
            Body: new BodyProfile(1.85f));
        var freshWs = new PlayerDef(
            "ws2", "WS2", Role.WingSpiker,
            new PlayerStats(86f, 84f, 84f, 84f, 80f, StaminaRatio: 0.95f),
            PlayerHabits.High,
            Body: new BodyProfile(1.92f));
        var mb = new PlayerDef(
            "mb1", "MB1", Role.MiddleBlocker,
            new PlayerStats(84f, 78f, 82f, 80f, 78f, StaminaRatio: 0.12f),
            PlayerHabits.High,
            Body: new BodyProfile(1.98f));

        var teamA = new TeamDef("A", CourtSide.TeamA, new[] { exhaustedWs, setter, freshWs, mb });
        var teamB = TeamPresets.CreateMedium(CourtSide.TeamB);

        var activeAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, exhaustedWs, new Vec3(-2.6f, 0f, -1.5f), isFrontRow: true),
            MakeSnapshot(1, setter, new Vec3(0.8f, 0f, -0.7f), isFrontRow: false),
            MakeSnapshot(2, freshWs, new Vec3(2.4f, 0f, -1.6f), isFrontRow: true),
            MakeSnapshot(3, mb, new Vec3(0.0f, 0f, -3.2f), isFrontRow: false)
        };
        var defAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, teamB.Roster[0], new Vec3(-2.2f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(1, teamB.Roster[1], new Vec3(0.6f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(2, teamB.Roster[2], new Vec3(2.0f, 0f, 3.6f), isFrontRow: false),
            MakeSnapshot(3, teamB.Roster[3], new Vec3(-1.5f, 0f, 3.6f), isFrontRow: false)
        };

        var snap = new CourtSnapshot(
            CourtSide.TeamA,
            new Vec3(0.8f, 2.2f, -0.7f),
            new Vec3(0f, -1f, 0f),
            teamA, teamB, activeAgents, defAgents,
            TeamOrders.Default, TeamOrders.Default,
            CourtSide.TeamA, IsServeFlight: false, TouchCount: 2);

        var decision = OffenseDecision.DecideSetExecution(
            snap, setterIndex: 1, attackerIndex: 0, decoyIndex: -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet,
            offensePlan: null, inSystem: true, court: court, rng: new Random(42));

        Assert.False(decision.IsSetterDump);
        Assert.False(decision.IsFreeBall);
        Assert.Equal(2, decision.SelectedAttackerIndex);
        Assert.Contains(decision.Trace.Steps, s => s.Stage == "SetterWitRead" && s.Summary.Contains("WIT+ SWITCH"));
    }

    [Fact]
    public void HighWitSetter_FallsBackToFreeBallOrDump_WhenNoSpikerIsViable()
    {
        var court = CourtSpec.Default4v4;
        var setter = new PlayerDef("s", "S1", Role.Setter, new PlayerStats(72f, 84f, 84f, 86f, 92f), PlayerHabits.High);
        var gassedWs1 = new PlayerDef("ws1", "WS1", Role.WingSpiker, new PlayerStats(60f, 60f, 60f, 60f, 60f, StaminaRatio: 0.08f));
        var gassedWs2 = new PlayerDef("ws2", "WS2", Role.WingSpiker, new PlayerStats(60f, 60f, 60f, 60f, 60f, StaminaRatio: 0.08f));
        var gassedMb = new PlayerDef("mb1", "MB1", Role.MiddleBlocker, new PlayerStats(60f, 60f, 60f, 60f, 60f, StaminaRatio: 0.08f));

        var teamA = new TeamDef("A", CourtSide.TeamA, new[] { gassedWs1, setter, gassedWs2, gassedMb });
        var teamB = TeamPresets.CreateMedium(CourtSide.TeamB);

        var defAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, teamB.Roster[0], new Vec3(-2.2f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(1, teamB.Roster[1], new Vec3(0.6f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(2, teamB.Roster[2], new Vec3(2.0f, 0f, 3.6f), isFrontRow: false),
            MakeSnapshot(3, teamB.Roster[3], new Vec3(-1.5f, 0f, 3.6f), isFrontRow: false)
        };

        // Back-row setter cannot dump -> must emit smart FreeBall
        var backRowSetterAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, gassedWs1, new Vec3(-2.6f, 0f, -1.5f), isFrontRow: true),
            MakeSnapshot(1, setter, new Vec3(0.8f, 0f, -0.7f), isFrontRow: false),
            MakeSnapshot(2, gassedWs2, new Vec3(2.4f, 0f, -1.6f), isFrontRow: true),
            MakeSnapshot(3, gassedMb, new Vec3(0.0f, 0f, -3.2f), isFrontRow: false)
        };
        var snapBack = new CourtSnapshot(
            CourtSide.TeamA, new Vec3(0.8f, 2.2f, -0.7f), new Vec3(0f, -1f, 0f),
            teamA, teamB, backRowSetterAgents, defAgents,
            TeamOrders.Default, TeamOrders.Default, CourtSide.TeamA, false, 2);

        var freeDecision = OffenseDecision.DecideSetExecution(
            snapBack, setterIndex: 1, attackerIndex: 0, decoyIndex: -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet,
            offensePlan: null, inSystem: true, court: court, rng: new Random(11));

        Assert.True(freeDecision.IsFreeBall);
        Assert.NotNull(freeDecision.FreeBallShot);
        Assert.Contains(freeDecision.Trace.Steps, s => s.Summary.Contains("WIT+ FREEBALL"));

        // Front-row setter with no viable spikers -> falls back to Setter Dump
        var frontRowSetterAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, gassedWs1, new Vec3(-2.6f, 0f, -1.5f), isFrontRow: true),
            MakeSnapshot(1, setter, new Vec3(0.8f, 0f, -0.7f), isFrontRow: true),
            MakeSnapshot(2, gassedWs2, new Vec3(2.4f, 0f, -3.2f), isFrontRow: false),
            MakeSnapshot(3, gassedMb, new Vec3(0.0f, 0f, -3.2f), isFrontRow: false)
        };
        var snapFront = new CourtSnapshot(
            CourtSide.TeamA, new Vec3(0.8f, 2.2f, -0.7f), new Vec3(0f, -1f, 0f),
            teamA, teamB, frontRowSetterAgents, defAgents,
            TeamOrders.Default, TeamOrders.Default, CourtSide.TeamA, false, 2);

        var dumpDecision = OffenseDecision.DecideSetExecution(
            snapFront, setterIndex: 1, attackerIndex: 0, decoyIndex: -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet,
            offensePlan: null, inSystem: false, court: court, rng: new Random(11));

        Assert.True(dumpDecision.IsSetterDump);
        Assert.NotNull(dumpDecision.DumpShot);
    }

    [Fact]
    public void LowWitSetter_MisreadsFatiguedSpikerAndForcesSetToPlannedTarget()
    {
        var court = CourtSpec.Default4v4;
        var lowWitSetter = new PlayerDef("s", "S1", Role.Setter, new PlayerStats(55f, 58f, 58f, 58f, 38f), PlayerHabits.Medium);
        var exhaustedWs = new PlayerDef(
            "ws1", "WS1", Role.WingSpiker,
            new PlayerStats(84f, 82f, 80f, 82f, 75f, StaminaRatio: 0.08f),
            PlayerHabits.Medium,
            Body: new BodyProfile(1.82f));
        var freshWs = new PlayerDef(
            "ws2", "WS2", Role.WingSpiker,
            new PlayerStats(86f, 84f, 84f, 84f, 80f, StaminaRatio: 0.95f),
            PlayerHabits.Medium,
            Body: new BodyProfile(1.92f));
        var mb = new PlayerDef("mb1", "MB1", Role.MiddleBlocker, new PlayerStats(80f, 76f, 80f, 76f, 70f));

        var teamA = new TeamDef("A", CourtSide.TeamA, new[] { exhaustedWs, lowWitSetter, freshWs, mb });
        var teamB = TeamPresets.CreateMedium(CourtSide.TeamB);

        var activeAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, exhaustedWs, new Vec3(-2.6f, 0f, -1.5f), isFrontRow: true),
            MakeSnapshot(1, lowWitSetter, new Vec3(0.8f, 0f, -0.7f), isFrontRow: false),
            MakeSnapshot(2, freshWs, new Vec3(2.4f, 0f, -1.6f), isFrontRow: true),
            MakeSnapshot(3, mb, new Vec3(0.0f, 0f, -3.2f), isFrontRow: false)
        };
        var defAgents = new List<AgentSnapshot>
        {
            MakeSnapshot(0, teamB.Roster[0], new Vec3(-2.2f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(1, teamB.Roster[1], new Vec3(0.6f, 0f, 0.7f), isFrontRow: true),
            MakeSnapshot(2, teamB.Roster[2], new Vec3(2.0f, 0f, 3.6f), isFrontRow: false),
            MakeSnapshot(3, teamB.Roster[3], new Vec3(-1.5f, 0f, 3.6f), isFrontRow: false)
        };

        var snap = new CourtSnapshot(
            CourtSide.TeamA, new Vec3(0.8f, 2.2f, -0.7f), new Vec3(0f, -1f, 0f),
            teamA, teamB, activeAgents, defAgents,
            TeamOrders.Default, TeamOrders.Default, CourtSide.TeamA, false, 2);

        var decision = OffenseDecision.DecideSetExecution(
            snap, setterIndex: 1, attackerIndex: 0, decoyIndex: -1,
            AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet,
            offensePlan: null, inSystem: true, court: court, rng: new Random(5));

        Assert.False(decision.IsFreeBall);
        Assert.Equal(0, decision.SelectedAttackerIndex);
        Assert.NotNull(decision.SetPlan);
        // Low-Wit setter overshoots above the exhausted spiker's real live strike apex
        float liveApex = JumpTiming.ComputeAttackerStrikeApexY(activeAgents[0].Profile, activeAgents[0].EffectiveRigConfig, 0.85f);
        Assert.True(decision.SetPlan!.Value.ContactTarget.Y > liveApex - court.BallRadius + 0.05f);
        Assert.Contains(decision.Trace.Steps, s => s.Summary.Contains("WIT- MISREAD"));
    }

    [Fact]
    public void BalanceJson_MatchesStatScalingConfigDefaults()
    {
        string? dir = AppContext.BaseDirectory;
        string? balancePath = null;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = Path.Combine(dir, "godot", "config", "balance.json");
            if (File.Exists(candidate))
            {
                balancePath = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(balancePath);
        var loaded = StatScalingConfig.LoadFromJsonFile(balancePath!);
        Assert.Equal(StatScalingConfig.Default, loaded);
    }

    [Fact]
    public void SoleSetter_YieldsFirstTouchToNearbyPasser_SoSetterStaysFreeForSet()
    {
        var team = TeamPresets.CreateHigh(CourtSide.TeamA, TeamComp.Balanced);
        // Balanced roster: [0]=WS1, [1]=S1, [2]=WS2, [3]=MB1
        var ballSpot = new Vec3(0.4f, 0f, -3.2f);
        var positions = new Vec3[]
        {
            new(-0.9f, 0f, -3.6f), // WS1 slightly farther than S1
            new(0.4f, 0f, -2.5f),  // S1 closer (0.7m) with higher Agility & Wit
            new(2.2f, 0f, -4.5f),
            new(-2.0f, 0f, -1.2f)
        };
        var spots = new Vec3?[] { ballSpot, ballSpot, ballSpot, ballSpot };

        var coord = PlayerPerception.ResolveReceiverCoordination(
            team, positions, spots, soleSetterReceivePenaltySec: MatchTuning.Default.SoleSetterReceivePenaltySec);

        // Sole Setter must yield Touch 1 to WS1 so S1 stays free for Touch 2
        Assert.Equal(0, coord.PrimaryIndex);
        Assert.NotEqual(Role.Setter, team.Roster[coord.PrimaryIndex].Role);
    }

    [Fact]
    public void SoftVsHardReceiveRecovery_ScalesWithBallSpeedAndLiveStats()
    {
        var freshElite = new PlayerStats(80f, 92f, 85f, 90f, 85f, StaminaRatio: 1.0f).ToPhysicalProfile();
        var tiredMed = new PlayerStats(60f, 55f, 60f, 55f, 60f, StaminaRatio: 0.15f).ToPhysicalProfile();

        float eliteSoft = freshElite.ComputeReceiveRecoverySec(8f);
        float eliteHard = freshElite.ComputeReceiveRecoverySec(23f);
        float tiredHard = tiredMed.ComputeReceiveRecoverySec(23f);

        Assert.True(eliteHard > eliteSoft + 0.12f);
        Assert.True(tiredHard > eliteHard + 0.12f);
    }
}
