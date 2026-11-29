using Spiker.Core.Court;
using Spiker.Core.Match;
using Xunit;

namespace Spiker.Core.Tests;

public class PlayRecognizerAndBoxScoreTests
{
    [Fact]
    public void RecognizesLetAce_ServiceAce_PipeKill_FirstTempo_StuffKill_AndBlockOutTool()
    {
        var letAce = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: true,
            ClippedNetOnFinalFlight: true, WasBlockedOnFinalExchange: false, null, false, false));
        Assert.Equal(RecognizedPlayKind.LetAce, letAce.Kind);

        var pipe = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false, AttackTempo.BackRowPipe, false, false));
        Assert.Equal(RecognizedPlayKind.PipeKill, pipe.Kind);

        var quick = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamA, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: false, AttackTempo.FirstQuick, false, false));
        Assert.Equal(RecognizedPlayKind.FirstTempoKill, quick.Kind);

        var stuff = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamB, CourtSide.TeamB, LandedInBounds: true, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: true, AttackTempo.ThirdHigh, false, false));
        Assert.Equal(RecognizedPlayKind.StuffBlockKill, stuff.Kind);

        var tool = PlayRecognizer.Recognize(new RallyOutcomeContext(
            CourtSide.TeamA, CourtSide.TeamB, LandedInBounds: false, WasServeOnly: false,
            ClippedNetOnFinalFlight: false, WasBlockedOnFinalExchange: true, AttackTempo.ThirdHigh, false, false));
        Assert.Equal(RecognizedPlayKind.BlockOutTool, tool.Kind);
    }

    [Fact]
    public void MatchBoxScore_AccumulatesKillsBlocksAcesDigsAndErrors()
    {
        var box = new MatchBoxScore();
        box.RecordDig(CourtSide.TeamA);
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.PipeKill, "PIPE KILL!", 0.14f));
        box.RecordPlay(CourtSide.TeamB, new RecognizedPlay(RecognizedPlayKind.StuffBlockKill, "STUFF KILL!", 0.15f));
        box.RecordPlay(CourtSide.TeamA, new RecognizedPlay(RecognizedPlayKind.LetAce, "LET ACE!", 0.14f));
        box.RecordPlay(CourtSide.TeamB, new RecognizedPlay(RecognizedPlayKind.OpponentError, "OUT ERROR", 0f));

        Assert.Equal(1, box.TeamA.Kills);
        Assert.Equal(1, box.TeamA.Aces);
        Assert.Equal(1, box.TeamA.Digs);
        Assert.Equal(1, box.TeamA.Errors);
        Assert.Equal(1, box.TeamB.Blocks);
        Assert.Contains("BOX  A:", box.FormatHudLine());
    }

    [Fact]
    public void ServeOrUnblockedShotDroppingOnOwnCourt_IsOpponentError_NotAceOrKill()
    {
        var serveNetErr = PlayRecognizer.Recognize(new RallyOutcomeContext(
            Winner: CourtSide.TeamB,
            LastTouchSide: CourtSide.TeamA,
            LandedInBounds: true,
            WasServeOnly: true,
            ClippedNetOnFinalFlight: true,
            WasBlockedOnFinalExchange: false,
            LastAttackTempo: null,
            LastAttackWasTip: false,
            WasFault: false));
        Assert.Equal(RecognizedPlayKind.OpponentError, serveNetErr.Kind);
        Assert.Equal("SERVICE NET ERROR", serveNetErr.Callout);

        var spikeNetErr = PlayRecognizer.Recognize(new RallyOutcomeContext(
            Winner: CourtSide.TeamB,
            LastTouchSide: CourtSide.TeamA,
            LandedInBounds: true,
            WasServeOnly: false,
            ClippedNetOnFinalFlight: true,
            WasBlockedOnFinalExchange: false,
            LastAttackTempo: AttackTempo.SecondShoot,
            LastAttackWasTip: false,
            WasFault: false));
        Assert.Equal(RecognizedPlayKind.OpponentError, spikeNetErr.Kind);
        Assert.Equal("NET ERROR", spikeNetErr.Callout);
    }
}
