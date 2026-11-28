using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class OffenseTacticsTests
{
    private static TeamDef BuildHighSkillTeam(CourtSide side) => new(
        "High",
        side,
        new[]
        {
            new PlayerDef("hs", "Setter", Role.Setter, new PlayerStats(75, 84, 82, 85, 92), PlayerHabits.High),
            new PlayerDef("hm", "Middle", Role.MiddleBlocker, new PlayerStats(86, 88, 84, 80, 82), PlayerHabits.High),
            new PlayerDef("hw1", "Wing1", Role.WingSpiker, new PlayerStats(88, 86, 84, 84, 84), PlayerHabits.High),
            new PlayerDef("hw2", "Wing2", Role.WingSpiker, new PlayerStats(85, 84, 82, 82, 80), PlayerHabits.High)
        });

    private static TeamDef BuildMediumTeam(CourtSide side) => new(
        "Med",
        side,
        new[]
        {
            new PlayerDef("ms", "Setter", Role.Setter, new PlayerStats(55, 62, 60, 62, 68), PlayerHabits.Medium),
            new PlayerDef("mm", "Middle", Role.MiddleBlocker, new PlayerStats(62, 65, 60, 58, 60), PlayerHabits.Medium),
            new PlayerDef("mw1", "Wing1", Role.WingSpiker, new PlayerStats(64, 62, 60, 60, 58), PlayerHabits.Medium),
            new PlayerDef("mw2", "Wing2", Role.WingSpiker, new PlayerStats(60, 60, 58, 58, 56), PlayerHabits.Medium)
        });

    [Fact]
    public void MinusTempo_IsStrictlyGatedByInSystemSetterWitAndMbQuickHabit()
    {
        var court = CourtSpec.Default4v4;
        var highTeam = BuildHighSkillTeam(CourtSide.TeamA);
        var medTeam = BuildMediumTeam(CourtSide.TeamA);
        var setterPos = Formations.SetterTargetZone(CourtSide.TeamA, court);
        bool FrontAll(int idx) => idx == 0 || idx == 1 || idx == 2;

        int highMinusInSystem = 0;
        int highMinusOutOfSystem = 0;
        int medMinus = 0;

        for (int seed = 0; seed < 250; seed++)
        {
            var planHigh = RallyBrain.PlanSynchronizedOffense(highTeam, 0, setterPos, inSystem: true, court, new Random(seed), isFrontRow: FrontAll);
            if (planHigh.PrimaryTempo == AttackTempo.MinusTempo) highMinusInSystem++;

            var planOos = RallyBrain.PlanSynchronizedOffense(highTeam, 0, setterPos, inSystem: false, court, new Random(seed), isFrontRow: FrontAll);
            if (planOos.PrimaryTempo == AttackTempo.MinusTempo) highMinusOutOfSystem++;

            var planMed = RallyBrain.PlanSynchronizedOffense(medTeam, 0, setterPos, inSystem: true, court, new Random(seed), isFrontRow: FrontAll);
            if (planMed.PrimaryTempo == AttackTempo.MinusTempo) medMinus++;
        }

        Assert.True(highMinusInSystem > 10, $"Expected high-tier In-System team to trigger MinusTempo, got {highMinusInSystem}");
        Assert.Equal(0, highMinusOutOfSystem);
        Assert.Equal(0, medMinus);
    }

    [Fact]
    public void PlanSynchronizedOffense_EmitsAllEligibleAttackersWithSlideAndQuickZones()
    {
        var court = CourtSpec.Default4v4;
        var highTeam = BuildHighSkillTeam(CourtSide.TeamA);
        var setterPos = Formations.SetterTargetZone(CourtSide.TeamA, court);
        bool Front(int idx) => idx == 0 || idx == 1 || idx == 2;

        var seenTempos = new HashSet<AttackTempo>();
        var seenZones = new HashSet<QuickZone>();
        bool sawBackSet = false;
        bool sawSlideWaypoints = false;

        for (int seed = 0; seed < 400; seed++)
        {
            var plan = RallyBrain.PlanSynchronizedOffense(highTeam, 0, setterPos, inSystem: true, court, new Random(seed), isFrontRow: Front);
            Assert.Equal(3, plan.AllAttackerApproaches.Count);
            Assert.Single(plan.AllAttackerApproaches, a => a.IsPrimary);
            Assert.Equal(2, plan.AllAttackerApproaches.Count(a => a.IsDecoy));

            seenTempos.Add(plan.PrimaryTempo);
            if (plan.PrimaryTempo is AttackTempo.FirstQuick or AttackTempo.MinusTempo)
                seenZones.Add(plan.QuickZone);
            if (plan.SetDirection == SetDirection.BackSet)
                sawBackSet = true;
            if (plan.PrimaryTempo == AttackTempo.Slide)
            {
                var primary = plan.AllAttackerApproaches.Single(a => a.IsPrimary);
                Assert.Equal(3, primary.Waypoints.Count);
                sawSlideWaypoints = true;
            }
        }

        Assert.Contains(AttackTempo.MinusTempo, seenTempos);
        Assert.Contains(AttackTempo.FirstQuick, seenTempos);
        Assert.Contains(AttackTempo.Slide, seenTempos);
        Assert.Contains(AttackTempo.SecondShoot, seenTempos);
        Assert.Contains(AttackTempo.BackRowPipe, seenTempos);
        Assert.True(seenZones.Count >= 2, "Expected Quick zones A/B/C to be sampled");
        Assert.True(sawBackSet, "Expected Back-Set direction on Slide/Quick C/Right-side");
        Assert.True(sawSlideWaypoints, "Expected 3 curved waypoints for Slide");
    }

    [Fact]
    public void ComputeTempoSet_MinusTempoUsesFastFlatFlightWindowAndStrictLadderOrder()
    {
        var court = CourtSpec.Default4v4;
        var team = BuildHighSkillTeam(CourtSide.TeamA);
        var setter = team.Roster[0];
        var mb = team.Roster[1];
        var wing = team.Roster[2];
        var ballPos = new Vec3(0.6f, 2.2f, -1.2f);
        var quickSpot = Formations.QuickZoneSpot(CourtSide.TeamA, QuickZone.A, ballPos, court);
        var wingSpot = Formations.AttackSpot(team, 2, court, isFrontRow: true);

        var minus = RallyBrain.ComputeTempoSet(setter, mb, ballPos, quickSpot, AttackTempo.MinusTempo, QuickZone.A, SetDirection.FrontSet, court, new Random(1));
        var quick = RallyBrain.ComputeTempoSet(setter, mb, ballPos, quickSpot, AttackTempo.FirstQuick, QuickZone.A, SetDirection.FrontSet, court, new Random(1));
        var shoot = RallyBrain.ComputeTempoSet(setter, wing, ballPos, wingSpot, AttackTempo.SecondShoot, QuickZone.A, SetDirection.FrontSet, court, new Random(1));
        var high = RallyBrain.ComputeTempoSet(setter, wing, ballPos, wingSpot, AttackTempo.ThirdHigh, QuickZone.A, SetDirection.FrontSet, court, new Random(1));

        Assert.InRange(minus.EstimatedFlightSec, TempoLadderTuning.Default.MinusTargetFlightMinSec, TempoLadderTuning.Default.MinusTargetFlightMaxSec);
        Assert.True(minus.JumpLeadBeforeSetSec > 0f, "Minus Tempo attacker must jump BEFORE setter touch");
        Assert.True(minus.EstimatedFlightSec < quick.EstimatedFlightSec);
        Assert.True(quick.EstimatedFlightSec < shoot.EstimatedFlightSec);
        Assert.True(shoot.EstimatedFlightSec < high.EstimatedFlightSec);
    }

    [Fact]
    public void EvaluateMinusTempoContact_CleanContactVsRealWhiffOnErrorDrift()
    {
        var attackerPos = new Vec3(-0.2f, 0.7f, -0.9f);
        float reach = 3.05f;
        var intended = new Vec3(-0.2f, 2.95f, -0.9f);

        var clean = RallyBrain.EvaluateMinusTempoContact(new Vec3(-0.15f, 2.90f, -0.85f), attackerPos, reach, intended);
        Assert.False(clean.IsWhiff);

        var drifted = RallyBrain.EvaluateMinusTempoContact(new Vec3(1.15f, 2.90f, -0.85f), attackerPos, reach, intended);
        Assert.True(drifted.IsWhiff);
        Assert.Equal("SET DRIFT", drifted.Reason);

        var tooHigh = RallyBrain.EvaluateMinusTempoContact(new Vec3(-0.2f, 3.45f, -0.9f), attackerPos, reach, intended);
        Assert.True(tooHigh.IsWhiff);
        Assert.Equal("SET TOO HIGH", tooHigh.Reason);
    }

    [Fact]
    public void EvaluateSetterDump_RequiresFrontRowInSystemHighWitAndOpenBlockers()
    {
        var court = CourtSpec.Default4v4;
        var highTeam = BuildHighSkillTeam(CourtSide.TeamA);
        var setterPos = new Vec3(0.7f, 0f, -1.1f);
        var ballPos = new Vec3(0.7f, 2.3f, -1.1f);
        var farBlockers = new[] { new Vec3(-2.6f, 0f, 0.5f), new Vec3(-1.8f, 0f, 0.5f) };
        var sealedBlockers = new[] { new Vec3(0.6f, 0f, 0.5f) };

        // Back-row setter cannot dump
        var backRow = RallyBrain.EvaluateSetterDump(highTeam, 0, setterPos, setterIsFrontRow: false, inSystem: true, ballPos, farBlockers, court, new Random(1));
        Assert.False(backRow.ShouldDump);

        // Sealed blocker prevents dump
        var sealedRes = RallyBrain.EvaluateSetterDump(highTeam, 0, setterPos, setterIsFrontRow: true, inSystem: true, ballPos, sealedBlockers, court, new Random(1));
        Assert.False(sealedRes.ShouldDump);

        // Open pocket with front-row high-Wit setter triggers dumps
        int dumps = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            var res = RallyBrain.EvaluateSetterDump(highTeam, 0, setterPos, setterIsFrontRow: true, inSystem: true, ballPos, farBlockers, court, new Random(seed));
            if (res.ShouldDump)
            {
                dumps++;
                Assert.True(res.TargetSpot.Z > 0f, "Dump from TeamA must target TeamB court (+Z)");
                Assert.True(court.IsInBounds(res.TargetSpot));
            }
        }
        Assert.True(dumps > 10, $"Expected front-row high-Wit setter to dump into open pocket, got {dumps}");
    }

    [Fact]
    public void ChooseServeTarget_HighWitTargetsSeamWeakAndShortInBounds()
    {
        var court = CourtSpec.Default4v4;
        var highTeam = BuildHighSkillTeam(CourtSide.TeamA);
        var server = highTeam.Roster[0]; // Wit 92
        var lowServer = BuildMediumTeam(CourtSide.TeamA).Roster[3]; // Wit 56 < 64

        // Receiving team on TeamB (+Z) with one deliberately weak passer at index 2
        var recvTeam = new TeamDef("Recv", CourtSide.TeamB, new[]
        {
            new PlayerDef("r0", "R0", Role.Setter, new PlayerStats(60, 70, 70, 82, 80)),
            new PlayerDef("r1", "R1", Role.MiddleBlocker, new PlayerStats(65, 70, 70, 78, 76)),
            new PlayerDef("r2", "WeakPasser", Role.WingSpiker, new PlayerStats(75, 65, 65, 32, 35)),
            new PlayerDef("r3", "R3", Role.WingSpiker, new PlayerStats(70, 70, 70, 80, 78))
        });
        var recvPositions = new[]
        {
            new Vec3(-1.4f, 0f, 5.2f),
            new Vec3(1.2f, 0f, 5.2f),
            new Vec3(-2.6f, 0f, 5.6f),
            new Vec3(2.2f, 0f, 2.6f)
        };

        // Low-Wit server stays Balanced
        var lowDecision = RallyBrain.ChooseServeTarget(lowServer, CourtSide.TeamA, recvTeam, recvPositions, court, new Random(1));
        Assert.Equal(ServeTargetKind.Balanced, lowDecision.Kind);

        // Explicit Seam lands between two adjacent passers
        var seam = RallyBrain.ChooseServeTarget(server, CourtSide.TeamA, recvTeam, recvPositions, court, new Random(1), ServeTargetOrder.Seam);
        Assert.Equal(ServeTargetKind.Seam, seam.Kind);
        Assert.True(court.IsInBounds(seam.AimPoint));
        Assert.True(seam.PrimaryTargetIndex >= 0 && seam.SecondaryTargetIndex >= 0);

        // Explicit Weak targets index 2 (lowest Flexibility/Wit)
        var weak = RallyBrain.ChooseServeTarget(server, CourtSide.TeamA, recvTeam, recvPositions, court, new Random(1), ServeTargetOrder.Weak);
        Assert.Equal(ServeTargetKind.Weak, weak.Kind);
        Assert.Equal(2, weak.PrimaryTargetIndex);
        Assert.True(court.IsInBounds(weak.AimPoint));

        // Explicit Short lands strictly in front of opponent's 3m Attack Line
        var shortServe = RallyBrain.ChooseServeTarget(server, CourtSide.TeamA, recvTeam, recvPositions, court, new Random(1), ServeTargetOrder.Short);
        Assert.Equal(ServeTargetKind.Short, shortServe.Kind);
        Assert.True(shortServe.AimPoint.Z > 0f && shortServe.AimPoint.Z < court.AttackLineDistance);

        // ComputeServe honors tactical aim point
        var shot = RallyBrain.ComputeServe(server, CourtSide.TeamA, court, new Random(2), targetDecision: shortServe);
        Assert.Equal(shortServe.AimPoint.X, shot.AimPoint.X, 3);
        Assert.Equal(shortServe.AimPoint.Z, shot.AimPoint.Z, 3);
    }

    [Fact]
    public void ChooseToolAim_TargetsOuterToolEdgeZoneClassifiedByBlockBrain()
    {
        var court = CourtSpec.Default4v4;
        var highWing = BuildHighSkillTeam(CourtSide.TeamA).Roster[2]; // Tool habit 0.80, Wit 84
        var rawWing = new PlayerDef("raw", "Raw", Role.WingSpiker, new PlayerStats(70, 70, 70, 50, 50), PlayerHabits.Raw);

        var contactPos = new Vec3(-2.6f, 3.0f, -0.9f);
        var doubleBlock = new[]
        {
            new Vec3(-2.55f, 0f, 0.45f),
            new Vec3(-1.75f, 0f, 0.45f)
        };

        // Raw player never attempts intentional Tool
        for (int seed = 0; seed < 30; seed++)
            Assert.Null(RallyBrain.ChooseToolAim(rawWing, contactPos, CourtSide.TeamA, doubleBlock, court, new Random(seed)));

        // High-Tool, high-Wit attacker deliberately aims into BlockBrain's ToolEdge zone
        ToolAimDecision? found = null;
        for (int seed = 0; seed < 60 && found == null; seed++)
            found = RallyBrain.ChooseToolAim(highWing, contactPos, CourtSide.TeamA, doubleBlock, court, new Random(seed));

        Assert.NotNull(found);
        var localOffset = new Vec3(found.Value.EdgeOffsetX, 0f, 0f);
        Assert.Equal(BlockContactKind.ToolEdge, BlockBrain.ClassifyBlockContact(localOffset));

        var toolShot = RallyBrain.ComputeToolSpike(highWing, contactPos, found.Value, court, new Random(5));
        Assert.True(toolShot.IdealVelocity.Z > 0f, "Tool spike from TeamA must cross net toward +Z");
    }
}
