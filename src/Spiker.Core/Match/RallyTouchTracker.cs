using Spiker.Core.Court;

namespace Spiker.Core.Match;

public enum TouchOutcome
{
    Valid,
    DoubleContactFault,
    FourHitsFault
}

/// <summary>
/// Pure C# FIVB 3-touch, double-contact, and block-touch exemption state tracker.
/// </summary>
public sealed class RallyTouchTracker
{
    public CourtSide PossessingSide { get; private set; }
    public CourtSide LastTouchSide { get; private set; }
    public int TouchCount { get; private set; }
    public int LastPlayerIndex { get; private set; } = -1;

    public void ResetForServe(CourtSide servingSide)
    {
        LastTouchSide = servingSide;
        PossessingSide = Opposite(servingSide);
        TouchCount = 0;
        LastPlayerIndex = -1;
    }

    /// <summary>
    /// FIVB rule: a block contact does NOT count toward the team's 3 touches,
    /// and the blocker is legally allowed to make the very next touch.
    /// </summary>
    public void RecordBlockTouch(CourtSide blockerSide)
    {
        LastTouchSide = blockerSide;
        TouchCount = 0;
        LastPlayerIndex = -1;
    }

    /// <summary>
    /// Called when the ball legally crosses the net plane between antennas onto <paramref name="enteredSide"/>.
    /// </summary>
    public void OnBallCrossedNet(CourtSide enteredSide)
    {
        if (PossessingSide != enteredSide)
        {
            PossessingSide = enteredSide;
            TouchCount = 0;
            LastPlayerIndex = -1;
        }
    }

    /// <summary>
    /// Validates and records a team contact.
    /// </summary>
    public TouchOutcome RecordTeamTouch(CourtSide side, int playerIndex)
    {
        if (side != PossessingSide)
        {
            PossessingSide = side;
            TouchCount = 1;
            LastPlayerIndex = playerIndex;
            LastTouchSide = side;
            return TouchOutcome.Valid;
        }

        if (TouchCount > 0 && playerIndex == LastPlayerIndex)
        {
            LastTouchSide = side;
            return TouchOutcome.DoubleContactFault;
        }

        TouchCount++;
        LastPlayerIndex = playerIndex;
        LastTouchSide = side;

        return TouchCount > 3 ? TouchOutcome.FourHitsFault : TouchOutcome.Valid;
    }

    private static CourtSide Opposite(CourtSide side) =>
        side == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;
}
