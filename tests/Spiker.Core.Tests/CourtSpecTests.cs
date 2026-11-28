using Spiker.Core.Court;
using Spiker.Core.Math;
using Xunit;

namespace Spiker.Core.Tests;

public class CourtSpecTests
{
    [Fact]
    public void Default4v4_LineTouchCountsAsInBounds()
    {
        var court = CourtSpec.Default4v4;
        // Exactly on sideline + touching via ball radius
        Assert.True(court.IsInBounds(new Vec3(court.HalfWidth, 0f, 2f)));
        Assert.True(court.IsInBounds(new Vec3(court.HalfWidth + court.BallRadius * 0.9f, 0f, 0f)));
        // Clearly outside
        Assert.False(court.IsInBounds(new Vec3(court.HalfWidth + court.BallRadius + 0.05f, 0f, 0f)));
        Assert.False(court.IsInBounds(new Vec3(0f, 0f, court.HalfLength + court.BallRadius + 0.05f)));
    }

    [Fact]
    public void SideOf_SplitsAtNetPlaneZ0()
    {
        var court = CourtSpec.Default4v4;
        Assert.Equal(CourtSide.TeamA, court.SideOf(new Vec3(0f, 0f, -1f)));
        Assert.Equal(CourtSide.TeamB, court.SideOf(new Vec3(0f, 0f, 1f)));
    }

    [Fact]
    public void IsBetweenAntennas_RejectsOutsideSidelines()
    {
        var court = CourtSpec.Default4v4;
        Assert.True(court.IsBetweenAntennas(0f));
        Assert.True(court.IsBetweenAntennas(court.HalfWidth - 0.2f));
        Assert.False(court.IsBetweenAntennas(court.HalfWidth));
        Assert.False(court.IsBetweenAntennas(-court.HalfWidth - 0.1f));
    }
}
