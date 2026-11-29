using Spiker.Core.Court;

namespace Spiker.Core.Match;

public enum TouchOutcome
{
    Valid,
    DoubleContactFault,
    FourHitsFault,
    ServiceFault
}

/// <summary>
/// Pure C# FIVB 3-touch, double-contact, service-fault, and block-touch exemption state tracker.
/// </summary>
public sealed class RallyTouchTracker
{
    public CourtSide PossessingSide { get; private set; }
    public CourtSide LastTouchSide { get; private set; }
    public int TouchCount { get; private set; }
    public int LastPlayerIndex { get; private set; } = -1;
    public bool IsServeInFlight { get; private set; }

    public void ResetForServe(CourtSide servingSide)
    {
        LastTouchSide = servingSide;
        PossessingSide = Opposite(servingSide);
        TouchCount = 0;
        LastPlayerIndex = -1;
        IsServeInFlight = true;
    }

    /// <summary>
    /// Returns false when <paramref name="side"/> cannot legally touch the ball
    /// (e.g., serving team trying to play their own serve bouncing back off the net,
    /// or a team that already used all 3 touches without an opponent block).
    /// </summary>
    public bool CanSidePlayBall(CourtSide side)
    {
        if (IsServeInFlight && side == LastTouchSide)
            return false;

        if (side == PossessingSide && TouchCount >= 3)
            return false;

        return true;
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
        IsServeInFlight = false;
    }

    /// <summary>
    /// Called when the ball legally crosses the net plane between antennas onto <paramref name="enteredSide"/>.
    /// </summary>
    public void OnBallCrossedNet(CourtSide enteredSide)
    {
        if (IsServeInFlight && enteredSide != LastTouchSide)
            IsServeInFlight = false;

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
        // FIVB Rule 12.6: the serving team can never play their own serve (e.g. bouncing back off the net)
        if (IsServeInFlight && side == LastTouchSide)
            return TouchOutcome.ServiceFault;

        IsServeInFlight = false;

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
