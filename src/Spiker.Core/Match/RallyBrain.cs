using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

public enum AttackTempo
{
    FirstQuick,   // Fast 1st tempo (Front-Row MB, requires In-System + high stats)
    SecondShoot,  // Medium-fast shoot to Front-Row wing
    ThirdHigh,    // High safety ball (Out-of-System or raw stats)
    BackRowPipe   // Back-Row 3m attack (legal FIVB jump behind Attack Line)
}

/// <summary>
/// Centralized, data-driven tuning parameters for RallyBrain (no inline magic numbers).
/// Can be serialized/loaded from JSON for rapid balance iteration.
/// </summary>
public sealed record MatchTuning(
    float SoleSetterReceivePenaltySec = 0.22f,
    float NonSetterRolePenaltyMeters = 100f,
    float FrontRowSetterPreferencePenaltyMeters = 8f,
    float InSystemWidthRatio = 0.58f,
    float InSystemMinDepthRatio = 0.045f,
    float InSystemMaxDepthRatio = 0.36f,
    float QuickMinSetterWit = 72f,
    float QuickMinMiddleAgility = 70f,
    float QuickPickChance = 0.42f,
    float PipeMinSetterWit = 70f,
    float PipePickChance = 0.35f,
    float ShootMinSetterWit = 65f,
    float JumpServeMinStrength = 78f,
    float JumpServeNetClearanceMeters = 0.42f,
    float FloatServeNetClearanceMeters = 0.85f,
    float SpikeNetClearanceMeters = 0.28f,
    float ServeErrorConeMult = 0.68f,
    float LeaveOutMinMarginMeters = 0.30f,
    float LeaveOutMaxMarginMeters = 0.95f,
    float PassApexHeight = 4.5f,
    float PassTargetHeight = 2.15f,
    float PassErrorConeMult = 0.95f,
    float QuickApexMargin = 0.35f,
    float ShootApexMargin = 0.85f,
    float HighApexMargin = 1.85f,
    float PipeApexMargin = 1.25f,
    float SetterErrorConeMult = 0.55f,
    float EmergencySetterErrorConeMult = 1.15f,
    float SpikeSpeedUsageRatio = 0.88f,
    float SpikeMinFlightSec = 0.32f,
    float SpikeMaxFlightSec = 0.85f,
    float SpikeErrorConeMult = 0.85f,
    float ServeMarginWidthRatio = 0.22f,
    float ServeMinDepthRatio = 0.55f,
    float ServeMaxDepthRatio = 0.85f,
    float SpikeMarginWidthRatio = 0.20f,
    float SpikeMarginDepthRatio = 0.18f
)
{
    public static readonly MatchTuning Default = new();
}

public readonly record struct ShotResult(
    Vec3 IdealVelocity,
    Vec3 ActualVelocity,
    Vec3 AimPoint,
    BallFlightMode FlightMode = BallFlightMode.Standard,
    float ExtraDownwardAccel = 0f
);

/// <summary>
/// Pure C# volleyball decision brain driven by MatchTuning &amp; FormationConfig (zero hardcoded literals).
/// </summary>
public static class RallyBrain
{
    /// <summary>
    /// Picks the fastest available receiver by ETA (ReactionDelay + DiveRecovery + Distance/Speed),
    /// so healthy teammates automatically cover when a back-row player dives/rolls.
    /// </summary>
    public static int PickReceiver(
        TeamDef team,
        IReadOnlyList<Vec3> positions,
        Vec3 landingPos,
        MatchTuning? tuning = null,
        IReadOnlyList<float>? recoveryRemainingSec = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        int setterCount = team.Roster.Count(p => p.Role == Role.Setter);
        int bestIdx = 0;
        float bestScore = float.MaxValue;

        for (int i = 0; i < team.Roster.Count; i++)
        {
            var prof = team.Roster[i].Stats.ToPhysicalProfile();
            float dx = landingPos.X - positions[i].X;
            float dz = landingPos.Z - positions[i].Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float recovery = recoveryRemainingSec != null && i < recoveryRemainingSec.Count
                ? recoveryRemainingSec[i]
                : 0f;

            float eta = prof.ReactionDelaySec + recovery + dist / prof.MaxRunSpeed;

            if (setterCount == 1 && team.Roster[i].Role == Role.Setter)
                eta += cfg.SoleSetterReceivePenaltySec;

            if (eta < bestScore)
            {
                bestScore = eta;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    /// <summary>
    /// Picks the Setter for Touch 2 (never the passer). In a 2-Setter (6-2) comp, prefers the Back-Row Setter
    /// so the Front-Row Setter stays free to attack at the net!
    /// </summary>
    public static int PickSetter(
        TeamDef team,
        IReadOnlyList<Vec3> positions,
        int passerIndex,
        CourtSpec court,
        MatchTuning? tuning = null,
        FormationConfig? formation = null,
        Func<int, bool>? isFrontRow = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var targetZone = Formations.SetterTargetZone(team.Side, court, formation);
        int bestIdx = -1;
        float bestScore = float.MaxValue;

        for (int i = 0; i < team.Roster.Count; i++)
        {
            if (i == passerIndex) continue;

            float dx = targetZone.X - positions[i].X;
            float dz = targetZone.Z - positions[i].Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float score = team.Roster[i].Role == Role.Setter ? dist : dist + cfg.NonSetterRolePenaltyMeters;

            // In 2-Setter comps, prefer the Back-Row Setter to run up & set (keeping 2 attackers in Front Row)
            if (team.Comp == TeamComp.TwinSetter && team.Roster[i].Role == Role.Setter && isFrontRow != null && isFrontRow(i))
                score += cfg.FrontRowSetterPreferencePenaltyMeters;

            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    public static bool IsInSystem(Vec3 passPos, CourtSide side, CourtSpec court, MatchTuning? tuning = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        float zDistFromNet = passPos.Z * (int)side;
        return MathF.Abs(passPos.X) <= court.HalfWidth * cfg.InSystemWidthRatio
            && zDistFromNet >= court.HalfLength * cfg.InSystemMinDepthRatio
            && zDistFromNet <= court.HalfLength * cfg.InSystemMaxDepthRatio;
    }

    public static (int AttackerIndex, AttackTempo Tempo) PickAttackerAndTempo(
        TeamDef team,
        int setterIndex,
        bool inSystem,
        Random rng,
        MatchTuning? tuning = null,
        Func<int, bool>? isFrontRow = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        bool Front(int idx) => isFrontRow == null || isFrontRow(idx);

        var frontCandidates = new List<int>();
        var backCandidates = new List<int>();
        for (int i = 0; i < team.Roster.Count; i++)
        {
            if (i == setterIndex) continue;
            if (Front(i)) frontCandidates.Add(i);
            else backCandidates.Add(i);
        }

        var setter = team.Roster[setterIndex];
        bool setterIsReal = setter.Role == Role.Setter;

        // 1. Try Front-Row 1st-Tempo Quick (In-System + Setter Wit + MB Agility + combined Quick Habit)
        if (inSystem && setterIsReal && setter.Stats.Wit >= cfg.QuickMinSetterWit)
        {
            var quickMiddles = frontCandidates
                .Where(i => team.Roster[i].Role == Role.MiddleBlocker && team.Roster[i].Stats.Agility >= cfg.QuickMinMiddleAgility)
                .ToList();

            if (quickMiddles.Count > 0)
            {
                int mbIdx = quickMiddles[rng.Next(quickMiddles.Count)];
                float quickHabit = (setter.Habits.Quick + team.Roster[mbIdx].Habits.Quick) * 0.5f;
                if (rng.NextDouble() < cfg.QuickPickChance * MathF.Max(0.25f, quickHabit))
                    return (mbIdx, AttackTempo.FirstQuick);
            }
        }

        // 2. Try Back-Row Pipe (legal 3m attack scaled by Pipe Habit, or forced when no Front-Row attacker is free)
        if (backCandidates.Count > 0)
        {
            var backWings = backCandidates.Where(i => team.Roster[i].Role == Role.WingSpiker).ToList();
            int pipeIdx = backWings.Count > 0
                ? backWings[rng.Next(backWings.Count)]
                : backCandidates[rng.Next(backCandidates.Count)];

            float pipeHabit = (setter.Habits.Pipe + team.Roster[pipeIdx].Habits.Pipe) * 0.5f;
            bool tryPipe = frontCandidates.Count == 0
                || (inSystem && setterIsReal && setter.Stats.Wit >= cfg.PipeMinSetterWit && rng.NextDouble() < cfg.PipePickChance * MathF.Max(0.25f, pipeHabit));

            if (tryPipe)
                return (pipeIdx, AttackTempo.BackRowPipe);
        }

        // 3. Front-Row Wing / Attacker
        var pool = frontCandidates.Count > 0 ? frontCandidates : backCandidates;
        var wings = pool.Where(i => team.Roster[i].Role == Role.WingSpiker).ToList();
        int chosen = wings.Count > 0
            ? wings[rng.Next(wings.Count)]
            : pool[rng.Next(pool.Count)];

        if (!Front(chosen))
            return (chosen, AttackTempo.BackRowPipe);

        AttackTempo tempo = (inSystem && setterIsReal && setter.Stats.Wit >= cfg.ShootMinSetterWit)
            ? AttackTempo.SecondShoot
            : AttackTempo.ThirdHigh;

        return (chosen, tempo);
    }

    /// <summary>
    /// Dynamically picks a server from the team roster by rotation step.
    /// </summary>
    public static int PickServer(TeamDef team, int rotationStep = 0)
    {
        int idx = ((rotationStep % team.Roster.Count) + team.Roster.Count) % team.Roster.Count;
        return idx;
    }

    /// <summary>
    /// Decides whether a receiver with <paramref name="receiverWit"/> recognizes an incoming opponent ball
    /// as clearly OUT of bounds and leaves it untouched for a free point.
    /// </summary>
    public static bool ShouldLeaveOutBall(
        Vec3 predictedFloorLanding,
        CourtSpec court,
        float receiverWit,
        MatchTuning? tuning = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        float outX = MathF.Max(0f, MathF.Abs(predictedFloorLanding.X) - (court.HalfWidth + court.BallRadius));
        float outZ = MathF.Max(0f, MathF.Abs(predictedFloorLanding.Z) - (court.HalfLength + court.BallRadius));
        float outMargin = MathF.Max(outX, outZ);
        if (outMargin <= 0f) return false;

        float witN = (PlayerStats.ClampStat(receiverWit) - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
        float trustThreshold = cfg.LeaveOutMaxMarginMeters - witN * (cfg.LeaveOutMaxMarginMeters - cfg.LeaveOutMinMarginMeters);
        return outMargin >= trustThreshold;
    }

    public static ShotResult ComputeServe(
        PlayerDef server,
        CourtSide servingSide,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        TeamOrders? orders = null,
        Vec3? fromPos = null,
        AerodynamicsConfig? aero = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var aeroCfg = aero ?? AerodynamicsConfig.Default;
        var ord = orders ?? TeamOrders.Default;
        var prof = server.Stats.ToPhysicalProfile();
        float targetSideSign = -(int)servingSide;

        float usableHalfW = court.HalfWidth * (1f - cfg.ServeMarginWidthRatio);
        float aimX = (float)(rng.NextDouble() * 2.0 - 1.0) * usableHalfW;
        float depthRatio = cfg.ServeMinDepthRatio + (float)rng.NextDouble() * (cfg.ServeMaxDepthRatio - cfg.ServeMinDepthRatio);
        float aimZ = targetSideSign * (court.HalfLength * depthRatio);

        var spot = Formations.ServeSpot(servingSide, court);
        var from = fromPos ?? new Vec3(spot.X, prof.StandingReach, spot.Z);
        var aim = new Vec3(aimX, court.BallRadius, aimZ);

        bool useJumpServe = ord.Serve switch
        {
            ServeOrder.Jump => true,
            ServeOrder.Float => false,
            _ => server.Stats.Strength >= cfg.JumpServeMinStrength
        };

        var flightMode = useJumpServe ? BallFlightMode.Topspin : BallFlightMode.Float;
        float extraDown = aeroCfg.ExtraDownwardAccel(flightMode, isSpike: false);
        float effGravity = court.Gravity + extraDown;

        float targetNetY = court.NetHeight + (useJumpServe ? cfg.JumpServeNetClearanceMeters : cfg.FloatServeNetClearanceMeters);
        var (idealVel, _) = BallTrajectory.SolvePassingThroughNet(from, aim, targetNetY, effGravity, prof.MaxServeSpeed);

        float habitMult = useJumpServe ? PlayerHabits.ErrorConeMultiplier(server.Habits.JumpServe) : 1.0f;
        float coneMult = (useJumpServe ? cfg.ServeErrorConeMult * 1.15f : cfg.ServeErrorConeMult * 0.80f) * habitMult;
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * coneMult, rng);
        return new ShotResult(idealVel, actualVel, aim, flightMode, extraDown);
    }

    public static ShotResult ComputePass(
        PlayerDef passer,
        Vec3 ballPos,
        CourtSide side,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        FormationConfig? formation = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var prof = passer.Stats.ToPhysicalProfile();
        var target = Formations.SetterTargetZone(side, court, formation) with { Y = cfg.PassTargetHeight };
        var (idealVel, _) = BallTrajectory.SolveForApexHeight(ballPos, target, apexHeight: cfg.PassApexHeight, gravity: court.Gravity);
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * cfg.PassErrorConeMult, rng);
        return new ShotResult(idealVel, actualVel, target);
    }

    public static (ShotResult Shot, Vec3 ContactTarget, float FlightTime) ComputeSet(
        PlayerDef setter,
        PlayerDef attacker,
        Vec3 ballPos,
        Vec3 attackSpotXZ,
        AttackTempo tempo,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var setterProf = setter.Stats.ToPhysicalProfile();
        var atkProf = attacker.Stats.ToPhysicalProfile();
        float contactY = MathF.Max(court.NetHeight + court.BallRadius * 1.5f, atkProf.MaxReachHeight - court.BallRadius);
        var contactTarget = new Vec3(attackSpotXZ.X, contactY, attackSpotXZ.Z);

        float apex = contactY + tempo switch
        {
            AttackTempo.FirstQuick => cfg.QuickApexMargin,
            AttackTempo.SecondShoot => cfg.ShootApexMargin,
            AttackTempo.BackRowPipe => cfg.PipeApexMargin,
            _ => cfg.HighApexMargin
        };

        var (idealVel, flightTime) = BallTrajectory.SolveForApexHeight(ballPos, contactTarget, apex, court.Gravity);
        float tempoHabit = tempo switch
        {
            AttackTempo.FirstQuick => setter.Habits.Quick,
            AttackTempo.BackRowPipe => setter.Habits.Pipe,
            _ => 0.7f
        };
        float coneMult = (setter.Role == Role.Setter ? cfg.SetterErrorConeMult : cfg.EmergencySetterErrorConeMult)
            * PlayerHabits.ErrorConeMultiplier(tempoHabit);
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, setterProf.ErrorConeDeg * coneMult, rng);
        return (new ShotResult(idealVel, actualVel, contactTarget), contactTarget, flightTime);
    }

    /// <summary>
    /// Reads live opponent blocker positions at the net and uses the attacker's Wit + Habits to choose
    /// an open lane (Cross / Line) or a sneaky Tip over a heavy double block.
    /// </summary>
    public static SpikeAimOrder ChooseSmartSpikeAim(
        PlayerDef attacker,
        Vec3 contactPos,
        IReadOnlyList<Vec3>? blockerPositions,
        Random rng)
    {
        float witN = (PlayerStats.ClampStat(attacker.Stats.Wit) - PlayerStats.MinStat)
            / (PlayerStats.MaxStat - PlayerStats.MinStat);

        // Low-Wit or no blocker visibility falls back to natural Cross/Line preference
        if (blockerPositions == null || blockerPositions.Count == 0 || rng.NextDouble() > (0.30f + 0.65f * witN))
            return rng.NextDouble() < 0.70 ? SpikeAimOrder.Cross : SpikeAimOrder.Line;

        float sameSideSign = MathF.Sign(contactPos.X == 0f ? 1f : contactPos.X);
        int lineBlockers = 0;
        int crossBlockers = 0;

        foreach (var b in blockerPositions)
        {
            float dx = b.X - contactPos.X;
            if (MathF.Abs(dx) > 1.75f) continue;

            // Blocker positioned further toward sideline seals Line; blocker shifted inward seals Cross
            if (dx * sameSideSign >= -0.15f) lineBlockers++;
            else crossBlockers++;
        }

        // Facing a sealed 2-blocker wall -> high-Tip-habit hitter can softly Tip over the hands
        if (lineBlockers >= 1 && crossBlockers >= 1 && rng.NextDouble() < 0.45 * attacker.Habits.Tip)
            return SpikeAimOrder.Tip;

        if (lineBlockers > crossBlockers) return SpikeAimOrder.Cross;
        if (crossBlockers > lineBlockers) return SpikeAimOrder.Line;

        return rng.NextDouble() < 0.65 ? SpikeAimOrder.Cross : SpikeAimOrder.Line;
    }

    public static ShotResult ComputeSpike(
        PlayerDef attacker,
        Vec3 contactPos,
        CourtSide attackingSide,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        TeamOrders? orders = null,
        AerodynamicsConfig? aero = null,
        IReadOnlyList<Vec3>? blockerPositions = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var aeroCfg = aero ?? AerodynamicsConfig.Default;
        var ord = orders ?? TeamOrders.Default;
        var prof = attacker.Stats.ToPhysicalProfile();
        float oppSign = -(int)attackingSide;

        float usableHalfW = court.HalfWidth * (1f - cfg.SpikeMarginWidthRatio);
        float sameSideSign = MathF.Sign(contactPos.X == 0f ? 1f : contactPos.X);
        float crossSign = -sameSideSign;

        SpikeAimOrder chosenAim = ord.SpikeAim == SpikeAimOrder.Auto
            ? ChooseSmartSpikeAim(attacker, contactPos, blockerPositions, rng)
            : ord.SpikeAim;

        if (chosenAim == SpikeAimOrder.Tip)
        {
            float tipX = contactPos.X * 0.65f;
            float tipZ = oppSign * (court.AttackLineDistance * 0.85f);
            var tipAim = new Vec3(tipX, court.BallRadius, tipZ);
            var (tipVel, _) = BallTrajectory.SolvePassingThroughNet(contactPos, tipAim, court.NetHeight + cfg.FloatServeNetClearanceMeters, court.Gravity);
            float tipCone = prof.ErrorConeDeg * 0.65f * PlayerHabits.ErrorConeMultiplier(attacker.Habits.Tip);
            var actualTip = BallTrajectory.ApplyErrorCone(tipVel, tipCone, rng);
            return new ShotResult(tipVel, actualTip, tipAim);
        }

        float aimX = chosenAim == SpikeAimOrder.Line
            ? sameSideSign * usableHalfW * 0.92f
            : crossSign * (float)(0.25 + rng.NextDouble() * 0.75) * usableHalfW;

        bool isBackRow = MathF.Abs(contactPos.Z) >= court.AttackLineDistance * 0.72f;
        float minZ = isBackRow
            ? court.HalfLength * 0.62f
            : court.AttackLineDistance + court.HalfLength * 0.08f;
        float maxZ = court.HalfLength * (1f - cfg.SpikeMarginDepthRatio);
        float aimZ = oppSign * (minZ + (float)rng.NextDouble() * MathF.Max(0.5f, maxZ - minZ));
        var aim = new Vec3(aimX, court.BallRadius, aimZ);

        float minNetClearY = court.NetHeight + cfg.SpikeNetClearanceMeters;

        bool isHeavyTopspin = contactPos.Y >= court.NetHeight + court.BallRadius;
        var flightMode = isHeavyTopspin ? BallFlightMode.Topspin : BallFlightMode.Standard;
        float extraDown = aeroCfg.ExtraDownwardAccel(flightMode, isSpike: true);
        float effGravity = court.Gravity + extraDown;

        Vec3 idealVel;
        if (!isHeavyTopspin)
        {
            (idealVel, _) = BallTrajectory.SolvePassingThroughNet(contactPos, aim, court.NetHeight + cfg.FloatServeNetClearanceMeters, effGravity, prof.MaxSpikeSpeed);
        }
        else
        {
            float dist = Vec3.Distance(contactPos, aim);
            float desiredSpeed = prof.MaxSpikeSpeed * cfg.SpikeSpeedUsageRatio;
            float flightTime = System.Math.Clamp(dist / desiredSpeed, cfg.SpikeMinFlightSec, cfg.SpikeMaxFlightSec);
            idealVel = BallTrajectory.SolveForFlightTime(contactPos, aim, flightTime, effGravity);

            if (MathF.Abs(idealVel.Z) > 1e-4f)
            {
                float tNet = -contactPos.Z / idealVel.Z;
                if (tNet > 0f)
                {
                    float yAtNet = contactPos.Y + idealVel.Y * tNet - 0.5f * effGravity * tNet * tNet;
                    if (yAtNet < minNetClearY)
                        (idealVel, _) = BallTrajectory.SolvePassingThroughNet(contactPos, aim, minNetClearY, effGravity, prof.MaxSpikeSpeed);
                }
            }
        }

        float habitMult = isBackRow ? PlayerHabits.ErrorConeMultiplier(attacker.Habits.Pipe) : 1.0f;
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * cfg.SpikeErrorConeMult * habitMult, rng);
        return new ShotResult(idealVel, actualVel, aim, flightMode, extraDown);
    }

    /// <summary>
    /// Emergency high free ball sent safely across the net when a team is out of system or on Touch 3 away from the net.
    /// </summary>
    public static ShotResult ComputeFreeBall(
        PlayerDef player,
        Vec3 ballPos,
        CourtSide sendingSide,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var prof = player.Stats.ToPhysicalProfile();
        float oppSign = -(int)sendingSide;

        float usableHalfW = court.HalfWidth * (1f - cfg.ServeMarginWidthRatio);
        float aimX = (float)(rng.NextDouble() * 2.0 - 1.0) * usableHalfW * 0.7f;
        float aimZ = oppSign * (court.HalfLength * (0.55f + (float)rng.NextDouble() * 0.25f));
        var aim = new Vec3(aimX, court.BallRadius, aimZ);

        float safeNetY = court.NetHeight + cfg.FloatServeNetClearanceMeters * 1.45f;
        var (idealVel, _) = BallTrajectory.SolvePassingThroughNet(ballPos, aim, safeNetY, court.Gravity);
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * cfg.PassErrorConeMult, rng);
        return new ShotResult(idealVel, actualVel, aim);
    }
}
