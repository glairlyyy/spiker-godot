using Spiker.Core.Court;

namespace Spiker.Core.Match;

public enum RecognizedPlayKind
{
    None,
    ServiceAce,
    LetAce,
    FirstTempoKill,
    PipeKill,
    TipKill,
    SpikeKill,
    StuffBlockKill,
    BlockOutTool,
    OpponentError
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
    bool WasFault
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
    public static RecognizedPlay Recognize(RallyOutcomeContext ctx)
    {
        if (ctx.WasFault)
            return new RecognizedPlay(RecognizedPlayKind.OpponentError, "FAULT", 0f);

        // Opponent hit OUT without a block deflection -> unforced error
        if (!ctx.LandedInBounds)
        {
            if (ctx.WasBlockedOnFinalExchange && ctx.Winner != ctx.LastTouchSide)
                return new RecognizedPlay(RecognizedPlayKind.BlockOutTool, "BLOCK-OUT (TOOL)!", 0.12f);

            return new RecognizedPlay(RecognizedPlayKind.OpponentError, "OUT ERROR", 0f);
        }

        // Ball landed IN on the loser's court
        if (ctx.WasServeOnly)
        {
            return ctx.ClippedNetOnFinalFlight
                ? new RecognizedPlay(RecognizedPlayKind.LetAce, "LET ACE!", 0.14f)
                : new RecognizedPlay(RecognizedPlayKind.ServiceAce, "SERVICE ACE!", 0.12f);
        }

        if (ctx.WasBlockedOnFinalExchange && ctx.Winner == ctx.LastTouchSide)
            return new RecognizedPlay(RecognizedPlayKind.StuffBlockKill, "STUFF KILL!", 0.15f);

        if (ctx.LastAttackWasTip)
            return new RecognizedPlay(RecognizedPlayKind.TipKill, "TIP KILL!", 0.10f);

        return ctx.LastAttackTempo switch
        {
            AttackTempo.FirstQuick => new RecognizedPlay(RecognizedPlayKind.FirstTempoKill, "1ST TEMPO KILL!", 0.14f),
            AttackTempo.BackRowPipe => new RecognizedPlay(RecognizedPlayKind.PipeKill, "PIPE KILL!", 0.14f),
            _ => new RecognizedPlay(RecognizedPlayKind.SpikeKill, "KILL!", 0.08f)
        };
    }
}
