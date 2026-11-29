using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

public class RallyTouchTrackerTests
{
    [Fact]
    public void ThreeTouchesAllowed_FourthTouchIsFourHitsFault()
    {
        var tracker = new RallyTouchTracker();
        tracker.ResetForServe(CourtSide.TeamA);

        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 0));
        Assert.Equal(1, tracker.TouchCount);
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 1));
        Assert.Equal(2, tracker.TouchCount);
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 2));
        Assert.Equal(3, tracker.TouchCount);
        Assert.Equal(TouchOutcome.FourHitsFault, tracker.RecordTeamTouch(CourtSide.TeamB, 3));
    }

    [Fact]
    public void SamePlayerTwoConsecutiveTouches_IsDoubleContactFault()
    {
        var tracker = new RallyTouchTracker();
        tracker.ResetForServe(CourtSide.TeamA);

        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 2));
        Assert.Equal(TouchOutcome.DoubleContactFault, tracker.RecordTeamTouch(CourtSide.TeamB, 2));
    }

    [Fact]
    public void BlockTouch_DoesNotCountAsTouchOne_AndBlockerCanDigOwnBlock()
    {
        var tracker = new RallyTouchTracker();
        tracker.ResetForServe(CourtSide.TeamA);

        tracker.RecordBlockTouch(CourtSide.TeamB);
        Assert.Equal(0, tracker.TouchCount);
        Assert.Equal(CourtSide.TeamB, tracker.LastTouchSide);

        // Blocker (index 1) digs their own block -> Touch 1 (legal!)
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 1));
        Assert.Equal(1, tracker.TouchCount);
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 0));
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 2));
    }

    [Fact]
    public void ComputeFreeBall_AlwaysClearsNetCleanly()
    {
        var court = CourtSpec.Default4v4;
        var player = TeamPresets.CreateMedium(CourtSide.TeamA).Roster[0];
        var deepPos = new Vec3(-3.0f, 1.1f, -6.5f);
        var rng = new Random(19);

        for (int i = 0; i < 20; i++)
        {
            var shot = RallyBrain.ComputeFreeBall(player, deepPos, CourtSide.TeamA, court, rng);
            float tNet = -deepPos.Z / shot.IdealVelocity.Z;
            Assert.True(tNet > 0f);
            float yAtNet = deepPos.Y + shot.IdealVelocity.Y * tNet - 0.5f * court.Gravity * tNet * tNet;
            Assert.True(yAtNet > court.NetHeight + 0.8f);
        }
    }

    [Fact]
    public void ServeBouncingBackOffNet_CannotBePlayedByServingTeam_AndReturnsServiceFault()
    {
        var tracker = new RallyTouchTracker();
        tracker.ResetForServe(CourtSide.TeamA);

        Assert.True(tracker.IsServeInFlight);
        Assert.False(tracker.CanSidePlayBall(CourtSide.TeamA));
        Assert.True(tracker.CanSidePlayBall(CourtSide.TeamB));
        Assert.Equal(TouchOutcome.ServiceFault, tracker.RecordTeamTouch(CourtSide.TeamA, 1));

        // Once the serve legally crosses the net onto TeamB, TeamB can play it cleanly
        tracker.OnBallCrossedNet(CourtSide.TeamB);
        Assert.False(tracker.IsServeInFlight);
        Assert.True(tracker.CanSidePlayBall(CourtSide.TeamB));
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 0));
    }

    [Fact]
    public void ThreeTouchAttackReboundingOffNet_CannotBePlayedBySameSide()
    {
        var tracker = new RallyTouchTracker();
        tracker.ResetForServe(CourtSide.TeamA);
        tracker.OnBallCrossedNet(CourtSide.TeamB);

        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 0));
        Assert.True(tracker.CanSidePlayBall(CourtSide.TeamB)); // Pass into net (Touch 1) can still be played!
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 1));
        Assert.True(tracker.CanSidePlayBall(CourtSide.TeamB)); // Set into net (Touch 2) can still be played!
        Assert.Equal(TouchOutcome.Valid, tracker.RecordTeamTouch(CourtSide.TeamB, 2));
        Assert.False(tracker.CanSidePlayBall(CourtSide.TeamB)); // Attack into net (Touch 3) has 0 touches left!
    }
}
