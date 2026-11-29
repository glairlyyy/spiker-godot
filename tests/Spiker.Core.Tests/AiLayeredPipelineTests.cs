using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spiker.Core.AI;
using Spiker.Core.AI.Decision;
using Spiker.Core.AI.Foundation;
using Spiker.Core.AI.Movement;
using Spiker.Core.AI.Perception;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

/// <summary>
/// Deterministic xUnit tests locking the structured 4-layer one-way AI pipeline
/// (<c>L0 Perception -&gt; L3 Decision -&gt; L2 Movement -&gt; L1 Foundation</c>),
/// <see cref="AiMatchOrchestrator"/> rally transitions, <see cref="DecisionTrace"/> formatting,
/// <see cref="FoundationControl"/> steering/separation/net-clamping, and static namespace layering guardrails.
/// </summary>
public class AiLayeredPipelineTests
{
    private static float HorizontalDist(Vec3 a, Vec3 b)
    {
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private static float HorizontalSpeed(Vec3 v) =>
        MathF.Sqrt(v.X * v.X + v.Z * v.Z);

    private static TeamDef BuildHighTeam(CourtSide side, string prefix) => new(
        $"{prefix}_High",
        side,
        new[]
        {
            new PlayerDef($"{prefix}_s", "Setter", Role.Setter, new PlayerStats(76f, 84f, 84f, 85f, 92f), PlayerHabits.High),
            new PlayerDef($"{prefix}_m", "Middle", Role.MiddleBlocker, new PlayerStats(88f, 90f, 86f, 84f, 84f), PlayerHabits.High),
            new PlayerDef($"{prefix}_w1", "Wing1", Role.WingSpiker, new PlayerStats(90f, 88f, 86f, 86f, 86f), PlayerHabits.High),
            new PlayerDef($"{prefix}_w2", "Wing2", Role.WingSpiker, new PlayerStats(86f, 86f, 84f, 84f, 82f), PlayerHabits.High)
        });

    private static TeamDef BuildLowWitTeam(CourtSide side, string prefix) => new(
        $"{prefix}_LowWit",
        side,
        new[]
        {
            new PlayerDef($"{prefix}_s", "Setter", Role.Setter, new PlayerStats(55f, 58f, 58f, 56f, 44f), PlayerHabits.Medium),
            new PlayerDef($"{prefix}_m", "Middle", Role.MiddleBlocker, new PlayerStats(60f, 60f, 58f, 55f, 45f), PlayerHabits.Medium),
            new PlayerDef($"{prefix}_w1", "Wing1", Role.WingSpiker, new PlayerStats(62f, 60f, 58f, 56f, 46f), PlayerHabits.Medium),
            new PlayerDef($"{prefix}_w2", "Wing2", Role.WingSpiker, new PlayerStats(58f, 58f, 56f, 55f, 44f), PlayerHabits.Medium)
        });

    private static List<AgentSnapshot> BuildAgents(
        TeamDef team,
        CourtSpec court,
        StatScalingConfig? scaling = null,
        Func<int, Vec3>? positionOverride = null,
        Func<int, bool>? isFrontRowOverride = null,
        Func<int, bool>? isBlockingOverride = null,
        Func<int, float>? momentumOverride = null,
        Func<int, bool>? canDoubleJumpOverride = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var basePositions = Formations.GetBasePositions(team, court);
        var list = new List<AgentSnapshot>(team.Roster.Count);

        for (int i = 0; i < team.Roster.Count; i++)
        {
            var def = team.Roster[i];
            var profile = def.Stats.ToPhysicalProfile(cfg);
            var pos = positionOverride != null ? positionOverride(i) : basePositions[i];
            bool front = isFrontRowOverride != null ? isFrontRowOverride(i) : (i == 0 || i == 1 || i == 2);
            bool blocking = isBlockingOverride != null && isBlockingOverride(i);
            float momentum = momentumOverride != null ? momentumOverride(i) : 0.75f;
            bool canDoubleJump = canDoubleJumpOverride != null && canDoubleJumpOverride(i);

            list.Add(new AgentSnapshot(
                RosterIndex: i,
                LiveDef: def,
                Profile: profile,
                Position: pos,
                Velocity: Vec3.Zero,
                IsGrounded: true,
                IsFrontRow: front,
                IsBlocking: blocking,
                IsReacting: false,
                RecoveryRemainingSec: 0f,
                CurrentApproachMomentum01: momentum,
                TakeoffMomentum01: momentum,
                CanJump: true,
                CanDoubleJumpNow: canDoubleJump));
        }

        return list;
    }

    private static CourtSnapshot BuildSnapshot(
        CourtSide activeSide,
        Vec3 ballPos,
        Vec3 ballVel,
        TeamDef activeTeam,
        TeamDef defendingTeam,
        IReadOnlyList<AgentSnapshot> activeAgents,
        IReadOnlyList<AgentSnapshot> defendingAgents,
        TeamOrders? activeOrders = null,
        TeamOrders? defendingOrders = null,
        CourtSide? lastTouchSide = null,
        bool isServeFlight = false,
        int touchCount = 0) =>
        new(
            ActiveSide: activeSide,
            BallPosition: ballPos,
            BallVelocity: ballVel,
            ActiveTeam: activeTeam,
            DefendingTeam: defendingTeam,
            ActiveAgents: activeAgents,
            DefendingAgents: defendingAgents,
            ActiveOrders: activeOrders ?? TeamOrders.Default,
            DefendingOrders: defendingOrders ?? TeamOrders.Default,
            LastTouchSide: lastTouchSide ?? activeSide,
            IsServeFlight: isServeFlight,
            TouchCount: touchCount);

    [Fact]
    public void AiMatchOrchestrator_EndToEndRallyPipeline_ProducesOutputsAndPopulatesRecentTraces()
    {
        var court = CourtSpec.Default4v4;
        var orchestrator = new AiMatchOrchestrator(court);
        var rng = new Random(2026);

        var teamA = BuildHighTeam(CourtSide.TeamA, "A");
        var teamB = BuildHighTeam(CourtSide.TeamB, "B");
        var agentsA = BuildAgents(teamA, court);
        // Place TeamB's setter (index 0) in back row so Phase 5 deterministically executes a tempo set (no dump)
        var agentsB = BuildAgents(teamB, court, isFrontRowOverride: i => i != 0);

        orchestrator.ClearTraces();
        Assert.Empty(orchestrator.RecentTraces);
        Assert.Null(orchestrator.LastTrace);

        // 1. Serve (TeamA -> TeamB)
        var serveSpot = Formations.ServeSpot(CourtSide.TeamA, court);
        var serveSnap = BuildSnapshot(
            CourtSide.TeamA,
            new Vec3(serveSpot.X, 2.4f, serveSpot.Z),
            Vec3.Zero,
            teamA,
            teamB,
            agentsA,
            agentsB,
            activeOrders: TeamOrders.Default with { Serve = ServeOrder.Jump, ServeTarget = ServeTargetOrder.Balanced },
            lastTouchSide: CourtSide.TeamA,
            isServeFlight: false,
            touchCount: 0);

        var serveOut = orchestrator.DecideServe(serveSnap, serverIndex: 3, rng);
        Assert.True(serveOut.Shot.ActualVelocity.Z > 0f);
        Assert.True(serveOut.IsJumpServe);
        Assert.NotEmpty(serveOut.Trace.Steps);
        Assert.Same(serveOut.Trace, orchestrator.LastTrace);

        // 2. Receive Tracking (TeamB tracking TeamA's incoming in-bounds serve)
        var recvBallPos = new Vec3(0.25f, 3.0f, 0.5f);
        const float recvVy = -0.8f;
        float tLand = (-recvVy + MathF.Sqrt(recvVy * recvVy + 2f * court.Gravity * recvBallPos.Y)) / court.Gravity;
        float recvVz = (court.HalfLength * 0.55f - recvBallPos.Z) / tLand;
        var recvBallVel = new Vec3(0.10f, recvVy, recvVz);
        var recvSnap = BuildSnapshot(
            CourtSide.TeamB,
            recvBallPos,
            recvBallVel,
            teamB,
            teamA,
            agentsB,
            agentsA,
            lastTouchSide: CourtSide.TeamA,
            isServeFlight: true,
            touchCount: 0);

        var recvOut = orchestrator.DecideReceiveTracking(
            recvSnap,
            rng,
            previousPrimaryIndex: -1,
            previousSecondaryIndex: -1,
            rotationStep: 0);
        Assert.False(recvOut.LeftAsOut);
        Assert.InRange(recvOut.PrimaryIndex, 0, teamB.Roster.Count - 1);
        Assert.NotEmpty(recvOut.Intents);
        Assert.True(recvOut.NextSampleIntervalSec > 0f);
        Assert.NotEmpty(recvOut.Trace.Steps);

        // 3. Post-Pass Offense (TeamB passes in-system to setter zone)
        var setSpot = Formations.SetterTargetZone(CourtSide.TeamB, court);
        var postPassSnap = BuildSnapshot(
            CourtSide.TeamB,
            new Vec3(setSpot.X, 2.5f, setSpot.Z),
            new Vec3(0f, 1.2f, -1.0f),
            teamB,
            teamA,
            agentsB,
            agentsA,
            defendingOrders: TeamOrders.Default with { MiddleBlock = BlockOrder.Commit },
            lastTouchSide: CourtSide.TeamB,
            isServeFlight: false,
            touchCount: 1);

        var offenseOut = orchestrator.DecidePostPassOffense(
            postPassSnap,
            passerIndex: recvOut.PrimaryIndex,
            setSpot,
            inSystem: true,
            rng);
        Assert.InRange(offenseOut.SetterIndex, 0, teamB.Roster.Count - 1);
        Assert.NotEmpty(offenseOut.Intents);
        Assert.NotEmpty(offenseOut.Trace.Steps);

        int primaryAttackerIdx = offenseOut.Plan.PrimaryAttackerIndex;

        // 4. Pre-Set Commit (TeamA defending TeamB's offense)
        var preSetOut = orchestrator.DecidePreSetCommit(
            postPassSnap,
            primaryAttackerIdx,
            offenseOut.DecoyPlayerIndex);
        Assert.NotEmpty(preSetOut.Trace.Steps);

        // 5. Set Execution (TeamB setter sets to planned primary attacker)
        var setSnap = BuildSnapshot(
            CourtSide.TeamB,
            new Vec3(setSpot.X, 2.35f, setSpot.Z),
            new Vec3(0f, -0.4f, 0f),
            teamB,
            teamA,
            agentsB,
            agentsA,
            lastTouchSide: CourtSide.TeamB,
            isServeFlight: false,
            touchCount: 2);

        var setOut = orchestrator.DecideSetExecution(
            setSnap,
            offenseOut.SetterIndex,
            primaryAttackerIdx,
            offenseOut.DecoyPlayerIndex,
            offenseOut.Plan.PrimaryTempo,
            offenseOut.Plan.QuickZone,
            offenseOut.Plan.SetDirection,
            offenseOut.Plan,
            inSystem: true,
            rng);
        Assert.False(setOut.IsSetterDump);
        Assert.NotNull(setOut.SetPlan);
        Assert.True(setOut.SetReadDelaySec >= 0f);
        Assert.NotEmpty(setOut.Trace.Steps);

        // 6. Post-Set Read & Funnel (TeamA reads live set ball and positions blockers + diggers)
        var liveSetVel = setOut.SetPlan!.Value.Shot.ActualVelocity;
        var postSetSnap = BuildSnapshot(
            CourtSide.TeamB,
            new Vec3(setSpot.X, 2.45f, setSpot.Z),
            liveSetVel,
            teamB,
            teamA,
            agentsB,
            agentsA,
            lastTouchSide: CourtSide.TeamB,
            isServeFlight: false,
            touchCount: 2);

        var postSetOut = orchestrator.DecidePostSetReadAndFunnel(
            postSetSnap,
            offenseOut.Plan.PrimaryTempo,
            preSetOut.CommittedBlockX,
            rng);
        Assert.NotEmpty(postSetOut.Intents);
        Assert.NotEmpty(postSetOut.Trace.Steps);

        // 7. Evaluate Jump Timing (L2 Movement via orchestrator)
        var jumpOut = orchestrator.EvaluateJumpTiming(
            postSetSnap,
            primaryAttackerIdx,
            offenseOut.Plan.PrimaryTempo,
            wasMinusTempoWhiff: false,
            setOut.AttackerTimingErrorSec,
            postSetOut.AssignedBlockers,
            postSetOut.BlockerTimingErrors,
            postSetOut.PerceivedAttackSpot,
            preSetOut.CommittedBlockX,
            hasReadLiveSetBall: true,
            offenseOut.DecoyPlayerIndex);
        Assert.False(string.IsNullOrWhiteSpace(jumpOut.MovementSummary));

        // 8. Attack Strike (TeamB attacker hits over net toward TeamA)
        var strikeSpot = setOut.TargetContactSpot;
        var strikeAgentsB = BuildAgents(
            teamB,
            court,
            positionOverride: i => i == primaryAttackerIdx ? new Vec3(strikeSpot.X, 0.7f, strikeSpot.Z) : agentsB[i].Position,
            isFrontRowOverride: i => i != 0,
            momentumOverride: _ => 0.9f);
        var strikeSnap = BuildSnapshot(
            CourtSide.TeamB,
            new Vec3(strikeSpot.X, System.Math.Max(2.85f, strikeSpot.Y), strikeSpot.Z),
            new Vec3(0f, -0.5f, 0f),
            teamB,
            teamA,
            strikeAgentsB,
            agentsA,
            lastTouchSide: CourtSide.TeamB,
            isServeFlight: false,
            touchCount: 2);

        var strikeOut = orchestrator.DecideAttackStrike(
            strikeSnap,
            primaryAttackerIdx,
            offenseOut.Plan.PrimaryTempo,
            offenseOut.Plan.QuickZone,
            lastAttackWasBackSet: offenseOut.Plan.SetDirection == SetDirection.BackSet,
            postSetOut.AssignedBlockers,
            rng);
        Assert.True(strikeOut.Shot.ActualVelocity.Length() > 1.0f);
        Assert.True(strikeOut.Shot.ActualVelocity.Z < 0f);
        Assert.NotEmpty(strikeOut.Trace.Steps);
        Assert.Same(strikeOut.Trace, orchestrator.LastTrace);

        // Verify RecentTraces history + report formatting + clear
        Assert.True(orchestrator.RecentTraces.Count >= 6);
        string recentReport = orchestrator.FormatRecentTracesReport(maxCount: 4);
        Assert.False(string.IsNullOrWhiteSpace(recentReport));
        Assert.Contains("\n", recentReport);

        orchestrator.ClearTraces();
        Assert.Empty(orchestrator.RecentTraces);
        Assert.Null(orchestrator.LastTrace);
    }

    [Fact]
    public void DecisionTrace_CompactLineAndMultilineReport_FormatAllLayersCleanly()
    {
        var trace = new DecisionTrace("AttackStrike", CourtSide.TeamA);
        Assert.Equal("AttackStrike", trace.Phase);
        Assert.Equal(CourtSide.TeamA, trace.ActingSide);
        Assert.Empty(trace.Steps);

        trace.Add(AiLayer.L0_Perception, "BallSight", "Contact at (-2.0, 3.05, -0.85)");
        trace.Add(AiLayer.L3_Decision, "MinimaxPolicy", "Selected Cross lane over Tool");
        trace.Add(AiLayer.L2_Movement, "JumpSync", "Takeoff synced to apex");
        trace.Add(AiLayer.L1_Foundation, "Footwork", "Curved approach + net clamp");

        Assert.Equal(4, trace.Steps.Count);
        Assert.Equal(AiLayer.L0_Perception, trace.Steps[0].Layer);
        Assert.Equal("BallSight", trace.Steps[0].Stage);
        Assert.Equal(AiLayer.L3_Decision, trace.Steps[1].Layer);
        Assert.Equal(AiLayer.L2_Movement, trace.Steps[2].Layer);
        Assert.Equal(AiLayer.L1_Foundation, trace.Steps[3].Layer);

        string compact = trace.ToCompactLine();
        Assert.False(string.IsNullOrWhiteSpace(compact));
        Assert.DoesNotContain("\n", compact);
        Assert.Contains("AttackStrike", compact);
        Assert.Contains("TeamA", compact);
        Assert.True(
            compact.Contains("MinimaxPolicy") || compact.Contains("Selected Cross lane over Tool"),
            $"Expected compact trace to contain decision step details, got: {compact}");

        string multiline = trace.ToMultilineReport();
        Assert.Contains("\n", multiline);
        Assert.Contains("AttackStrike", multiline);
        Assert.Contains("TeamA", multiline);
        Assert.Contains("BallSight", multiline);
        Assert.Contains("Selected Cross lane over Tool", multiline);
        Assert.Contains("JumpSync", multiline);
        Assert.Contains("Footwork", multiline);
    }

    [Fact]
    public void FoundationControl_TeammateSeparationSidestepsTangentially_AndOverlapNetClampEnforcesBounds()
    {
        var cfg = FoundationConfig.Default;
        Assert.Equal(0.64f, cfg.HardBodySpacingMeters, precision: 3);
        Assert.Equal(0.35f, cfg.NetClearanceMeters, precision: 3);

        var profile = new PlayerStats(80f, 86f, 82f, 82f, 80f).ToPhysicalProfile(StatScalingConfig.Default);

        // Agent 2 running forward (+Z) directly toward teammate 1 standing inside sidestep radius (0.90m ahead)
        var agentPos = new Vec3(0f, 0f, -3.0f);
        var desiredVel = new Vec3(0f, 0f, 5.2f);
        var closeTeammates = new List<(int RosterIndex, Vec3 Position)>
        {
            (1, new Vec3(0.06f, 0f, -2.1f)),
            (2, agentPos)
        };

        var sep = FoundationControl.ComputeTeammateSeparation(
            agentPos,
            rosterIndex: 2,
            CourtSide.TeamA,
            desiredVel,
            isNearTarget: false,
            isBlocking: false,
            profile,
            closeTeammates,
            cfg);

        Assert.True(HorizontalSpeed(sep) > 0.05f, "Expected active separation velocity when teammate blocks runway");
        Assert.True(MathF.Abs(sep.X) > 0.05f, $"Expected tangential lateral sidestep component in X, got {sep}");

        // Far teammates should produce zero separation force
        var farTeammates = new List<(int RosterIndex, Vec3 Position)>
        {
            (1, new Vec3(3.5f, 0f, -5.0f)),
            (2, agentPos)
        };
        var farSep = FoundationControl.ComputeTeammateSeparation(
            agentPos,
            rosterIndex: 2,
            CourtSide.TeamA,
            desiredVel,
            isNearTarget: false,
            isBlocking: false,
            profile,
            farTeammates,
            cfg);
        Assert.True(HorizontalSpeed(farSep) < 0.001f);

        // Net clamp on TeamA (Z <= -0.35m) and TeamB (Z >= +0.35m)
        var emptyTeammates = Array.Empty<(int RosterIndex, Vec3 Position)>();
        var clampedA = FoundationControl.ResolveBodyOverlapAndNetClamp(
            new Vec3(0.2f, 0f, -0.05f),
            rosterIndex: 1,
            CourtSide.TeamA,
            emptyTeammates,
            cfg);
        Assert.True(clampedA.Z <= -cfg.NetClearanceMeters + 0.001f, $"TeamA net clamp failed: Z={clampedA.Z}");

        var clampedB = FoundationControl.ResolveBodyOverlapAndNetClamp(
            new Vec3(0.2f, 0f, 0.05f),
            rosterIndex: 1,
            CourtSide.TeamB,
            emptyTeammates,
            cfg);
        Assert.True(clampedB.Z >= cfg.NetClearanceMeters - 0.001f, $"TeamB net clamp failed: Z={clampedB.Z}");

        // Hard 0.64m body overlap separation (symmetric push applied to both overlapping teammates per tick)
        var pos0 = new Vec3(0f, 0f, -2.0f);
        var pos1 = new Vec3(0.15f, 0f, -2.0f);
        var overlapTeammates = new List<(int RosterIndex, Vec3 Position)>
        {
            (0, pos0),
            (1, pos1)
        };
        var resolved0 = FoundationControl.ResolveBodyOverlapAndNetClamp(pos0, rosterIndex: 0, CourtSide.TeamA, overlapTeammates, cfg);
        var resolved1 = FoundationControl.ResolveBodyOverlapAndNetClamp(pos1, rosterIndex: 1, CourtSide.TeamA, overlapTeammates, cfg);
        float finalSpacing = HorizontalDist(resolved0, resolved1);
        Assert.True(
            finalSpacing >= cfg.HardBodySpacingMeters - 0.005f,
            $"Expected hard body spacing >= {cfg.HardBodySpacingMeters:F2}m, got {finalSpacing:F3}m");
    }

    [Fact]
    public void FoundationControl_StepGroundedMotion_AppliesBackpedalAndSideShuffleSpeedScaling()
    {
        var court = CourtSpec.Default4v4;
        var scaling = StatScalingConfig.Default;
        var cfg = FoundationConfig.Default;
        var profile = new PlayerStats(75f, 88f, 80f, 82f, 80f).ToPhysicalProfile(scaling);
        var noTeammates = Array.Empty<(int RosterIndex, Vec3 Position)>();

        // 1. Short retreat -> Backpedal gait & speed scaled by BackpedalSpeedRatio (< 1.0)
        float retreatDist = MathF.Min(1.4f, court.HalfLength * scaling.TurnSprintDistanceThresholdRatio * 0.45f);
        var startPos = new Vec3(0f, 0f, -2.0f);
        var backTarget = new Vec3(0f, 0f, -2.0f - retreatDist);
        var ballPos = new Vec3(0f, 3.0f, 2.0f);

        var directFootwork = FoundationControl.EvaluateFootwork(
            startPos,
            new Vec3(0f, 0f, -1f),
            retreatDist,
            ballPos,
            CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            court,
            profile,
            scaling);
        Assert.Equal(MovementGait.Backpedal, directFootwork.Gait);

        var backVel = new Vec3(0f, 0f, -profile.MaxRunSpeed);
        var backStep = FoundationControl.StepGroundedMotion(
            startPos,
            backVel,
            backTarget,
            hasMoreWaypoints: false,
            ballPos,
            rosterIndex: 2,
            CourtSide.TeamA,
            isBlocking: false,
            isCurvedApproach: false,
            dt: 0.25f,
            court,
            profile,
            noTeammates,
            scaling,
            cfg);

        Assert.Equal(MovementGait.Backpedal, backStep.Footwork.Gait);
        Assert.Equal(profile.BackpedalSpeedRatio, backStep.Footwork.SpeedMultiplier, precision: 3);
        Assert.True(backStep.Footwork.SpeedMultiplier < 1.0f);
        Assert.True(backStep.ClampedNextPosition.Z < startPos.Z);
        Assert.True(
            HorizontalSpeed(backStep.DesiredVelocity) <= profile.MaxRunSpeed * profile.BackpedalSpeedRatio + 0.08f,
            $"Backpedal speed {HorizontalSpeed(backStep.DesiredVelocity):F2} exceeded scaled cap {profile.MaxRunSpeed * profile.BackpedalSpeedRatio:F2}");

        // 2. Blocker lateral shift -> SideShuffleLeft gait & speed scaled by SideShuffleSpeedRatio (< 1.0)
        var blockPos = new Vec3(0f, 0f, -0.55f);
        var lateralTarget = new Vec3(1.8f, 0f, -0.55f);
        var shuffleVel = new Vec3(profile.MaxRunSpeed, 0f, 0f);
        var shuffleStep = FoundationControl.StepGroundedMotion(
            blockPos,
            shuffleVel,
            lateralTarget,
            hasMoreWaypoints: false,
            new Vec3(0f, 3.2f, 1.4f),
            rosterIndex: 1,
            CourtSide.TeamA,
            isBlocking: true,
            isCurvedApproach: false,
            dt: 0.25f,
            court,
            profile,
            noTeammates,
            scaling,
            cfg);

        Assert.Equal(MovementGait.SideShuffleLeft, shuffleStep.Footwork.Gait);
        Assert.Equal(profile.SideShuffleSpeedRatio, shuffleStep.Footwork.SpeedMultiplier, precision: 3);
        Assert.True(shuffleStep.Footwork.SpeedMultiplier < 1.0f);
        Assert.True(shuffleStep.ClampedNextPosition.X > blockPos.X);
        Assert.True(
            HorizontalSpeed(shuffleStep.DesiredVelocity) <= profile.MaxRunSpeed * profile.SideShuffleSpeedRatio + 0.08f,
            $"Side-shuffle speed {HorizontalSpeed(shuffleStep.DesiredVelocity):F2} exceeded scaled cap {profile.MaxRunSpeed * profile.SideShuffleSpeedRatio:F2}");
    }

    [Fact]
    public void ApproachPlanner_SlideSetsCurvedApproach_IdentifiesFrontRowMbDecoy_AndComputesWideArcRunway()
    {
        var court = CourtSpec.Default4v4;
        var team = BuildHighTeam(CourtSide.TeamA, "App");
        var agents = BuildAgents(team, court, isFrontRowOverride: i => i == 0 || i == 1 || i == 2);
        var setterPos = Formations.SetterTargetZone(CourtSide.TeamA, court);
        bool Front(int idx) => idx == 0 || idx == 1 || idx == 2;

        SynchronizedOffensePlan? slidePlan = null;
        SynchronizedOffensePlan? wingPrimaryPlan = null;

        for (int seed = 0; seed < 400 && (slidePlan is null || wingPrimaryPlan is null); seed++)
        {
            var plan = RallyBrain.PlanSynchronizedOffense(team, 0, setterPos, inSystem: true, court, new Random(seed), isFrontRow: Front);
            if (slidePlan is null && plan.PrimaryTempo == AttackTempo.Slide)
                slidePlan = plan;
            if (wingPrimaryPlan is null &&
                plan.PrimaryTempo is AttackTempo.SecondShoot or AttackTempo.ThirdHigh or AttackTempo.BackRowPipe &&
                team.Roster[plan.PrimaryAttackerIndex].Role == Role.WingSpiker)
                wingPrimaryPlan = plan;
        }

        Assert.NotNull(slidePlan);
        Assert.NotNull(wingPrimaryPlan);

        // Slide approach sets IsCurvedApproach = true with curved waypoints
        var slideBundle = ApproachPlanner.BuildApproachIntents(CourtSide.TeamA, team, slidePlan!.Value, agents, inSystem: true);
        Assert.NotEmpty(slideBundle.Intents);
        var slideIntent = slideBundle.Intents.Single(i => i.PlayerIndex == slidePlan!.Value.PrimaryAttackerIndex);
        Assert.True(slideIntent.IsCurvedApproach);
        Assert.Equal(AgentIntentKind.FollowWaypoints, slideIntent.Kind);
        Assert.NotNull(slideIntent.Waypoints);
        Assert.True(slideIntent.Waypoints!.Count >= 2);

        // Wing primary offense identifies front-row MB (index 1) as the DecoyPlayerIndex
        var wingBundle = ApproachPlanner.BuildApproachIntents(CourtSide.TeamA, team, wingPrimaryPlan!.Value, agents, inSystem: true);
        Assert.Equal(1, wingBundle.DecoyPlayerIndex);
        Assert.False(string.IsNullOrWhiteSpace(wingBundle.MovementSummary));

        // Wide-arc runway flares outside sideline and pulls back from takeoff
        var wingProfile = team.Roster[2].Stats.ToPhysicalProfile(StatScalingConfig.Default);
        var takeoffSpot = new Vec3(-court.HalfWidth * 0.85f, 0f, -0.9f);
        var runwayStart = ApproachPlanner.ComputeWideArcRunwayStart(takeoffSpot, CourtSide.TeamA, court, wingProfile);
        Assert.True(MathF.Abs(runwayStart.X) > MathF.Abs(takeoffSpot.X), $"Expected wide-arc X flare outside {takeoffSpot.X:F2}, got {runwayStart.X:F2}");
        Assert.True(runwayStart.Z < takeoffSpot.Z, $"Expected TeamA runway start behind takeoff Z={takeoffSpot.Z:F2}, got {runwayStart.Z:F2}");

        // Base transition emits MoveTo intents for all 4 roster players
        var baseIntents = ApproachPlanner.BuildBaseTransitionIntents(team, court, rotationStep: 0);
        Assert.Equal(team.Roster.Count, baseIntents.Count);
        Assert.All(baseIntents, intent =>
        {
            Assert.Equal(CourtSide.TeamA, intent.Side);
            Assert.Equal(AgentIntentKind.MoveTo, intent.Kind);
        });
    }

    [Fact]
    public void JumpController_EvaluateAttackAndBlockJumps_EmitsAttackBlockAndDoubleJumpCallout()
    {
        var court = CourtSpec.Default4v4;
        var scaling = StatScalingConfig.Default;
        float g = court.Gravity;

        var teamA = BuildHighTeam(CourtSide.TeamA, "JA");
        var teamB = BuildHighTeam(CourtSide.TeamB, "JB");

        var attackerPos = new Vec3(-2.0f, 0f, -0.80f);
        var blockerPos = new Vec3(-2.0f, 0f, 0.45f);

        var agentsA = BuildAgents(
            teamA,
            court,
            scaling,
            positionOverride: i => i == 2 ? attackerPos : Formations.GetBasePositions(teamA, court)[i],
            momentumOverride: _ => 0.90f);

        var agentsBNormal = BuildAgents(
            teamB,
            court,
            scaling,
            positionOverride: i => i == 1 ? blockerPos : Formations.GetBasePositions(teamB, court)[i],
            isBlockingOverride: i => i == 1,
            canDoubleJumpOverride: _ => false);

        var attackerProfile = agentsA[2].Profile;
        var blockerProfile = agentsBNormal[1].Profile;

        // Verify strike apex scales with approach momentum and clears net height
        float standingApexY = JumpController.ComputeStrikeApexY(attackerProfile, RigConfig.Default, approachMomentum01: 0f);
        float runwayApexY = JumpController.ComputeStrikeApexY(attackerProfile, RigConfig.Default, approachMomentum01: 1f);
        Assert.True(runwayApexY > standingApexY);
        Assert.True(standingApexY > court.NetHeight);

        // Verify sampled timing errors stay finite and bounded
        var sampleRng = new Random(17);
        for (int i = 0; i < 40; i++)
        {
            float errQuick = JumpController.SampleSetTimingError(teamA.Roster[2].Stats, AttackTempo.FirstQuick, sampleRng, scaling);
            float errHigh = JumpController.SampleSetTimingError(teamA.Roster[2].Stats, AttackTempo.ThirdHigh, sampleRng, scaling);
            Assert.False(float.IsNaN(errQuick));
            Assert.False(float.IsNaN(errHigh));
            Assert.InRange(errQuick, -0.5f, 0.5f);
            Assert.InRange(errHigh, -0.5f, 0.5f);
        }

        // Construct a descending set ball synchronized right inside both attacker and blocker time-to-peak
        float attackerApexY = JumpController.ComputeStrikeApexY(attackerProfile, RigConfig.Default, approachMomentum01: 0.90f);
        float attackerPeakSec = JumpTiming.ComputeEffectiveJumpVelocity(attackerProfile, 0.85f, g) / g;
        float blockerPeakSec = JumpTiming.ComputeEffectiveJumpVelocity(blockerProfile, 0f, g) / g;
        float tBall = MathF.Min(attackerPeakSec, blockerPeakSec) * 0.72f;
        const float vy = -0.5f;
        var ballVel = new Vec3(0f, vy, 0f);
        var ballPos = new Vec3(attackerPos.X, attackerApexY - vy * tBall + 0.5f * g * tBall * tBall, attackerPos.Z);
        var perceivedSpot = new Vec3(attackerPos.X, attackerApexY, attackerPos.Z);

        var assignedBlockers = new[] { 1 };
        var blockerErrors = new Dictionary<int, float> { [1] = 0f };

        var normalSnap = BuildSnapshot(
            CourtSide.TeamA,
            ballPos,
            ballVel,
            teamA,
            teamB,
            agentsA,
            agentsBNormal,
            lastTouchSide: CourtSide.TeamA,
            touchCount: 2);

        var normalResult = JumpController.EvaluateAttackAndBlockJumps(
            normalSnap,
            attackerIndex: 2,
            AttackTempo.SecondShoot,
            wasMinusTempoWhiff: false,
            attackerTimingErrorSec: 0f,
            assignedBlockers,
            blockerErrors,
            perceivedSpot,
            committedBlockX: null,
            hasReadLiveSetBall: true,
            decoyPlayerIndex: 1,
            court);

        Assert.NotNull(normalResult.AttackerIntent);
        Assert.Equal(AgentIntentKind.JumpAttack, normalResult.AttackerIntent!.Value.Kind);
        Assert.Equal(2, normalResult.AttackerIntent.Value.PlayerIndex);
        Assert.Contains(normalResult.BlockerIntents, b => b.PlayerIndex == 1 && b.Kind == AgentIntentKind.JumpBlock);
        Assert.DoesNotContain(normalResult.BlockerIntents, b => b.CalloutTag.Contains("DOUBLE JUMP!", StringComparison.Ordinal));

        // Now mark defending MB as eligible for faked-only Elite DOUBLE JUMP!
        var agentsBDoubleJump = BuildAgents(
            teamB,
            court,
            scaling,
            positionOverride: i => i == 1 ? blockerPos : Formations.GetBasePositions(teamB, court)[i],
            isBlockingOverride: i => i == 1,
            canDoubleJumpOverride: i => i == 1);

        var doubleJumpSnap = BuildSnapshot(
            CourtSide.TeamA,
            ballPos,
            ballVel,
            teamA,
            teamB,
            agentsA,
            agentsBDoubleJump,
            lastTouchSide: CourtSide.TeamA,
            touchCount: 2);

        var doubleJumpResult = JumpController.EvaluateAttackAndBlockJumps(
            doubleJumpSnap,
            attackerIndex: 2,
            AttackTempo.SecondShoot,
            wasMinusTempoWhiff: false,
            attackerTimingErrorSec: 0f,
            assignedBlockers,
            blockerErrors,
            perceivedSpot,
            committedBlockX: null,
            hasReadLiveSetBall: true,
            decoyPlayerIndex: 1,
            court);

        var djIntent = doubleJumpResult.BlockerIntents.Single(b => b.PlayerIndex == 1 && b.Kind == AgentIntentKind.JumpBlock);
        Assert.Contains("DOUBLE JUMP!", djIntent.CalloutTag, StringComparison.Ordinal);
    }

    [Fact]
    public void PerceptionLayer_AndServeReceiveDecisions_ScaleWitDeceptionAndTrackServe()
    {
        var court = CourtSpec.Default4v4;
        var scaling = StatScalingConfig.Default;
        var orchestrator = new AiMatchOrchestrator(court);

        var eliteTeam = BuildHighTeam(CourtSide.TeamA, "El");
        var lowWitTeam = BuildLowWitTeam(CourtSide.TeamB, "Lw");
        var eliteAgents = BuildAgents(eliteTeam, court, scaling);
        var lowWitAgents = BuildAgents(lowWitTeam, court, scaling);

        // High-Wit setter deceives Low-Wit defenders longer than Low-Wit setter against Elite defenders
        float eliteReadDelay = PerceptionLayer.ComputeSetReadDelay(eliteAgents[0], lowWitAgents, scaling);
        float lowReadDelay = PerceptionLayer.ComputeSetReadDelay(lowWitAgents[0], eliteAgents, scaling);
        Assert.True(eliteReadDelay > lowReadDelay, $"Expected elite setter read delay ({eliteReadDelay:F3}s) > low-wit ({lowReadDelay:F3}s)");

        float eliteDumpDeception = PerceptionLayer.ComputeSetterDumpDeception(eliteAgents[0], lowWitAgents, scaling);
        float lowDumpDeception = PerceptionLayer.ComputeSetterDumpDeception(lowWitAgents[0], eliteAgents, scaling);
        Assert.True(eliteDumpDeception > lowDumpDeception, $"Expected elite dump deception ({eliteDumpDeception:F3}s) > low-wit ({lowDumpDeception:F3}s)");

        // ServeDecision: Jump Serve vs Float Serve
        var serveSpot = Formations.ServeSpot(CourtSide.TeamA, court);
        var jumpServeSnap = BuildSnapshot(
            CourtSide.TeamA,
            new Vec3(serveSpot.X, 2.4f, serveSpot.Z),
            Vec3.Zero,
            eliteTeam,
            lowWitTeam,
            eliteAgents,
            lowWitAgents,
            activeOrders: TeamOrders.Default with { Serve = ServeOrder.Jump });

        var floatServeSnap = BuildSnapshot(
            CourtSide.TeamA,
            new Vec3(serveSpot.X, 2.2f, serveSpot.Z),
            Vec3.Zero,
            eliteTeam,
            lowWitTeam,
            eliteAgents,
            lowWitAgents,
            activeOrders: TeamOrders.Default with { Serve = ServeOrder.Float });

        var jumpOut = orchestrator.DecideServe(jumpServeSnap, serverIndex: 3, new Random(7));
        var floatOut = orchestrator.DecideServe(floatServeSnap, serverIndex: 3, new Random(7));

        Assert.True(jumpOut.IsJumpServe);
        Assert.False(floatOut.IsJumpServe);
        Assert.True(jumpOut.Shot.ActualVelocity.Z > 0f);
        Assert.True(floatOut.Shot.ActualVelocity.Z > 0f);
        Assert.True(jumpOut.Shot.ActualVelocity.Length() > floatOut.Shot.ActualVelocity.Length());

        // PerceptionLayer.SampleIncomingBall + ReceiveDecision (guaranteed in-bounds serve trajectory)
        var inBoundsStart = new Vec3(0.25f, 3.0f, 0.5f);
        const float srvVy = -0.8f;
        float srvLandSec = (-srvVy + MathF.Sqrt(srvVy * srvVy + 2f * court.Gravity * inBoundsStart.Y)) / court.Gravity;
        float srvVz = (court.HalfLength * 0.55f - inBoundsStart.Z) / srvLandSec;
        var receiveSnap = BuildSnapshot(
            CourtSide.TeamB,
            inBoundsStart,
            new Vec3(0.10f, srvVy, srvVz),
            lowWitTeam,
            eliteTeam,
            lowWitAgents,
            eliteAgents,
            lastTouchSide: CourtSide.TeamA,
            isServeFlight: true,
            touchCount: 0);

        var perceptionFrame = PerceptionLayer.SampleIncomingBall(receiveSnap, targetY: 1.0f, court, new Random(11));
        Assert.Equal(lowWitTeam.Roster.Count, perceptionFrame.PerceivedSpots.Count);
        Assert.True(perceptionFrame.MaxTeamWit > 0f);
        Assert.True(perceptionFrame.NextSampleIntervalSec > 0f);

        var recvOut = orchestrator.DecideReceiveTracking(
            receiveSnap,
            new Random(11),
            previousPrimaryIndex: -1,
            previousSecondaryIndex: -1,
            rotationStep: 0);

        Assert.False(recvOut.LeftAsOut);
        Assert.InRange(recvOut.PrimaryIndex, 0, lowWitTeam.Roster.Count - 1);
        Assert.True(recvOut.PrimarySpot.HasValue);
        Assert.NotEmpty(recvOut.Intents);
        Assert.NotEmpty(recvOut.Trace.Steps);
    }

    [Fact]
    public void OffenseDecision_DecideAttackStrike_AppliesApproachMomentumAndProvidesMinimaxRationale()
    {
        var court = CourtSpec.Default4v4;
        var orchestrator = new AiMatchOrchestrator(court);
        var teamA = BuildHighTeam(CourtSide.TeamA, "OA");
        var teamB = BuildHighTeam(CourtSide.TeamB, "OB");

        var contactPos = new Vec3(-2.3f, 3.25f, -0.75f);
        var defendingAgents = BuildAgents(
            teamB,
            court,
            positionOverride: i => i switch
            {
                1 => new Vec3(-1.75f, 0f, 0.45f),
                2 => new Vec3(-2.45f, 0f, 0.45f),
                _ => Formations.GetBasePositions(teamB, court)[i]
            },
            isBlockingOverride: i => i == 1 || i == 2);

        var standingAgentsA = BuildAgents(
            teamA,
            court,
            positionOverride: i => i == 2 ? new Vec3(contactPos.X, 0.7f, contactPos.Z) : Formations.GetBasePositions(teamA, court)[i],
            momentumOverride: _ => 0.0f);

        var runwayAgentsA = BuildAgents(
            teamA,
            court,
            positionOverride: i => i == 2 ? new Vec3(contactPos.X, 0.7f, contactPos.Z) : Formations.GetBasePositions(teamA, court)[i],
            momentumOverride: _ => 1.0f);

        var assignedBlockers = new[] { 1, 2 };

        // 1. Auto Minimax policy produces rationale, tag, forward strike velocity, and trace
        var autoSnap = BuildSnapshot(
            CourtSide.TeamA,
            contactPos,
            new Vec3(0f, -0.4f, 0f),
            teamA,
            teamB,
            runwayAgentsA,
            defendingAgents,
            activeOrders: TeamOrders.Default,
            touchCount: 2);

        var autoStrike = orchestrator.DecideAttackStrike(
            autoSnap,
            attackerIndex: 2,
            AttackTempo.SecondShoot,
            QuickZone.A,
            lastAttackWasBackSet: false,
            assignedBlockers,
            new Random(42));

        Assert.False(string.IsNullOrWhiteSpace(autoStrike.Rationale));
        Assert.False(string.IsNullOrWhiteSpace(autoStrike.HitTag));
        Assert.True(autoStrike.Shot.ActualVelocity.Z > 0f);
        Assert.NotEmpty(autoStrike.Trace.Steps);

        // 2. Same Cross order & seed: full runway momentum yields strictly faster strike than standing takeoff
        var crossOrders = TeamOrders.Default with { SpikeAim = SpikeAimOrder.Cross };
        var standingSnap = BuildSnapshot(
            CourtSide.TeamA,
            contactPos,
            new Vec3(0f, -0.4f, 0f),
            teamA,
            teamB,
            standingAgentsA,
            defendingAgents,
            activeOrders: crossOrders,
            touchCount: 2);

        var runwaySnap = BuildSnapshot(
            CourtSide.TeamA,
            contactPos,
            new Vec3(0f, -0.4f, 0f),
            teamA,
            teamB,
            runwayAgentsA,
            defendingAgents,
            activeOrders: crossOrders,
            touchCount: 2);

        var standingStrike = orchestrator.DecideAttackStrike(
            standingSnap,
            attackerIndex: 2,
            AttackTempo.SecondShoot,
            QuickZone.A,
            lastAttackWasBackSet: false,
            assignedBlockers,
            new Random(99));

        var runwayStrike = orchestrator.DecideAttackStrike(
            runwaySnap,
            attackerIndex: 2,
            AttackTempo.SecondShoot,
            QuickZone.A,
            lastAttackWasBackSet: false,
            assignedBlockers,
            new Random(99));

        Assert.True(
            runwayStrike.Shot.ActualVelocity.Length() > standingStrike.Shot.ActualVelocity.Length(),
            $"Expected full-momentum strike ({runwayStrike.Shot.ActualVelocity.Length():F2} m/s) > standing ({standingStrike.Shot.ActualVelocity.Length():F2} m/s)");
    }

    [Fact]
    public void BlockDecision_CommitCommitsEarlyOnDecoy_ReadHoldsPreSet_AndPostSetFunnelsDefense()
    {
        var court = CourtSpec.Default4v4;
        var orchestrator = new AiMatchOrchestrator(court);

        var offenseTeam = BuildHighTeam(CourtSide.TeamA, "BA");
        var defenseTeam = BuildHighTeam(CourtSide.TeamB, "BB");
        var offenseAgents = BuildAgents(
            offenseTeam,
            court,
            positionOverride: i => i switch
            {
                0 => Formations.SetterTargetZone(CourtSide.TeamA, court),
                1 => new Vec3(0.15f, 0f, -0.85f),
                2 => new Vec3(-2.65f, 0f, -0.90f),
                _ => Formations.GetBasePositions(offenseTeam, court)[i]
            });
        var defenseAgents = BuildAgents(defenseTeam, court);

        var setOrigin = Formations.SetterTargetZone(CourtSide.TeamA, court);

        // Pre-Set Commit: MB commits early onto the front-row middle decoy
        var commitSnap = BuildSnapshot(
            CourtSide.TeamA,
            new Vec3(setOrigin.X, 2.4f, setOrigin.Z),
            new Vec3(0f, 1.0f, 0f),
            offenseTeam,
            defenseTeam,
            offenseAgents,
            defenseAgents,
            defendingOrders: TeamOrders.Default with { MiddleBlock = BlockOrder.Commit },
            touchCount: 1);

        var commitOut = orchestrator.DecidePreSetCommit(commitSnap, attackerIndex: 2, decoyIndex: 1);
        Assert.True(commitOut.CommittedBlockX.HasValue);
        Assert.NotEmpty(commitOut.AssignedBlockers);
        Assert.NotEmpty(commitOut.Intents);
        Assert.NotEmpty(commitOut.Trace.Steps);

        // Pre-Set Read: defenders stay patient before setter release
        var readSnap = BuildSnapshot(
            CourtSide.TeamA,
            new Vec3(setOrigin.X, 2.4f, setOrigin.Z),
            new Vec3(0f, 1.0f, 0f),
            offenseTeam,
            defenseTeam,
            offenseAgents,
            defenseAgents,
            defendingOrders: TeamOrders.Default with { MiddleBlock = BlockOrder.Read },
            touchCount: 1);

        var readOut = orchestrator.DecidePreSetCommit(readSnap, attackerIndex: 2, decoyIndex: 1);
        Assert.Null(readOut.CommittedBlockX);
        Assert.Empty(readOut.AssignedBlockers);
        Assert.NotEmpty(readOut.Trace.Steps);

        // Post-Set Read & Funnel: set ball flies toward left wing; blockers + diggers form funnel
        var postSetSnap = BuildSnapshot(
            CourtSide.TeamA,
            new Vec3(setOrigin.X, 2.55f, setOrigin.Z),
            new Vec3(-4.2f, 3.6f, 0.1f),
            offenseTeam,
            defenseTeam,
            offenseAgents,
            defenseAgents,
            defendingOrders: TeamOrders.Default with { MiddleBlock = BlockOrder.Read },
            touchCount: 2);

        var oppFrontPositions = new[] { offenseAgents[1].Position, offenseAgents[2].Position };
        var sightPlan = PerceptionLayer.SampleBlockerSight(
            postSetSnap,
            oppFrontPositions,
            ballReleasedBySetter: true,
            committedX: commitOut.CommittedBlockX,
            court);
        Assert.NotNull(sightPlan.Assignments);

        var postSetOut = orchestrator.DecidePostSetReadAndFunnel(
            postSetSnap,
            AttackTempo.SecondShoot,
            committedBlockX: commitOut.CommittedBlockX,
            new Random(19));

        Assert.NotEmpty(postSetOut.AssignedBlockers);
        Assert.NotNull(postSetOut.FunnelPlan);
        Assert.NotEmpty(postSetOut.Intents);
        Assert.NotEmpty(postSetOut.Trace.Steps);
    }

    [Fact]
    public void ArchitectureGuardrail_AiLayersRespectStrictOneWayDependencyDirection()
    {
        string? dir = AppContext.BaseDirectory;
        string? repoRoot = null;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Spiker.sln")))
            {
                repoRoot = dir;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(repoRoot);

        string aiRoot = Path.Combine(repoRoot!, "src", "Spiker.Core", "AI");
        string perceptionDir = Path.Combine(aiRoot, "Perception");
        string foundationDir = Path.Combine(aiRoot, "Foundation");
        string movementDir = Path.Combine(aiRoot, "Movement");
        string decisionDir = Path.Combine(aiRoot, "Decision");

        Assert.True(Directory.Exists(perceptionDir), $"Missing directory: {perceptionDir}");
        Assert.True(Directory.Exists(foundationDir), $"Missing directory: {foundationDir}");
        Assert.True(Directory.Exists(movementDir), $"Missing directory: {movementDir}");
        Assert.True(Directory.Exists(decisionDir), $"Missing directory: {decisionDir}");

        string[] perceptionFiles = Directory.GetFiles(perceptionDir, "*.cs", SearchOption.AllDirectories);
        string[] foundationFiles = Directory.GetFiles(foundationDir, "*.cs", SearchOption.AllDirectories);
        string[] movementFiles = Directory.GetFiles(movementDir, "*.cs", SearchOption.AllDirectories);
        string[] decisionFiles = Directory.GetFiles(decisionDir, "*.cs", SearchOption.AllDirectories);

        Assert.NotEmpty(perceptionFiles);
        Assert.NotEmpty(foundationFiles);
        Assert.NotEmpty(movementFiles);
        Assert.NotEmpty(decisionFiles);

        // L0 Perception MUST NOT reference Foundation, Movement, or Decision
        foreach (string file in perceptionFiles)
        {
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("Spiker.Core.AI.Foundation", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Spiker.Core.AI.Movement", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Spiker.Core.AI.Decision", source, StringComparison.Ordinal);
        }

        // L1 Foundation MUST NOT reference Movement or Decision
        foreach (string file in foundationFiles)
        {
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("Spiker.Core.AI.Movement", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Spiker.Core.AI.Decision", source, StringComparison.Ordinal);
        }

        // L2 Movement MUST NOT reference Decision
        foreach (string file in movementFiles)
        {
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("Spiker.Core.AI.Decision", source, StringComparison.Ordinal);
        }

        // Pure Core invariant: zero Godot references anywhere under src/Spiker.Core/AI/
        foreach (string file in Directory.GetFiles(aiRoot, "*.cs", SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("using Godot", source, StringComparison.Ordinal);
        }
    }
}
