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
    public int Dumps { get; internal set; }
    public int MinusKills { get; internal set; }
    public int SlideKills { get; internal set; }
    public int BackSetKills { get; internal set; }
    public int SeamAces { get; internal set; }
    public int Whiffs { get; internal set; }
}

/// <summary>
/// Live match Box Score tracking Kills, Blocks, Aces, Digs, Tools, Dumps, Whiffs, and Errors for both teams.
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
            case RecognizedPlayKind.SeamAce:
                winStats.Aces++;
                winStats.SeamAces++;
                break;
            case RecognizedPlayKind.StuffBlockKill:
                winStats.Blocks++;
                break;
            case RecognizedPlayKind.BlockOutTool:
                winStats.Kills++;
                winStats.Tools++;
                break;
            case RecognizedPlayKind.MinusTempoKill:
                winStats.Kills++;
                winStats.MinusKills++;
                break;
            case RecognizedPlayKind.SlideKill:
                winStats.Kills++;
                winStats.SlideKills++;
                break;
            case RecognizedPlayKind.SetterDumpKill:
                winStats.Kills++;
                winStats.Dumps++;
                break;
            case RecognizedPlayKind.BackSetKill:
                winStats.Kills++;
                winStats.BackSetKills++;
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
            case RecognizedPlayKind.WhiffError:
                loseStats.Errors++;
                loseStats.Whiffs++;
                break;
        }
    }

    public string FormatHudLine() =>
        $"BOX  A: K {TeamA.Kills} · B {TeamA.Blocks} · A {TeamA.Aces} · D {TeamA.Digs} · T {TeamA.Tools} · DMP {TeamA.Dumps} · E {TeamA.Errors} · W {TeamA.Whiffs}   |   " +
        $"B: K {TeamB.Kills} · B {TeamB.Blocks} · A {TeamB.Aces} · D {TeamB.Digs} · T {TeamB.Tools} · DMP {TeamB.Dumps} · E {TeamB.Errors} · W {TeamB.Whiffs}";
}
