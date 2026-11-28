using Spiker.Core.Court;

namespace Spiker.Core.Match;

public sealed class TeamBoxStats
{
    public int Kills { get; internal set; }
    public int Blocks { get; internal set; }
    public int Aces { get; internal set; }
    public int Digs { get; internal set; }
    public int Errors { get; internal set; }
    public int Tools { get; internal set; }
}

/// <summary>
/// Live match Box Score tracking Kills, Blocks, Aces, Digs, Tools, and Errors for both teams.
/// </summary>
public sealed class MatchBoxScore
{
    public TeamBoxStats TeamA { get; } = new();
    public TeamBoxStats TeamB { get; } = new();

    public TeamBoxStats Of(CourtSide side) => side == CourtSide.TeamA ? TeamA : TeamB;

    public void RecordDig(CourtSide side) => Of(side).Digs++;

    public void RecordPlay(CourtSide winner, RecognizedPlay play)
    {
        var winStats = Of(winner);
        var loseStats = Of(winner == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA);

        switch (play.Kind)
        {
            case RecognizedPlayKind.ServiceAce:
            case RecognizedPlayKind.LetAce:
                winStats.Aces++;
                break;
            case RecognizedPlayKind.StuffBlockKill:
                winStats.Blocks++;
                break;
            case RecognizedPlayKind.BlockOutTool:
                winStats.Kills++;
                winStats.Tools++;
                break;
            case RecognizedPlayKind.FirstTempoKill:
            case RecognizedPlayKind.PipeKill:
            case RecognizedPlayKind.TipKill:
            case RecognizedPlayKind.SpikeKill:
                winStats.Kills++;
                break;
            case RecognizedPlayKind.OpponentError:
                loseStats.Errors++;
                break;
        }
    }

    public string FormatHudLine() =>
        $"BOX  A: K {TeamA.Kills} · B {TeamA.Blocks} · A {TeamA.Aces} · D {TeamA.Digs} · E {TeamA.Errors}   |   " +
        $"B: K {TeamB.Kills} · B {TeamB.Blocks} · A {TeamB.Aces} · D {TeamB.Digs} · E {TeamB.Errors}";
}
