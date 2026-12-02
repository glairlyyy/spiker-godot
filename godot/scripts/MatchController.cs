using Godot;
using Spiker.Core.AI;
using Spiker.Core.AI.Decision;
using Spiker.Core.AI.Movement;
using Spiker.Core.Animation;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// Thin Godot 3D execution bridge connecting Spiker.Core.AI.Decision.AiMatchOrchestrator (L0→L3→L2→L1)
/// to Godot Jolt Physics, PlayerAgent rigs, MatchCameraController, MatchDebugVisuals, and MatchHud.
/// </summary>
public partial class MatchController : Node3D
{
    private enum MatchupPreset { MedVsMed, HighVsHigh, MedVsHigh }
    private enum RallyPhase { Ready, IncomingBall, Setting, Attacking, PointOver, MatchOver }

    private readonly CourtSpec _spec = CourtSpec.Default4v4;
    private readonly BlockTuning _blockTuning = BlockTuning.Default;
    private readonly PerceptionConfig _perceptionCfg = PerceptionConfig.Default;
    private readonly MatchRulesConfig _rules = MatchRulesConfig.Default;
    private readonly StaminaTuning _staminaTuning = StaminaTuning.Default;
    private readonly TempoLadderTuning _tempoTuning = TempoLadderTuning.Default;
    private readonly FunnelTuning _funnelTuning = FunnelTuning.Default;
    private readonly ServeTargetTuning _serveTargetTuning = ServeTargetTuning.Default;
    private readonly DumpToolTuning _dumpToolTuning = DumpToolTuning.Default;
    private readonly RallyTouchTracker _touches = new();
    private readonly Random _rng = new();
    private StatScalingConfig _statScaling = StatScalingConfig.Default;
    private AiMatchOrchestrator _ai = null!;

    private CourtBuilder _courtBuilder = null!;
    private VolleyballBody _ball = null!;
    private MatchCameraController _cameraCtrl = null!;
    private MatchDebugVisuals _debugVisuals = null!;
    private MatchHud _hud = null!;
    private Node3D _agentsRoot = null!;

    private TeamDef _teamA = null!;
    private TeamDef _teamB = null!;
    private MatchState _match = null!;
    private MatchBoxScore _boxScore = new();
    private TeamOrders _ordersA = TeamOrders.Default;
    private readonly TeamOrders _ordersB = TeamOrders.Default;

    private readonly List<PlayerAgent> _agentsA = new();
    private readonly List<PlayerAgent> _agentsB = new();

    private MatchupPreset _preset = MatchupPreset.MedVsHigh;
    private TeamComp _teamAComp = TeamComp.Balanced;
    private enum HumanTacticalWindow { None, ServeTarget, SetCall, BlockCall }

    private CourtSide _activeSide = CourtSide.TeamB;
    private RallyPhase _phase = RallyPhase.Ready;
    private int _splitStepSequence;
    private float _pointOverElapsedSec;

    private bool _humanControlEnabled;
    private HumanTacticalWindow _humanWindow = HumanTacticalWindow.None;
    private float _humanWindowRealTimer;
    private HumanServeOverride? _humanServeOverride;
    private HumanOffenseOverride? _humanOffenseOverride;
    private HumanBlockOverride? _humanBlockOverride;

    private int _activePlayerIdx = -1;
    private int _secondaryReceiverIdx = -1;
    private int _passerIdx = -1;
    private int _setterIdx = -1;
    private int _attackerIdx = -1;
    private int _decoyPlayerIdx = -1;
    private float? _committedBlockX;
    private readonly List<int> _assignedBlockers = new();
    private readonly Dictionary<int, float> _blockerTimingErrors = new();
    private float _attackerTimingErrorSec;
    private Vec3 _perceivedAttackSpot;
    private SynchronizedOffensePlan? _offensePlan;
    private AttackTempo _plannedTempo = AttackTempo.ThirdHigh;
    private QuickZone _plannedQuickZone = QuickZone.A;
    private SetDirection _plannedSetDirection = SetDirection.FrontSet;
    private Vec3 _plannedSetContactTarget;
    private bool _setIsInSystem;
    private float _estimatedTimeToSetSec;
    private bool _minusPreJumpTriggered;
    private bool _minusSwingEvaluated;
    private bool _attackerSwingCommitted;
    private bool _wasMinusTempoWhiff;
    private bool _wasSeamServe;
    private bool _lastAttackWasDump;
    private bool _lastAttackWasBackSet;
    private bool _isServeFlight;
    private bool _deadBallNoPlay;
    private bool _clippedNetOnFlight;
    private bool _blockedOnFinalExchange;
    private bool _lastAttackWasTip;
    private bool _mineAnnounced;
    private bool _hasReadLiveSetBall;
    private float _perceptionTimer;
    private float _setReadTimer;
    private float _touchCooldown;
    private float _autoNextTimer;
    private bool _showHitboxes = true;
    private bool _showAiSight = true;
    private bool _showTracePanel;
    private int _speedIndex;
    private static readonly float[] SpeedSteps = { 1.0f, 0.5f, 0.25f };

    private string _statusLine = "Press [Space] or click SERVE to start";
    private string _detailLine = "";

    public override void _Ready()
    {
        _statScaling = StatScalingConfig.LoadFromJsonFile(ProjectSettings.GlobalizePath("res://config/balance.json"));
        _ai = new AiMatchOrchestrator(
            court: _spec,
            matchTuning: MatchTuning.Default,
            blockTuning: _blockTuning,
            perceptionConfig: _perceptionCfg,
            tempoTuning: _tempoTuning,
            funnelTuning: _funnelTuning,
            serveTargetTuning: _serveTargetTuning,
            dumpToolTuning: _dumpToolTuning,
            rigConfig: RigConfig.Default,
            statScaling: _statScaling);

        _courtBuilder = GetNode<CourtBuilder>("../CourtBuilder");
        _ball = GetNode<VolleyballBody>("../VolleyballBody");
        _ball.FloorHit += OnFloorHit;
        _ball.NetHit += OnNetHit;
        _ball.BlockHit += OnBlockHit;
        _ball.NetCrossed += OnNetCrossed;
        _ball.AntennaFault += OnAntennaFault;

        _agentsRoot = new Node3D { Name = "Players" };
        AddChild(_agentsRoot);

        _cameraCtrl = new MatchCameraController { Name = "MatchCameraController" };
        AddChild(_cameraCtrl);
        _cameraCtrl.Initialize(GetNode<Camera3D>("../Camera3D"), _spec);

        _debugVisuals = new MatchDebugVisuals { Name = "MatchDebugVisuals" };
        AddChild(_debugVisuals);
        _debugVisuals.Initialize(_spec);

        _hud = new MatchHud();
        AddChild(_hud);
        WireHudEvents();

        LoadMatchup(_preset);
    }

    private void WireHudEvents()
    {
        _hud.ServeRequested += () => { if (_phase == RallyPhase.MatchOver) LoadMatchup(_preset); else StartServe(); };
        _hud.BlockDrillRequested += StartBlockDrill;
        _hud.ServeOrderCycled += CycleServeOrder;
        _hud.SpikeOrderCycled += CycleSpikeOrder;
        _hud.BlockOrderCycled += CycleBlockOrder;
        _hud.SpeedCycled += CycleSpeed;
        _hud.CameraCycled += CycleCamera;
        _hud.HitboxToggled += ToggleHitboxes;
        _hud.ArcToggled += ToggleTrajectory;
        _hud.AiSightToggled += ToggleAiSight;
        _hud.TraceToggled += ToggleTracePanel;
        _hud.HumanControlToggled += ToggleHumanControl;
        _hud.TacticalConfirmRequested += ConfirmHumanTacticalWindow;
        _hud.RematchRequested += () => LoadMatchup(_preset);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
        {
            if (_humanControlEnabled && _humanWindow != HumanTacticalWindow.None)
                HandleHumanCourtClick(mb.Position);
            return;
        }

        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;

        if (key.Keycode == Key.P)
        {
            ToggleHumanControl();
            return;
        }

        if (_humanControlEnabled && _humanWindow != HumanTacticalWindow.None && HandleHumanWindowKey(key.Keycode))
            return;

        switch (key.Keycode)
        {
            case Key.Space:
                if (_phase == RallyPhase.MatchOver) LoadMatchup(_preset);
                else StartServe();
                break;
            case Key.Key1: LoadMatchup(MatchupPreset.MedVsMed); break;
            case Key.Key2: LoadMatchup(MatchupPreset.HighVsHigh); break;
            case Key.Key3: LoadMatchup(MatchupPreset.MedVsHigh); break;
            case Key.Key4: StartBlockDrill(); break;
            case Key.C:
                _teamAComp = (TeamComp)(((int)_teamAComp + 1) % 3);
                LoadMatchup(_preset);
                break;
            case Key.B: CycleBlockOrder(); break;
            case Key.H: ToggleHitboxes(); break;
            case Key.T: ToggleTrajectory(); break;
            case Key.G: ToggleAiSight(); break;
            case Key.L: ToggleTracePanel(); break;
            case Key.S: CycleSpeed(); break;
            case Key.V: CycleCamera(); break;
            case Key.F11:
                var mode = DisplayServer.WindowGetMode();
                DisplayServer.WindowSetMode(mode == DisplayServer.WindowMode.Fullscreen
                    ? DisplayServer.WindowMode.Windowed
                    : DisplayServer.WindowMode.Fullscreen);
                break;
        }
    }

    private void LoadMatchup(MatchupPreset preset)
    {
        _preset = preset;
        _teamA = preset switch
        {
            MatchupPreset.HighVsHigh => TeamPresets.CreateHigh(CourtSide.TeamA, _teamAComp, $"TEAM A HIGH ({_teamAComp})"),
            _ => TeamPresets.CreateMedium(CourtSide.TeamA, _teamAComp, $"TEAM A MED ({_teamAComp})")
        };

        _teamB = preset switch
        {
            MatchupPreset.MedVsMed => TeamPresets.CreateMedium(CourtSide.TeamB, TeamComp.Balanced, "TEAM B MED"),
            _ => TeamPresets.CreateHigh(CourtSide.TeamB, TeamComp.Balanced, "TEAM B HIGH")
        };

        _match = new MatchState(_teamA, _teamB, CourtSide.TeamA, _rules, _staminaTuning, _statScaling);
        _boxScore = new MatchBoxScore();
        _hud.SetRematchVisible(false);

        SpawnTeams();
        ResetForServe();
    }

    private void SpawnTeams()
    {
        foreach (Node child in _agentsRoot.GetChildren())
            child.QueueFree();
        _agentsA.Clear();
        _agentsB.Clear();

        SpawnTeam(_teamA, _match.PlayersA, _agentsA, new Color(0.18f, 0.56f, 0.92f));
        SpawnTeam(_teamB, _match.PlayersB, _agentsB, new Color(0.90f, 0.28f, 0.22f));
    }

    private void SpawnTeam(TeamDef team, IReadOnlyList<PlayerMatchState> states, List<PlayerAgent> list, Color color)
    {
        var basePos = Formations.GetBasePositions(team, _spec, _match.RotationOf(team.Side));
        for (int i = 0; i < team.Roster.Count; i++)
        {
            var agent = new PlayerAgent();
            _agentsRoot.AddChild(agent);
            agent.Initialize(team.Roster[i], team.Side, i, basePos[i].ToGodot(), color, _spec.Gravity, _blockTuning, states[i], _staminaTuning, statScaling: _statScaling);
            agent.SetDebugHitboxVisible(_showHitboxes);
            agent.SetAiSightVisible(_showAiSight);
            list.Add(agent);
        }
        foreach (var a in list)
            a.SetTeammates(list);
    }

    private void ResetForServe()
    {
        _phase = RallyPhase.Ready;
        _autoNextTimer = 0f;
        _touchCooldown = 0f;
        _assignedBlockers.Clear();
        _blockerTimingErrors.Clear();
        _attackerTimingErrorSec = 0f;
        _activePlayerIdx = -1;
        _secondaryReceiverIdx = -1;
        _decoyPlayerIdx = -1;
        _committedBlockX = null;
        _offensePlan = null;
        _hasReadLiveSetBall = false;
        _mineAnnounced = false;
        _wasSeamServe = false;
        _lastAttackWasDump = false;
        _lastAttackWasBackSet = false;
        _wasMinusTempoWhiff = false;
        _minusPreJumpTriggered = false;
        _minusSwingEvaluated = false;
        _deadBallNoPlay = false;

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);

        var servingSide = _match.ServingSide;
        var (_, servingAgents) = GetSide(servingSide);
        int serverIdx = _match.CurrentServerIndex(servingSide);
        var serveSpot = Formations.ServeSpot(servingSide, _spec);
        servingAgents[serverIdx].TeleportTo(serveSpot.ToGodot());

        var ballHoldPos = new Vector3(serveSpot.X, 1.35f, serveSpot.Z - (int)servingSide * 0.25f);
        _ball.ParkAt(ballHoldPos);
        _debugVisuals.Clear();

        _statusLine = $"SET TO {_rules.PointsToWin} (WIN BY {_rules.MinLead}) — {_match.ServingSide} to serve";
        _detailLine = "Cyan = Intended | Red = Actual | [G] AI Sight + Funnel Lines | [V] Camera";
        UpdateHud();
    }

    private void ResetTeamPositions(TeamDef team, List<PlayerAgent> agents)
    {
        int rot = _match.RotationOf(team.Side);
        var basePos = Formations.GetBasePositions(team, _spec, rot);
        for (int i = 0; i < agents.Count; i++)
        {
            agents[i].SetFrontRow(_match.IsFrontRow(team.Side, i));
            agents[i].TeleportTo(basePos[i].ToGodot());
            agents[i].ResetRallyJumpFlags();
            agents[i].RefreshProfile();
        }
    }

    private void StartServe()
    {
        if (_match.Winner.HasValue) return;

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);
        _assignedBlockers.Clear();
        _blockerTimingErrors.Clear();
        _attackerTimingErrorSec = 0f;
        _debugVisuals.ClearFunnelOverlay();
        _decoyPlayerIdx = -1;
        _committedBlockX = null;
        _offensePlan = null;
        _hasReadLiveSetBall = false;
        _minusPreJumpTriggered = false;
        _minusSwingEvaluated = false;
        _wasMinusTempoWhiff = false;
        _lastAttackWasDump = false;
        _lastAttackWasBackSet = false;
        _deadBallNoPlay = false;

        var servingSide = _match.ServingSide;
        var (servingTeam, servingAgents) = GetSide(servingSide);
        var recvSide = Opposite(servingSide);

        int serverIdx = _match.CurrentServerIndex(servingSide);
        var serverAgent = servingAgents[serverIdx];

        var serveSpot = Formations.ServeSpot(servingSide, _spec);
        serverAgent.TeleportTo(serveSpot.ToGodot());
        serverAgent.OnHitBall();

        _ai.ClearTraces();
        HumanServeOverride? serveOv = (_humanControlEnabled && servingSide == CourtSide.TeamA) ? _humanServeOverride : null;
        _humanServeOverride = null;
        _humanOffenseOverride = null;
        _humanBlockOverride = null;
        CloseHumanTacticalWindow();
        _debugVisuals.SetHumanTargetMarker(null, Colors.White);

        var serveDecision = _ai.DecideServe(BuildCourtSnapshot(servingSide), serverIdx, _rng, serveOv);
        var serveTarget = serveDecision.Target;
        var shot = serveDecision.Shot;
        var from = serveDecision.LaunchPosition;
        _wasSeamServe = serveTarget.Kind == ServeTargetKind.Seam;

        if (!string.IsNullOrEmpty(serveDecision.CalloutTag))
            serverAgent.SetCalloutTag(serveDecision.CalloutTag, 1.15f);

        if (serveDecision.IsJumpServe)
            serverAgent.TriggerJump(asBlock: false);
        serverAgent.TriggerSpikeSwing();
        TriggerDefendersSplitStep(recvSide);

        Color serveTrail = shot.FlightMode == BallFlightMode.Topspin
            ? new Color(1.0f, 0.55f, 0.18f)
            : new Color(0.65f, 0.92f, 1.0f);
        _ball.Launch(from.ToGodot(), shot.ActualVelocity.ToGodot(), trailColor: serveTrail,
            flightMode: shot.FlightMode, extraDownwardAccel: shot.ExtraDownwardAccel,
            floatWobbleAccel: shot.FloatWobbleAccel);
        _touchCooldown = 0.25f;

        TransitionSideToBase(servingSide);

        _touches.ResetForServe(servingSide);
        _isServeFlight = true;
        _clippedNetOnFlight = false;
        _blockedOnFinalExchange = false;
        _lastAttackWasTip = false;

        _activeSide = recvSide;
        _phase = RallyPhase.IncomingBall;
        float effG = _spec.Gravity + shot.ExtraDownwardAccel;
        float aimErr = _debugVisuals.DrawShotComparison(from, shot, targetY: _spec.BallRadius, effectiveGravity: effG);
        BeginLiveReceiveTracking(drawSimpleArc: false);
        UpdateAgentIdleStances();

        string targetNote = serveTarget.Kind != ServeTargetKind.Balanced ? $" [{serveTarget.Kind.ToString().ToUpper()}]" : "";
        _statusLine = $"{servingTeam.Name}: {serverAgent.Def.Name} SERVES [{shot.FlightMode}]{targetNote} ({shot.ActualVelocity.Length():F1} m/s | Err {aimErr:F2}m)";
        UpdateHud();
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (_touchCooldown > 0f)
            _touchCooldown -= dt;

        // Tick Clutch Slow-Mo tactical call window in real unscaled seconds
        if (_humanWindow is HumanTacticalWindow.SetCall or HumanTacticalWindow.BlockCall)
        {
            float realDt = dt / MathF.Max(0.05f, (float)Engine.TimeScale);
            _humanWindowRealTimer -= realDt;
            if (_humanWindowRealTimer <= 0f)
                CloseHumanTacticalWindow();
            else
                _hud.SetHumanControlState(_humanControlEnabled, BuildHumanTacticalPrompt());
        }

        UpdateAgentIdleStances();

        if (_phase == RallyPhase.PointOver)
        {
            _pointOverElapsedSec += dt;
            _autoNextTimer -= dt;
            bool allArrived = _pointOverElapsedSec >= 0.60f && AllAgentsAtWalkTargets();
            if (allArrived || _autoNextTimer <= 0f)
            {
                if (_humanControlEnabled && _match.ServingSide == CourtSide.TeamA)
                {
                    ResetForServe();
                    OpenHumanTacticalWindow(HumanTacticalWindow.ServeTarget);
                }
                else
                {
                    StartServe();
                }
            }
            return;
        }

        if (_phase == RallyPhase.Ready)
        {
            if (_humanControlEnabled && _match.ServingSide == CourtSide.TeamA && _humanWindow != HumanTacticalWindow.ServeTarget)
                OpenHumanTacticalWindow(HumanTacticalWindow.ServeTarget);
            return;
        }

        if (_phase == RallyPhase.MatchOver || _deadBallNoPlay)
            return;

        var ballPos = _ball.GlobalPosition;
        var ballVel = _ball.LinearVelocity;

        // Keep every player's chest orientation & head look-at tracking the live ball
        foreach (var a in _agentsA) a.SetLookTarget(ballPos);
        foreach (var b in _agentsB) b.SetLookTarget(ballPos);

        // Live real-input AI perception runs continuously regardless of touch cooldown
        if (_phase == RallyPhase.IncomingBall)
            UpdateLiveReceivePerception(dt, ballPos, ballVel);
        else if (_phase == RallyPhase.Setting)
        {
            _estimatedTimeToSetSec = MathF.Max(0f, _estimatedTimeToSetSec - dt);
            UpdateMinusTempoPreJump();
            UpdatePreSetCommitSight();
        }
        else if (_phase == RallyPhase.Attacking)
            UpdatePostSetBlockerSight(dt, ballPos, ballVel);

        if (_touchCooldown > 0f)
            return;

        switch (_phase)
        {
            case RallyPhase.IncomingBall: CheckReceiveContact(ballPos, ballVel); break;
            case RallyPhase.Setting: CheckSetContact(ballPos, ballVel); break;
            case RallyPhase.Attacking: CheckAttackAndBlockTiming(ballPos, ballVel); break;
        }
    }

    private void TriggerDefendersSplitStep(CourtSide defendingSide)
    {
        _splitStepSequence++;
        var (_, defenders) = GetSide(defendingSide);
        for (int i = 0; i < defenders.Count; i++)
        {
            int seed = _splitStepSequence * 31 + (int)defendingSide * 7 + defenders[i].RosterIndex;
            defenders[i].TriggerSplitStep(seed);
        }
    }

    private void UpdateAgentIdleStances()
    {
        if (_phase == RallyPhase.PointOver)
        {
            foreach (var a in _agentsA) a.SetIdleStance(AgentIdleStance.BetweenRally);
            foreach (var b in _agentsB) b.SetIdleStance(AgentIdleStance.BetweenRally);
            return;
        }

        if (_phase == RallyPhase.Ready || _phase == RallyPhase.MatchOver)
        {
            foreach (var a in _agentsA) a.SetIdleStance(AgentIdleStance.Relaxed);
            foreach (var b in _agentsB) b.SetIdleStance(AgentIdleStance.Relaxed);
            return;
        }

        var (_, activeAgents) = GetSide(_activeSide);
        var (_, otherAgents) = GetSide(Opposite(_activeSide));

        if (_phase == RallyPhase.IncomingBall)
        {
            for (int i = 0; i < activeAgents.Count; i++)
                activeAgents[i].SetIdleStance(AgentIdleStance.Ready);
            for (int i = 0; i < otherAgents.Count; i++)
                otherAgents[i].SetIdleStance(AgentIdleStance.Relaxed);
        }
        else if (_phase == RallyPhase.Setting)
        {
            for (int i = 0; i < otherAgents.Count; i++)
                otherAgents[i].SetIdleStance(AgentIdleStance.Ready);
            for (int i = 0; i < activeAgents.Count; i++)
            {
                bool involved = i == _activePlayerIdx || i == _decoyPlayerIdx || activeAgents[i].IsFrontRow;
                activeAgents[i].SetIdleStance(involved ? AgentIdleStance.Ready : AgentIdleStance.Relaxed);
            }
        }
        else if (_phase == RallyPhase.Attacking)
        {
            for (int i = 0; i < otherAgents.Count; i++)
                otherAgents[i].SetIdleStance(AgentIdleStance.Ready);
            for (int i = 0; i < activeAgents.Count; i++)
                activeAgents[i].SetIdleStance(i == _attackerIdx ? AgentIdleStance.Ready : AgentIdleStance.Relaxed);
        }
    }

    private void BeginBetweenRallyWalkBack()
    {
        _pointOverElapsedSec = 0f;
        var servingSide = _match.ServingSide;
        int serverIdx = _match.CurrentServerIndex(servingSide);
        var serveSpot = Formations.ServeSpot(servingSide, _spec);

        AssignWalkTargets(_teamA, _agentsA, servingSide == CourtSide.TeamA ? serverIdx : -1, serveSpot);
        AssignWalkTargets(_teamB, _agentsB, servingSide == CourtSide.TeamB ? serverIdx : -1, serveSpot);
    }

    private void AssignWalkTargets(TeamDef team, List<PlayerAgent> agents, int serverIdx, Vec3 serveSpot)
    {
        int rot = _match.RotationOf(team.Side);
        var basePos = Formations.GetBasePositions(team, _spec, rot);
        for (int i = 0; i < agents.Count; i++)
        {
            var dest = i == serverIdx ? serveSpot : basePos[i];
            agents[i].SetWalkTarget(dest.ToGodot());
        }
    }

    private bool AllAgentsAtWalkTargets()
    {
        float tol = _statScaling.BetweenRallyArriveDistMeters;
        for (int i = 0; i < _agentsA.Count; i++)
            if (!_agentsA[i].IsAtMoveTarget(tol)) return false;
        for (int i = 0; i < _agentsB.Count; i++)
            if (!_agentsB[i].IsAtMoveTarget(tol)) return false;
        return true;
    }

    private void UpdateMinusTempoPreJump()
    {
        if (_plannedTempo != AttackTempo.MinusTempo || _minusPreJumpTriggered || _attackerIdx < 0)
            return;

        float jumpLead = _tempoTuning.GetProfile(AttackTempo.MinusTempo).JumpLeadBeforeSetSec;
        if (_estimatedTimeToSetSec > jumpLead)
            return;

        var (_, agents) = GetSide(_activeSide);
        if (_attackerIdx >= agents.Count) return;

        var attacker = agents[_attackerIdx];
        if (!attacker.IsGrounded) return;

        // Launch MB into the air BEFORE the setter even touches the ball!
        _minusPreJumpTriggered = true;
        attacker.TriggerJump(asBlock: false);
        attacker.SetCalloutTag("MINUS!", 1.25f);
    }

    private void BeginLiveReceiveTracking(bool drawSimpleArc = false)
    {
        _activePlayerIdx = -1;
        _secondaryReceiverIdx = -1;
        _mineAnnounced = false;
        _perceptionTimer = 0f;
        _debugVisuals.ClearPerceivedSpots();

        if (drawSimpleArc)
            _debugVisuals.DrawActualOnly(_ball.GlobalPosition.ToCore(), _ball.LinearVelocity.ToCore(), _spec.Gravity);
    }

    private void UpdateLiveReceivePerception(float dt, Vector3 ballPos, Vector3 ballVel)
    {
        _perceptionTimer -= dt;
        if (_perceptionTimer > 0f)
            return;

        var (team, agents) = GetSide(_activeSide);
        int prevPrimary = _activePlayerIdx;
        int prevSecondary = _secondaryReceiverIdx;

        var rec = _ai.DecideReceiveTracking(
            BuildCourtSnapshot(), _rng,
            previousPrimaryIndex: prevPrimary,
            previousSecondaryIndex: prevSecondary,
            rotationStep: _match.RotationOf(_activeSide));

        _perceptionTimer = rec.NextSampleIntervalSec;

        if (rec.LeftAsOut)
        {
            _activePlayerIdx = -1;
            _secondaryReceiverIdx = -1;
            if (rec.PrimaryIndex >= 0 && rec.PrimaryIndex < agents.Count)
                agents[rec.PrimaryIndex].SetCalloutTag("OUT?", 0.35f);
            _debugVisuals.UpdatePerceivedSpots(rec.PrimarySpot, null);
            _detailLine = $"{team.Name}: {(rec.PrimaryIndex >= 0 ? team.Roster[rec.PrimaryIndex].Name : "Receiver")} reads OUT — holding off!";
            UpdateHud();
            return;
        }

        if (rec.PrimaryIndex < 0)
            return;

        _activePlayerIdx = rec.PrimaryIndex;
        _secondaryReceiverIdx = rec.SecondaryIndex;
        if (prevSecondary >= 0 && prevSecondary != rec.SecondaryIndex && prevSecondary != rec.PrimaryIndex && prevSecondary < agents.Count)
            agents[prevSecondary].ClearCalloutTag();

        ApplyAgentIntents(rec.Intents);

        if (rec.IsSeamContested && rec.SecondaryIndex >= 0)
        {
            _debugVisuals.UpdatePerceivedSpots(rec.PrimarySpot, rec.SecondarySpot);
            _detailLine = $"{team.Name}: SEAM confusion between {team.Roster[rec.PrimaryIndex].Name} & {team.Roster[rec.SecondaryIndex].Name}!";
        }
        else
        {
            if (!_mineAnnounced || prevPrimary != rec.PrimaryIndex)
            {
                _mineAnnounced = true;
                agents[rec.PrimaryIndex].SetCalloutTag("MINE!", 0.85f);
            }
            _debugVisuals.UpdatePerceivedSpots(rec.PrimarySpot, null);
            _detailLine = $"{team.Name}: {team.Roster[rec.PrimaryIndex].Name} calls MINE! (live sight)";
        }
        UpdateHud();
    }

    private bool TryRecordTouchOrFault(CourtSide side, int playerIndex, Vector3 pos)
    {
        var outcome = _touches.RecordTeamTouch(side, playerIndex);
        if (outcome == TouchOutcome.Valid)
            return true;

        string faultText = outcome switch
        {
            TouchOutcome.FourHitsFault => "4 HITS FAULT!",
            TouchOutcome.ServiceFault => "SERVICE FAULT!",
            _ => "DOUBLE CONTACT!"
        };
        _debugVisuals.SpawnImpactEffect(pos, faultText, new Color(1.0f, 0.20f, 0.16f));
        AwardPoint(Opposite(side), $"{faultText} by {side}", landedInBounds: false, wasFault: true, pos);
        return false;
    }

    private void CheckReceiveContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_activePlayerIdx < 0 && _secondaryReceiverIdx < 0) return;
        if (_spec.SideOf(ballPos.ToCore()) != _activeSide) return;
        if (ballVel.Y > 1.5f || ballPos.Y > 1.85f || ballPos.Y < 0.25f) return;

        var (team, agents) = GetSide(_activeSide);

        // If a Seam ball is contested by two players, whichever physically gets within reach first makes contact
        int contactIdx = -1;
        float contactDist = float.MaxValue;
        bool contactWasStanding = false;
        int[] candidates = _secondaryReceiverIdx >= 0
            ? new[] { _activePlayerIdx, _secondaryReceiverIdx }
            : new[] { _activePlayerIdx };

        foreach (int idx in candidates)
        {
            if (idx < 0 || idx >= agents.Count) continue;
            var cand = agents[idx];
            // Airborne players or players absorbing landing/dive/receive impact cannot execute a receive
            if (!cand.IsGrounded || cand.RecoveryRemainingSec > 0.05f)
                continue;
            float bodyDist = HorizontalDist(cand.GlobalPosition, ballPos);
            float platformDist = cand.PassPlatformWorldPos.DistanceTo(ballPos);
            float standingHorizRadius = cand.RigConfig.PassPlatformHitRadiusMeters + 0.18f;

            bool inStandingPass = platformDist <= cand.RigConfig.PassPlatformHitRadiusMeters
                || (bodyDist <= standingHorizRadius && ballPos.Y >= 0.45f);

            bool inDiveReach = false;
            if (!inStandingPass
                && ballPos.Y <= cand.RigConfig.HipsHeightMeters * 0.85f
                && bodyDist <= cand.Profile.DiveReach * 0.78f)
            {
                // Do not dive if the ball is still flying into standing reach before dropping near the floor
                float toPlayerX = cand.GlobalPosition.X - ballPos.X;
                float toPlayerZ = cand.GlobalPosition.Z - ballPos.Z;
                float horizSpeedSq = ballVel.X * ballVel.X + ballVel.Z * ballVel.Z;
                bool willArriveInStandingReach = false;
                if (horizSpeedSq > 0.25f)
                {
                    float tClosest = MathF.Max(0f, (toPlayerX * ballVel.X + toPlayerZ * ballVel.Z) / horizSpeedSq);
                    float closestX = ballPos.X + ballVel.X * tClosest;
                    float closestZ = ballPos.Z + ballVel.Z * tClosest;
                    float closestDist = MathF.Sqrt((cand.GlobalPosition.X - closestX) * (cand.GlobalPosition.X - closestX)
                        + (cand.GlobalPosition.Z - closestZ) * (cand.GlobalPosition.Z - closestZ));
                    float yAtClosest = ballPos.Y + ballVel.Y * tClosest - 0.5f * _spec.Gravity * tClosest * tClosest;
                    willArriveInStandingReach = closestDist <= standingHorizRadius && yAtClosest >= 0.42f;
                }
                inDiveReach = !willArriveInStandingReach;
            }

            if ((inStandingPass || inDiveReach) && bodyDist < contactDist)
            {
                contactDist = bodyDist;
                contactIdx = idx;
                contactWasStanding = inStandingPass;
            }
        }

        if (contactIdx < 0)
            return;

        if (!TryRecordTouchOrFault(_activeSide, contactIdx, ballPos))
            return;

        _debugVisuals.ClearPerceivedSpots();
        _debugVisuals.ClearFunnelOverlay();

        // Credit a defensive Dig whenever digging an attack or block rebound
        if (!_isServeFlight)
            _boxScore.RecordDig(_activeSide);

        _isServeFlight = false;
        _wasSeamServe = false;
        _clippedNetOnFlight = false;
        _blockedOnFinalExchange = false;
        _lastAttackWasTip = false;
        _lastAttackWasDump = false;
        _lastAttackWasBackSet = false;
        _wasMinusTempoWhiff = false;
        _minusPreJumpTriggered = false;
        _minusSwingEvaluated = false;

        var receiver = agents[contactIdx];
        bool wasDiving = !contactWasStanding;
        if (wasDiving)
            receiver.TriggerDiveRecovery(ballPos);
        else
            receiver.TriggerPassPose(ballPos, ballVel.Length());

        receiver.OnHitBall();
        _passerIdx = contactIdx;
        _activePlayerIdx = contactIdx;
        _secondaryReceiverIdx = -1;

        var livePasser = receiver.Def with { Stats = receiver.LiveState!.LiveStats };
        var shot = RallyBrain.ComputePass(
            livePasser, ballPos.ToCore(), _activeSide, _spec, _rng,
            incomingSpeed: ballVel.Length(), wasDiving: wasDiving);
        _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: Colors.White);
        _touchCooldown = 0.22f;

        var passPred = BallTrajectory.PredictLanding(ballPos.ToCore(), shot.ActualVelocity, targetY: 2.0f, gravity: _spec.Gravity);
        var setSpot = passPred?.Position ?? Formations.SetterTargetZone(_activeSide, _spec);
        bool inSystem = RallyBrain.IsInSystem(setSpot, _activeSide, _spec);
        _setIsInSystem = inSystem;
        _estimatedTimeToSetSec = passPred?.Time ?? 0.90f;

        // Structured AI Pipeline (L0→L3→L2): pick Setter + 6-tier synchronized offense + wide-arc/slide runways
        var offense = _ai.DecidePostPassOffense(BuildCourtSnapshot(), _passerIdx, setSpot, inSystem, _rng);
        _setterIdx = offense.SetterIndex;
        _offensePlan = offense.Plan;
        _attackerIdx = offense.Plan.PrimaryAttackerIndex;
        _plannedTempo = offense.Plan.PrimaryTempo;
        _plannedQuickZone = offense.Plan.QuickZone;
        _plannedSetDirection = offense.Plan.SetDirection;
        _decoyPlayerIdx = offense.DecoyPlayerIndex;
        _committedBlockX = null;
        _hasReadLiveSetBall = false;

        ApplyAgentIntents(offense.Intents);
        UpdatePreSetCommitSight();

        float aimErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), shot, targetY: 2.0f);

        _phase = RallyPhase.Setting;
        if (_humanControlEnabled)
        {
            _humanOffenseOverride = null;
            _humanBlockOverride = null;
            _debugVisuals.SetHumanTargetMarker(null, Colors.White);
            OpenHumanTacticalWindow(_activeSide == CourtSide.TeamA
                ? HumanTacticalWindow.SetCall
                : HumanTacticalWindow.BlockCall);
        }
        string dirNote = _plannedSetDirection == SetDirection.BackSet ? " BACK-SET" : "";
        string zoneNote = _plannedTempo is AttackTempo.FirstQuick or AttackTempo.MinusTempo ? $" ({_plannedQuickZone})" : "";
        string decoyNote = _decoyPlayerIdx >= 0 ? $" | {team.Roster[_decoyPlayerIdx].Name} DECOY" : "";
        _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {receiver.Def.Name} PASS ({(inSystem ? "IN-SYSTEM" : "OUT-OF-SYSTEM")} | Err {aimErr:F2}m)";
        _detailLine = $"Setter: {team.Roster[_setterIdx].Name} → {team.Roster[_attackerIdx].Name} ({_plannedTempo}{zoneNote}{dirNote}){decoyNote}";
        UpdateHud();
    }

    private void CheckSetContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_setterIdx < 0) return;
        if (ballVel.Y > 2.0f || ballPos.Y > 2.65f || ballPos.Y < 0.75f) return;

        var (team, agents) = GetSide(_activeSide);
        var setter = agents[_setterIdx];
        bool inSetHands = setter.SetHandsWorldPos.DistanceTo(ballPos) <= setter.RigConfig.SetHandsHitRadiusMeters
            || HorizontalDist(setter.GlobalPosition, ballPos) <= setter.Profile.DiveReach * 0.85f;
        if (!inSetHands)
            return;

        if (!TryRecordTouchOrFault(_activeSide, _setterIdx, ballPos))
            return;

        if (_humanWindow is HumanTacticalWindow.SetCall or HumanTacticalWindow.BlockCall)
            CloseHumanTacticalWindow();

        setter.TriggerSetPose();
        setter.OnHitBall();
        var liveSetter = setter.Def with { Stats = setter.LiveState!.LiveStats };

        // Emergency Free Ball: if Touch 2 occurs deep out-of-bounds or very far from the net, send a safe Free Ball over!
        bool severelyOutOfSystem = !_spec.IsInBounds(ballPos.ToCore())
            || MathF.Abs(ballPos.Z) > _spec.HalfLength * 0.72f;

        if (severelyOutOfSystem)
        {
            var freeShot = RallyBrain.ComputeFreeBall(liveSetter, ballPos.ToCore(), _activeSide, _spec, _rng);
            _ball.Launch(ballPos, freeShot.ActualVelocity.ToGodot(), trailColor: new Color(0.55f, 0.90f, 1.0f));
            _touchCooldown = 0.22f;
            _debugVisuals.SpawnImpactEffect(ballPos, "FREE BALL!", new Color(0.55f, 0.90f, 1.0f));
            _debugVisuals.ClearFunnelOverlay();

            _decoyPlayerIdx = -1;
            _committedBlockX = null;
            _offensePlan = null;
            TransitionSideToBase(_activeSide);
            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float err = _debugVisuals.DrawShotComparison(ballPos.ToCore(), freeShot, targetY: _spec.BallRadius);
            BeginLiveReceiveTracking(drawSimpleArc: false);
            _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {setter.Def.Name} EMERGENCY FREE BALL (Err {err:F2}m)";
            UpdateHud();
            return;
        }

        // Structured AI Pipeline (L0→L3→L2): evaluate Setter Dump vs Tempo Set + Wit-vs-Wit delays + timing error
        HumanOffenseOverride? offOv = (_humanControlEnabled && _activeSide == CourtSide.TeamA) ? _humanOffenseOverride : null;
        var setDecision = _ai.DecideSetExecution(
            BuildCourtSnapshot(), _setterIdx, _attackerIdx, _decoyPlayerIdx,
            _plannedTempo, _plannedQuickZone, _plannedSetDirection,
            _offensePlan, _setIsInSystem, _rng, offOv);

        if (setDecision.IsSetterDump && setDecision.DumpShot.HasValue && setDecision.DumpDecision.HasValue)
        {
            var dumpShot = setDecision.DumpShot.Value;
            var dumpDecision = setDecision.DumpDecision.Value;
            var dumpColor = new Color(1.0f, 0.78f, 0.16f);
            _ball.Launch(ballPos, dumpShot.ActualVelocity.ToGodot(), trailColor: dumpColor);
            _touchCooldown = 0.22f;

            _lastAttackWasDump = true;
            _lastAttackWasTip = false;
            _lastAttackWasBackSet = false;
            _wasMinusTempoWhiff = false;
            _isServeFlight = false;
            _clippedNetOnFlight = false;
            _blockedOnFinalExchange = false;
            _decoyPlayerIdx = -1;
            _committedBlockX = null;
            _offensePlan = null;

            setter.SetCalloutTag("DUMP!", 1.25f);
            _debugVisuals.SpawnImpactEffect(ballPos, "DUMP!", dumpColor);
            _debugVisuals.ClearFunnelOverlay();

            TransitionSideToBase(_activeSide);
            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float dumpErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), dumpShot, targetY: _spec.BallRadius);
            BeginLiveReceiveTracking(drawSimpleArc: false);
            _perceptionTimer = setDecision.DumpDeceptionDelaySec;
            _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {setter.Def.Name} SETTER DUMP! (Err {dumpErr:F2}m)";
            _detailLine = $"Front-row setter spotted open pocket (clearance {dumpDecision.BlockerClearanceMeters:F1}m)!";
            UpdateHud();
            return;
        }

        if (setDecision.IsFreeBall && setDecision.FreeBallShot.HasValue)
        {
            var freeShot = setDecision.FreeBallShot.Value;
            _ball.Launch(ballPos, freeShot.ActualVelocity.ToGodot(), trailColor: new Color(0.55f, 0.90f, 1.0f));
            _touchCooldown = 0.22f;
            setter.SetCalloutTag("FREE!", 1.15f);
            _debugVisuals.SpawnImpactEffect(ballPos, "FREE BALL!", new Color(0.55f, 0.90f, 1.0f));
            _debugVisuals.ClearFunnelOverlay();

            _decoyPlayerIdx = -1;
            _committedBlockX = null;
            _offensePlan = null;
            TransitionSideToBase(_activeSide);
            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float err = _debugVisuals.DrawShotComparison(ballPos.ToCore(), freeShot, targetY: _spec.BallRadius);
            BeginLiveReceiveTracking(drawSimpleArc: false);
            _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {setter.Def.Name} SMART FREE BALL (Err {err:F2}m)";
            _detailLine = "No viable attacker available — setter sent a safe free ball over the net.";
            UpdateHud();
            return;
        }

        if (setDecision.SelectedAttackerIndex >= 0 && setDecision.SelectedAttackerIndex < agents.Count)
            _attackerIdx = setDecision.SelectedAttackerIndex;

        var attacker = agents[_attackerIdx];
        var setPlan = setDecision.SetPlan!.Value;
        _plannedTempo = setPlan.Tempo;
        var shot = setPlan.Shot;
        _plannedSetContactTarget = setPlan.ContactTarget;
        _lastAttackWasBackSet = setPlan.Direction == SetDirection.BackSet;

        // If Minus Tempo MB hasn't launched yet, launch immediately on setter touch
        if (_plannedTempo == AttackTempo.MinusTempo && !_minusPreJumpTriggered && attacker.IsGrounded)
        {
            _minusPreJumpTriggered = true;
            attacker.TriggerJump(asBlock: false);
            attacker.SetCalloutTag("MINUS!", 1.25f);
        }

        Color setTrail = _plannedTempo == AttackTempo.MinusTempo
            ? new Color(1.0f, 0.88f, 0.25f)
            : (_plannedTempo == AttackTempo.Slide ? new Color(0.95f, 0.45f, 1.0f) : Colors.White);
        _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: setTrail);
        _touchCooldown = _plannedTempo == AttackTempo.MinusTempo
            ? _tempoTuning.MinusTempoCooldownSec
            : _tempoTuning.StandardTempoCooldownSec;

        // Decoy MB jumps briefly as a real visual fake if active, then joins coverage
        if (_decoyPlayerIdx >= 0 && _decoyPlayerIdx < agents.Count && agents[_decoyPlayerIdx].IsGrounded)
            agents[_decoyPlayerIdx].TriggerJump(asBlock: false);

        ApplyAgentIntents(setDecision.Intents);

        _attackerTimingErrorSec = setDecision.AttackerTimingErrorSec;
        _blockerTimingErrors.Clear();
        _perceivedAttackSpot = setDecision.TargetContactSpot;
        _hasReadLiveSetBall = false;
        _setReadTimer = setDecision.SetReadDelaySec;
        _attackerSwingCommitted = false;

        float aimErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), shot, targetY: setDecision.TargetContactSpot.Y);

        _phase = RallyPhase.Attacking;
        string setDirLabel = setPlan.Direction == SetDirection.BackSet ? " BACK-SET" : "";
        _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {setter.Def.Name} SETS {_plannedTempo}{setDirLabel} ({setPlan.EstimatedFlightSec:F2}s) → {attacker.Def.Name} (Err {aimErr:F2}m)";
        UpdateHud();
    }

    private void UpdatePreSetCommitSight()
    {
        HumanBlockOverride? blkOv = (_humanControlEnabled && _activeSide == CourtSide.TeamB) ? _humanBlockOverride : null;
        var commit = _ai.DecidePreSetCommit(BuildCourtSnapshot(), _attackerIdx, _decoyPlayerIdx, blkOv);
        _assignedBlockers.Clear();
        _assignedBlockers.AddRange(commit.AssignedBlockers);
        ApplyAgentIntents(commit.Intents);
        if (commit.CommittedBlockX.HasValue)
            _committedBlockX = commit.CommittedBlockX;
    }

    private void UpdatePostSetBlockerSight(float dt, Vector3 ballPos, Vector3 ballVel)
    {
        if (_hasReadLiveSetBall)
            return;

        _setReadTimer -= dt;
        if (_setReadTimer > 0f)
            return;

        _hasReadLiveSetBall = true;
        CourtSide defSide = Opposite(_activeSide);
        var (defTeam, defAgents) = GetSide(defSide);

        var read = _ai.DecidePostSetReadAndFunnel(BuildCourtSnapshot(), _plannedTempo, _committedBlockX, _rng);
        _perceivedAttackSpot = read.PerceivedAttackSpot;

        _assignedBlockers.Clear();
        _assignedBlockers.AddRange(read.AssignedBlockers);
        _blockerTimingErrors.Clear();
        foreach (var kv in read.BlockerTimingErrors)
            _blockerTimingErrors[kv.Key] = kv.Value;

        ApplyAgentIntents(read.Intents);

        if (read.FunnelPlan.HasValue)
            _debugVisuals.UpdateFunnelOverlay(read.FunnelPlan.Value.Overlay);

        if (read.SightPlan.WasFakedOut && read.SightPlan.FakedBlockerIndex >= 0)
        {
            var faked = defAgents[read.SightPlan.FakedBlockerIndex];
            faked.MarkFakedOut();
            faked.SetCalloutTag("FAKED!", 1.05f);
            float actualFakeSec = BlockBrain.ComputeCommitFakePenaltySec(faked.LiveState!.LiveStats, _statScaling);
            _detailLine = $"{defTeam.Name}: {faked.Def.Name} FAKED OUT by Decoy! (+{actualFakeSec:F2}s)";
            UpdateHud();
        }
        else if (read.FunnelPlan.HasValue && read.FunnelPlan.Value.Decision.Mode != FunnelMode.Neutral)
        {
            var fd = read.FunnelPlan.Value.Decision;
            _detailLine = $"{defTeam.Name}: Block Funnel [{fd.CalloutTag}] (shift {fd.BlockShiftMeters:+0.00;-0.00}m)";
            UpdateHud();
        }
    }

    private void CheckAttackAndBlockTiming(Vector3 ballPos, Vector3 ballVel)
    {
        if (_attackerIdx < 0) return;
        var (team, agents) = GetSide(_activeSide);
        var attacker = agents[_attackerIdx];
        var tempoProfile = _tempoTuning.GetProfile(_plannedTempo);
        float horizDist = HorizontalDist(attacker.GlobalPosition, ballPos);

        // Layer 2 Advanced Movement: Time-to-Apex Attacker & Hybrid Read/Commit Blocker jump intents + DOUBLE JUMP!
        var jumpControl = _ai.EvaluateJumpTiming(
            BuildCourtSnapshot(), _attackerIdx, _plannedTempo, _wasMinusTempoWhiff,
            _attackerTimingErrorSec, _assignedBlockers, _blockerTimingErrors,
            _perceivedAttackSpot, _committedBlockX, _hasReadLiveSetBall, _decoyPlayerIdx);
        if (jumpControl.AttackerIntent.HasValue)
            ApplyAgentIntents(new[] { jumpControl.AttackerIntent.Value });
        if (jumpControl.BlockerIntents.Count > 0)
            ApplyAgentIntents(jumpControl.BlockerIntents);

        if (_wasMinusTempoWhiff)
            return;

        bool isMinus = _plannedTempo == AttackTempo.MinusTempo;
        float hitHoriz = isMinus ? tempoProfile.HitWindowHorizMeters : MathF.Max(1.15f, tempoProfile.HitWindowHorizMeters);
        float maxContactVelY = isMinus ? 3.5f : 1.2f;

        // Real Commit-to-Swing + Mid-Air WHIFF! across ALL tempos driven by actual StrikeHandWorldPos
        bool inHitWindow = false;
        if (!attacker.IsGrounded || _attackerSwingCommitted)
        {
            var swingEval = RigPoseSolver.EvaluateAirborneSwing(
                strikeHandWorldPos: attacker.StrikeHandWorldPos.ToCore(),
                ballPos: ballPos.ToCore(),
                ballVel: ballVel.ToCore(),
                attackerWorldPos: attacker.GlobalPosition.ToCore(),
                currentReachHeight: attacker.CurrentReachHeight,
                isAirborne: !attacker.IsGrounded,
                hasCommittedSwing: _attackerSwingCommitted,
                isSwingActive: attacker.IsSwingActive,
                swingFinishedWithoutHit: _attackerSwingCommitted && (attacker.HasSwingFinished || attacker.IsGrounded),
                tempoHitWindowHorizMeters: hitHoriz,
                maxContactVelY: maxContactVelY,
                config: attacker.RigConfig);

            if (swingEval.ShouldCommitSwing && !_attackerSwingCommitted)
            {
                _attackerSwingCommitted = true;
                attacker.TriggerSpikeSwing();
                TriggerDefendersSplitStep(Opposite(_activeSide));
            }

            if (swingEval.IsMidAirWhiff)
            {
                _minusSwingEvaluated = true;
                _wasMinusTempoWhiff = true;
                attacker.SetCalloutTag("WHIFF!", 1.35f);
                _debugVisuals.SpawnImpactEffect(attacker.StrikeHandWorldPos, "WHIFF!", new Color(1.0f, 0.32f, 0.20f));
                _debugVisuals.ClearFunnelOverlay();
                _statusLine = $"{team.Name}: {attacker.Def.Name} MID-AIR WHIFF! ({swingEval.Reason}, miss {swingEval.HandBallDistanceMeters:F2}m)";
                UpdateHud();
                return;
            }

            inHitWindow = swingEval.IsHandContact;
        }
        else if (ballPos.Y < 1.55f && ballPos.Y >= 0.55f && horizDist <= attacker.Profile.DiveReach * 0.78f && ballVel.Y <= 1.2f)
        {
            // Grounded low emergency free-ball save when set never reached jumping height
            inHitWindow = true;
        }

        if (inHitWindow)
        {
            if (!TryRecordTouchOrFault(_activeSide, _attackerIdx, ballPos))
                return;

            _minusSwingEvaluated = true;
            _attackerSwingCommitted = false;
            if (!attacker.IsSwingActive && ballPos.Y >= 1.55f)
                attacker.TriggerSpikeSwing();
            attacker.OnHitBall();

            // Layer 3 Action Decision: Minimax Cross/Line/Tip/Tool + kinetic takeoff momentum transfer
            HumanOffenseOverride? strikeOv = (_humanControlEnabled && _activeSide == CourtSide.TeamA) ? _humanOffenseOverride : null;
            _humanOffenseOverride = null;
            _debugVisuals.SetHumanTargetMarker(null, Colors.White);

            var strike = _ai.DecideAttackStrike(
                BuildCourtSnapshot(), _attackerIdx, _plannedTempo, _plannedQuickZone,
                _lastAttackWasBackSet, _assignedBlockers, _rng, strikeOv);
            var shot = strike.Shot;
            if (strike.IsTool)
                attacker.SetCalloutTag("TOOL!", 1.15f);

            _isServeFlight = false;
            _clippedNetOnFlight = false;
            _blockedOnFinalExchange = false;
            _lastAttackWasTip = strike.IsTip;
            _lastAttackWasDump = false;
            _decoyPlayerIdx = -1;
            _committedBlockX = null;
            _offensePlan = null;
            _debugVisuals.ClearFunnelOverlay();

            Color trail = strike.IsEmergencySave
                ? new Color(0.55f, 0.90f, 1.0f)
                : strike.IsTool
                    ? new Color(1.0f, 0.72f, 0.22f)
                    : _plannedTempo == AttackTempo.MinusTempo
                        ? new Color(1.0f, 0.88f, 0.18f)
                        : _plannedTempo == AttackTempo.Slide
                            ? new Color(0.95f, 0.35f, 1.0f)
                            : new Color(1.0f, 0.22f, 0.16f);
            _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: trail,
                flightMode: shot.FlightMode, extraDownwardAccel: shot.ExtraDownwardAccel);
            _touchCooldown = 0.20f;

            _debugVisuals.SpawnImpactEffect(ballPos, strike.HitTag, trail);
            TransitionSideToBase(_activeSide);

            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float effG = _spec.Gravity + shot.ExtraDownwardAccel;
            float aimErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), shot, targetY: _spec.BallRadius, effectiveGravity: effG);
            BeginLiveReceiveTracking(drawSimpleArc: false);

            _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {attacker.Def.Name} {strike.HitTag} ({shot.ActualVelocity.Length():F1} m/s | Err {aimErr:F2}m)";
            UpdateHud();
        }
    }

    private void TransitionSideToBase(CourtSide side)
    {
        var (team, _) = GetSide(side);
        ApplyAgentIntents(ApproachPlanner.BuildBaseTransitionIntents(team, _spec, _match.RotationOf(side)));
    }

    private void StartBlockDrill()
    {
        if (_match.Winner.HasValue)
            LoadMatchup(_preset);

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);
        _assignedBlockers.Clear();
        _blockerTimingErrors.Clear();
        _attackerTimingErrorSec = 0f;

        int wsIdx = _teamA.Roster.ToList().FindIndex(p => p.Role == Role.WingSpiker);
        if (wsIdx < 0) wsIdx = 0;

        _touches.ResetForServe(CourtSide.TeamB);
        _touches.RecordTeamTouch(CourtSide.TeamA, (wsIdx + 1) % 4);
        _touches.RecordTeamTouch(CourtSide.TeamA, (wsIdx + 2) % 4);
        _isServeFlight = false;
        _deadBallNoPlay = false;
        _clippedNetOnFlight = false;
        _blockedOnFinalExchange = false;
        _lastAttackWasTip = false;
        _lastAttackWasDump = false;
        _lastAttackWasBackSet = false;
        _wasSeamServe = false;
        _wasMinusTempoWhiff = false;
        _attackerSwingCommitted = false;
        _activeSide = CourtSide.TeamA;
        _attackerIdx = wsIdx;
        _plannedTempo = AttackTempo.ThirdHigh;

        var atkSpot = Formations.AttackSpot(_teamA, wsIdx, _spec);
        _perceivedAttackSpot = atkSpot;
        var attacker = _agentsA[wsIdx];
        attacker.TeleportTo(atkSpot.ToGodot());

        var defPositions = _agentsB.Select(a => a.GlobalPosition.ToCore()).ToList();
        var plan = BlockBrain.PlanBlocks(_teamB, defPositions, atkSpot, _spec, BlockOrder.Read, isCommitPhase: false, _blockTuning, scaling: _statScaling);
        foreach (var b in plan)
        {
            _assignedBlockers.Add(b.PlayerIndex);
            _agentsB[b.PlayerIndex].TeleportTo(b.TargetSpot.ToGodot());
        }

        var setFrom = Formations.SetterTargetZone(CourtSide.TeamA, _spec) with { Y = 2.2f };
        var contactTarget = new Vec3(atkSpot.X, JumpTiming.ComputeAttackerStrikeApexY(attacker.Profile, attacker.RigConfig), atkSpot.Z);
        var (setVel, _) = BallTrajectory.SolveForApexHeight(setFrom, contactTarget, contactTarget.Y + 1.15f, _spec.Gravity);

        _ball.Launch(setFrom.ToGodot(), setVel.ToGodot(), trailColor: Colors.White);
        _debugVisuals.DrawActualOnly(setFrom, setVel);

        _touchCooldown = 0.15f;
        _decoyPlayerIdx = -1;
        _committedBlockX = null;
        _hasReadLiveSetBall = true;
        _phase = RallyPhase.Attacking;
        _statusLine = "BLOCK DRILL — Live Set vs Double Block at the Net!";
        _detailLine = "Press [V] for Net Side camera & [S] for Slow-Mo to inspect 3D block collisions!";
        UpdateHud();
    }

    private void OnBlockHit(Vector3 worldPos, PlayerAgent blocker, Vector3 preImpactVelocity)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;

        _touches.RecordBlockTouch(blocker.Side);
        _blockedOnFinalExchange = true;
        _isServeFlight = false;
        _deadBallNoPlay = false;

        Vector3 localHit = blocker.GetBlockWallLocalHit(worldPos);
        var deflection = BlockBrain.ResolveBlockDeflection(
            localHit.ToCore(),
            preImpactVelocity.ToCore(),
            blocker.Profile.BlockStiffness,
            blocker.Side,
            _blockTuning,
            pressTiltDegrees: blocker.Profile.BlockPressTiltDeg,
            softTouchTopZoneRatio: blocker.Profile.SoftTouchTopZoneRatio,
            toolEdgeZoneRatio: blocker.Profile.ToolEdgeZoneRatio);

        var kind = deflection.Kind;
        _match.RecordBlockMorale(blocker.Side, blocker.RosterIndex);
        blocker.RefreshProfile();

        Vector3 outVel = deflection.OutgoingVelocity.ToGodot();
        float intoBlockerZ = (int)blocker.Side;
        Vector3 handCenter = blocker.BlockWallCenterWorldPos;
        float clearOffset = _blockTuning.HandBoxThicknessMeters * 0.5f + _spec.BallRadius + 0.04f;
        Vector3 releasePos = kind == BlockContactKind.Stuff
            ? worldPos
            : new Vector3(worldPos.X, worldPos.Y, handCenter.Z + intoBlockerZ * clearOffset);

        Color fxColor = kind switch
        {
            BlockContactKind.Stuff => new Color(1.0f, 0.20f, 0.16f),
            BlockContactKind.Breakthrough => new Color(1.0f, 0.48f, 0.12f),
            BlockContactKind.SoftTouch => new Color(1.0f, 0.88f, 0.18f),
            _ => Colors.White
        };
        string callout = kind switch
        {
            BlockContactKind.Stuff => "STUFF BLOCK!",
            BlockContactKind.Breakthrough => "BREAKTHROUGH!",
            BlockContactKind.SoftTouch => "ONE TOUCH!",
            _ => "BLOCK OUT!"
        };

        _ball.ApplyDeflection(releasePos, outVel, trailColor: fxColor);
        _debugVisuals.SpawnImpactEffect(worldPos, callout, fxColor);

        _activeSide = outVel.Z < 0f ? CourtSide.TeamA : CourtSide.TeamB;
        _phase = RallyPhase.IncomingBall;
        _touchCooldown = 0.15f;

        BeginLiveReceiveTracking(drawSimpleArc: true);
        _statusLine = $"BLOCK {kind.ToString().ToUpper()} by {blocker.Def.Name} ({blocker.Side}) [{outVel.Length():F1} m/s]!";
        UpdateHud();
    }

    private void OnNetCrossed(Vector3 crossPos, CourtSide enteredSide)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;

        _touches.OnBallCrossedNet(enteredSide);

        if (_deadBallNoPlay && _touches.CanSidePlayBall(enteredSide))
        {
            _deadBallNoPlay = false;
            _activeSide = enteredSide;
            _phase = RallyPhase.IncomingBall;
            BeginLiveReceiveTracking(drawSimpleArc: true);
            UpdateHud();
            return;
        }

        if ((_phase == RallyPhase.Setting || _phase == RallyPhase.Attacking) && enteredSide != _activeSide)
        {
            TransitionSideToBase(_activeSide);
            _activeSide = enteredSide;
            _phase = RallyPhase.IncomingBall;
            _debugVisuals.SpawnImpactEffect(crossPos, "OVERPASS!", new Color(1.0f, 0.78f, 0.20f));
            BeginLiveReceiveTracking(drawSimpleArc: true);
            _statusLine = $"OVERPASS onto {enteredSide} — free counter-attack!";
            UpdateHud();
        }
    }

    private void OnAntennaFault(Vector3 crossPos)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;
        _debugVisuals.SpawnImpactEffect(crossPos, "ANTENNA OUT!", new Color(1.0f, 0.20f, 0.16f));
        AwardPoint(Opposite(_touches.LastTouchSide), $"ANTENNA OUT (last touch: {_touches.LastTouchSide})", landedInBounds: false, wasFault: true, crossPos);
    }

    private void OnFloorHit(Vector3 pos, bool isIn, CourtSide landedSide)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;

        CourtSide pointWinner = MatchState.DeterminePointWinner(isIn, landedSide, _touches.LastTouchSide);
        string verdict = isIn ? $"IN on {landedSide}" : $"OUT (last touch: {_touches.LastTouchSide})";
        AwardPoint(pointWinner, verdict, landedInBounds: isIn, wasFault: false, pos);
    }

    private void AwardPoint(CourtSide pointWinner, string reason, bool landedInBounds, bool wasFault, Vector3 impactPos)
    {
        _deadBallNoPlay = false;
        _debugVisuals.ClearPerceivedSpots();
        _debugVisuals.ClearFunnelOverlay();

        var recognized = PlayRecognizer.Recognize(new RallyOutcomeContext(
            Winner: pointWinner,
            LastTouchSide: _touches.LastTouchSide,
            LandedInBounds: landedInBounds,
            WasServeOnly: _isServeFlight,
            ClippedNetOnFinalFlight: _clippedNetOnFlight,
            WasBlockedOnFinalExchange: _blockedOnFinalExchange,
            LastAttackTempo: _plannedTempo,
            LastAttackWasTip: _lastAttackWasTip,
            WasFault: wasFault,
            LastAttackWasDump: _lastAttackWasDump,
            LastAttackWasBackSet: _lastAttackWasBackSet,
            WasSeamServe: _wasSeamServe,
            WasMinusTempoWhiff: _wasMinusTempoWhiff
        ));

        _boxScore.RecordPlay(pointWinner, recognized);
        _match.RecordPoint(pointWinner);

        if (recognized.WinnerMoraleBonus > 0f)
        {
            foreach (var ps in _match.PlayersOf(pointWinner))
                ps.AddMorale(recognized.WinnerMoraleBonus * 0.5f);

            if (recognized.Kind != RecognizedPlayKind.OpponentError)
                _debugVisuals.SpawnImpactEffect(impactPos + Vector3.Up * 0.6f, recognized.Callout, new Color(1.0f, 0.88f, 0.18f));
        }
        else if (recognized.Kind == RecognizedPlayKind.WhiffError)
        {
            _debugVisuals.SpawnImpactEffect(impactPos + Vector3.Up * 0.6f, recognized.Callout, new Color(1.0f, 0.30f, 0.20f));
        }

        foreach (var a in _agentsA.Concat(_agentsB))
            a.RefreshProfile();

        if (_match.Winner.HasValue)
        {
            _phase = RallyPhase.MatchOver;
            _hud.SetRematchVisible(true);
            _statusLine = $"SET OVER — {_match.Winner.Value} WINS {_match.ScoreA}–{_match.ScoreB}!  [{recognized.Callout}]";
            _detailLine = "Click [REMATCH] or press [Space] to play again.";
            UpdateHud();
            return;
        }

        CloseHumanTacticalWindow();
        _humanOffenseOverride = null;
        _humanBlockOverride = null;
        _debugVisuals.SetHumanTargetMarker(null, Colors.White);

        _phase = RallyPhase.PointOver;
        _autoNextTimer = _statScaling.BetweenRallyTimeoutSec;
        BeginBetweenRallyWalkBack();

        _statusLine = $"POINT {pointWinner}! [{recognized.Callout}] ({reason})";
        _detailLine = "Players walking to positions... (or press [Space])";
        UpdateHud();
    }

    private void OnNetHit(Vector3 pos)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;
        _clippedNetOnFlight = true;
        _courtBuilder.TriggerNetShake(0.16f);
        _debugVisuals.SpawnImpactEffect(pos, "NET!", Colors.White);
        _detailLine = $"Ball clipped the NET at y={pos.Y:F2}m!";
        CallDeferred(nameof(ReassignAfterNetClip));
        UpdateHud();
    }

    private void ReassignAfterNetClip()
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;
        var pos = _ball.GlobalPosition;
        var vel = _ball.LinearVelocity;

        CourtSide targetSide = MathF.Abs(vel.Z) > 0.25f
            ? (vel.Z < 0f ? CourtSide.TeamA : CourtSide.TeamB)
            : _spec.SideOf(pos.ToCore());

        // FIVB rule: serving team can NEVER play their own serve bouncing back off the net,
        // and a team that already used 3 touches cannot play a net rebound back onto their own side.
        if (!_touches.CanSidePlayBall(targetSide))
        {
            _deadBallNoPlay = true;
            _activePlayerIdx = -1;
            _secondaryReceiverIdx = -1;
            _debugVisuals.ClearPerceivedSpots();
            _debugVisuals.ClearFunnelOverlay();
            _debugVisuals.DrawActualOnly(pos.ToCore(), vel.ToCore(), _spec.Gravity);
            _detailLine = _touches.IsServeInFlight
                ? $"SERVICE NET ERROR — serve rebounded back onto {targetSide}!"
                : $"NET ERROR — {targetSide} has no touches left!";
            UpdateHud();
            return;
        }

        _deadBallNoPlay = false;
        _activeSide = targetSide;
        _phase = RallyPhase.IncomingBall;
        BeginLiveReceiveTracking(drawSimpleArc: true);
        UpdateHud();
    }

    private TeamOrders OrdersOf(CourtSide side) => side == CourtSide.TeamA ? _ordersA : _ordersB;
    private static CourtSide Opposite(CourtSide side) => side == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;
    private (TeamDef Team, List<PlayerAgent> Agents) GetSide(CourtSide side) =>
        side == CourtSide.TeamA ? (_teamA, _agentsA) : (_teamB, _agentsB);

    private static float HorizontalDist(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private void CycleServeOrder()
    {
        _ordersA = _ordersA with { Serve = (ServeOrder)(((int)_ordersA.Serve + 1) % 3) };
        UpdateHud();
    }

    private void CycleSpikeOrder()
    {
        _ordersA = _ordersA with { SpikeAim = (SpikeAimOrder)(((int)_ordersA.SpikeAim + 1) % 4) };
        UpdateHud();
    }

    private void CycleBlockOrder()
    {
        _ordersA = _ordersA with { MiddleBlock = (BlockOrder)(((int)_ordersA.MiddleBlock + 1) % 3) };
        UpdateHud();
    }

    private void CycleSpeed()
    {
        _speedIndex = (_speedIndex + 1) % SpeedSteps.Length;
        Engine.TimeScale = SpeedSteps[_speedIndex];
        UpdateHud();
    }

    private void CycleCamera()
    {
        _cameraCtrl.CycleMode();
        UpdateHud();
    }

    private void ToggleHitboxes()
    {
        _showHitboxes = !_showHitboxes;
        foreach (var a in _agentsA.Concat(_agentsB))
            a.SetDebugHitboxVisible(_showHitboxes);
        UpdateHud();
    }

    private void ToggleTrajectory()
    {
        _debugVisuals.ToggleArcs();
        UpdateHud();
    }

    private CourtSnapshot BuildCourtSnapshot(CourtSide? activeOverride = null)
    {
        CourtSide actSide = activeOverride ?? _activeSide;
        CourtSide defSide = Opposite(actSide);
        var (actTeam, actAgents) = GetSide(actSide);
        var (defTeam, defAgents) = GetSide(defSide);

        var actSnaps = new List<AgentSnapshot>(actAgents.Count);
        var actLiveDefs = new List<PlayerDef>(actAgents.Count);
        for (int i = 0; i < actAgents.Count; i++)
        {
            var s = actAgents[i].ToSnapshot();
            actSnaps.Add(s);
            actLiveDefs.Add(s.LiveDef);
        }

        var defSnaps = new List<AgentSnapshot>(defAgents.Count);
        var defLiveDefs = new List<PlayerDef>(defAgents.Count);
        for (int i = 0; i < defAgents.Count; i++)
        {
            var s = defAgents[i].ToSnapshot();
            defSnaps.Add(s);
            defLiveDefs.Add(s.LiveDef);
        }

        return new CourtSnapshot(
            ActiveSide: actSide,
            BallPosition: _ball.GlobalPosition.ToCore(),
            BallVelocity: _ball.LinearVelocity.ToCore(),
            ActiveTeam: new TeamDef(actTeam.Name, actTeam.Side, actLiveDefs),
            DefendingTeam: new TeamDef(defTeam.Name, defTeam.Side, defLiveDefs),
            ActiveAgents: actSnaps,
            DefendingAgents: defSnaps,
            ActiveOrders: OrdersOf(actSide),
            DefendingOrders: OrdersOf(defSide),
            LastTouchSide: _touches.LastTouchSide,
            IsServeFlight: _isServeFlight,
            TouchCount: _touches.TouchCount);
    }

    private void ApplyAgentIntents(IReadOnlyList<AgentIntent> intents)
    {
        for (int i = 0; i < intents.Count; i++)
        {
            var intent = intents[i];
            var (team, agents) = GetSide(intent.Side);
            if (intent.PlayerIndex < 0 || intent.PlayerIndex >= agents.Count)
                continue;

            var agent = agents[intent.PlayerIndex];
            bool didDoubleJump = agent.ApplyIntent(intent);
            if (didDoubleJump)
            {
                _debugVisuals.SpawnDoubleJumpBurst(agent.GlobalPosition);
                _detailLine = $"{team.Name}: {agent.Def.Name} DOUBLE JUMP! (Reflex Recovery)";
            }
        }
    }

    private void ToggleAiSight()
    {
        _showAiSight = _debugVisuals.ToggleAiSight();
        foreach (var a in _agentsA.Concat(_agentsB))
            a.SetAiSightVisible(_showAiSight);
        UpdateHud();
    }

    private void ToggleTracePanel()
    {
        _showTracePanel = !_showTracePanel;
        UpdateHud();
    }

    private void ToggleHumanControl()
    {
        _humanControlEnabled = !_humanControlEnabled;
        if (!_humanControlEnabled)
        {
            CloseHumanTacticalWindow();
            _humanServeOverride = null;
            _humanOffenseOverride = null;
            _humanBlockOverride = null;
            _debugVisuals.SetHumanTargetMarker(null, Colors.White);
        }
        else if (_phase == RallyPhase.Ready && _match.ServingSide == CourtSide.TeamA)
        {
            OpenHumanTacticalWindow(HumanTacticalWindow.ServeTarget);
        }
        UpdateHud();
    }

    private void OpenHumanTacticalWindow(HumanTacticalWindow window)
    {
        _humanWindow = window;
        if (window is HumanTacticalWindow.SetCall or HumanTacticalWindow.BlockCall)
        {
            _humanWindowRealTimer = _statScaling.TacticalCallWindowRealSec;
            Engine.TimeScale = _statScaling.TacticalSlowMoScale;
        }
        UpdateHud();
    }

    private void CloseHumanTacticalWindow()
    {
        bool wasSlow = _humanWindow is HumanTacticalWindow.SetCall or HumanTacticalWindow.BlockCall;
        _humanWindow = HumanTacticalWindow.None;
        _humanWindowRealTimer = 0f;
        if (wasSlow)
            Engine.TimeScale = SpeedSteps[_speedIndex];
        _hud?.SetHumanControlState(_humanControlEnabled, "");
    }

    private void ConfirmHumanTacticalWindow()
    {
        if (_humanWindow == HumanTacticalWindow.ServeTarget)
            StartServe();
        else if (_humanWindow is HumanTacticalWindow.SetCall or HumanTacticalWindow.BlockCall)
            CloseHumanTacticalWindow();
    }

    private Vector3? RaycastCourtPlane(Vector2 screenPos)
    {
        var cam = GetViewport()?.GetCamera3D();
        if (cam == null) return null;
        Vector3 origin = cam.ProjectRayOrigin(screenPos);
        Vector3 dir = cam.ProjectRayNormal(screenPos);
        if (MathF.Abs(dir.Y) < 1e-4f) return null;
        float t = -origin.Y / dir.Y;
        if (t <= 0f) return null;
        return origin + dir * t;
    }

    /// <summary>
    /// Picks a character directly from a 3D mouse ray by testing closest distance from the camera ray
    /// to each agent's vertical body segment (feet to head) — works accurately from any camera angle.
    /// </summary>
    private int PickAgentByScreenClick(Vector2 screenPos, List<PlayerAgent> agents, bool frontRowOnly = false)
    {
        var cam = GetViewport()?.GetCamera3D();
        if (cam == null) return -1;
        Vector3 rayO = cam.ProjectRayOrigin(screenPos);
        Vector3 rayD = cam.ProjectRayNormal(screenPos).Normalized();

        int bestIdx = -1;
        float bestDist = 0.65f; // generous 3D capsule radius around torso/head/legs

        for (int i = 0; i < agents.Count; i++)
        {
            if (frontRowOnly && !agents[i].IsFrontRow)
                continue;

            Vector3 p = agents[i].GlobalPosition;
            float h = agents[i].Def.EffectiveBody.HeightMeters;

            // Sample 3 vertical anchor points along the player's body (feet/knees, torso, head)
            for (int k = 0; k < 3; k++)
            {
                float y = p.Y + h * (0.20f + 0.35f * k);
                Vector3 sample = new(p.X, y, p.Z);
                Vector3 toSample = sample - rayO;
                float proj = toSample.Dot(rayD);
                if (proj <= 0f) continue;
                float perpDist = (sample - (rayO + rayD * proj)).Length();
                if (perpDist < bestDist)
                {
                    bestDist = perpDist;
                    bestIdx = i;
                }
            }
        }
        return bestIdx;
    }

    private List<int> GetTeamASpikerOptions()
    {
        var list = new List<int>(_agentsA.Count);
        for (int i = 0; i < _agentsA.Count; i++)
        {
            if (i != _setterIdx)
                list.Add(i);
        }
        return list;
    }

    private void HandleHumanCourtClick(Vector2 screenPos)
    {
        if (_humanWindow == HumanTacticalWindow.SetCall)
        {
            // 1. Direct 3D click on any Team A character (spiker = set to them, setter = Setter Dump!)
            int clickedA = PickAgentByScreenClick(screenPos, _agentsA);
            if (clickedA >= 0)
            {
                var cur = _humanOffenseOverride ?? new HumanOffenseOverride();
                if (clickedA == _setterIdx)
                {
                    _humanOffenseOverride = cur with { PreferredAttackerIndex = null, ForceSetterDump = true };
                    _agentsA[clickedA].SetCalloutTag("★ DUMP!", 1.2f);
                }
                else
                {
                    _humanOffenseOverride = cur with { PreferredAttackerIndex = clickedA, ForceSetterDump = false };
                    _agentsA[clickedA].SetCalloutTag("★ SET ME!", 1.2f);
                }
                UpdateHud();
                return;
            }

            // 2. Otherwise click on Team B's court floor to set exact spike landing spot
            var hit = RaycastCourtPlane(screenPos);
            if (hit.HasValue && hit.Value.Z > 0f)
            {
                var clamped = HumanTacticalOverride.ClampToOpponentCourt(hit.Value.ToCore(), CourtSide.TeamA, _spec);
                var cur = _humanOffenseOverride ?? new HumanOffenseOverride();
                _humanOffenseOverride = cur with { PreferredSpikeSpotXZ = clamped };
                _debugVisuals.SetHumanTargetMarker(clamped.ToGodot(), new Color(1.0f, 0.85f, 0.22f, 0.95f));
                UpdateHud();
            }
            return;
        }

        if (_humanWindow == HumanTacticalWindow.BlockCall)
        {
            // Direct 3D click on any front-row Team B attacker to commit block onto them
            int clickedOpp = PickAgentByScreenClick(screenPos, _agentsB, frontRowOnly: true);
            if (clickedOpp >= 0)
            {
                _humanBlockOverride = new HumanBlockOverride(BlockOrder.Commit, clickedOpp);
                _agentsB[clickedOpp].SetCalloutTag("★ TARGET!", 1.2f);
                UpdatePreSetCommitSight();
                UpdateHud();
            }
            return;
        }

        if (_humanWindow == HumanTacticalWindow.ServeTarget)
        {
            var hit = RaycastCourtPlane(screenPos);
            if (hit.HasValue && hit.Value.Z > 0f)
            {
                var clamped = HumanTacticalOverride.ClampToOpponentCourt(hit.Value.ToCore(), CourtSide.TeamA, _spec);
                bool? jumpPref = _humanServeOverride?.ForceJumpServe;
                _humanServeOverride = new HumanServeOverride(clamped, jumpPref);
                _debugVisuals.SetHumanTargetMarker(clamped.ToGodot(), new Color(0.24f, 1.0f, 0.52f, 0.95f));
                UpdateHud();
            }
        }
    }

    private bool HandleHumanWindowKey(Key keycode)
    {
        if (_humanWindow == HumanTacticalWindow.ServeTarget)
        {
            if (keycode == Key.J)
            {
                bool nextJump = !(_humanServeOverride?.ForceJumpServe ?? true);
                var spot = _humanServeOverride?.TargetSpotXZ ?? new Vec3(0f, _spec.BallRadius, _spec.HalfLength * 0.65f);
                _humanServeOverride = new HumanServeOverride(spot, nextJump);
                UpdateHud();
                return true;
            }
            return false;
        }

        if (_humanWindow == HumanTacticalWindow.SetCall)
        {
            var opts = GetTeamASpikerOptions();
            if (keycode == Key.Space) { CloseHumanTacticalWindow(); return true; }
            if (keycode == Key.Key1 && opts.Count > 0)
            {
                _humanOffenseOverride = (_humanOffenseOverride ?? new HumanOffenseOverride()) with { PreferredAttackerIndex = opts[0], ForceSetterDump = false };
                _agentsA[opts[0]].SetCalloutTag("SET ME!", 0.9f);
                UpdateHud();
                return true;
            }
            if (keycode == Key.Key2 && opts.Count > 1)
            {
                _humanOffenseOverride = (_humanOffenseOverride ?? new HumanOffenseOverride()) with { PreferredAttackerIndex = opts[1], ForceSetterDump = false };
                _agentsA[opts[1]].SetCalloutTag("SET ME!", 0.9f);
                UpdateHud();
                return true;
            }
            if (keycode == Key.Key3 && opts.Count > 2)
            {
                _humanOffenseOverride = (_humanOffenseOverride ?? new HumanOffenseOverride()) with { PreferredAttackerIndex = opts[2], ForceSetterDump = false };
                _agentsA[opts[2]].SetCalloutTag("SET ME!", 0.9f);
                UpdateHud();
                return true;
            }
            if (keycode == Key.Key4)
            {
                _humanOffenseOverride = (_humanOffenseOverride ?? new HumanOffenseOverride()) with { PreferredAttackerIndex = null, ForceSetterDump = true };
                UpdateHud();
                return true;
            }
        }
        else if (_humanWindow == HumanTacticalWindow.BlockCall)
        {
            if (keycode == Key.Space) { CloseHumanTacticalWindow(); return true; }
            if (keycode == Key.Key1)
            {
                _humanBlockOverride = new HumanBlockOverride(BlockOrder.Read);
                UpdatePreSetCommitSight();
                UpdateHud();
                return true;
            }
            if (keycode == Key.Key2)
            {
                int mbIdx = _agentsB.FindIndex(a => a.IsFrontRow && a.Def.Role == Role.MiddleBlocker);
                _humanBlockOverride = new HumanBlockOverride(BlockOrder.Commit, mbIdx >= 0 ? mbIdx : null);
                UpdatePreSetCommitSight();
                UpdateHud();
                return true;
            }
            if (keycode == Key.Key3)
            {
                int wsIdx = _agentsB.FindIndex(a => a.IsFrontRow && a.Def.Role == Role.WingSpiker);
                _humanBlockOverride = new HumanBlockOverride(BlockOrder.Commit, wsIdx >= 0 ? wsIdx : null);
                UpdatePreSetCommitSight();
                UpdateHud();
                return true;
            }
        }

        return false;
    }

    private string BuildHumanTacticalPrompt()
    {
        if (!_humanControlEnabled) return "";
        if (_humanWindow == HumanTacticalWindow.ServeTarget)
        {
            string style = _humanServeOverride?.ForceJumpServe.HasValue == true
                ? (_humanServeOverride.Value.ForceJumpServe.Value ? "JUMP" : "FLOAT")
                : "AUTO";
            string aim = _humanServeOverride.HasValue
                ? $"({ _humanServeOverride.Value.TargetSpotXZ.X:0.0}, { _humanServeOverride.Value.TargetSpotXZ.Z:0.0})"
                : "Click Opp Court";
            return $"SERVE AIM [{aim}] | Style [J]: {style} | [Space] SERVE";
        }
        if (_humanWindow == HumanTacticalWindow.SetCall)
        {
            var opts = GetTeamASpikerOptions();
            var parts = new List<string>(4);
            for (int i = 0; i < opts.Count && i < 3; i++)
            {
                string mark = _humanOffenseOverride?.PreferredAttackerIndex == opts[i] ? "*" : "";
                parts.Add($"[{i + 1}]{mark}{_agentsA[opts[i]].Def.Name}");
            }
            string dumpMark = _humanOffenseOverride?.ForceSetterDump == true ? "*" : "";
            parts.Add($"[4]{dumpMark}DUMP");
            string spikeMark = _humanOffenseOverride?.PreferredSpikeSpotXZ.HasValue == true ? "Target SET" : "Click Opp Court=Spike";
            return $"SET CALL ({_humanWindowRealTimer:0.0}s): {string.Join("  ", parts)} | {spikeMark} | [Space] Go";
        }
        if (_humanWindow == HumanTacticalWindow.BlockCall)
        {
            string cur = _humanBlockOverride.HasValue ? _humanBlockOverride.Value.Order.ToString().ToUpper() : "AUTO";
            return $"BLOCK CALL ({_humanWindowRealTimer:0.0}s) [{cur}]: [1] Read  [2] Commit MB  [3] Commit Wing  | Click Opp=Commit | [Space] Go";
        }
        return "";
    }

    private void UpdateHud()
    {
        string? compactTrace = _ai?.LastTrace?.ToCompactLine();
        string? fullTrace = _showTracePanel ? _ai?.FormatRecentTracesReport(4) : null;
        _hud.Refresh(
            _teamA, _teamB, _match, _teamAComp, _ordersA,
            SpeedSteps[_speedIndex], _cameraCtrl.Mode, _statusLine, _detailLine,
            _boxScore.FormatHudLine(),
            aiSightOn: _showAiSight,
            compactTraceLine: compactTrace,
            fullTraceReport: fullTrace,
            tracePanelOn: _showTracePanel);
        _hud.SetHumanControlState(_humanControlEnabled, BuildHumanTacticalPrompt());
    }
}
