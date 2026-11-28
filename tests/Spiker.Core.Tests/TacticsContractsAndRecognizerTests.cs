using System.Text.Json;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Xunit;

namespace Spiker.Core.Tests;

public class TacticsContractsAndRecognizerTests
{
    [Fact]
    public void TempoLadderTuning_CoversAllSixTemposWithExpectedFlightAndJumpTiming()
    {
        var cfg = TempoLadderTuning.Default;
        var allTempos = Enum.GetValues<AttackTempo>();
        Assert.Equal(6, allTempos.Length);

        foreach (AttackTempo tempo in allTempos)
        {
            var profile = cfg.GetProfile(tempo);
            Assert.NotNull(profile);
            Assert.Equal(tempo, profile.Tempo);
            Assert.True(profile.TargetFlightTimeSec > 0f);
            Assert.True(profile.ApexMarginMeters > 0f);
            Assert.True(profile.HitWindowHorizMeters > 0f);
            Assert.True(profile.HitWindowVertMarginMeters > 0f);
        }

        // Fast front-row tempos use flight-time solve; higher tempos use apex-height solve
        var minus = cfg.GetProfile(AttackTempo.MinusTempo);
        var quick = cfg.GetProfile(AttackTempo.FirstQuick);
        var slide = cfg.GetProfile(AttackTempo.Slide);
        var shoot = cfg.GetProfile(AttackTempo.SecondShoot);
        var pipe = cfg.GetProfile(AttackTempo.BackRowPipe);
        var high = cfg.GetProfile(AttackTempo.ThirdHigh);

        Assert.True(minus.UseFlightTimeSolve);
        Assert.True(quick.UseFlightTimeSolve);
        Assert.True(slide.UseFlightTimeSolve);
        Assert.False(shoot.UseFlightTimeSolve);
        Assert.False(pipe.UseFlightTimeSolve);
        Assert.False(high.UseFlightTimeSolve);

        // Minus Tempo fires into the airborne hitter's hand in 0.28..0.34s with positive pre-jump lead
        Assert.InRange(minus.TargetFlightTimeSec, cfg.MinusTargetFlightMinSec, cfg.MinusTargetFlightMaxSec);
        Assert.InRange(minus.TargetFlightTimeSec, 0.28f, 0.34f);
        Assert.True(minus.JumpLeadBeforeSetSec > 0f);
        Assert.True(quick.JumpLeadBeforeSetSec > 0f);
        Assert.True(slide.JumpLeadBeforeSetSec > 0f);
        Assert.True(shoot.JumpLeadBeforeSetSec < 0f);
        Assert.True(pipe.JumpLeadBeforeSetSec < 0f);
        Assert.True(high.JumpLeadBeforeSetSec < 0f);

        // High-tier Minus Tempo gates and ordered flight duration ladder
        Assert.True(cfg.MinusMinSetterWit >= 80f);
        Assert.True(cfg.MinusMinQuickHabit >= 0.70f);
        Assert.True(minus.TargetFlightTimeSec < quick.TargetFlightTimeSec);
        Assert.True(quick.TargetFlightTimeSec < slide.TargetFlightTimeSec);
        Assert.True(slide.TargetFlightTimeSec < shoot.TargetFlightTimeSec);
        Assert.True(shoot.TargetFlightTimeSec < pipe.TargetFlightTimeSec);
        Assert.True(pipe.TargetFlightTimeSec < high.TargetFlightTimeSec);
    }

    [Fact]
    public void CentralizedConfigs_RoundTripThroughSystemTextJson()
    {
        var customTempo = TempoLadderTuning.Default with
        {
            MinusMinSetterWit = 84f,
            MinusTempo = TempoLadderTuning.DefaultMinusTempo with { TargetFlightTimeSec = 0.30f }
        };
        var tempoJson = JsonSerializer.Serialize(customTempo);
        var tempoDeserialized = JsonSerializer.Deserialize<TempoLadderTuning>(tempoJson);
        Assert.NotNull(tempoDeserialized);
        Assert.Equal(84f, tempoDeserialized!.MinusMinSetterWit);
        Assert.Equal(0.30f, tempoDeserialized.GetProfile(AttackTempo.MinusTempo).TargetFlightTimeSec);

        var customFunnel = FunnelTuning.Default with { FunnelBlockShiftRatio = 0.12f, FunnelMinBlockerWit = 66f };
        var funnelDeserialized = JsonSerializer.Deserialize<FunnelTuning>(JsonSerializer.Serialize(customFunnel));
        Assert.Equal(customFunnel, funnelDeserialized);

        var customServe = ServeTargetTuning.Default with { ShortServeDepthRatioOfAttackLine = 0.75f };
        var serveDeserialized = JsonSerializer.Deserialize<ServeTargetTuning>(JsonSerializer.Serialize(customServe));
        Assert.Equal(customServe, serveDeserialized);

        var customDumpTool = DumpToolTuning.Default with { ToolEdgeTargetFracOfHalfWidth = 0.78f };
        var dumpToolDeserialized = JsonSerializer.Deserialize<DumpToolTuning>(JsonSerializer.Serialize(customDumpTool));
        Assert.Equal(customDumpTool, dumpToolDeserialized);

        var customPhysics = ContactPhysicsTuning.Default with { TipSpeedThreshold = 12.2f };
        var physicsDeserialized = JsonSerializer.Deserialize<ContactPhysicsTuning>(JsonSerializer.Serialize(customPhysics));
        Assert.Equal(customPhysics, physicsDeserialized);

        var customRec = PlayRecognitionTuning.Default with { MinusTempoKillMorale = 0.20f };
        var recDeserialized = JsonSerializer.Deserialize<PlayRecognitionTuning>(JsonSerializer.Serialize(customRec));
        Assert.Equal(customRec, recDeserialized);
    }

    [Fact]
    public void NormalizedRatios_ScaleCleanlyAcrossCourtSpecs()
    {
        var courts = new[]
        {
            new CourtSpec(Width: 6f, Length: 12f, AttackLineDistance: 2.0f),
            CourtSpec.Default4v4,
            new CourtSpec(Width: 9f, Length: 18f, AttackLineDistance: 3.0f)
        };

        var funnel = FunnelTuning.Default;
        var serve = ServeTargetTuning.Default;
        var dump = DumpToolTuning.Default;

        Assert.InRange(funnel.FunnelBlockShiftRatio, 0.01f, 0.5f);
        Assert.InRange(funnel.DiggerOpenLaneDepthRatio, 0.1f, 1.0f);
        Assert.InRange(funnel.DiggerOpenLaneLateralRatio, 0.1f, 1.0f);
        Assert.InRange(funnel.DiggerTipCoverDepthRatio, 0.05f, 1.0f);
        Assert.InRange(funnel.DiggerTipCoverLateralRatio, 0.05f, 1.0f);
        Assert.InRange(serve.ShortServeDepthRatioOfAttackLine, 0.1f, serve.ShortServeMaxDepthRatioOfAttackLine);
        Assert.InRange(serve.SeamTargetMixRatio, 0.1f, 0.9f);
        Assert.InRange(dump.ToolEdgeTargetFracOfHalfWidth, 0.52f, 1.0f);

        foreach (var court in courts)
        {
            float blockShift = court.HalfWidth * funnel.FunnelBlockShiftRatio;
            float openDiggerZ = court.HalfLength * funnel.DiggerOpenLaneDepthRatio;
            float openDiggerX = court.HalfWidth * funnel.DiggerOpenLaneLateralRatio;
            float tipCoverZ = court.HalfLength * funnel.DiggerTipCoverDepthRatio;
            float shortServeZ = court.AttackLineDistance * serve.ShortServeDepthRatioOfAttackLine;
            float dumpTargetZ = court.HalfLength * dump.SetterDumpTargetDepthRatio;

            foreach (float v in new[] { blockShift, openDiggerZ, openDiggerX, tipCoverZ, shortServeZ, dumpTargetZ })
            {
                Assert.True(float.IsFinite(v) && !float.IsNaN(v) && v > 0f);
            }

            Assert.True(shortServeZ < court.AttackLineDistance);
            Assert.True(court.IsInBounds(new Vec3(openDiggerX, 0f, openDiggerZ)));
            Assert.True(court.IsInBounds(new Vec3(0f, 0f, dumpTargetZ)));
        }

        // Exact 0.40m shift on Default4v4 (HalfWidth = 4.0m)
        Assert.Equal(0.40f, CourtSpec.Default4v4.HalfWidth * funnel.FunnelBlockShiftRatio, 3);
    }

    [Fact]
    public void TeamOrders_PreservesPositionalAndNamedBackwardCompatibility()
    {
        var def = new TeamOrders();
        var oneArg = new TeamOrders(ServeOrder.Jump);
        var twoArg = new TeamOrders(ServeOrder.Float, SpikeAimOrder.Line);
        var threeArg = new TeamOrders(ServeOrder.Jump, SpikeAimOrder.Cross, BlockOrder.Commit);
        var named = new TeamOrders(SpikeAim: SpikeAimOrder.Tip);
        var full = new TeamOrders(
            ServeOrder.Jump,
            SpikeAimOrder.Auto,
            BlockOrder.Read,
            BlockFunnelOrder.TakeCross,
            ServeTargetOrder.Seam);

        Assert.Equal(BlockFunnelOrder.Auto, def.BlockFunnel);
        Assert.Equal(ServeTargetOrder.Auto, def.ServeTarget);
        Assert.Equal(BlockFunnelOrder.Auto, oneArg.BlockFunnel);
        Assert.Equal(ServeTargetOrder.Auto, oneArg.ServeTarget);
        Assert.Equal(BlockFunnelOrder.Auto, twoArg.BlockFunnel);
        Assert.Equal(ServeTargetOrder.Auto, twoArg.ServeTarget);
        Assert.Equal(BlockFunnelOrder.Auto, threeArg.BlockFunnel);
        Assert.Equal(ServeTargetOrder.Auto, threeArg.ServeTarget);
        Assert.Equal(BlockFunnelOrder.Auto, named.BlockFunnel);
        Assert.Equal(ServeTargetOrder.Auto, named.ServeTarget);
        Assert.Equal(BlockFunnelOrder.TakeCross, full.BlockFunnel);
        Assert.Equal(ServeTargetOrder.Seam, full.ServeTarget);
    }

    [Fact]
    public void PlayRecognizer_RecognizesAllSixNewPlayKinds_PrecedenceAndCustomTuning()
    {
        var cfg = PlayRecognitionTuning.Default;

        var whiff = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamB, CourtSide.TeamA, LandedInBounds: false, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            AttackTempo.MinusTempo, LastAttackWasTip: false, WasFault: false, WasMinusTempoWhiff: true));
        Assert.Equal(RecognizedPlayKind.WhiffError, whiff.Kind);
        Assert.Equal("WHIFF!", whiff.Callout);
        Assert.Equal(cfg.WhiffErrorMorale, whiff.WinnerMoraleBonus);

        var seamAce = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: true,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            null, LastAttackWasTip: false, WasFault: false, WasSeamServe: true));
        Assert.Equal(RecognizedPlayKind.SeamAce, seamAce.Kind);
        Assert.Equal("SEAM ACE!", seamAce.Callout);
        Assert.Equal(cfg.SeamAceMorale, seamAce.WinnerMoraleBonus);

        // Precedence: ClippedNetOnFinalFlight still beats WasSeamServe -> LetAce
        var letBeatsSeam = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: true,
            ClippedNetOnFinalFlight: true, WasBlockedOnFinalExchange: false,
            null, LastAttackWasTip: false, WasFault: false, WasSeamServe: true));
        Assert.Equal(RecognizedPlayKind.LetAce, letBeatsSeam.Kind);

        var minusKill = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            AttackTempo.MinusTempo, LastAttackWasTip: false, WasFault: false));
        Assert.Equal(RecognizedPlayKind.MinusTempoKill, minusKill.Kind);
        Assert.Equal("MINUS TEMPO!", minusKill.Callout);
        Assert.Equal(cfg.MinusTempoKillMorale, minusKill.WinnerMoraleBonus);

        var slideKill = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            AttackTempo.Slide, LastAttackWasTip: false, WasFault: false, LastAttackWasBackSet: true));
        Assert.Equal(RecognizedPlayKind.SlideKill, slideKill.Kind);
        Assert.Equal("SLIDE KILL!", slideKill.Callout);
        Assert.Equal(cfg.SlideKillMorale, slideKill.WinnerMoraleBonus);

        // Precedence: SetterDump beats LastAttackWasTip
        var dumpBeatsTip = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            AttackTempo.ThirdHigh, LastAttackWasTip: true, WasFault: false, LastAttackWasDump: true));
        Assert.Equal(RecognizedPlayKind.SetterDumpKill, dumpBeatsTip.Kind);
        Assert.Equal("SETTER DUMP!", dumpBeatsTip.Callout);
        Assert.Equal(cfg.SetterDumpKillMorale, dumpBeatsTip.WinnerMoraleBonus);

        var backSetKill = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamB, CourtSide.TeamB, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            AttackTempo.SecondShoot, LastAttackWasTip: false, WasFault: false, LastAttackWasBackSet: true));
        Assert.Equal(RecognizedPlayKind.BackSetKill, backSetKill.Kind);
        Assert.Equal("BACK-SET KILL!", backSetKill.Callout);
        Assert.Equal(cfg.BackSetKillMorale, backSetKill.WinnerMoraleBonus);

        // Custom PlayRecognitionTuning override
        var customTuning = cfg with { MinusTempoKillMorale = 0.25f };
        var customMinus = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false,
            AttackTempo.MinusTempo, LastAttackWasTip: false, WasFault: false), customTuning);
        Assert.Equal(0.25f, customMinus.WinnerMoraleBonus);
    }

    [Fact]
    public void MatchBoxScore_TracksAllP18Counters_AndFormatsConciseHudLine()
    {
        var box = new MatchBoxScore();
        var cfg = PlayRecognitionTuning.Default;

        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.MinusTempoKill, "MINUS TEMPO!", cfg.MinusTempoKillMorale));
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.SlideKill, "SLIDE KILL!", cfg.SlideKillMorale));
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.SetterDumpKill, "SETTER DUMP!", cfg.SetterDumpKillMorale));
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.BackSetKill, "BACK-SET KILL!", cfg.BackSetKillMorale));
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.BlockOutTool, "BLOCK-OUT (TOOL)!", cfg.BlockOutToolMorale));
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.SeamAce, "SEAM ACE!", cfg.SeamAceMorale));
        box.RecordPlay(CourtSide.TeamB, new RecognizedPlay(RecognizedPlayKind.WhiffError, "WHIFF!", cfg.WhiffErrorMorale));

        Assert.Equal(5, box.TeamA.Kills);
        Assert.Equal(1, box.TeamA.MinusKills);
        Assert.Equal(1, box.TeamA.SlideKills);
        Assert.Equal(1, box.TeamA.Dumps);
        Assert.Equal(1, box.TeamA.BackSetKills);
        Assert.Equal(1, box.TeamA.Tools);
        Assert.Equal(1, box.TeamA.Aces);
        Assert.Equal(1, box.TeamA.SeamAces);
        Assert.Equal(1, box.TeamA.Errors);
        Assert.Equal(1, box.TeamA.Whiffs);

        Assert.Equal(0, box.TeamB.Kills);
        Assert.Equal(0, box.TeamB.Errors);
        Assert.Equal(0, box.TeamB.Whiffs);

        string hud = box.FormatHudLine();
        Assert.StartsWith("BOX  A:", hud);
        Assert.Contains("K 5", hud);
        Assert.Contains("T 1", hud);
        Assert.Contains("DMP 1", hud);
        Assert.Contains("W 1", hud);
        Assert.Contains("B: K 0", hud);
    }

    [Fact]
    public void SharedPlanningDtos_ConstructWithExpectedFields()
    {
        var approach = new AttackerApproachPlan(
            PlayerIndex: 3,
            Tempo: AttackTempo.MinusTempo,
            Zone: QuickZone.A,
            Direction: SetDirection.FrontSet,
            Waypoints: new[] { new Vec3(0.4f, 0f, -1.2f), new Vec3(0.2f, 0f, -0.7f) },
            JumpLeadBeforeSetSec: 0.22f,
            IsPrimary: true,
            IsDecoy: false);

        var sync = new SynchronizedOffensePlan(
            PrimaryAttackerIndex: 3,
            PrimaryTempo: AttackTempo.MinusTempo,
            QuickZone: QuickZone.A,
            SetDirection: SetDirection.FrontSet,
            AllAttackerApproaches: new[] { approach });

        var setPlan = new TempoSetPlan(
            Shot: new ShotResult(new Vec3(1f, 3f, 0.5f), new Vec3(1f, 3f, 0.5f), new Vec3(0.2f, 2.8f, -0.7f)),
            ContactTarget: new Vec3(0.2f, 2.8f, -0.7f),
            EstimatedFlightSec: 0.31f,
            JumpLeadBeforeSetSec: 0.22f,
            Tempo: AttackTempo.MinusTempo,
            Zone: QuickZone.A,
            Direction: SetDirection.FrontSet);

        var whiff = new MinusTempoWhiffResult(true, 0.52f, "Set missed by 0.52m");
        var funnel = new FunnelDecision(FunnelMode.TakeCross, -0.40f, true, "FUNNEL:X");
        var digger = new DiggerAssignment(2, new Vec3(-2.2f, 0f, 4.9f), "Line");
        var overlay = new FunnelOverlayGeometry(
            FunnelMode.TakeCross,
            new Vec3(-3.0f, 0f, -0.8f),
            new Vec3(-3.0f, 0.04f, -0.8f),
            new Vec3(2.2f, 0.04f, 5.0f),
            new Vec3(1.0f, 0.04f, 5.0f),
            new Vec3(-3.0f, 0.04f, -0.8f),
            new Vec3(-2.6f, 0.04f, 5.2f),
            digger.TargetSpot);
        var defPlan = new FunnelDefensePlan(
            funnel,
            new[] { new BlockAssignment(1, new Vec3(-2.6f, 0f, 0.44f), true) },
            new[] { digger },
            overlay);
        var serveDecision = new ServeTargetDecision(ServeTargetKind.Seam, new Vec3(0f, 0.1f, 4.5f), 0, 2, "Seam");
        var dumpDecision = new SetterDumpDecision(true, new Vec3(0.8f, 0.1f, 3.0f), 2.1f, "Open middle");
        var toolDecision = new ToolAimDecision(1, new Vec3(-2.9f, 2.6f, 0.44f), new Vec3(-3.2f, 0.1f, 4.6f), -0.27f, -1f);

        Assert.Single(sync.AllAttackerApproaches);
        Assert.Equal(0.31f, setPlan.EstimatedFlightSec);
        Assert.True(whiff.IsWhiff);
        Assert.Equal(FunnelMode.TakeCross, defPlan.Decision.Mode);
        Assert.Equal(ServeTargetKind.Seam, serveDecision.Kind);
        Assert.True(dumpDecision.ShouldDump);
        Assert.Equal(-1f, toolDecision.OuterSideSign);
    }
}
