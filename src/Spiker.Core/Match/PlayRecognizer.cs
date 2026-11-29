using Spiker.Core.Court;

namespace Spiker.Core.Match;

public enum RecognizedPlayKind
{
    None,
    ServiceAce,
    LetAce,
    SeamAce,
    MinusTempoKill,
    FirstTempoKill,
    SlideKill,
    PipeKill,
    SetterDumpKill,
    BackSetKill,
    TipKill,
    SpikeKill,
    StuffBlockKill,
    BlockOutTool,
    OpponentError,
    WhiffError
}

public readonly record struct RallyOutcomeContext(
    CourtSide Winner,
    CourtSide LastTouchSide,
    bool LandedInBounds,
    bool WasServeOnly,
    bool ClippedNetOnFinalFlight,
    bool WasBlockedOnFinalExchange,
    AttackTempo? LastAttackTempo,
    bool LastAttackWasTip,
    bool WasFault,
    bool LastAttackWasDump = false,
    bool LastAttackWasBackSet = false,
    bool WasSeamServe = false,
    bool WasMinusTempoWhiff = false
);

public readonly record struct RecognizedPlay(
    RecognizedPlayKind Kind,
    string Callout,
    float WinnerMoraleBonus
);

/// <summary>
/// Pure emergent play recognizer: inspects real physical rally outcomes (never drives or forces them)
/// to award Morale bonuses, HUD callouts, and Box Score credit.
/// </summary>
public static class PlayRecognizer
{
    public static RecognizedPlay Recognize(RallyOutcomeContext ctx, PlayRecognitionTuning? tuning = null)
    {
        var cfg = tuning ?? PlayRecognitionTuning.Default;

        if (ctx.WasMinusTempoWhiff)
            return new RecognizedPlay(RecognizedPlayKind.WhiffError, "WHIFF!", cfg.WhiffErrorMorale);

        if (ctx.WasFault)
            return new RecognizedPlay(RecognizedPlayKind.OpponentError, "FAULT", cfg.OpponentErrorMorale);

        // Opponent hit OUT without a block deflection -> unforced error
        if (!ctx.LandedInBounds)
        {
            if (ctx.WasBlockedOnFinalExchange && ctx.Winner != ctx.LastTouchSide)
                return new RecognizedPlay(RecognizedPlayKind.BlockOutTool, "BLOCK-OUT (TOOL)!", cfg.BlockOutToolMorale);

            return new RecognizedPlay(RecognizedPlayKind.OpponentError, "OUT ERROR", cfg.OpponentErrorMorale);
        }

        // Ball landed IN on a court
        if (ctx.WasServeOnly)
        {
            // Serve hit the net and dropped onto the serving team's own side -> service error, NOT an ace!
            if (ctx.Winner != ctx.LastTouchSide)
            {
                string errLabel = ctx.ClippedNetOnFinalFlight ? "SERVICE NET ERROR" : "SERVICE ERROR";
                return new RecognizedPlay(RecognizedPlayKind.OpponentError, errLabel, cfg.OpponentErrorMorale);
            }

            if (ctx.ClippedNetOnFinalFlight)
                return new RecognizedPlay(RecognizedPlayKind.LetAce, "LET ACE!", cfg.LetAceMorale);

            return ctx.WasSeamServe
                ? new RecognizedPlay(RecognizedPlayKind.SeamAce, "SEAM ACE!", cfg.SeamAceMorale)
                : new RecognizedPlay(RecognizedPlayKind.ServiceAce, "SERVICE ACE!", cfg.ServiceAceMorale);
        }

        if (ctx.WasBlockedOnFinalExchange && ctx.Winner == ctx.LastTouchSide)
            return new RecognizedPlay(RecognizedPlayKind.StuffBlockKill, "STUFF KILL!", cfg.StuffBlockKillMorale);

        // Unblocked shot (e.g. spike/pass/set hitting the net and dropping on own court) -> error, NOT a kill!
        if (!ctx.WasBlockedOnFinalExchange && ctx.Winner != ctx.LastTouchSide)
        {
            string errLabel = ctx.ClippedNetOnFinalFlight ? "NET ERROR" : "UNFORCED ERROR";
            return new RecognizedPlay(RecognizedPlayKind.OpponentError, errLabel, cfg.OpponentErrorMorale);
        }

        if (ctx.LastAttackWasDump)
            return new RecognizedPlay(RecognizedPlayKind.SetterDumpKill, "SETTER DUMP!", cfg.SetterDumpKillMorale);

        if (ctx.LastAttackTempo == AttackTempo.MinusTempo)
            return new RecognizedPlay(RecognizedPlayKind.MinusTempoKill, "MINUS TEMPO!", cfg.MinusTempoKillMorale);

        if (ctx.LastAttackTempo == AttackTempo.Slide)
            return new RecognizedPlay(RecognizedPlayKind.SlideKill, "SLIDE KILL!", cfg.SlideKillMorale);

        if (ctx.LastAttackWasTip)
            return new RecognizedPlay(RecognizedPlayKind.TipKill, "TIP KILL!", cfg.TipKillMorale);

        if (ctx.LastAttackTempo == AttackTempo.FirstQuick)
            return new RecognizedPlay(RecognizedPlayKind.FirstTempoKill, "1ST TEMPO KILL!", cfg.FirstTempoKillMorale);

        if (ctx.LastAttackTempo == AttackTempo.BackRowPipe)
            return new RecognizedPlay(RecognizedPlayKind.PipeKill, "PIPE KILL!", cfg.PipeKillMorale);

        if (ctx.LastAttackWasBackSet)
            return new RecognizedPlay(RecognizedPlayKind.BackSetKill, "BACK-SET KILL!", cfg.BackSetKillMorale);

        return new RecognizedPlay(RecognizedPlayKind.SpikeKill, "KILL!", cfg.SpikeKillMorale);
    }
}
