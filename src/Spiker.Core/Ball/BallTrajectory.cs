using Spiker.Core.Math;

namespace Spiker.Core.Ball;

/// <summary>
/// Analytical 3D ballistic trajectory solver and physical Error Cone perturbation.
/// Used by both AI (to aim serves/sets/spikes and predict landing spots) and debug visualizers.
/// </summary>
public static class BallTrajectory
{
    /// <summary>
    /// Solves the exact initial velocity required to launch a ball from <paramref name="from"/>
    /// to <paramref name="to"/> in <paramref name="flightTime"/> seconds under downward gravity.
    /// </summary>
    public static Vec3 SolveForFlightTime(Vec3 from, Vec3 to, float flightTime, float gravity = 9.81f)
    {
        if (flightTime <= 0.01f)
            throw new ArgumentOutOfRangeException(nameof(flightTime), "Flight time must be positive.");

        Vec3 delta = to - from;
        float vx = delta.X / flightTime;
        float vz = delta.Z / flightTime;
        float vy = (delta.Y + 0.5f * gravity * flightTime * flightTime) / flightTime;
        return new Vec3(vx, vy, vz);
    }

    /// <summary>
    /// Solves initial velocity so the ball reaches a specified <paramref name="apexHeight"/>
    /// (must be &gt;= max(from.Y, to.Y)) and lands at <paramref name="to"/>.
    /// Ideal for high sets, passes, and float serves.
    /// </summary>
    public static (Vec3 Velocity, float FlightTime) SolveForApexHeight(
        Vec3 from,
        Vec3 to,
        float apexHeight,
        float gravity = 9.81f)
    {
        float minApex = MathF.Max(from.Y, to.Y) + 0.05f;
        float apex = MathF.Max(apexHeight, minApex);

        float rise = apex - from.Y;
        float fall = apex - to.Y;

        float vy = MathF.Sqrt(2f * gravity * rise);
        float tUp = vy / gravity;
        float tDown = MathF.Sqrt(2f * fall / gravity);
        float totalTime = tUp + tDown;

        Vec3 delta = to - from;
        return (new Vec3(delta.X / totalTime, vy, delta.Z / totalTime), totalTime);
    }

    /// <summary>
    /// Analytically solves the exact ballistic velocity from <paramref name="from"/> to <paramref name="to"/>
    /// (on opposite sides of Z = 0) that is mathematically guaranteed to pass through <paramref name="targetNetY"/>
    /// at the net plane (Z = 0). If <paramref name="maxSpeed"/> is specified, lengthens flight time (raising arc)
    /// toward the minimum-energy parabola rather than scaling velocity down into the net.
    /// </summary>
    public static (Vec3 Velocity, float FlightTime) SolvePassingThroughNet(
        Vec3 from,
        Vec3 to,
        float targetNetY,
        float gravity = 9.81f,
        float maxSpeed = float.MaxValue)
    {
        float dz = to.Z - from.Z;
        if (MathF.Abs(dz) < 1e-4f || MathF.Sign(from.Z) == MathF.Sign(to.Z))
            return SolveForApexHeight(from, to, MathF.Max(targetNetY, MathF.Max(from.Y, to.Y) + 0.3f), gravity);

        float u = -from.Z / dz; // fraction of flight time at Z = 0, strictly in (0, 1)
        float yLinearAtNet = from.Y + u * (to.Y - from.Y);
        float deltaY = MathF.Max(0.08f, targetNetY - yLinearAtNet);

        float t = MathF.Sqrt((2f * deltaY) / (gravity * u * (1f - u)));
        Vec3 vel = SolveForFlightTime(from, to, t, gravity);

        // If faster than physical cap, slightly increase flight time (which raises net clearance, never lowers it)
        if (vel.Length() > maxSpeed)
        {
            float dist = Vec3.Distance(from, to);
            float tMinEnergy = MathF.Sqrt(2f * dist / gravity);
            if (t < tMinEnergy)
            {
                t = tMinEnergy;
                vel = SolveForFlightTime(from, to, t, gravity);
            }
        }

        return (vel, t);
    }

    /// <summary>
    /// Computes the ball position at time <paramref name="t"/> under pure gravity.
    /// </summary>
    public static Vec3 PredictPosition(Vec3 startPos, Vec3 startVel, float t, float gravity = 9.81f)
    {
        return new Vec3(
            startPos.X + startVel.X * t,
            startPos.Y + startVel.Y * t - 0.5f * gravity * t * t,
            startPos.Z + startVel.Z * t
        );
    }

    /// <summary>
    /// Predicts when and where the ball will cross <paramref name="targetY"/> on its way down.
    /// Returns null if the trajectory never reaches <paramref name="targetY"/>.
    /// </summary>
    public static (Vec3 Position, float Time)? PredictLanding(
        Vec3 startPos,
        Vec3 startVel,
        float targetY,
        float gravity = 9.81f)
    {
        // Solve: startPos.Y + startVel.Y * t - 0.5 * g * t^2 = targetY
        // => 0.5*g*t^2 - vy*t + (targetY - y0) = 0
        float a = 0.5f * gravity;
        float b = -startVel.Y;
        float c = targetY - startPos.Y;

        float disc = b * b - 4f * a * c;
        if (disc < 0f)
            return null;

        float sqrtDisc = MathF.Sqrt(disc);
        float t1 = (-b - sqrtDisc) / (2f * a);
        float t2 = (-b + sqrtDisc) / (2f * a);

        // Pick the descending root (the larger positive root).
        float t = t2 > 0f ? t2 : t1;
        if (t <= 0f)
            return null;

        return (PredictPosition(startPos, startVel, t, gravity), t);
    }

    /// <summary>
    /// Perturbs a launch velocity within a physical Error Cone (half-angle in degrees).
    /// Uses a clamped Gaussian-like radial distribution so shots cluster around the true aim
    /// while bad stats / fatigue widen the cone and naturally produce outs or net hits.
    /// </summary>
    public static Vec3 ApplyErrorCone(Vec3 velocity, float coneHalfAngleDeg, Random rng)
    {
        float speed = velocity.Length();
        if (speed < 1e-5f || coneHalfAngleDeg <= 0f)
            return velocity;

        Vec3 dir = velocity / speed;

        // Build an orthonormal basis (right, up) perpendicular to dir.
        Vec3 refUp = MathF.Abs(dir.Y) < 0.99f ? Vec3.Up : new Vec3(1f, 0f, 0f);
        Vec3 right = Vec3.Cross(refUp, dir).Normalized();
        Vec3 up = Vec3.Cross(dir, right).Normalized();

        // Box-Muller normal sample clamped to [0, 1] of coneHalfAngleDeg (sigma = 0.45 * halfAngle)
        double u1 = System.Math.Max(1e-7, rng.NextDouble());
        double u2 = rng.NextDouble();
        float normalMag = (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * 0.45);
        float angleRad = MathF.Min(normalMag, 1.0f) * coneHalfAngleDeg * (MathF.PI / 180f);
        float phi = (float)(u2 * 2.0 * System.Math.PI);

        float sinA = MathF.Sin(angleRad);
        float cosA = MathF.Cos(angleRad);

        Vec3 perturbedDir = (
            dir * cosA
            + right * (sinA * MathF.Cos(phi))
            + up * (sinA * MathF.Sin(phi))
        ).Normalized();

        return perturbedDir * speed;
    }

    /// <summary>
    /// Returns boundary velocities around the perimeter of the Error Cone (e.g. 4 rays: +right, -right, +up, -up)
    /// so visualizers can render the faint Error Cone envelope alongside the actual ball trajectory.
    /// </summary>
    public static Vec3[] GetErrorConeBoundaryVelocities(Vec3 idealVelocity, float coneHalfAngleDeg, int rays = 4)
    {
        float speed = idealVelocity.Length();
        if (speed < 1e-5f || coneHalfAngleDeg <= 0f || rays <= 0)
            return Array.Empty<Vec3>();

        Vec3 dir = idealVelocity / speed;
        Vec3 refUp = MathF.Abs(dir.Y) < 0.99f ? Vec3.Up : new Vec3(1f, 0f, 0f);
        Vec3 right = Vec3.Cross(refUp, dir).Normalized();
        Vec3 up = Vec3.Cross(dir, right).Normalized();

        float angleRad = coneHalfAngleDeg * (MathF.PI / 180f);
        float sinA = MathF.Sin(angleRad);
        float cosA = MathF.Cos(angleRad);

        var result = new Vec3[rays];
        for (int i = 0; i < rays; i++)
        {
            float phi = (float)(i * 2.0 * System.Math.PI / rays);
            Vec3 boundDir = (
                dir * cosA
                + right * (sinA * MathF.Cos(phi))
                + up * (sinA * MathF.Sin(phi))
            ).Normalized();
            result[i] = boundDir * speed;
        }
        return result;
    }
}
