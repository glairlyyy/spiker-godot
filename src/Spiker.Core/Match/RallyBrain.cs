using Spiker.Core.Animation;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

/// <summary>
/// Centralized, data-driven tuning parameters for RallyBrain (no inline magic numbers).
/// Can be serialized/loaded from JSON for rapid balance iteration.
/// </summary>
public sealed record MatchTuning(
    float SoleSetterReceivePenaltySec = 0.45f,
    float NonSetterRolePenaltyMeters = 100f,
    float FrontRowSetterPreferencePenaltyMeters = 8f,
    float InSystemWidthRatio = 0.44f,
    float InSystemMinDepthRatio = 0.045f,
    float InSystemMaxDepthRatio = 0.28f,
    float QuickMinSetterWit = 72f,
    float QuickMinMiddleAgility = 70f,
    float QuickPickChance = 0.42f,
    float PipeMinSetterWit = 70f,
    float PipePickChance = 0.35f,
    float ShootMinSetterWit = 65f,
    float JumpServeMinStrength = 78f,
    float JumpServeNetClearanceMeters = 0.56f,
    float FloatServeNetClearanceMeters = 0.82f,
    float SpikeNetClearanceMeters = 0.42f,
    float BackRowSpikeExtraNetClearanceMeters = 0.14f,
    float ServeErrorConeMult = 0.62f,
    float LeaveOutMinMarginMeters = 0.30f,
    float LeaveOutMaxMarginMeters = 0.95f,
    float PassApexHeight = 4.5f,
    float PassTargetHeight = 2.15f,
    float PassErrorConeMult = 1.05f,
    float PassIncomingSpeedPenaltyScale = 0.14f,
    float PassDiveErrorMult = 1.65f,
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
    float ServeMarginWidthRatio = 0.14f,
    float ServeMinDepthRatio = 0.55f,
    float ServeMaxDepthRatio = 0.88f,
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
    float ExtraDownwardAccel = 0f,
    float FloatWobbleAccel = 0f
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
        AerodynamicsConfig? aero = null,
        ServeTargetDecision? targetDecision = null,
        ServeTargetTuning? serveTuning = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var aeroCfg = aero ?? AerodynamicsConfig.Default;
        var ord = orders ?? TeamOrders.Default;
        var sCfg = serveTuning ?? ServeTargetTuning.Default;
        var prof = server.Stats.ToPhysicalProfile();
        float targetSideSign = -(int)servingSide;

        Vec3 aim;
        bool isShortTactical = targetDecision.HasValue && targetDecision.Value.Kind == ServeTargetKind.Short;
        if (targetDecision.HasValue && (targetDecision.Value.Kind != ServeTargetKind.Balanced || targetDecision.Value.Rationale == "HUMAN TARGET"))
        {
            aim = targetDecision.Value.AimPoint with { Y = court.BallRadius };
        }
        else
        {
            float usableHalfW = court.HalfWidth * (1f - cfg.ServeMarginWidthRatio);
            float aimX = (float)(rng.NextDouble() * 2.0 - 1.0) * usableHalfW;
            float depthRatio = cfg.ServeMinDepthRatio + (float)rng.NextDouble() * (cfg.ServeMaxDepthRatio - cfg.ServeMinDepthRatio);
            float aimZ = targetSideSign * (court.HalfLength * depthRatio);
            aim = new Vec3(aimX, court.BallRadius, aimZ);
        }

        var spot = Formations.ServeSpot(servingSide, court);
        var from = fromPos ?? new Vec3(spot.X, prof.StandingReach, spot.Z);

        bool useJumpServe = !isShortTactical && ord.Serve switch
        {
            ServeOrder.Jump => true,
            ServeOrder.Float => false,
            _ => server.Stats.Strength >= cfg.JumpServeMinStrength
        };

        var flightMode = useJumpServe ? BallFlightMode.Topspin : BallFlightMode.Float;
        float extraDown = aeroCfg.ExtraDownwardAccel(flightMode, isSpike: false, prof.TopspinScale);
        float floatWobble = aeroCfg.EffectiveFloatWobbleAccel(flightMode, prof.FloatWobbleScale);
        float effGravity = court.Gravity + extraDown;

        float habitMult = useJumpServe ? PlayerHabits.ErrorConeMultiplier(server.Habits.JumpServe) : 1.0f;
        float coneMult = (useJumpServe ? cfg.ServeErrorConeMult * 1.10f : cfg.ServeErrorConeMult * 0.80f) * habitMult;
        float coneDeg = prof.ErrorConeDeg * coneMult;

        // Add physical ball-radius + small error-cone safety margin over the 8m+ distance to the net tape
        float distToNet = MathF.Abs(from.Z);
        float coneSafetyY = distToNet * MathF.Tan(coneDeg * 0.30f * (MathF.PI / 180f));
        float netClearance = isShortTactical
            ? sCfg.ShortServeNetClearanceMeters
            : (useJumpServe ? cfg.JumpServeNetClearanceMeters : cfg.FloatServeNetClearanceMeters);
        float targetNetY = court.NetHeight + court.BallRadius + netClearance + coneSafetyY;
        var (idealVel, _) = BallTrajectory.SolvePassingThroughNet(from, aim, targetNetY, effGravity, prof.MaxServeSpeed);

        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, coneDeg, rng);
        return new ShotResult(idealVel, actualVel, aim, flightMode, extraDown, floatWobble);
    }

    public static ShotResult ComputePass(
        PlayerDef passer,
        Vec3 ballPos,
        CourtSide side,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        FormationConfig? formation = null,
        float incomingSpeed = 0f,
        bool wasDiving = false)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var prof = passer.Stats.ToPhysicalProfile();
        var target = Formations.SetterTargetZone(side, court, formation) with { Y = cfg.PassTargetHeight };
        var (idealVel, _) = BallTrajectory.SolveForApexHeight(ballPos, target, apexHeight: cfg.PassApexHeight, gravity: court.Gravity);

        // Hard serves/spikes and outstretched dives realistically widen pass error cone -> real Out-of-System plays!
        float speedMult = 1f + MathF.Max(0f, incomingSpeed - 10f) * cfg.PassIncomingSpeedPenaltyScale;
        float diveMult = wasDiving ? cfg.PassDiveErrorMult : 1f;
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, prof.ErrorConeDeg * cfg.PassErrorConeMult * speedMult * diveMult, rng);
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
        MatchTuning? tuning = null,
        RigConfig? attackerRigConfig = null,
        StatScalingConfig? scaling = null,
        float expectedApproachMomentum01 = 0.75f,
        float? contactHeightOverride = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        var setterProf = setter.Stats.ToPhysicalProfile(sCfg, setter.EffectiveBody);
        var atkRig = attackerRigConfig ?? RigConfig.FromBodyProfile(attacker.EffectiveBody, sCfg);
        var atkProf = attacker.Stats.ToPhysicalProfile(sCfg, attacker.EffectiveBody);
        float strikeApexY = JumpTiming.ComputeAttackerStrikeApexY(atkProf, atkRig, expectedApproachMomentum01);
        float defaultContactY = strikeApexY - court.BallRadius - sCfg.SetterStrikeComfortMarginMeters;
        float contactY = MathF.Max(court.BallRadius * 2f, contactHeightOverride ?? defaultContactY);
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
    /// Candidate attack options evaluated in the Minimax / Policy-Head array.
    /// </summary>
    public readonly record struct AttackPolicyOption(
        SpikeAimOrder Aim,
        ToolAimDecision? ToolAim = null
    );

    /// <summary>
    /// Unified Minimax / Policy-Head attack evaluator over mapped actions [Cross, Line, Tip, Tool].
    /// Computes real ExecutionProb * (1 - OpponentCounterProb) from live blocker positions, Wit, and Habits,
    /// then sorts descending and picks head (or random tie-break).
    /// Tool ONLY wins when a closed block seals Cross &amp; Line (eliminating mindless Tool spam).
    /// </summary>
    public static PolicyDecision<AttackPolicyOption> EvaluateAttackPolicy(
        PlayerDef attacker,
        Vec3 contactPos,
        CourtSide attackingSide,
        IReadOnlyList<Vec3>? blockerPositions,
        CourtSpec court,
        Random rng,
        bool allowTool = true,
        BlockTuning? blockTuning = null,
        DumpToolTuning? dumpTuning = null,
        PolicyConfig? policyConfig = null)
    {
        var bCfg = blockTuning ?? BlockTuning.Default;
        var dCfg = dumpTuning ?? DumpToolTuning.Default;
        float flexN = (PlayerStats.ClampStat(attacker.Stats.Flexibility) - PlayerStats.MinStat)
            / (PlayerStats.MaxStat - PlayerStats.MinStat);

        float sameSideSign = MathF.Sign(contactPos.X == 0f ? 1f : contactPos.X);
        int lineBlockers = 0;
        int crossBlockers = 0;
        int outerBlockerIdx = -1;
        float bestOuterScore = float.MinValue;

        if (blockerPositions != null)
        {
            for (int i = 0; i < blockerPositions.Count; i++)
            {
                float dx = blockerPositions[i].X - contactPos.X;
                if (MathF.Abs(dx) > dCfg.ToolAimMaxBlockerApproachDistMeters) continue;

                if (dx * sameSideSign >= -0.15f) lineBlockers++;
                else crossBlockers++;

                float sidelineScore = blockerPositions[i].X * sameSideSign;
                if (sidelineScore > bestOuterScore)
                {
                    bestOuterScore = sidelineScore;
                    outerBlockerIdx = i;
                }
            }
        }

        int totalSeal = lineBlockers + crossBlockers;
        bool sealedDouble = lineBlockers >= 1 && crossBlockers >= 1;
        var candidates = new List<ActionCandidate<AttackPolicyOption>>(4);

        // 1. Cross Spike: highest base execution margin, countered by cross blockers (+double-block seam seal)
        float crossExec = 0.86f + 0.10f * flexN;
        float crossCounter = (crossBlockers switch { 0 => 0.20f, 1 => 0.52f, _ => 0.72f }) + (sealedDouble ? 0.08f : 0f);
        candidates.Add(ActionPolicy.Evaluate(
            new AttackPolicyOption(SpikeAimOrder.Cross),
            crossExec, crossCounter, attacker.Stats.Wit, rng, "CROSS LANE", policyConfig));

        // 2. Line Spike: slightly tighter sideline margin, countered by line blockers (+double-block seam seal)
        float lineExec = 0.82f + 0.12f * flexN;
        float lineCounter = (lineBlockers switch { 0 => 0.22f, 1 => 0.54f, _ => 0.74f }) + (sealedDouble ? 0.08f : 0f);
        candidates.Add(ActionPolicy.Evaluate(
            new AttackPolicyOption(SpikeAimOrder.Line),
            lineExec, lineCounter, attacker.Stats.Wit, rng, "LINE LANE", policyConfig));

        // 3. Soft Tip over sealed hands: situational change-up against double block (easily dug if overused)
        float tipExec = 0.60f + 0.26f * attacker.Habits.Tip;
        float tipCounter = sealedDouble ? 0.50f : (totalSeal == 1 ? 0.68f : 0.82f);
        candidates.Add(ActionPolicy.Evaluate(
            new AttackPolicyOption(SpikeAimOrder.Tip),
            tipExec, tipCounter, attacker.Stats.Wit, rng, "TIP OVER BLOCK", policyConfig));

        // 4. Intentional Tool off outer blocker hand edge: shines against a sealed double block
        if (allowTool && outerBlockerIdx >= 0
            && attacker.Habits.Tool >= dCfg.ToolAimMinHabit
            && attacker.Stats.Wit >= dCfg.ToolAimMinWit)
        {
            var toolDecision = BuildToolAimDecision(contactPos, attackingSide, blockerPositions![outerBlockerIdx], outerBlockerIdx, court, bCfg, dCfg);
            float toolExec = 0.58f + 0.28f * attacker.Habits.Tool;
            float toolCounter = sealedDouble ? 0.36f : 0.66f;
            candidates.Add(ActionPolicy.Evaluate(
                new AttackPolicyOption(SpikeAimOrder.Auto, toolDecision),
                toolExec, toolCounter, attacker.Stats.Wit, rng, "TOOL OUTER EDGE", policyConfig));
        }

        return ActionPolicy.Select(candidates, rng, policyConfig);
    }

    /// <summary>
    /// Reads live opponent blocker positions at the net and uses the Minimax ActionPolicy
    /// to choose Cross, Line, or Tip over a heavy double block.
    /// </summary>
    public static SpikeAimOrder ChooseSmartSpikeAim(
        PlayerDef attacker,
        Vec3 contactPos,
        IReadOnlyList<Vec3>? blockerPositions,
        Random rng)
    {
        var decision = EvaluateAttackPolicy(
            attacker, contactPos,
            attackingSide: contactPos.Z <= 0f ? CourtSide.TeamA : CourtSide.TeamB,
            blockerPositions, CourtSpec.Default4v4, rng, allowTool: false);
        return decision.ChosenAction.Aim;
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
        IReadOnlyList<Vec3>? blockerPositions = null,
        float approachMomentum01 = 1.0f,
        Vec3? customAimSpot = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var aeroCfg = aero ?? AerodynamicsConfig.Default;
        var ord = orders ?? TeamOrders.Default;
        var prof = attacker.Stats.ToPhysicalProfile();
        float oppSign = -(int)attackingSide;

        float usableHalfW = court.HalfWidth * (1f - cfg.SpikeMarginWidthRatio);
        float sameSideSign = MathF.Sign(contactPos.X == 0f ? 1f : contactPos.X);
        float crossSign = -sameSideSign;

        SpikeAimOrder chosenAim = customAimSpot.HasValue
            ? SpikeAimOrder.Cross
            : (ord.SpikeAim == SpikeAimOrder.Auto
                ? ChooseSmartSpikeAim(attacker, contactPos, blockerPositions, rng)
                : ord.SpikeAim);

        if (!customAimSpot.HasValue && chosenAim == SpikeAimOrder.Tip)
        {
            float tipX = contactPos.X * 0.65f;
            float tipZ = oppSign * (court.AttackLineDistance * 0.85f);
            var tipAim = new Vec3(tipX, court.BallRadius, tipZ);
            var (tipVel, _) = BallTrajectory.SolvePassingThroughNet(contactPos, tipAim, court.NetHeight + cfg.FloatServeNetClearanceMeters, court.Gravity);
            float tipCone = prof.ErrorConeDeg * 0.65f * PlayerHabits.ErrorConeMultiplier(attacker.Habits.Tip);
            var actualTip = BallTrajectory.ApplyErrorCone(tipVel, tipCone, rng);
            return new ShotResult(tipVel, actualTip, tipAim);
        }

        bool isBackRow = MathF.Abs(contactPos.Z) >= court.AttackLineDistance * 0.72f;
        Vec3 aim;
        if (customAimSpot.HasValue)
        {
            float clampedX = System.Math.Clamp(customAimSpot.Value.X, -usableHalfW, usableHalfW);
            float maxZ = court.HalfLength * (1f - cfg.SpikeMarginDepthRatio);
            float clampedDepth = System.Math.Clamp(customAimSpot.Value.Z * oppSign, court.BallRadius * 3f, maxZ);
            aim = new Vec3(clampedX, court.BallRadius, oppSign * clampedDepth);
        }
        else
        {
            float aimX = chosenAim == SpikeAimOrder.Line
                ? sameSideSign * usableHalfW * 0.92f
                : crossSign * (float)(0.25 + rng.NextDouble() * 0.75) * usableHalfW;

            float minZ = isBackRow
                ? court.HalfLength * 0.62f
                : court.AttackLineDistance + court.HalfLength * 0.08f;
            float maxZ = court.HalfLength * (1f - cfg.SpikeMarginDepthRatio);
            float aimZ = oppSign * (minZ + (float)rng.NextDouble() * MathF.Max(0.5f, maxZ - minZ));
            aim = new Vec3(aimX, court.BallRadius, aimZ);
        }

        float minNetClearY = court.NetHeight + court.BallRadius + cfg.SpikeNetClearanceMeters
            + (isBackRow ? cfg.BackRowSpikeExtraNetClearanceMeters : 0f);

        bool isHeavyTopspin = contactPos.Y >= court.NetHeight + court.BallRadius;
        var flightMode = isHeavyTopspin ? BallFlightMode.Topspin : BallFlightMode.Standard;
        float extraDown = aeroCfg.ExtraDownwardAccel(flightMode, isSpike: true, prof.TopspinScale);
        float effGravity = court.Gravity + extraDown;

        float momentumSpikeMult = prof.StandingSpikeSpeedRatio
            + prof.ApproachSpikeBonusRatio * System.Math.Clamp(approachMomentum01, 0f, 1f);
        float effectiveMaxSpikeSpeed = prof.MaxSpikeSpeed * momentumSpikeMult;

        Vec3 idealVel;
        if (!isHeavyTopspin)
        {
            (idealVel, _) = BallTrajectory.SolvePassingThroughNet(contactPos, aim, court.NetHeight + cfg.FloatServeNetClearanceMeters, effGravity, effectiveMaxSpikeSpeed);
        }
        else
        {
            float dist = Vec3.Distance(contactPos, aim);
            float desiredSpeed = effectiveMaxSpikeSpeed * cfg.SpikeSpeedUsageRatio;
            float flightTime = System.Math.Clamp(dist / desiredSpeed, cfg.SpikeMinFlightSec, cfg.SpikeMaxFlightSec);
            idealVel = BallTrajectory.SolveForFlightTime(contactPos, aim, flightTime, effGravity);

            if (MathF.Abs(idealVel.Z) > 1e-4f)
            {
                float tNet = -contactPos.Z / idealVel.Z;
                if (tNet > 0f)
                {
                    float yAtNet = contactPos.Y + idealVel.Y * tNet - 0.5f * effGravity * tNet * tNet;
                    if (yAtNet < minNetClearY)
                        (idealVel, _) = BallTrajectory.SolvePassingThroughNet(contactPos, aim, minNetClearY, effGravity, effectiveMaxSpikeSpeed);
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

    /// <summary>
    /// Plans a full synchronized team offense during Setting: picks primary attacker, 6-tier tempo
    /// (MinusTempo / FirstQuick A-B-C / Slide / SecondShoot / BackRowPipe / ThirdHigh), Back-Set vs Front-Set,
    /// and real multi-waypoint approach paths for all eligible attackers (including MB decoys).
    /// </summary>
    public static SynchronizedOffensePlan PlanSynchronizedOffense(
        TeamDef team,
        int setterIndex,
        Vec3 setterPos,
        bool inSystem,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        TempoLadderTuning? tempoTuning = null,
        FormationConfig? formation = null,
        Func<int, bool>? isFrontRow = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var tCfg = tempoTuning ?? TempoLadderTuning.Default;
        var fCfg = formation ?? FormationConfig.Default;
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
        float s = (int)team.Side;
        float setterWitN = (PlayerStats.ClampStat(setter.Stats.Wit) - PlayerStats.MinStat)
            / (PlayerStats.MaxStat - PlayerStats.MinStat);

        // Minimax / Policy-Head mapped array over ALL legal offensive options in this rotation
        var offenseCandidates = new List<ActionCandidate<(int AttackerIdx, AttackTempo Tempo, QuickZone Zone, SetDirection Dir)>>();

        for (int i = 0; i < team.Roster.Count; i++)
        {
            if (i == setterIndex) continue;
            var p = team.Roster[i];
            bool isFront = Front(i);
            float strN = (PlayerStats.ClampStat(p.Stats.Strength) - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
            float agiN = (PlayerStats.ClampStat(p.Stats.Agility) - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);

            if (isFront && inSystem && setterIsReal && p.Role == Role.MiddleBlocker)
            {
                float quickHabit = (setter.Habits.Quick + p.Habits.Quick) * 0.5f;

                // Option A: Minus Tempo (strict gate: In-System + Setter Wit >= 80 + MB Quick Habit >= 0.70)
                if (setter.Stats.Wit >= tCfg.MinusMinSetterWit
                    && p.Habits.Quick >= tCfg.MinusMinQuickHabit
                    && p.Stats.Agility >= tCfg.FirstQuickPickMinMiddleAgility)
                {
                    var mZone = rng.NextDouble() < 0.62 ? QuickZone.A : QuickZone.B;
                    float exec = 0.62f + 0.12f * quickHabit + 0.04f * setterWitN;
                    float oppCounter = 0.25f; // High reward, real whiff risk
                    offenseCandidates.Add(ActionPolicy.Evaluate(
                        (i, AttackTempo.MinusTempo, mZone, SetDirection.FrontSet),
                        exec, oppCounter, setter.Stats.Wit, rng, "MINUS TEMPO"));
                }

                // Option B: Curved Slide behind setter
                if (setter.Stats.Wit >= tCfg.SlideMinSetterWit && p.Habits.Quick >= tCfg.SlideMinQuickHabit)
                {
                    float exec = 0.66f + 0.12f * quickHabit + 0.04f * agiN;
                    float oppCounter = 0.28f;
                    offenseCandidates.Add(ActionPolicy.Evaluate(
                        (i, AttackTempo.Slide, QuickZone.C, SetDirection.BackSet),
                        exec, oppCounter, setter.Stats.Wit, rng, "SLIDE BACK-SET"));
                }

                // Option C: 1st-Tempo Quick (Zones A / B / C)
                if (setter.Stats.Wit >= tCfg.FirstQuickPickMinSetterWit && p.Stats.Agility >= tCfg.FirstQuickPickMinMiddleAgility)
                {
                    double zRoll = rng.NextDouble();
                    QuickZone qZone = zRoll < 0.44 ? QuickZone.A : (zRoll < 0.76 || setter.Stats.Wit < tCfg.BackSetMinSetterWit ? QuickZone.B : QuickZone.C);
                    SetDirection qDir = qZone == QuickZone.C ? SetDirection.BackSet : SetDirection.FrontSet;
                    float exec = 0.70f + 0.12f * quickHabit;
                    float oppCounter = 0.30f;
                    offenseCandidates.Add(ActionPolicy.Evaluate(
                        (i, AttackTempo.FirstQuick, qZone, qDir),
                        exec, oppCounter, setter.Stats.Wit, rng, $"QUICK {qZone}"));
                }
            }

            if (!isFront)
            {
                // Back-Row Pipe option (strictly behind 3m line)
                bool canPipe = frontCandidates.Count == 0
                    || (inSystem && setterIsReal && setter.Stats.Wit >= tCfg.PipeMinSetterWit);
                if (canPipe)
                {
                    float pipeHabit = (setter.Habits.Pipe + p.Habits.Pipe) * 0.5f;
                    float roleBonus = p.Role == Role.WingSpiker ? 0.06f : -0.06f;
                    float exec = 0.68f + 0.14f * pipeHabit + roleBonus;
                    float oppCounter = 0.31f;
                    offenseCandidates.Add(ActionPolicy.Evaluate(
                        (i, AttackTempo.BackRowPipe, QuickZone.A, SetDirection.FrontSet),
                        exec, oppCounter, setter.Stats.Wit, rng, "BACK-ROW PIPE"));
                }
            }
            else
            {
                // Front-Row Wing / Shoot / High / Back-Set
                AttackTempo wingTempo = (inSystem && setterIsReal && setter.Stats.Wit >= tCfg.ShootMinSetterWit)
                    ? AttackTempo.SecondShoot
                    : AttackTempo.ThirdHigh;
                var spot = Formations.AttackSpot(team, i, court, isFrontRow: true, fCfg);
                bool isBehindSetter = (spot.X - setterPos.X) * s < -court.HalfWidth * 0.06f;
                SetDirection dir = (isBehindSetter && setterIsReal && setter.Stats.Wit >= tCfg.BackSetMinSetterWit)
                    ? SetDirection.BackSet
                    : SetDirection.FrontSet;

                float roleBonus = p.Role == Role.WingSpiker ? 0.08f : (p.Role == Role.MiddleBlocker ? -0.08f : -0.10f);
                float exec = (wingTempo == AttackTempo.SecondShoot ? 0.78f : 0.84f) + 0.08f * strN + roleBonus;
                float oppCounter = wingTempo == AttackTempo.SecondShoot ? 0.35f : 0.44f;
                offenseCandidates.Add(ActionPolicy.Evaluate(
                    (i, wingTempo, QuickZone.A, dir),
                    exec, oppCounter, setter.Stats.Wit, rng, $"{wingTempo} {dir}"));
            }
        }

        var policyPick = ActionPolicy.Select(offenseCandidates, rng);
        int primaryIdx = policyPick.ChosenAction.AttackerIdx;
        AttackTempo primaryTempo = policyPick.ChosenAction.Tempo;
        QuickZone primaryZone = policyPick.ChosenAction.Zone;
        SetDirection primaryDirection = policyPick.ChosenAction.Dir;

        // Build synchronized approach plans for ALL eligible attackers (primary + real sync decoys)
        var approaches = new List<AttackerApproachPlan>();
        for (int i = 0; i < team.Roster.Count; i++)
        {
            if (i == setterIndex) continue;

            bool isPrimary = i == primaryIdx;
            bool isFront = Front(i);
            AttackTempo planTempo;
            QuickZone planZone = QuickZone.A;
            SetDirection planDir = SetDirection.FrontSet;
            IReadOnlyList<Vec3> waypoints;

            if (isPrimary)
            {
                planTempo = primaryTempo;
                planZone = primaryZone;
                planDir = primaryDirection;

                if (primaryTempo == AttackTempo.Slide)
                {
                    waypoints = Formations.SlideWaypoints(team.Side, setterPos, court, fCfg);
                }
                else if (primaryTempo is AttackTempo.MinusTempo or AttackTempo.FirstQuick)
                {
                    var takeoff = Formations.QuickZoneSpot(team.Side, primaryZone, setterPos, court, fCfg);
                    waypoints = new[] { Formations.ApproachStartSpot(takeoff, team.Side, court, fCfg), takeoff };
                }
                else
                {
                    var takeoff = Formations.AttackSpot(team, i, court, isFront, fCfg);
                    Vec3 approachStart = isFront && (primaryTempo is AttackTempo.SecondShoot or AttackTempo.ThirdHigh)
                        ? Formations.WideArcApproachStartSpot(
                            takeoff, team.Side, court,
                            team.Roster[i].Stats.ToPhysicalProfile().WideArcApproachWidthRatio, fCfg)
                        : Formations.ApproachStartSpot(takeoff, team.Side, court, fCfg);
                    waypoints = new[] { approachStart, takeoff };
                }
            }
            else
            {
                // Decoy / secondary sync attacker: MB runs Quick or Slide decoy; Wing runs Shoot/High; Back-Row runs Pipe sync
                var role = team.Roster[i].Role;
                if (isFront && role == Role.MiddleBlocker)
                {
                    planTempo = inSystem ? AttackTempo.FirstQuick : AttackTempo.ThirdHigh;
                    planZone = QuickZone.A;
                    var takeoff = Formations.QuickZoneSpot(team.Side, planZone, setterPos, court, fCfg);
                    waypoints = new[] { Formations.ApproachStartSpot(takeoff, team.Side, court, fCfg), takeoff };
                }
                else if (!isFront)
                {
                    planTempo = AttackTempo.BackRowPipe;
                    var takeoff = Formations.AttackSpot(team, i, court, isFrontRow: false, fCfg);
                    waypoints = new[] { Formations.ApproachStartSpot(takeoff, team.Side, court, fCfg), takeoff };
                }
                else
                {
                    planTempo = inSystem ? AttackTempo.SecondShoot : AttackTempo.ThirdHigh;
                    var takeoff = Formations.AttackSpot(team, i, court, isFrontRow: true, fCfg);
                    bool behind = (takeoff.X - setterPos.X) * s < -court.HalfWidth * 0.06f;
                    planDir = behind ? SetDirection.BackSet : SetDirection.FrontSet;
                    var approachStart = Formations.WideArcApproachStartSpot(
                        takeoff, team.Side, court,
                        team.Roster[i].Stats.ToPhysicalProfile().WideArcApproachWidthRatio, fCfg);
                    waypoints = new[] { approachStart, takeoff };
                }
            }

            var profile = tCfg.GetProfile(planTempo);
            approaches.Add(new AttackerApproachPlan(
                PlayerIndex: i,
                Tempo: planTempo,
                Zone: planZone,
                Direction: planDir,
                Waypoints: waypoints,
                JumpLeadBeforeSetSec: profile.JumpLeadBeforeSetSec,
                IsPrimary: isPrimary,
                IsDecoy: !isPrimary
            ));
        }

        return new SynchronizedOffensePlan(
            PrimaryAttackerIndex: primaryIdx,
            PrimaryTempo: primaryTempo,
            QuickZone: primaryZone,
            SetDirection: primaryDirection,
            AllAttackerApproaches: approaches
        );
    }

    /// <summary>
    /// Solves a set trajectory using the full 6-tier <see cref="TempoLadderTuning"/>:
    /// flight-time flat fast sets (0.28–0.34s for Minus Tempo, fast FirstQuick/Slide) vs apex-height arcs.
    /// </summary>
    public static TempoSetPlan ComputeTempoSet(
        PlayerDef setter,
        PlayerDef attacker,
        Vec3 ballPos,
        Vec3 attackSpotXZ,
        AttackTempo tempo,
        QuickZone zone,
        SetDirection direction,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        TempoLadderTuning? tempoTuning = null,
        RigConfig? attackerRigConfig = null,
        StatScalingConfig? scaling = null,
        float expectedApproachMomentum01 = 0.85f,
        float? contactHeightOverride = null)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var tCfg = tempoTuning ?? TempoLadderTuning.Default;
        var sCfg = scaling ?? StatScalingConfig.Default;
        var profile = tCfg.GetProfile(tempo);
        var setterProf = setter.Stats.ToPhysicalProfile(sCfg, setter.EffectiveBody);
        var atkRig = attackerRigConfig ?? RigConfig.FromBodyProfile(attacker.EffectiveBody, sCfg);
        var atkProf = attacker.Stats.ToPhysicalProfile(sCfg, attacker.EffectiveBody);

        float strikeApexY = JumpTiming.ComputeAttackerStrikeApexY(atkProf, atkRig, expectedApproachMomentum01);
        float defaultContactY = strikeApexY - court.BallRadius - sCfg.SetterStrikeComfortMarginMeters;
        float contactY = MathF.Max(court.BallRadius * 2f, contactHeightOverride ?? defaultContactY);
        var contactTarget = new Vec3(attackSpotXZ.X, contactY, attackSpotXZ.Z);

        Vec3 idealVel;
        float flightTime;
        if (profile.UseFlightTimeSolve)
        {
            flightTime = tempo == AttackTempo.MinusTempo
                ? System.Math.Clamp(profile.TargetFlightTimeSec, tCfg.MinusTargetFlightMinSec, tCfg.MinusTargetFlightMaxSec)
                : MathF.Max(0.22f, profile.TargetFlightTimeSec);
            idealVel = BallTrajectory.SolveForFlightTime(ballPos, contactTarget, flightTime, court.Gravity);
        }
        else
        {
            float apex = contactY + profile.ApexMarginMeters;
            (idealVel, flightTime) = BallTrajectory.SolveForApexHeight(ballPos, contactTarget, apex, court.Gravity);
        }

        float tempoHabit = tempo switch
        {
            AttackTempo.MinusTempo => setter.Habits.Quick,
            AttackTempo.FirstQuick => setter.Habits.Quick,
            AttackTempo.Slide => setter.Habits.Quick,
            AttackTempo.BackRowPipe => setter.Habits.Pipe,
            _ => 0.72f
        };

        float coneMult = (setter.Role == Role.Setter ? cfg.SetterErrorConeMult : cfg.EmergencySetterErrorConeMult)
            * profile.ErrorConeScale
            * PlayerHabits.ErrorConeMultiplier(tempoHabit);
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, setterProf.ErrorConeDeg * coneMult, rng);

        return new TempoSetPlan(
            Shot: new ShotResult(idealVel, actualVel, contactTarget),
            ContactTarget: contactTarget,
            EstimatedFlightSec: flightTime,
            JumpLeadBeforeSetSec: profile.JumpLeadBeforeSetSec,
            Tempo: tempo,
            Zone: zone,
            Direction: direction
        );
    }

    /// <summary>
    /// Evaluates whether an airborne Minus Tempo attacker makes clean contact or suffers a real mid-air WHIFF!
    /// caused by setter Error Cone drift pushing the fast flat ball outside their strike window.
    /// </summary>
    public static MinusTempoWhiffResult EvaluateMinusTempoContact(
        Vec3 ballPos,
        Vec3 attackerPos,
        float currentReachHeight,
        Vec3 intendedContactTarget,
        TempoLadderTuning? tempoTuning = null)
    {
        var tCfg = tempoTuning ?? TempoLadderTuning.Default;
        var profile = tCfg.GetProfile(AttackTempo.MinusTempo);

        float dx = ballPos.X - attackerPos.X;
        float dz = ballPos.Z - attackerPos.Z;
        float horizDist = MathF.Sqrt(dx * dx + dz * dz);
        float setDrift = Vec3.Distance(ballPos, intendedContactTarget);

        if (ballPos.Y > currentReachHeight + profile.HitWindowVertMarginMeters)
            return new MinusTempoWhiffResult(true, ballPos.Y - currentReachHeight, "SET TOO HIGH");

        if (horizDist > profile.HitWindowHorizMeters)
            return new MinusTempoWhiffResult(true, horizDist, setDrift >= tCfg.MinusWhiffMinSetErrorMeters ? "SET DRIFT" : "OUT OF REACH");

        float lowFloor = MathF.Max(1.0f, currentReachHeight - 0.85f);
        if (ballPos.Y < lowFloor)
            return new MinusTempoWhiffResult(true, lowFloor - ballPos.Y, "SET TOO LOW");

        return new MinusTempoWhiffResult(false, horizDist, "CLEAN CONTACT");
    }

    /// <summary>
    /// Evaluates whether a Front-Row Setter on Touch 2 should execute an emergent Setter Dump
    /// directly into open opponent court instead of setting an attacker.
    /// </summary>
    public static SetterDumpDecision EvaluateSetterDump(
        TeamDef attackingTeam,
        int setterIndex,
        Vec3 setterPos,
        bool setterIsFrontRow,
        bool inSystem,
        Vec3 ballPos,
        IReadOnlyList<Vec3>? oppBlockerPositions,
        CourtSpec court,
        Random rng,
        DumpToolTuning? dumpTuning = null)
    {
        var dCfg = dumpTuning ?? DumpToolTuning.Default;
        var setter = attackingTeam.Roster[setterIndex];
        float oppSign = -(int)attackingTeam.Side;

        if (!setterIsFrontRow || !inSystem || setter.Role != Role.Setter)
            return new SetterDumpDecision(false, Vec3.Zero, 0f, "NOT ELIGIBLE");

        if (setter.Stats.Wit < dCfg.SetterDumpMinWit)
            return new SetterDumpDecision(false, Vec3.Zero, 0f, "LOW WIT");

        if (ballPos.Y > dCfg.SetterDumpMaxBallHeightMeters)
            return new SetterDumpDecision(false, Vec3.Zero, 0f, "BALL TOO HIGH");

        float minClearance = float.MaxValue;
        float nearestBlockerX = 0f;
        if (oppBlockerPositions != null && oppBlockerPositions.Count > 0)
        {
            foreach (var b in oppBlockerPositions)
            {
                float dx = b.X - setterPos.X;
                float dz = b.Z - setterPos.Z;
                float d = MathF.Sqrt(dx * dx + dz * dz);
                if (d < minClearance)
                {
                    minClearance = d;
                    nearestBlockerX = b.X;
                }
            }
        }
        else
        {
            minClearance = court.HalfWidth;
        }

        if (minClearance < dCfg.SetterDumpMinBlockerClearanceMeters)
            return new SetterDumpDecision(false, Vec3.Zero, minClearance, "BLOCKER SEALED");

        // Minimax / Policy-Head comparison: Dump into open pocket vs Set to attackers
        float witExcess = (setter.Stats.Wit - dCfg.SetterDumpMinWit) / MathF.Max(1f, PlayerStats.MaxStat - dCfg.SetterDumpMinWit);
        float dumpExec = 0.72f + 0.20f * witExcess;
        float dumpCounter = System.Math.Clamp(0.62f - (minClearance - dCfg.SetterDumpMinBlockerClearanceMeters) * 0.16f, 0.22f, 0.72f);
        var dumpCandidates = new[]
        {
            ActionPolicy.Evaluate(true, dumpExec, dumpCounter, setter.Stats.Wit, rng, "SETTER DUMP"),
            ActionPolicy.Evaluate(false, 0.84f, 0.34f, setter.Stats.Wit, rng, "HOLD SET")
        };
        if (!ActionPolicy.Select(dumpCandidates, rng).ChosenAction)
            return new SetterDumpDecision(false, Vec3.Zero, minClearance, "HELD SET");

        // Aim away from nearest opponent blocker into open short pocket just past the net
        float awayDir = nearestBlockerX >= 0f ? -1f : 1f;
        float targetX = System.Math.Clamp(awayDir * court.HalfWidth * 0.52f, -court.HalfWidth * 0.82f, court.HalfWidth * 0.82f);
        float targetZ = oppSign * court.HalfLength * dCfg.SetterDumpTargetDepthRatio;
        return new SetterDumpDecision(true, new Vec3(targetX, court.BallRadius, targetZ), minClearance, "OPEN POCKET");
    }

    /// <summary>
    /// Computes the deceptive Touch-2 Setter Dump trajectory just clearing the net into the open short pocket.
    /// </summary>
    public static ShotResult ComputeSetterDumpShot(
        PlayerDef setter,
        Vec3 ballPos,
        Vec3 targetSpot,
        CourtSpec court,
        Random rng,
        DumpToolTuning? dumpTuning = null,
        MatchTuning? tuning = null)
    {
        var dCfg = dumpTuning ?? DumpToolTuning.Default;
        var cfg = tuning ?? MatchTuning.Default;
        var prof = setter.Stats.ToPhysicalProfile();

        var aim = targetSpot with { Y = court.BallRadius };
        float netY = court.NetHeight + court.BallRadius + dCfg.SetterDumpNetClearanceMeters;
        var (idealVel, _) = BallTrajectory.SolvePassingThroughNet(ballPos, aim, netY, court.Gravity, prof.MaxSpikeSpeed * 0.78f);
        float cone = prof.ErrorConeDeg * cfg.SetterErrorConeMult * PlayerHabits.ErrorConeMultiplier(setter.Habits.Tip);
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, cone, rng);
        return new ShotResult(idealVel, actualVel, aim);
    }

    /// <summary>
    /// Emergent tactical serve target selector driven by Minimax ActionPolicy over [Seam, Weak, Short, Balanced]:
    /// Seam prefers Back-Row passer gaps, Weak targets lowest Flexibility/Wit back-court passer, Short drops in front of 3m line.
    /// </summary>
    public static ServeTargetDecision ChooseServeTarget(
        PlayerDef server,
        CourtSide servingSide,
        TeamDef receivingTeam,
        IReadOnlyList<Vec3> receiverPositions,
        CourtSpec court,
        Random rng,
        ServeTargetOrder order = ServeTargetOrder.Auto,
        ServeTargetTuning? serveTuning = null)
    {
        var sCfg = serveTuning ?? ServeTargetTuning.Default;
        float oppSign = -(int)servingSide;
        float maxSafeX = court.HalfWidth * (1f - sCfg.TacticalServeMarginWidthRatio);
        float minSafeZ = court.AttackLineDistance * 0.45f;
        float maxSafeZ = court.HalfLength * (1f - sCfg.TacticalServeMarginWidthRatio * 0.65f);

        Vec3 ClampInOppCourt(float x, float absZ)
        {
            float cx = System.Math.Clamp(x, -maxSafeX, maxSafeX);
            float cz = oppSign * System.Math.Clamp(absZ, minSafeZ, maxSafeZ);
            return new Vec3(cx, court.BallRadius, cz);
        }

        if (order == ServeTargetOrder.Balanced || (order == ServeTargetOrder.Auto && server.Stats.Wit < sCfg.MinTacticalServeWit))
        {
            float bx = (float)(rng.NextDouble() * 2.0 - 1.0) * maxSafeX;
            float bz = court.HalfLength * sCfg.DeepTargetDepthRatio;
            return new ServeTargetDecision(ServeTargetKind.Balanced, ClampInOppCourt(bx, bz), -1, -1, "BALANCED");
        }

        // Identify Seam pair: strongly prefer BACK-ROW passers (behind 3m line) before falling back to front-row pairs
        int seamA = -1, seamB = -1;
        float bestSeamScore = float.MaxValue;
        float minSpan = court.HalfWidth * sCfg.SeamMinPairLateralSpanRatio;
        float maxSpan = court.HalfWidth * sCfg.SeamMaxPairLateralSpanRatio;

        for (int i = 0; i < receiverPositions.Count; i++)
        {
            for (int j = i + 1; j < receiverPositions.Count; j++)
            {
                float dzDiff = MathF.Abs(receiverPositions[i].Z - receiverPositions[j].Z);
                if (dzDiff > court.HalfLength * 0.42f) continue;

                float dx = MathF.Abs(receiverPositions[i].X - receiverPositions[j].X);
                if (dx < minSpan || dx > maxSpan) continue;

                bool bothBack = MathF.Abs(receiverPositions[i].Z) >= court.AttackLineDistance * 0.90f
                    && MathF.Abs(receiverPositions[j].Z) >= court.AttackLineDistance * 0.90f;
                // Prefer back-row seam pairs (lower score wins)
                float pairScore = dx + (bothBack ? 0f : court.HalfWidth * 2.0f);
                if (pairScore < bestSeamScore)
                {
                    bestSeamScore = pairScore;
                    seamA = i;
                    seamB = j;
                }
            }
        }

        // Identify Weakest passer (lowest weighted Flexibility + Wit; slight preference for back-row passers)
        int weakIdx = 0;
        float lowestPassScore = float.MaxValue;
        float weakestRawStat = 99f;
        for (int i = 0; i < receivingTeam.Roster.Count && i < receiverPositions.Count; i++)
        {
            var st = receivingTeam.Roster[i].Stats;
            float rawScore = st.Flexibility * sCfg.WeakFlexibilityWeight + st.Wit * sCfg.WeakWitWeight;
            bool isBack = MathF.Abs(receiverPositions[i].Z) >= court.AttackLineDistance * 0.90f;
            float effectiveScore = rawScore + (isBack ? 0f : 6f);
            if (effectiveScore < lowestPassScore)
            {
                lowestPassScore = effectiveScore;
                weakestRawStat = rawScore;
                weakIdx = i;
            }
        }

        ServeTargetKind chosenKind;
        if (order == ServeTargetOrder.Seam)
            chosenKind = seamA >= 0 ? ServeTargetKind.Seam : ServeTargetKind.Weak;
        else if (order == ServeTargetOrder.Weak)
            chosenKind = ServeTargetKind.Weak;
        else if (order == ServeTargetOrder.Short)
            chosenKind = ServeTargetKind.Short;
        else
        {
            // Minimax / Policy-Head mapped array over [Seam, Weak, Short, Balanced]
            float flexN = (PlayerStats.ClampStat(server.Stats.Flexibility) - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
            float weakNorm = (PlayerStats.ClampStat(weakestRawStat) - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
            var serveCandidates = new List<ActionCandidate<ServeTargetKind>>(4);

            if (seamA >= 0)
            {
                float seamExec = 0.78f + 0.12f * flexN;
                float seamCounter = 0.37f; // Creates SEAM? hesitation
                serveCandidates.Add(ActionPolicy.Evaluate(ServeTargetKind.Seam, seamExec, seamCounter, server.Stats.Wit, rng, "SEAM GAP"));
            }

            // Weak passer: clearly dominates when opponent has a low-Flexibility/Wit passer, ties Seam against strong passers
            float weakExec = 0.82f + 0.10f * flexN;
            float weakCounter = 0.24f + 0.22f * weakNorm;
            serveCandidates.Add(ActionPolicy.Evaluate(ServeTargetKind.Weak, weakExec, weakCounter, server.Stats.Wit, rng, "WEAK PASSER"));

            if (server.Stats.Wit >= sCfg.ShortServeMinWit)
            {
                float shortExec = 0.76f + 0.14f * flexN;
                float shortCounter = 0.36f;
                serveCandidates.Add(ActionPolicy.Evaluate(ServeTargetKind.Short, shortExec, shortCounter, server.Stats.Wit, rng, "SHORT FRONT-3M"));
            }

            serveCandidates.Add(ActionPolicy.Evaluate(ServeTargetKind.Balanced, 0.86f, 0.46f, server.Stats.Wit, rng, "DEEP BALANCED"));
            chosenKind = ActionPolicy.Select(serveCandidates, rng).ChosenAction;
        }

        if (chosenKind == ServeTargetKind.Seam && seamA >= 0 && seamB >= 0)
        {
            float mix = sCfg.SeamTargetMixRatio;
            float sx = receiverPositions[seamA].X * (1f - mix) + receiverPositions[seamB].X * mix;
            float sz = MathF.Abs(receiverPositions[seamA].Z * (1f - mix) + receiverPositions[seamB].Z * mix);
            return new ServeTargetDecision(ServeTargetKind.Seam, ClampInOppCourt(sx, sz), seamA, seamB, "SEAM GAP");
        }

        if (chosenKind == ServeTargetKind.Short)
        {
            int frontIdx = 0;
            float smallestZ = float.MaxValue;
            for (int i = 0; i < receiverPositions.Count; i++)
            {
                float az = MathF.Abs(receiverPositions[i].Z);
                if (az < smallestZ)
                {
                    smallestZ = az;
                    frontIdx = i;
                }
            }
            float awayX = receiverPositions.Count > 0 && receiverPositions[frontIdx].X >= 0f
                ? -court.HalfWidth * 0.45f
                : court.HalfWidth * 0.45f;
            float shortAbsZ = court.AttackLineDistance * System.Math.Clamp(sCfg.ShortServeDepthRatioOfAttackLine, 0.45f, sCfg.ShortServeMaxDepthRatioOfAttackLine);
            return new ServeTargetDecision(ServeTargetKind.Short, ClampInOppCourt(awayX, shortAbsZ), frontIdx, -1, "SHORT FRONT-3M");
        }

        if (chosenKind == ServeTargetKind.Balanced)
        {
            float bx = (float)(rng.NextDouble() * 2.0 - 1.0) * maxSafeX;
            float bz = court.HalfLength * sCfg.DeepTargetDepthRatio;
            return new ServeTargetDecision(ServeTargetKind.Balanced, ClampInOppCourt(bx, bz), -1, -1, "BALANCED");
        }

        // Weak passer target
        var weakPos = receiverPositions.Count > weakIdx ? receiverPositions[weakIdx] : new Vec3(0f, 0f, oppSign * court.HalfLength * sCfg.DeepTargetDepthRatio);
        float weakAbsZ = MathF.Max(court.AttackLineDistance * 1.15f, MathF.Abs(weakPos.Z));
        return new ServeTargetDecision(ServeTargetKind.Weak, ClampInOppCourt(weakPos.X, weakAbsZ), weakIdx, -1, "WEAK PASSER");
    }

    private static ToolAimDecision BuildToolAimDecision(
        Vec3 contactPos,
        CourtSide attackingSide,
        Vec3 targetBlocker,
        int outerBlockerIdx,
        CourtSpec court,
        BlockTuning bCfg,
        DumpToolTuning dCfg)
    {
        float outerSideSign = targetBlocker.X >= 0f ? 1f : -1f;
        float halfHandW = bCfg.HandBoxWidthMeters * 0.5f;
        // Aim squarely inside BlockBrain.ClassifyBlockContact's outer ToolEdge zone
        float edgeOffsetX = outerSideSign * halfHandW * dCfg.ToolEdgeTargetFracOfHalfWidth;

        float oppSign = -(int)attackingSide;
        float netBlockerZ = targetBlocker.Z;
        float handY = MathF.Max(court.NetHeight + court.BallRadius * 1.4f, contactPos.Y - 0.14f);
        var handEdgeTarget = new Vec3(targetBlocker.X + edgeOffsetX, handY, netBlockerZ);

        // Keep fallback FloorAimPoint strictly IN BOUNDS near the back sideline/corner so if the blocker
        // fails to touch it, the spike still lands in court instead of flying 6m out of bounds!
        float floorZ = oppSign * court.HalfLength * dCfg.ToolAimTargetDepthRatio;
        float dzToNet = netBlockerZ - contactPos.Z;
        float dzToFloor = floorZ - contactPos.Z;
        float tScale = MathF.Abs(dzToNet) > 0.05f ? dzToFloor / dzToNet : 2.5f;
        float projectedX = contactPos.X + (handEdgeTarget.X - contactPos.X) * tScale;
        float floorX = System.Math.Clamp(projectedX, -court.HalfWidth * 0.90f, court.HalfWidth * 0.90f);
        var floorAim = new Vec3(floorX, court.BallRadius, floorZ);

        return new ToolAimDecision(
            TargetBlockerIndex: outerBlockerIdx,
            HandEdgeTarget: handEdgeTarget,
            FloorAimPoint: floorAim,
            EdgeOffsetX: edgeOffsetX,
            OuterSideSign: outerSideSign
        );
    }

    /// <summary>
    /// Evaluates via the Minimax AttackPolicy whether a high-Tool-habit, high-Wit attacker should
    /// deliberately aim at the outer ToolEdge of a closed block rather than hitting Cross/Line/Tip.
    /// </summary>
    public static ToolAimDecision? ChooseToolAim(
        PlayerDef attacker,
        Vec3 contactPos,
        CourtSide attackingSide,
        IReadOnlyList<Vec3>? blockerPositions,
        CourtSpec court,
        Random rng,
        BlockTuning? blockTuning = null,
        DumpToolTuning? dumpTuning = null)
    {
        var decision = EvaluateAttackPolicy(
            attacker, contactPos, attackingSide, blockerPositions, court, rng,
            allowTool: true, blockTuning: blockTuning, dumpTuning: dumpTuning);
        return decision.ChosenAction.ToolAim;
    }

    /// <summary>
    /// Fires a high-speed downward spike aimed cleanly through the blocker's outer <see cref="ToolAimDecision.HandEdgeTarget"/>
    /// height while landing IN BOUNDS at <see cref="ToolAimDecision.FloorAimPoint"/> if untouched.
    /// </summary>
    public static ShotResult ComputeToolSpike(
        PlayerDef attacker,
        Vec3 contactPos,
        ToolAimDecision toolAim,
        CourtSpec court,
        Random rng,
        MatchTuning? tuning = null,
        AerodynamicsConfig? aero = null,
        float approachMomentum01 = 1.0f)
    {
        var cfg = tuning ?? MatchTuning.Default;
        var aeroCfg = aero ?? AerodynamicsConfig.Default;
        var prof = attacker.Stats.ToPhysicalProfile();
        float momentumSpikeMult = prof.StandingSpikeSpeedRatio
            + prof.ApproachSpikeBonusRatio * System.Math.Clamp(approachMomentum01, 0f, 1f);
        float effectiveMaxSpikeSpeed = prof.MaxSpikeSpeed * momentumSpikeMult;

        var flightMode = BallFlightMode.Topspin;
        float extraDown = aeroCfg.ExtraDownwardAccel(flightMode, isSpike: true, prof.TopspinScale);
        float effGravity = court.Gravity + extraDown;

        // Pass cleanly through net height at outer hand height while descending into the in-bounds back corner!
        float netPassY = System.Math.Clamp(toolAim.HandEdgeTarget.Y, court.NetHeight + court.BallRadius + cfg.SpikeNetClearanceMeters, court.NetHeight + court.BallRadius + 0.58f);
        var (idealVel, _) = BallTrajectory.SolvePassingThroughNet(
            contactPos, toolAim.FloorAimPoint, netPassY, effGravity, effectiveMaxSpikeSpeed * cfg.SpikeSpeedUsageRatio);

        float cone = prof.ErrorConeDeg * cfg.SpikeErrorConeMult * 0.65f * PlayerHabits.ErrorConeMultiplier(attacker.Habits.Tool);
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, cone, rng);
        return new ShotResult(idealVel, actualVel, toolAim.FloorAimPoint, flightMode, extraDown);
    }
}
