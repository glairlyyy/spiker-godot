using Godot;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// Clean match orchestration controller connecting Spiker.Core rules/AI to Godot 3D physics,
/// delegating camera to MatchCameraController, visuals to MatchDebugVisuals, and UI to MatchHud.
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
    private readonly RallyTouchTracker _touches = new();
    private readonly Random _rng = new();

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
    private CourtSide _activeSide = CourtSide.TeamB;
    private RallyPhase _phase = RallyPhase.Ready;

    private int _activePlayerIdx = -1;
    private int _secondaryReceiverIdx = -1;
    private int _passerIdx = -1;
    private int _setterIdx = -1;
    private int _attackerIdx = -1;
    private int _decoyPlayerIdx = -1;
    private float? _committedBlockX;
    private readonly List<int> _assignedBlockers = new();
    private AttackTempo _plannedTempo = AttackTempo.ThirdHigh;
    private bool _isServeFlight;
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
    private int _speedIndex;
    private static readonly float[] SpeedSteps = { 1.0f, 0.5f, 0.25f };

    private string _statusLine = "Press [Space] or click SERVE to start";
    private string _detailLine = "";

    public override void _Ready()
    {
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
        _hud.RematchRequested += () => LoadMatchup(_preset);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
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
            case Key.S: CycleSpeed(); break;
            case Key.V: CycleCamera(); break;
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

        _match = new MatchState(_teamA, _teamB, CourtSide.TeamA, _rules, _staminaTuning);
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
            agent.Initialize(team.Roster[i], team.Side, i, basePos[i].ToGodot(), color, _spec.Gravity, _blockTuning, states[i], _staminaTuning);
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
        _activePlayerIdx = -1;
        _secondaryReceiverIdx = -1;
        _decoyPlayerIdx = -1;
        _committedBlockX = null;
        _hasReadLiveSetBall = false;
        _mineAnnounced = false;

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
        _detailLine = "Cyan = Intended | Red = Actual | Green Ring = AI Live Sight [G] | [V] Camera";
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
            agents[i].RefreshProfile();
        }
    }

    private void StartServe()
    {
        if (_match.Winner.HasValue) return;

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);
        _assignedBlockers.Clear();
        _decoyPlayerIdx = -1;
        _committedBlockX = null;
        _hasReadLiveSetBall = false;

        var servingSide = _match.ServingSide;
        var (servingTeam, servingAgents) = GetSide(servingSide);
        var orders = OrdersOf(servingSide);

        int serverIdx = _match.CurrentServerIndex(servingSide);
        var serverAgent = servingAgents[serverIdx];

        var serveSpot = Formations.ServeSpot(servingSide, _spec);
        serverAgent.TeleportTo(serveSpot.ToGodot());
        serverAgent.OnHitBall();

        var liveDef = serverAgent.Def with { Stats = serverAgent.LiveState!.LiveStats };
        bool isJumpServe = orders.Serve == ServeOrder.Jump
            || (orders.Serve == ServeOrder.Auto && liveDef.Stats.Strength >= MatchTuning.Default.JumpServeMinStrength);

        if (isJumpServe)
            serverAgent.TriggerJump(asBlock: false);

        float contactY = isJumpServe ? serverAgent.Profile.MaxReachHeight - 0.15f : serverAgent.Profile.StandingReach;
        var from = new Vec3(serveSpot.X, contactY, serveSpot.Z - (int)servingSide * 0.2f);
        var shot = RallyBrain.ComputeServe(liveDef, servingSide, _spec, _rng, orders: orders, fromPos: from);

        Color serveTrail = shot.FlightMode == BallFlightMode.Topspin
            ? new Color(1.0f, 0.55f, 0.18f)
            : new Color(0.65f, 0.92f, 1.0f);
        _ball.Launch(from.ToGodot(), shot.ActualVelocity.ToGodot(), trailColor: serveTrail,
            flightMode: shot.FlightMode, extraDownwardAccel: shot.ExtraDownwardAccel);
        _touchCooldown = 0.25f;

        TransitionSideToBase(servingSide);

        _touches.ResetForServe(servingSide);
        _isServeFlight = true;
        _clippedNetOnFlight = false;
        _blockedOnFinalExchange = false;
        _lastAttackWasTip = false;

        _activeSide = Opposite(servingSide);
        _phase = RallyPhase.IncomingBall;
        float effG = _spec.Gravity + shot.ExtraDownwardAccel;
        float aimErr = _debugVisuals.DrawShotComparison(from, shot, targetY: _spec.BallRadius, effectiveGravity: effG);
        BeginLiveReceiveTracking(drawSimpleArc: false);

        _statusLine = $"{servingTeam.Name}: {liveDef.Name} SERVES [{shot.FlightMode}] ({shot.ActualVelocity.Length():F1} m/s | Err {aimErr:F2}m)";
        UpdateHud();
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (_touchCooldown > 0f)
            _touchCooldown -= dt;

        if (_phase == RallyPhase.PointOver)
        {
            _autoNextTimer -= dt;
            if (_autoNextTimer <= 0f)
                StartServe();
            return;
        }

        if (_phase == RallyPhase.Ready || _phase == RallyPhase.MatchOver)
            return;

        var ballPos = _ball.GlobalPosition;
        var ballVel = _ball.LinearVelocity;

        // Live real-input AI perception runs continuously regardless of touch cooldown
        if (_phase == RallyPhase.IncomingBall)
            UpdateLiveReceivePerception(dt, ballPos, ballVel);
        else if (_phase == RallyPhase.Setting)
            UpdatePreSetCommitSight();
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
        float maxWit = 0f;
        for (int i = 0; i < agents.Count; i++)
        {
            float w = agents[i].LiveState?.LiveStats.Wit ?? team.Roster[i].Stats.Wit;
            if (w > maxWit) maxWit = w;
        }
        _perceptionTimer = PlayerPerception.SampleInterval(maxWit, _perceptionCfg);

        Vec3 corePos = ballPos.ToCore();
        Vec3 coreVel = ballVel.ToCore();
        float targetY = ballPos.Y > 1.15f ? 1.05f : _spec.BallRadius;

        var positions = new List<Vec3>(agents.Count);
        var recoveries = new List<float>(agents.Count);
        var perceivedSpots = new List<Vec3?>(agents.Count);

        for (int i = 0; i < agents.Count; i++)
        {
            positions.Add(agents[i].GlobalPosition.ToCore());
            recoveries.Add(agents[i].RecoveryRemainingSec);
            float wit = agents[i].LiveState?.LiveStats.Wit ?? team.Roster[i].Stats.Wit;
            // Real input: sample ONLY live (pos, vel) under standard gravity (Magnus dip & Float wobble are hidden!)
            var est = PlayerPerception.EstimateBallLanding(corePos, coreVel, targetY, _spec.Gravity, wit, _rng, _perceptionCfg);
            perceivedSpots.Add(est?.EstimatedSpot);
        }

        var coord = PlayerPerception.ResolveReceiverCoordination(team, positions, perceivedSpots, recoveries, _perceptionCfg);
        if (coord.PrimaryIndex < 0)
            return;

        int pIdx = coord.PrimaryIndex;
        Vec3 primarySpot = perceivedSpots[pIdx] ?? perceivedSpots.First(s => s.HasValue)!.Value;
        float primaryWit = agents[pIdx].LiveState?.LiveStats.Wit ?? team.Roster[pIdx].Stats.Wit;

        // Perceived OUT judgment (can be fooled early by heavy Topspin dip, then corrected on later ticks!)
        if (_touches.LastTouchSide != _activeSide)
        {
            var floorEst = PlayerPerception.EstimateBallLanding(corePos, coreVel, _spec.BallRadius, _spec.Gravity, primaryWit, _rng, _perceptionCfg);
            if (floorEst.HasValue && RallyBrain.ShouldLeaveOutBall(floorEst.Value.EstimatedSpot, _spec, primaryWit))
            {
                _activePlayerIdx = -1;
                _secondaryReceiverIdx = -1;
                agents[pIdx].SetCalloutTag("OUT?", 0.35f);
                _debugVisuals.UpdatePerceivedSpots(floorEst.Value.EstimatedSpot, null);
                _detailLine = $"{team.Name}: {team.Roster[pIdx].Name} reads OUT — holding off!";
                return;
            }
        }

        int prevPrimary = _activePlayerIdx;
        int prevSecondary = _secondaryReceiverIdx;
        bool isFirstPick = prevPrimary < 0;

        _activePlayerIdx = pIdx;
        agents[pIdx].SetMoveTarget(primarySpot.ToGodot(), applyReactionDelay: isFirstPick);

        // If a previous secondary chaser was released by a "MINE!" call, drift them back toward base
        if (prevSecondary >= 0 && prevSecondary != coord.SecondaryIndex && prevSecondary != pIdx)
        {
            var basePos = Formations.GetBasePositions(team, _spec, _match.RotationOf(_activeSide));
            agents[prevSecondary].SetMoveTarget(basePos[prevSecondary].ToGodot(), applyReactionDelay: false);
            agents[prevSecondary].ClearCalloutTag();
        }

        _secondaryReceiverIdx = coord.SecondaryIndex;
        if (coord.IsSeamContested && coord.SecondaryIndex >= 0)
        {
            int sIdx = coord.SecondaryIndex;
            Vec3 secSpot = perceivedSpots[sIdx] ?? primarySpot;
            agents[sIdx].SetMoveTarget(secSpot.ToGodot(), applyReactionDelay: isFirstPick);
            agents[pIdx].SetCalloutTag("SEAM?", 0.45f);
            agents[sIdx].SetCalloutTag("SEAM?", 0.45f);
            _debugVisuals.UpdatePerceivedSpots(primarySpot, secSpot);
            _detailLine = $"{team.Name}: SEAM confusion between {team.Roster[pIdx].Name} & {team.Roster[sIdx].Name}!";
        }
        else
        {
            if (!_mineAnnounced || prevPrimary != pIdx)
            {
                _mineAnnounced = true;
                agents[pIdx].SetCalloutTag("MINE!", 0.85f);
            }
            _debugVisuals.UpdatePerceivedSpots(primarySpot, null);
            _detailLine = $"{team.Name}: {team.Roster[pIdx].Name} calls MINE! (live sight)";
        }
    }

    private bool TryRecordTouchOrFault(CourtSide side, int playerIndex, Vector3 pos)
    {
        var outcome = _touches.RecordTeamTouch(side, playerIndex);
        if (outcome == TouchOutcome.Valid)
            return true;

        string faultText = outcome == TouchOutcome.FourHitsFault ? "4 HITS FAULT!" : "DOUBLE CONTACT!";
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
        int[] candidates = _secondaryReceiverIdx >= 0
            ? new[] { _activePlayerIdx, _secondaryReceiverIdx }
            : new[] { _activePlayerIdx };

        foreach (int idx in candidates)
        {
            if (idx < 0 || idx >= agents.Count) continue;
            float d = HorizontalDist(agents[idx].GlobalPosition, ballPos);
            if (d <= agents[idx].Profile.DiveReach * 0.72f && d < contactDist)
            {
                contactDist = d;
                contactIdx = idx;
            }
        }

        if (contactIdx < 0)
            return;

        if (!TryRecordTouchOrFault(_activeSide, contactIdx, ballPos))
            return;

        _debugVisuals.ClearPerceivedSpots();

        // Credit a defensive Dig whenever digging an attack or block rebound
        if (!_isServeFlight)
            _boxScore.RecordDig(_activeSide);

        _isServeFlight = false;
        _clippedNetOnFlight = false;
        _blockedOnFinalExchange = false;
        _lastAttackWasTip = false;

        var receiver = agents[contactIdx];
        if (contactDist > 0.75f)
            receiver.TriggerDiveRecovery();

        receiver.OnHitBall();
        _passerIdx = contactIdx;
        _activePlayerIdx = contactIdx;
        _secondaryReceiverIdx = -1;

        var livePasser = receiver.Def with { Stats = receiver.LiveState!.LiveStats };
        var shot = RallyBrain.ComputePass(livePasser, ballPos.ToCore(), _activeSide, _spec, _rng);
        _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: Colors.White);
        _touchCooldown = 0.22f;

        var passPred = BallTrajectory.PredictLanding(ballPos.ToCore(), shot.ActualVelocity, targetY: 2.0f, gravity: _spec.Gravity);
        var setSpot = passPred?.Position ?? Formations.SetterTargetZone(_activeSide, _spec);
        bool inSystem = RallyBrain.IsInSystem(setSpot, _activeSide, _spec);

        var positions = agents.Select(a => a.GlobalPosition.ToCore()).ToList();
        Func<int, bool> isFront = idx => _match.IsFrontRow(_activeSide, idx);
        _setterIdx = RallyBrain.PickSetter(team, positions, _passerIdx, _spec, isFrontRow: isFront);
        agents[_setterIdx].SetMoveTarget(setSpot.ToGodot(), applyReactionDelay: true);

        (_attackerIdx, _plannedTempo) = RallyBrain.PickAttackerAndTempo(team, _setterIdx, inSystem, _rng, isFrontRow: isFront);
        bool atkIsFront = _match.IsFrontRow(_activeSide, _attackerIdx);
        var atkSpot = Formations.AttackSpot(team, _attackerIdx, _spec, isFrontRow: atkIsFront);
        agents[_attackerIdx].SetMoveTarget(atkSpot.ToGodot(), applyReactionDelay: false);

        // Real MB Decoy approach: if a non-selected Front-Row MB is available, send them on a real fake middle run!
        _decoyPlayerIdx = -1;
        _committedBlockX = null;
        _hasReadLiveSetBall = false;
        if (inSystem && _rng.NextDouble() < _perceptionCfg.DecoyApproachChance)
        {
            for (int i = 0; i < team.Roster.Count; i++)
            {
                if (i == _setterIdx || i == _attackerIdx) continue;
                if (team.Roster[i].Role == Role.MiddleBlocker && isFront(i))
                {
                    _decoyPlayerIdx = i;
                    var decoySpot = Formations.AttackSpot(team, i, _spec, isFrontRow: true);
                    agents[i].SetMoveTarget(decoySpot.ToGodot(), applyReactionDelay: false);
                    agents[i].SetCalloutTag("DECOY!", 1.35f);
                    break;
                }
            }
        }

        UpdatePreSetCommitSight();

        float aimErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), shot, targetY: 2.0f);

        _phase = RallyPhase.Setting;
        string decoyNote = _decoyPlayerIdx >= 0 ? $" | {team.Roster[_decoyPlayerIdx].Name} DECOY" : "";
        _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {receiver.Def.Name} PASS ({(inSystem ? "IN-SYSTEM" : "OUT-OF-SYSTEM")} | Err {aimErr:F2}m)";
        _detailLine = $"Setter: {team.Roster[_setterIdx].Name} → {team.Roster[_attackerIdx].Name} ({_plannedTempo}){decoyNote}";
        UpdateHud();
    }

    private void CheckSetContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_setterIdx < 0) return;
        if (ballVel.Y > 2.0f || ballPos.Y > 2.65f || ballPos.Y < 0.75f) return;

        var (team, agents) = GetSide(_activeSide);
        var setter = agents[_setterIdx];
        if (HorizontalDist(setter.GlobalPosition, ballPos) > setter.Profile.DiveReach * 0.85f)
            return;

        if (!TryRecordTouchOrFault(_activeSide, _setterIdx, ballPos))
            return;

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

            _decoyPlayerIdx = -1;
            _committedBlockX = null;
            TransitionSideToBase(_activeSide);
            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float err = _debugVisuals.DrawShotComparison(ballPos.ToCore(), freeShot, targetY: _spec.BallRadius);
            BeginLiveReceiveTracking(drawSimpleArc: false);
            _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {setter.Def.Name} EMERGENCY FREE BALL (Err {err:F2}m)";
            UpdateHud();
            return;
        }

        var attacker = agents[_attackerIdx];
        var liveAttacker = attacker.Def with { Stats = attacker.LiveState!.LiveStats };

        bool atkIsFront = _match.IsFrontRow(_activeSide, _attackerIdx);
        var atkSpot = Formations.AttackSpot(team, _attackerIdx, _spec, isFrontRow: atkIsFront);
        var (shot, contactTarget, _) = RallyBrain.ComputeSet(
            liveSetter, liveAttacker, ballPos.ToCore(), atkSpot, _plannedTempo, _spec, _rng);

        _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: Colors.White);
        _touchCooldown = 0.22f;

        var pred = BallTrajectory.PredictLanding(ballPos.ToCore(), shot.ActualVelocity, targetY: contactTarget.Y - 0.1f, gravity: _spec.Gravity);
        var intercept = pred?.Position ?? contactTarget;
        attacker.SetMoveTarget(intercept.ToGodot(), applyReactionDelay: false);

        // Decoy MB jumps briefly as a real visual fake if active, then joins coverage
        if (_decoyPlayerIdx >= 0 && _decoyPlayerIdx < agents.Count && agents[_decoyPlayerIdx].IsGrounded)
            agents[_decoyPlayerIdx].TriggerJump(asBlock: false);

        var coverage = BlockBrain.PlanCoverage(team, _attackerIdx, intercept, _spec, _blockTuning);
        foreach (var (idx, covPos) in coverage)
        {
            if (idx != _decoyPlayerIdx)
                agents[idx].SetMoveTarget(covPos.ToGodot(), applyReactionDelay: false);
        }

        // Blockers do NOT receive the setter's secret intercept — they will read live ball velocity after release!
        _hasReadLiveSetBall = false;
        _setReadTimer = 0.05f;

        float aimErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), shot, targetY: contactTarget.Y - 0.1f);

        _phase = RallyPhase.Attacking;
        _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {setter.Def.Name} SETS {_plannedTempo} → {attacker.Def.Name} (Err {aimErr:F2}m)";
        UpdateHud();
    }

    private void UpdatePreSetCommitSight()
    {
        CourtSide defSide = Opposite(_activeSide);
        var (defTeam, defAgents) = GetSide(defSide);
        var (_, atkAgents) = GetSide(_activeSide);

        var approachingOpp = new List<Vec3>();
        if (_attackerIdx >= 0 && _match.IsFrontRow(_activeSide, _attackerIdx))
            approachingOpp.Add(atkAgents[_attackerIdx].GlobalPosition.ToCore());
        if (_decoyPlayerIdx >= 0 && _match.IsFrontRow(_activeSide, _decoyPlayerIdx))
            approachingOpp.Add(atkAgents[_decoyPlayerIdx].GlobalPosition.ToCore());

        var defPositions = defAgents.Select(a => a.GlobalPosition.ToCore()).ToList();
        var mbOrder = OrdersOf(defSide).MiddleBlock;
        var sight = PlayerPerception.EvaluateBlockerSight(
            defTeam, defPositions,
            observedBallPos: null, observedBallVel: null,
            approachingOppFrontPositions: approachingOpp,
            court: _spec, mbOrder: mbOrder,
            ballReleasedBySetter: false, committedX: null,
            blockTuning: _blockTuning, perceptionConfig: _perceptionCfg,
            isFrontRow: idx => _match.IsFrontRow(defSide, idx));

        _assignedBlockers.Clear();
        foreach (var b in sight.Assignments)
        {
            _assignedBlockers.Add(b.PlayerIndex);
            defAgents[b.PlayerIndex].SetMoveTarget(b.TargetSpot.ToGodot(), b.ApplyReactionDelay, b.ExtraReactionDelaySec);
        }

        if (sight.Assignments.Count > 0)
            _committedBlockX = sight.PerceivedAttackX;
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
        var defPositions = defAgents.Select(a => a.GlobalPosition.ToCore()).ToList();
        var mbOrder = OrdersOf(defSide).MiddleBlock;

        var sight = PlayerPerception.EvaluateBlockerSight(
            defTeam, defPositions,
            observedBallPos: ballPos.ToCore(),
            observedBallVel: ballVel.ToCore(),
            approachingOppFrontPositions: Array.Empty<Vec3>(),
            court: _spec, mbOrder: mbOrder,
            ballReleasedBySetter: true,
            committedX: _committedBlockX,
            blockTuning: _blockTuning, perceptionConfig: _perceptionCfg,
            isFrontRow: idx => _match.IsFrontRow(defSide, idx));

        _assignedBlockers.Clear();
        foreach (var b in sight.Assignments)
        {
            _assignedBlockers.Add(b.PlayerIndex);
            defAgents[b.PlayerIndex].SetMoveTarget(b.TargetSpot.ToGodot(), b.ApplyReactionDelay, b.ExtraReactionDelaySec);
        }

        if (sight.WasFakedOut && sight.FakedBlockerIndex >= 0)
        {
            var faked = defAgents[sight.FakedBlockerIndex];
            faked.SetCalloutTag("FAKED!", 1.05f);
            _detailLine = $"{defTeam.Name}: {faked.Def.Name} FAKED OUT by Decoy! (+{_blockTuning.CommitFakePenaltySec:F2}s)";
            UpdateHud();
        }
    }

    private void CheckAttackAndBlockTiming(Vector3 ballPos, Vector3 ballVel)
    {
        if (_attackerIdx < 0) return;
        var (team, agents) = GetSide(_activeSide);
        var attacker = agents[_attackerIdx];
        float horizDist = HorizontalDist(attacker.GlobalPosition, ballPos);

        if (attacker.IsGrounded && horizDist < 1.45f && ballPos.Y > 2.15f && ballVel.Y < 2.8f)
        {
            float broadJump = _plannedTempo == AttackTempo.BackRowPipe ? 2.4f : 0f;
            attacker.TriggerJump(asBlock: false, forwardImpulse: broadJump);
        }

        // Pure Blocker AI: blockers cannot jump until their Wit reaction / Commit fake-out timer finishes!
        var (_, defAgents) = GetSide(Opposite(_activeSide));
        if (ballPos.Y > 2.15f && ballVel.Y < 2.8f)
        {
            foreach (int bIdx in _assignedBlockers)
            {
                var blocker = defAgents[bIdx];
                if (blocker.IsGrounded && !blocker.IsReacting && MathF.Abs(blocker.GlobalPosition.X - ballPos.X) < 1.85f)
                    blocker.TriggerJump(asBlock: true);
            }
        }

        if (horizDist <= 1.15f && ballPos.Y <= attacker.CurrentReachHeight + 0.18f && ballPos.Y >= 1.0f && ballVel.Y <= 1.2f)
        {
            if (!TryRecordTouchOrFault(_activeSide, _attackerIdx, ballPos))
                return;

            attacker.OnHitBall();
            var liveAttacker = attacker.Def with { Stats = attacker.LiveState!.LiveStats };
            var orders = OrdersOf(_activeSide);

            // Feed live defending blocker positions so high-Wit attackers read the open lane!
            var blockerPosList = _assignedBlockers.Select(i => defAgents[i].GlobalPosition.ToCore()).ToList();

            bool emergencySave = ballPos.Y < 1.55f;
            var shot = emergencySave
                ? RallyBrain.ComputeFreeBall(liveAttacker, ballPos.ToCore(), _activeSide, _spec, _rng)
                : RallyBrain.ComputeSpike(liveAttacker, ballPos.ToCore(), _activeSide, _spec, _rng, orders: orders, blockerPositions: blockerPosList);

            _isServeFlight = false;
            _clippedNetOnFlight = false;
            _blockedOnFinalExchange = false;
            _lastAttackWasTip = !emergencySave && shot.FlightMode == BallFlightMode.Standard && shot.ActualVelocity.Length() < 11.5f;
            _decoyPlayerIdx = -1;
            _committedBlockX = null;

            Color trail = emergencySave ? new Color(0.55f, 0.90f, 1.0f) : new Color(1.0f, 0.22f, 0.16f);
            _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: trail,
                flightMode: shot.FlightMode, extraDownwardAccel: shot.ExtraDownwardAccel);
            _touchCooldown = 0.20f;

            string hitTag = emergencySave
                ? "FREE BALL!"
                : _lastAttackWasTip
                    ? "TIP!"
                    : (_plannedTempo == AttackTempo.BackRowPipe ? "PIPE SPIKE!" : "SPIKE!");
            _debugVisuals.SpawnImpactEffect(ballPos, hitTag, trail);

            TransitionSideToBase(_activeSide);

            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float effG = _spec.Gravity + shot.ExtraDownwardAccel;
            float aimErr = _debugVisuals.DrawShotComparison(ballPos.ToCore(), shot, targetY: _spec.BallRadius, effectiveGravity: effG);
            BeginLiveReceiveTracking(drawSimpleArc: false);

            _statusLine = $"{team.Name}: [T{_touches.TouchCount}] {attacker.Def.Name} {hitTag} ({shot.ActualVelocity.Length():F1} m/s | Err {aimErr:F2}m)";
            UpdateHud();
        }
    }

    private void TransitionSideToBase(CourtSide side)
    {
        var (team, agents) = GetSide(side);
        var basePos = Formations.GetBasePositions(team, _spec, _match.RotationOf(side));
        for (int i = 0; i < agents.Count; i++)
            agents[i].SetMoveTarget(basePos[i].ToGodot(), applyReactionDelay: false);
    }

    private void StartBlockDrill()
    {
        if (_match.Winner.HasValue)
            LoadMatchup(_preset);

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);
        _assignedBlockers.Clear();

        int wsIdx = _teamA.Roster.ToList().FindIndex(p => p.Role == Role.WingSpiker);
        if (wsIdx < 0) wsIdx = 0;

        _touches.ResetForServe(CourtSide.TeamB);
        _touches.RecordTeamTouch(CourtSide.TeamA, (wsIdx + 1) % 4);
        _touches.RecordTeamTouch(CourtSide.TeamA, (wsIdx + 2) % 4);
        _isServeFlight = false;
        _clippedNetOnFlight = false;
        _blockedOnFinalExchange = false;
        _lastAttackWasTip = false;
        _activeSide = CourtSide.TeamA;
        _attackerIdx = wsIdx;
        _plannedTempo = AttackTempo.ThirdHigh;

        var atkSpot = Formations.AttackSpot(_teamA, wsIdx, _spec);
        var attacker = _agentsA[wsIdx];
        attacker.TeleportTo(atkSpot.ToGodot());

        var defPositions = _agentsB.Select(a => a.GlobalPosition.ToCore()).ToList();
        var plan = BlockBrain.PlanBlocks(_teamB, defPositions, atkSpot, _spec, BlockOrder.Read, isCommitPhase: false, _blockTuning);
        foreach (var b in plan)
        {
            _assignedBlockers.Add(b.PlayerIndex);
            _agentsB[b.PlayerIndex].TeleportTo(b.TargetSpot.ToGodot());
        }

        var setFrom = Formations.SetterTargetZone(CourtSide.TeamA, _spec) with { Y = 2.2f };
        var contactTarget = new Vec3(atkSpot.X, attacker.Profile.MaxReachHeight - _spec.BallRadius, atkSpot.Z);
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

        Vector3 localHit = blocker.BlockHandsBody.ToLocal(worldPos);
        var deflection = BlockBrain.ResolveBlockDeflection(
            localHit.ToCore(),
            preImpactVelocity.ToCore(),
            blocker.Profile.BlockStiffness,
            blocker.Side,
            _blockTuning);

        var kind = deflection.Kind;
        _match.RecordBlockMorale(blocker.Side, blocker.RosterIndex);
        blocker.RefreshProfile();

        Vector3 outVel = deflection.OutgoingVelocity.ToGodot();
        float intoBlockerZ = (int)blocker.Side;
        Vector3 handCenter = blocker.BlockHandsBody.GlobalPosition;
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
        _debugVisuals.ClearPerceivedSpots();

        var recognized = PlayRecognizer.Recognize(new RallyOutcomeContext(
            Winner: pointWinner,
            LastTouchSide: _touches.LastTouchSide,
            LandedInBounds: landedInBounds,
            WasServeOnly: _isServeFlight,
            ClippedNetOnFinalFlight: _clippedNetOnFlight,
            WasBlockedOnFinalExchange: _blockedOnFinalExchange,
            LastAttackTempo: _plannedTempo,
            LastAttackWasTip: _lastAttackWasTip,
            WasFault: wasFault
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

        _phase = RallyPhase.PointOver;
        _autoNextTimer = 1.8f;

        _statusLine = $"POINT {pointWinner}! [{recognized.Callout}] ({reason})";
        _detailLine = "Next serve in 1.8s... (or press [Space])";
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

    private void ToggleAiSight()
    {
        _showAiSight = _debugVisuals.ToggleAiSight();
        foreach (var a in _agentsA.Concat(_agentsB))
            a.SetAiSightVisible(_showAiSight);
        UpdateHud();
    }

    private void UpdateHud()
    {
        _hud.Refresh(
            _teamA, _teamB, _match, _teamAComp, _ordersA,
            SpeedSteps[_speedIndex], _cameraCtrl.Mode, _statusLine, _detailLine,
            _boxScore.FormatHudLine(),
            aiSightOn: _showAiSight);
    }
}
