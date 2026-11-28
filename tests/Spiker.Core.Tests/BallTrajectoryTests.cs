using Spiker.Core.Ball;
using Spiker.Core.Math;
using Xunit;

namespace Spiker.Core.Tests;

public class BallTrajectoryTests
{
    [Fact]
    public void SolveForFlightTime_HitsExactTarget()
    {
        var from = new Vec3(-2f, 2.8f, -2f);
        var to = new Vec3(2.5f, 0.1f, 5.5f);
        float t = 0.55f;

        var vel = BallTrajectory.SolveForFlightTime(from, to, t);
        var landed = BallTrajectory.PredictPosition(from, vel, t);

        Assert.InRange(Vec3.Distance(landed, to), 0f, 1e-3f);
    }

    [Fact]
    public void SolveForApexHeight_ReachesApexAndLandsAtTarget()
    {
        var from = new Vec3(0f, 2.2f, -1.5f);
        var to = new Vec3(-3.2f, 2.9f, -0.5f);
        float apex = 4.6f;

        var (vel, flightTime) = BallTrajectory.SolveForApexHeight(from, to, apex);
        var landed = BallTrajectory.PredictPosition(from, vel, flightTime);
        float tApex = vel.Y / 9.81f;
        var atApex = BallTrajectory.PredictPosition(from, vel, tApex);

        Assert.InRange(atApex.Y, apex - 0.01f, apex + 0.01f);
        Assert.InRange(Vec3.Distance(landed, to), 0f, 1e-3f);
    }

    [Fact]
    public void PredictLanding_MatchesSolvedTarget()
    {
        var from = new Vec3(0f, 2.5f, -7.5f);
        var to = new Vec3(1.5f, 0.105f, 5.0f);
        var (vel, expectedT) = BallTrajectory.SolveForApexHeight(from, to, 4.0f);

        var pred = BallTrajectory.PredictLanding(from, vel, targetY: to.Y);
        Assert.NotNull(pred);
        Assert.InRange(pred!.Value.Time, expectedT - 1e-3f, expectedT + 1e-3f);
        Assert.InRange(Vec3.Distance(pred.Value.Position, to), 0f, 1e-3f);
    }

    [Fact]
    public void ApplyErrorCone_PreservesSpeedAndStaysWithinCone()
    {
        var vel = new Vec3(4f, 6f, 12f);
        var rng = new Random(42);
        float maxDeg = 5f;
        float speed = vel.Length();
        var dir = vel.Normalized();

        for (int i = 0; i < 200; i++)
        {
            var p = BallTrajectory.ApplyErrorCone(vel, maxDeg, rng);
            Assert.InRange(p.Length(), speed - 1e-3f, speed + 1e-3f);

            float cosAngle = System.Math.Clamp(Vec3.Dot(dir, p.Normalized()), -1f, 1f);
            float deg = MathF.Acos(cosAngle) * (180f / MathF.PI);
            Assert.True(deg <= maxDeg + 0.01f, $"Perturbed angle {deg} exceeded cone {maxDeg}");
        }
    }
}
