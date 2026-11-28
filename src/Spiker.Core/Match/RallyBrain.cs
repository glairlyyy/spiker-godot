using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

public enum AttackTempo
{
    FirstQuick,   // Fast 1st tempo (requires In-System + high stats)
    SecondShoot,  // Medium-fast shoot to wing
    ThirdHigh     // High safety ball (Out-of-System or raw stats)
}

/// <summary>
/// Pure C# volleyball decision brain: picks receiver, setter (with 2-Setter awareness),
/// attacker/tempo (enforcing grounded difficulty), and computes physical launch velocities with Error Cone.
/// </summary>
public static class RallyBrain
{
    /// <summary>
    /// Picks which player should chase the incoming ball based on arrival time
    /// (distance / MaxRunSpeed + ReactionDelaySec), slightly protecting the sole Setter so they stay free to set.
    /// </summary>
    public static int PickReceiver(TeamDef team, IReadOnlyList<Vec3> positions, Vec3 landingPos)
    {
        int setterCount = team.Roster.Count(p => p.Role == Role.Setter);
        int bestIdx = 0;
        float bestScore = float.MaxValue;

        for (int i = 0; i < team.Roster.Count; i++)
        {
            var prof = team.Roster[i].Stats.ToPhysicalProfile();
            float dx = landingPos.X - positions[i].X;
            float dz = landingPos.Z - positions[i].Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float eta = prof.ReactionDelaySec + dist / prof.MaxRunSpeed;

            // If there is only 1 Setter, give non-setters a small priority bonus when close
            if (setterCount == 1 && team.Roster[i].Role == Role.Setter)
                eta += 0.22f;

            if (eta < bestScore)
            {
                bestScore = eta;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    /// <summary>
    /// Picks the Setter for Touch 2. Never picks the same player who just passed (FIVB double-touch rule).
    /// Prefers any free Role.Setter closest to the target zone; falls back to closest free teammate.
    /// </summary>
    public static int PickSetter(TeamDef team, IReadOnlyList<Vec3> positions, int passerIndex)
    {
        var targetZone = Formations.SetterTargetZone(team.Side);
        int bestIdx = -1;
        float bestScore = float.MaxValue;

        for (int i = 0; i < team.Roster.Count; i++)
        {
            if (i == passerIndex) continue;

            float dx = targetZone.X - positions[i].X;
            float dz = targetZone.Z - positions[i].Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float score = team.Roster[i].Role == Role.Setter ? dist : dist + 100f;

            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    /// <summary>
    /// Returns true if the pass landed inside the Setter's In-System target box near the net.
    /// </summary>
    public static bool IsInSystem(Vec3 passPos, CourtSide side)
    {
        float zDistFromNet = passPos.Z * (int)side; // positive on own side
        return MathF.Abs(passPos.X) <= 2.3f && zDistFromNet >= 0.35f && zDistFromNet <= 2.85f;
    }

    /// <summary>
    /// Picks an attacker (not the setter) and AttackTempo.
    /// Grounded difficulty: 1st-Tempo Quick requires In-System + Setter Wit >= 72 + MB Agility >= 70.
    /// </summary>
    public static (int AttackerIndex, AttackTempo Tempo) PickAttackerAndTempo(
        TeamDef team,
        int setterIndex,
        bool inSystem,
        Random rng)
    {
        var candidates = new List<int>();
        for (int i = 0; i < team.Roster.Count; i++)
        {
            if (i != setterIndex) candidates.Add(i);
        }

        var setter = team.Roster[setterIndex];
        bool setterIsReal = setter.Role == Role.Setter;

        // Try 1st-tempo Quick if In-System and Setter + MB meet the physical skill threshold
        if (inSystem && setterIsReal && setter.Stats.Wit >= 72f)
        {
            var quickMiddles = candidates
                .Where(i => team.Roster[i].Role == Role.MiddleBlocker && team.Roster[i].Stats.Agility >= 70f)
                .ToList();

            if (quickMiddles.Count > 0 && rng.NextDouble() < 0.42)
            {
                int mbIdx = quickMiddles[rng.Next(quickMiddles.Count)];
                return (mbIdx, AttackTempo.FirstQuick);
            }
        }

        // Prefer WingSpikers for outside attacks
        var wings = candidates.Where(i => team.Roster[i].Role == Role.WingSpiker).ToList();
        int chosen = wings.Count > 0
            ? wings[rng.Next(wings.Count)]
            : candidates[rng.Next(candidates.Count)];

        AttackTempo tempo = (inSystem && setterIsReal && setter.Stats.Wit >= 65f)
            ? AttackTempo.SecondShoot
            : AttackTempo.ThirdHigh;

        return (chosen, tempo);
    }

    /// <summary>
    /// Computes physical Serve launch velocity across the net with Error Cone.
    /// </summary>
    public static Vec3 ComputeServe(PlayerDef server, CourtSide servingSide, CourtSpec court, Random rng)
    {
        var prof = server.Stats.ToPhysicalProfile();
        float targetSideSign = -(int)servingSide;
        float aimX = (float)(rng.NextDouble() * 2.0 - 1.0) * (court.HalfWidth - 0.9f);
        float aimZ = targetSideSign * (court.HalfLength * (0.55f + (float)rng.NextDouble() * 0.30f));

        var from = new Vec3(0.6f * (int)servingSide, 2.35f, (int)servingSide * (court.HalfLength + 0.25f));
        var aim = new Vec3(aimX, court.BallRadius, aimZ);

        // High-Strength players hit a faster, flatter jump serve; medium players hit a safer float arc
        float apex = server.Stats.Strength >= 78f ? 3.05f : 3.55f;
        var (idealVel, _) = BallTrajectory.SolveForApexHeight(from, aim, apex, court.Gravity);

        // Cap speed to server's physical limit
        float spd = idealVel.Length();
        if (spd > prof.MaxServeSpeed)
            idealVel = idealVel * (prof.MaxServeSpeed / spd);

        return BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * 0.75f, rng);
    }

    /// <summary>
    /// Computes Touch 1 (Receive/Pass) velocity aiming for the Setter's target zone.
    /// </summary>
    public static Vec3 ComputePass(PlayerDef passer, Vec3 ballPos, CourtSide side, CourtSpec court, Random rng)
    {
        var prof = passer.Stats.ToPhysicalProfile();
        var target = Formations.SetterTargetZone(side) with { Y = 2.15f };
        var (idealVel, _) = BallTrajectory.SolveForApexHeight(ballPos, target, apexHeight: 4.5f, gravity: court.Gravity);
        return BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * 0.95f, rng);
    }

    /// <summary>
    /// Computes Touch 2 (Set) velocity toward the attacker's jump contact point based on Tempo.
    /// </summary>
    public static (Vec3 Velocity, Vec3 ContactTarget, float FlightTime) ComputeSet(
        PlayerDef setter,
        PlayerDef attacker,
        Vec3 ballPos,
        Vec3 attackSpotXZ,
        AttackTempo tempo,
        CourtSpec court,
        Random rng)
    {
        var setterProf = setter.Stats.ToPhysicalProfile();
        var atkProf = attacker.Stats.ToPhysicalProfile();
        float contactY = MathF.Max(court.NetHeight + 0.15f, atkProf.MaxReachHeight - 0.12f);
        var contactTarget = new Vec3(attackSpotXZ.X, contactY, attackSpotXZ.Z);

        float apex = tempo switch
        {
            AttackTempo.FirstQuick => contactY + 0.35f,
            AttackTempo.SecondShoot => contactY + 0.85f,
            _ => contactY + 1.85f
        };

        var (idealVel, flightTime) = BallTrajectory.SolveForApexHeight(ballPos, contactTarget, apex, court.Gravity);
        // Out-of-role setter has wider Error Cone
        float coneMult = setter.Role == Role.Setter ? 0.55f : 1.15f;
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, setterProf.ErrorConeDeg * coneMult, rng);
        return (actualVel, contactTarget, flightTime);
    }

    /// <summary>
    /// Computes Touch 3 (Spike) velocity aimed at the opponent's court with physical speed cap &amp; Error Cone.
    /// </summary>
    public static Vec3 ComputeSpike(
        PlayerDef attacker,
        Vec3 contactPos,
        CourtSide attackingSide,
        CourtSpec court,
        Random rng)
    {
        var prof = attacker.Stats.ToPhysicalProfile();
        float oppSign = -(int)attackingSide;

        // Cross-court or deep line aim
        float aimX = -MathF.Sign(contactPos.X == 0 ? 1f : contactPos.X) * (float)(0.8 + rng.NextDouble() * (court.HalfWidth - 1.4));
        float aimZ = oppSign * (float)(court.AttackLineDistance + 0.6 + rng.NextDouble() * (court.HalfLength - court.AttackLineDistance - 1.4));
        var aim = new Vec3(aimX, court.BallRadius, aimZ);

        // If contact point is below net height, send a safe lob/roll shot over the net instead of hitting into the net
        if (contactPos.Y < court.NetHeight + 0.12f)
        {
            var (lobVel, _) = BallTrajectory.SolveForApexHeight(contactPos, aim, court.NetHeight + 1.25f, court.Gravity);
            return BallTrajectory.ApplyErrorCone(lobVel, prof.ErrorConeDeg * 0.9f, rng);
        }

        // Compute flight time from physical spike speed
        float dist = Vec3.Distance(contactPos, aim);
        float desiredSpeed = prof.MaxSpikeSpeed * 0.88f;
        float flightTime = System.Math.Clamp(dist / desiredSpeed, 0.32f, 0.85f);

        var idealVel = BallTrajectory.SolveForFlightTime(contactPos, aim, flightTime, court.Gravity);
        return BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * 0.85f, rng);
    }
}
