using Godot;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// M4 complete Phase 1 Match Physics POC:
/// - Full set scoring (MatchState, default 15 pts win-by-2) + live Stamina &amp; Morale bars
/// - Real 3D Serve -> Receive -> Set -> Spike + 3D Block Hand Hitboxes + Block Coverage
/// - VoiceBox-styled clickable Tactical Role Orders HUD for Team A (Serve / Spike Aim / MB Block / Speed / Debug)
/// </summary>
public partial class MatchPocController : Node3D
{
    private enum MatchupPreset { MedVsMed, HighVsHigh, MedVsHigh }
    private enum RallyPhase { Ready, IncomingBall, Setting, Attacking, PointOver, MatchOver }

    private readonly CourtSpec _spec = CourtSpec.Default4v4;
    private readonly BlockTuning _blockTuning = BlockTuning.Default;
    private readonly MatchRulesConfig _rules = MatchRulesConfig.Default;
    private readonly StaminaTuning _staminaTuning = StaminaTuning.Default;
    private readonly Random _rng = new();

    private CourtBuilder _courtBuilder = null!;
    private VolleyballBody _ball = null!;
    private MeshInstance3D _trajectoryLine = null!;
    private MeshInstance3D _intendedLine = null!;
    private MeshInstance3D _errorDeltaLine = null!;
    private MeshInstance3D _landingMarker = null!;
    private MeshInstance3D _intendedMarker = null!;
    private Label _hudLabel = null!;
    private Button _serveOrderBtn = null!;
    private Button _spikeOrderBtn = null!;
    private Button _blockOrderBtn = null!;
    private Button _speedBtn = null!;
    private Button _rematchBtn = null!;
    private Node3D _agentsRoot = null!;

    private TeamDef _teamA = null!;
    private TeamDef _teamB = null!;
    private MatchState _match = null!;
    private TeamOrders _ordersA = TeamOrders.Default;
    private readonly TeamOrders _ordersB = TeamOrders.Default;

    private readonly List<PlayerAgent> _agentsA = new();
    private readonly List<PlayerAgent> _agentsB = new();

    private MatchupPreset _preset = MatchupPreset.MedVsHigh;
    private TeamComp _teamAComp = TeamComp.Balanced;
    private CourtSide _activeSide = CourtSide.TeamB;
    private CourtSide _lastTouchSide = CourtSide.TeamA;
    private RallyPhase _phase = RallyPhase.Ready;

    private int _activePlayerIdx = -1;
    private int _passerIdx = -1;
    private int _setterIdx = -1;
    private int _attackerIdx = -1;
    private readonly List<int> _assignedBlockers = new();
    private AttackTempo _plannedTempo = AttackTempo.ThirdHigh;
    private float _touchCooldown;
    private float _autoNextTimer;
    private bool _showTrajectory = true;
    private bool _showHitboxes = true;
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

        _agentsRoot = new Node3D { Name = "Players" };
        AddChild(_agentsRoot);

        BuildDebugVisuals();
        BuildVoiceBoxHud();
        LoadMatchup(_preset);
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
            case Key.S: CycleSpeed(); break;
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
        _rematchBtn.Visible = false;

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

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);

        // Place the serving player physically behind the endline holding the ball
        var servingSide = _match.ServingSide;
        var (_, servingAgents) = GetSide(servingSide);
        int serverIdx = _match.CurrentServerIndex(servingSide);
        var serveSpot = Formations.ServeSpot(servingSide, _spec);
        servingAgents[serverIdx].TeleportTo(serveSpot.ToGodot());

        var ballHoldPos = new Vector3(serveSpot.X, 1.35f, serveSpot.Z - (int)servingSide * 0.25f);
        _ball.ParkAt(ballHoldPos);
        _landingMarker.Visible = false;
        _intendedMarker.Visible = false;
        _trajectoryLine.Mesh = null;
        _intendedLine.Mesh = null;
        _errorDeltaLine.Mesh = null;

        _statusLine = $"SET TO {_rules.PointsToWin} (WIN BY {_rules.MinLead}) — {_match.ServingSide} to serve";
        _detailLine = "Cyan = Intended Aim | Red = Actual Path | Yellow = Aim Error";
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

        var servingSide = _match.ServingSide;
        var (servingTeam, servingAgents) = GetSide(servingSide);
        var orders = OrdersOf(servingSide);

        int serverIdx = _match.CurrentServerIndex(servingSide);
        var serverAgent = servingAgents[serverIdx];

        // Stand server strictly behind the endline and launch ball directly from their contact hand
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

        _ball.Launch(from.ToGodot(), shot.ActualVelocity.ToGodot(), trailColor: Colors.White);
        _touchCooldown = 0.25f;

        // Server immediately sprints onto the court into their defensive Base slot after serving!
        TransitionSideToBase(servingSide);

        _lastTouchSide = servingSide;
        _activeSide = Opposite(servingSide);
        _phase = RallyPhase.IncomingBall;
        float aimErr = DrawShotComparison(from, shot, targetY: _spec.BallRadius);
        AssignReceiver(from, shot.ActualVelocity);

        _statusLine = $"{servingTeam.Name}: {liveDef.Name} SERVES [{orders.Serve}] ({shot.ActualVelocity.Length():F1} m/s | Aim Error: {aimErr:F2}m)";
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

        if (_phase == RallyPhase.Ready || _phase == RallyPhase.MatchOver || _touchCooldown > 0f)
            return;

        var ballPos = _ball.GlobalPosition;
        var ballVel = _ball.LinearVelocity;

        switch (_phase)
        {
            case RallyPhase.IncomingBall: CheckReceiveContact(ballPos, ballVel); break;
            case RallyPhase.Setting: CheckSetContact(ballPos, ballVel); break;
            case RallyPhase.Attacking: CheckAttackAndBlockTiming(ballPos, ballVel); break;
        }
    }

    private void AssignReceiver(Vec3 startPos, Vec3 startVel, bool drawSimpleArc = false)
    {
        if (drawSimpleArc)
            DrawActualOnly(startPos, startVel);

        var pred = BallTrajectory.PredictLanding(startPos, startVel, targetY: 1.05f, gravity: _spec.Gravity);
        if (!pred.HasValue) return;

        var landPos = pred.Value.Position;
        var (team, agents) = GetSide(_activeSide);
        var positions = agents.Select(a => a.GlobalPosition.ToCore()).ToList();
        var recoveries = agents.Select(a => a.RecoveryRemainingSec).ToList();
        int candidateIdx = RallyBrain.PickReceiver(team, positions, landPos, recoveryRemainingSec: recoveries);

        // If the ball came from the opponent and is clearly predicted OUT, let it drop (Wit-based judgment!)
        if (_lastTouchSide != _activeSide)
        {
            var floorPred = BallTrajectory.PredictLanding(startPos, startVel, targetY: _spec.BallRadius, gravity: _spec.Gravity);
            if (floorPred.HasValue && RallyBrain.ShouldLeaveOutBall(floorPred.Value.Position, _spec, team.Roster[candidateIdx].Stats.Wit))
            {
                _activePlayerIdx = -1;
                _detailLine = $"{team.Name}: {team.Roster[candidateIdx].Name} calls OUT — leaving the ball!";
                return;
            }
        }

        _activePlayerIdx = candidateIdx;
        agents[_activePlayerIdx].SetMoveTarget(landPos.ToGodot(), applyReactionDelay: true);
        _detailLine = $"{team.Name}: {team.Roster[_activePlayerIdx].Name} chasing receive (ETA {pred.Value.Time:F2}s)";
    }

    private void CheckReceiveContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_activePlayerIdx < 0) return;
        if (_spec.SideOf(ballPos.ToCore()) != _activeSide) return;
        if (ballVel.Y > 1.5f || ballPos.Y > 1.85f || ballPos.Y < 0.25f) return;

        var (team, agents) = GetSide(_activeSide);
        var receiver = agents[_activePlayerIdx];
        float horizDist = HorizontalDist(receiver.GlobalPosition, ballPos);
        if (horizDist > receiver.Profile.DiveReach * 0.72f)
            return;

        if (horizDist > 0.75f)
            receiver.TriggerDiveRecovery();

        receiver.OnHitBall();
        _lastTouchSide = _activeSide;
        _passerIdx = _activePlayerIdx;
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

        AssignDefendingBlocks(Opposite(_activeSide), atkSpot, isCommitPhase: true);

        float aimErr = DrawShotComparison(ballPos.ToCore(), shot, targetY: 2.0f);

        _phase = RallyPhase.Setting;
        _statusLine = $"{team.Name}: {receiver.Def.Name} PASS ({(inSystem ? "IN-SYSTEM" : "OUT-OF-SYSTEM")} | Err {aimErr:F2}m)";
        _detailLine = $"Setter: {team.Roster[_setterIdx].Name} → {team.Roster[_attackerIdx].Name} ({_plannedTempo})";
        UpdateHud();
    }

    private void CheckSetContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_setterIdx < 0) return;
        if (ballVel.Y > 2.0f || ballPos.Y > 2.65f || ballPos.Y < 0.9f) return;

        var (team, agents) = GetSide(_activeSide);
        var setter = agents[_setterIdx];
        if (HorizontalDist(setter.GlobalPosition, ballPos) > setter.Profile.DiveReach * 0.85f)
            return;

        setter.OnHitBall();
        _lastTouchSide = _activeSide;
        var attacker = agents[_attackerIdx];
        var liveSetter = setter.Def with { Stats = setter.LiveState!.LiveStats };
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

        var coverage = BlockBrain.PlanCoverage(team, _attackerIdx, intercept, _spec, _blockTuning);
        foreach (var (idx, covPos) in coverage)
            agents[idx].SetMoveTarget(covPos.ToGodot(), applyReactionDelay: false);

        AssignDefendingBlocks(Opposite(_activeSide), intercept, isCommitPhase: false);

        float aimErr = DrawShotComparison(ballPos.ToCore(), shot, targetY: contactTarget.Y - 0.1f);

        _phase = RallyPhase.Attacking;
        _statusLine = $"{team.Name}: {setter.Def.Name} SETS {_plannedTempo} → {attacker.Def.Name} (Err {aimErr:F2}m)";
        UpdateHud();
    }

    private void AssignDefendingBlocks(CourtSide defendingSide, Vec3 attackSpot, bool isCommitPhase)
    {
        var (defTeam, defAgents) = GetSide(defendingSide);
        var defPositions = defAgents.Select(a => a.GlobalPosition.ToCore()).ToList();
        var mbOrder = OrdersOf(defendingSide).MiddleBlock;
        var plan = BlockBrain.PlanBlocks(
            defTeam, defPositions, attackSpot, _spec, mbOrder, isCommitPhase, _blockTuning,
            isFrontRow: idx => _match.IsFrontRow(defendingSide, idx));

        _assignedBlockers.Clear();
        foreach (var b in plan)
        {
            _assignedBlockers.Add(b.PlayerIndex);
            defAgents[b.PlayerIndex].SetMoveTarget(b.TargetSpot.ToGodot(), b.ApplyReactionDelay);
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

        var (_, defAgents) = GetSide(Opposite(_activeSide));
        if (ballPos.Y > 2.15f && ballVel.Y < 2.8f)
        {
            foreach (int bIdx in _assignedBlockers)
            {
                var blocker = defAgents[bIdx];
                if (blocker.IsGrounded && MathF.Abs(blocker.GlobalPosition.X - ballPos.X) < 1.85f)
                    blocker.TriggerJump(asBlock: true);
            }
        }

        if (horizDist <= 1.15f && ballPos.Y <= attacker.CurrentReachHeight + 0.18f && ballPos.Y >= 1.4f && ballVel.Y <= 1.2f)
        {
            attacker.OnHitBall();
            _lastTouchSide = _activeSide;
            var liveAttacker = attacker.Def with { Stats = attacker.LiveState!.LiveStats };
            var orders = OrdersOf(_activeSide);
            var shot = RallyBrain.ComputeSpike(liveAttacker, ballPos.ToCore(), _activeSide, _spec, _rng, orders: orders);
            _ball.Launch(ballPos, shot.ActualVelocity.ToGodot(), trailColor: new Color(1.0f, 0.22f, 0.16f));
            _touchCooldown = 0.20f;

            string hitTag = _plannedTempo == AttackTempo.BackRowPipe ? "PIPE SPIKE!" : "SPIKE!";
            SpawnImpactEffect(ballPos, hitTag, new Color(1.0f, 0.28f, 0.20f));

            // Attacking team fans back out to 4-corner defensive Base while the ball crosses the net
            TransitionSideToBase(_activeSide);

            _activeSide = Opposite(_activeSide);
            _phase = RallyPhase.IncomingBall;
            float aimErr = DrawShotComparison(ballPos.ToCore(), shot, targetY: _spec.BallRadius);
            AssignReceiver(ballPos.ToCore(), shot.ActualVelocity);

            _statusLine = $"{team.Name}: {attacker.Def.Name} {hitTag} [{orders.SpikeAim}] ({shot.ActualVelocity.Length():F1} m/s | Err {aimErr:F2}m)";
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

        // Pick Team A's primary WingSpiker dynamically by Role
        int wsIdx = _teamA.Roster.ToList().FindIndex(p => p.Role == Role.WingSpiker);
        if (wsIdx < 0) wsIdx = 0;

        _lastTouchSide = CourtSide.TeamA;
        _activeSide = CourtSide.TeamA;
        _attackerIdx = wsIdx;
        _plannedTempo = AttackTempo.ThirdHigh;

        var atkSpot = Formations.AttackSpot(_teamA, wsIdx, _spec);
        var attacker = _agentsA[wsIdx];
        attacker.TeleportTo(atkSpot.ToGodot());

        // Position Team B's blockers right at the net facing the attacker for an immediate 3D block clash
        var defPositions = _agentsB.Select(a => a.GlobalPosition.ToCore()).ToList();
        var plan = BlockBrain.PlanBlocks(_teamB, defPositions, atkSpot, _spec, BlockOrder.Read, isCommitPhase: false, _blockTuning);
        foreach (var b in plan)
        {
            _assignedBlockers.Add(b.PlayerIndex);
            _agentsB[b.PlayerIndex].TeleportTo(b.TargetSpot.ToGodot());
        }

        // Launch a clean set directly into the attacker's jump contact window
        var setFrom = Formations.SetterTargetZone(CourtSide.TeamA, _spec) with { Y = 2.2f };
        var contactTarget = new Vec3(atkSpot.X, attacker.Profile.MaxReachHeight - _spec.BallRadius, atkSpot.Z);
        var (setVel, _) = BallTrajectory.SolveForApexHeight(setFrom, contactTarget, contactTarget.Y + 1.15f, _spec.Gravity);

        _ball.Launch(setFrom.ToGodot(), setVel.ToGodot(), trailColor: Colors.White);
        DrawActualOnly(setFrom, setVel);
        _landingMarker.GlobalPosition = new Vector3(contactTarget.X, 0.02f, contactTarget.Z);
        _landingMarker.Visible = _showTrajectory;

        _touchCooldown = 0.15f;
        _phase = RallyPhase.Attacking;
        _statusLine = "BLOCK DRILL — Live Set vs Double Block at the Net!";
        _detailLine = "Press [S] for Slow-Mo (0.5x / 0.25x) to inspect the 3D hand hitbox collision!";
        UpdateHud();
    }

    private void OnBlockHit(Vector3 worldPos, PlayerAgent blocker)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;

        // Blocker is now the last touch (crucial for FIVB Block-Out / Tool scoring!)
        _lastTouchSide = blocker.Side;

        Vector3 localHit = blocker.BlockHandsBody.ToLocal(worldPos);
        var kind = BlockBrain.ClassifyBlockContact(localHit.ToCore(), _blockTuning);
        _match.RecordBlockMorale(blocker.Side, blocker.RosterIndex);
        blocker.RefreshProfile();

        if (kind == BlockContactKind.SoftTouch)
        {
            var v = _ball.LinearVelocity;
            _ball.LinearVelocity = new Vector3(v.X * 0.45f, MathF.Max(v.Y, 5.2f), v.Z * 0.45f);
        }

        Color fxColor = kind switch
        {
            BlockContactKind.Stuff => new Color(1.0f, 0.20f, 0.16f),
            BlockContactKind.SoftTouch => new Color(1.0f, 0.88f, 0.18f),
            _ => Colors.White
        };
        string callout = kind switch
        {
            BlockContactKind.Stuff => "STUFF BLOCK!",
            BlockContactKind.SoftTouch => "ONE TOUCH!",
            _ => "BLOCK OUT!"
        };
        SpawnImpactEffect(worldPos, callout, fxColor);

        var vel = _ball.LinearVelocity;
        _activeSide = vel.Z < 0f ? CourtSide.TeamA : CourtSide.TeamB;
        _phase = RallyPhase.IncomingBall;
        _touchCooldown = 0.15f;

        AssignReceiver(worldPos.ToCore(), vel.ToCore(), drawSimpleArc: true);
        _statusLine = $"BLOCK {kind.ToString().ToUpper()} by {blocker.Def.Name} ({blocker.Side})!";
        UpdateHud();
    }

    private void SpawnImpactEffect(Vector3 worldPos, string text, Color color)
    {
        var fxRoot = new Node3D { GlobalPosition = worldPos };
        AddChild(fxRoot);

        var ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.22f, OuterRadius = 0.30f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = color,
                EmissionEnabled = true,
                Emission = color
            }
        };
        fxRoot.AddChild(ring);

        var lbl = new Label3D
        {
            Text = text,
            Position = new Vector3(0f, 0.45f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 56,
            OutlineSize = 10,
            Modulate = color
        };
        fxRoot.AddChild(lbl);

        var tween = CreateTween().SetParallel(true);
        tween.TweenProperty(ring, "scale", new Vector3(2.8f, 2.8f, 2.8f), 0.35f);
        tween.TweenProperty(lbl, "position:y", 1.25f, 0.95f);
        tween.TweenProperty(lbl, "modulate:a", 0f, 0.95f);
        tween.Chain().TweenCallback(Callable.From(() => fxRoot.QueueFree()));
    }

    private void OnFloorHit(Vector3 pos, bool isIn, CourtSide landedSide)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;

        CourtSide pointWinner = MatchState.DeterminePointWinner(isIn, landedSide, _lastTouchSide);
        _match.RecordPoint(pointWinner);

        foreach (var a in _agentsA.Concat(_agentsB))
            a.RefreshProfile();

        if (_match.Winner.HasValue)
        {
            _phase = RallyPhase.MatchOver;
            _rematchBtn.Visible = true;
            _statusLine = $"SET OVER — {_match.Winner.Value} WINS {_match.ScoreA}–{_match.ScoreB}!";
            _detailLine = "Click [REMATCH] or press [Space] to play again.";
            UpdateHud();
            return;
        }

        _phase = RallyPhase.PointOver;
        _autoNextTimer = 1.8f;

        string verdict = isIn ? $"IN on {landedSide}" : $"OUT (last touch: {_lastTouchSide})";
        _statusLine = $"POINT {pointWinner}! ({verdict})";
        _detailLine = "Next serve in 1.8s... (or press [Space])";
        UpdateHud();
    }

    private void OnNetHit(Vector3 pos)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;
        _courtBuilder.TriggerNetShake(0.16f);
        SpawnImpactEffect(pos, "NET!", Colors.White);
        _detailLine = $"Ball clipped the NET at y={pos.Y:F2}m!";
        // Defer 1 tick so Jolt finishes applying the rebound velocity before we re-assign the nearest defender
        CallDeferred(nameof(ReassignAfterNetClip));
        UpdateHud();
    }

    private void ReassignAfterNetClip()
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver || _phase == RallyPhase.MatchOver) return;
        var pos = _ball.GlobalPosition;
        var vel = _ball.LinearVelocity;

        // Re-target whichever side the deflected ball is actually falling onto
        CourtSide targetSide = MathF.Abs(vel.Z) > 0.25f
            ? (vel.Z < 0f ? CourtSide.TeamA : CourtSide.TeamB)
            : _spec.SideOf(pos.ToCore());

        _activeSide = targetSide;
        _phase = RallyPhase.IncomingBall;
        AssignReceiver(pos.ToCore(), vel.ToCore(), drawSimpleArc: true);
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
        var next = (ServeOrder)(((int)_ordersA.Serve + 1) % 3);
        _ordersA = _ordersA with { Serve = next };
        UpdateHud();
    }

    private void CycleSpikeOrder()
    {
        var next = (SpikeAimOrder)(((int)_ordersA.SpikeAim + 1) % 4);
        _ordersA = _ordersA with { SpikeAim = next };
        UpdateHud();
    }

    private void CycleBlockOrder()
    {
        var next = (BlockOrder)(((int)_ordersA.MiddleBlock + 1) % 3);
        _ordersA = _ordersA with { MiddleBlock = next };
        UpdateHud();
    }

    private void CycleSpeed()
    {
        _speedIndex = (_speedIndex + 1) % SpeedSteps.Length;
        Engine.TimeScale = SpeedSteps[_speedIndex];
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
        _showTrajectory = !_showTrajectory;
        _trajectoryLine.Visible = _showTrajectory;
        _intendedLine.Visible = _showTrajectory;
        _errorDeltaLine.Visible = _showTrajectory;
        _landingMarker.Visible = _showTrajectory && _phase != RallyPhase.Ready;
        _intendedMarker.Visible = _showTrajectory && _phase != RallyPhase.Ready;
        UpdateHud();
    }

    private void BuildDebugVisuals()
    {
        // Actual ball path (crisp red)
        _trajectoryLine = new MeshInstance3D
        {
            Name = "TrajectoryLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.28f, 0.18f)
            }
        };
        AddChild(_trajectoryLine);

        // Intended aim path (faint cyan)
        _intendedLine = new MeshInstance3D
        {
            Name = "IntendedLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.35f, 0.85f, 1.0f, 0.45f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            }
        };
        AddChild(_intendedLine);

        // Floor error connector from Intended -> Actual (bright yellow)
        _errorDeltaLine = new MeshInstance3D
        {
            Name = "ErrorDeltaLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.90f, 0.15f)
            }
        };
        AddChild(_errorDeltaLine);

        // Actual landing ring (red)
        _landingMarker = new MeshInstance3D
        {
            Name = "LandingMarker",
            Mesh = new CylinderMesh { TopRadius = 0.26f, BottomRadius = 0.26f, Height = 0.02f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.25f, 0.18f, 0.85f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_landingMarker);

        // Intended aim ring (faint cyan)
        _intendedMarker = new MeshInstance3D
        {
            Name = "IntendedMarker",
            Mesh = new CylinderMesh { TopRadius = 0.32f, BottomRadius = 0.32f, Height = 0.015f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.35f, 0.85f, 1.0f, 0.55f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_intendedMarker);
    }

    private float DrawShotComparison(Vec3 from, ShotResult shot, float targetY)
    {
        _trajectoryLine.Mesh = BuildArcMesh(from, shot.ActualVelocity);
        _intendedLine.Mesh = BuildArcMesh(from, shot.IdealVelocity);
        _trajectoryLine.Visible = _showTrajectory;
        _intendedLine.Visible = _showTrajectory;

        var intendedPred = BallTrajectory.PredictLanding(from, shot.IdealVelocity, targetY, _spec.Gravity);
        var actualPred = BallTrajectory.PredictLanding(from, shot.ActualVelocity, targetY, _spec.Gravity);

        Vec3 intendedSpot = intendedPred?.Position ?? shot.AimPoint;
        Vec3 actualSpot = actualPred?.Position ?? shot.AimPoint;

        _intendedMarker.GlobalPosition = new Vector3(intendedSpot.X, 0.018f, intendedSpot.Z);
        _landingMarker.GlobalPosition = new Vector3(actualSpot.X, 0.024f, actualSpot.Z);
        _intendedMarker.Visible = _showTrajectory;
        _landingMarker.Visible = _showTrajectory;

        // Draw yellow connector line on floor from Intended -> Actual
        var errMesh = new ImmediateMesh();
        errMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        errMesh.SurfaceAddVertex(new Vector3(intendedSpot.X, 0.04f, intendedSpot.Z));
        errMesh.SurfaceAddVertex(new Vector3(actualSpot.X, 0.04f, actualSpot.Z));
        errMesh.SurfaceEnd();
        _errorDeltaLine.Mesh = errMesh;
        _errorDeltaLine.Visible = _showTrajectory;

        float dx = actualSpot.X - intendedSpot.X;
        float dz = actualSpot.Z - intendedSpot.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private void DrawActualOnly(Vec3 from, Vec3 actualVel)
    {
        _trajectoryLine.Mesh = BuildArcMesh(from, actualVel);
        _intendedLine.Mesh = null;
        _errorDeltaLine.Mesh = null;
        _intendedMarker.Visible = false;
        _trajectoryLine.Visible = _showTrajectory;

        var pred = BallTrajectory.PredictLanding(from, actualVel, _spec.BallRadius, _spec.Gravity);
        if (pred.HasValue)
        {
            _landingMarker.GlobalPosition = new Vector3(pred.Value.Position.X, 0.024f, pred.Value.Position.Z);
            _landingMarker.Visible = _showTrajectory;
        }
    }

    private ImmediateMesh BuildArcMesh(Vec3 from, Vec3 vel)
    {
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        for (int i = 0; i <= 45; i++)
        {
            var p = BallTrajectory.PredictPosition(from, vel, i * 0.04f, _spec.Gravity);
            if (p.Y < 0f && i > 0) break;
            mesh.SurfaceAddVertex(p.ToGodot());
        }
        mesh.SurfaceEnd();
        return mesh;
    }

    private void BuildVoiceBoxHud()
    {
        var canvas = new CanvasLayer { Name = "HudLayer" };

        // Top-left VoiceBox scoreboard + status
        var topPanel = MakeVoiceBoxPanel(new Vector2(16, 16), 760);
        _hudLabel = new Label();
        _hudLabel.AddThemeColorOverride("font_color", Colors.White);
        topPanel.AddChild(_hudLabel);
        canvas.AddChild(topPanel);

        // Bottom-left VoiceBox Tactical Role Orders Bar (clickable!)
        var barPanel = MakeVoiceBoxPanel(new Vector2(16, 646), 0);
        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 8);

        var serveNowBtn = MakeVoiceBoxButton("SERVE [Space]", accent: true);
        serveNowBtn.Pressed += () => { if (_phase == RallyPhase.MatchOver) LoadMatchup(_preset); else StartServe(); };
        hbox.AddChild(serveNowBtn);

        var blockDrillBtn = MakeVoiceBoxButton("BLOCK DRILL [4]");
        blockDrillBtn.Pressed += StartBlockDrill;
        hbox.AddChild(blockDrillBtn);

        _serveOrderBtn = MakeVoiceBoxButton("Serve: Auto");
        _serveOrderBtn.Pressed += CycleServeOrder;
        hbox.AddChild(_serveOrderBtn);

        _spikeOrderBtn = MakeVoiceBoxButton("Spike: Auto");
        _spikeOrderBtn.Pressed += CycleSpikeOrder;
        hbox.AddChild(_spikeOrderBtn);

        _blockOrderBtn = MakeVoiceBoxButton("MB Block: Read");
        _blockOrderBtn.Pressed += CycleBlockOrder;
        hbox.AddChild(_blockOrderBtn);

        _speedBtn = MakeVoiceBoxButton("Speed: 1.0x");
        _speedBtn.Pressed += CycleSpeed;
        hbox.AddChild(_speedBtn);

        var hitboxBtn = MakeVoiceBoxButton("Hitbox [H]");
        hitboxBtn.Pressed += ToggleHitboxes;
        hbox.AddChild(hitboxBtn);

        var arcBtn = MakeVoiceBoxButton("Arc [T]");
        arcBtn.Pressed += ToggleTrajectory;
        hbox.AddChild(arcBtn);

        _rematchBtn = MakeVoiceBoxButton("REMATCH", accent: true);
        _rematchBtn.Visible = false;
        _rematchBtn.Pressed += () => LoadMatchup(_preset);
        hbox.AddChild(_rematchBtn);

        barPanel.AddChild(hbox);
        canvas.AddChild(barPanel);
        AddChild(canvas);
    }

    private static PanelContainer MakeVoiceBoxPanel(Vector2 pos, float minWidth)
    {
        var panel = new PanelContainer
        {
            Position = pos,
            CustomMinimumSize = new Vector2(minWidth, 0)
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.05f, 0.06f, 0.92f),
            BorderColor = Colors.White,
            BorderWidthBottom = 2,
            BorderWidthTop = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 8,
            ContentMarginBottom = 8
        });
        return panel;
    }

    private static Button MakeVoiceBoxButton(string text, bool accent = false)
    {
        var btn = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        var bg = accent ? new Color(0.86f, 0.16f, 0.14f) : new Color(0.10f, 0.10f, 0.12f);
        var hover = accent ? new Color(0.95f, 0.24f, 0.20f) : new Color(0.20f, 0.20f, 0.24f);

        btn.AddThemeStyleboxOverride("normal", MakeBtnBox(bg, Colors.White));
        btn.AddThemeStyleboxOverride("hover", MakeBtnBox(hover, Colors.White));
        btn.AddThemeStyleboxOverride("pressed", MakeBtnBox(Colors.White, Colors.Black));
        btn.AddThemeColorOverride("font_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", Colors.Black);
        return btn;
    }

    private static StyleBoxFlat MakeBtnBox(Color bg, Color border) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthBottom = 2,
        BorderWidthTop = 2,
        BorderWidthLeft = 2,
        BorderWidthRight = 2,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 6,
        ContentMarginBottom = 6
    };

    private void UpdateHud()
    {
        _serveOrderBtn.Text = $"Serve: {_ordersA.Serve}";
        _spikeOrderBtn.Text = $"Spike: {_ordersA.SpikeAim}";
        _blockOrderBtn.Text = $"MB Block: {_ordersA.MiddleBlock}";
        _speedBtn.Text = $"Speed: {SpeedSteps[_speedIndex]:0.##}x";

        _hudLabel.Text =
            $"KILL LINE — PHASE 1 COMPLETE   [1] Med/Med  [2] High/High  [3] Med/High  [C] Flex ({_teamAComp})\n" +
            $"{_teamA.Name} (ROT {_match.RotationA + 1}/4)   {_match.ScoreA}  —  {_match.ScoreB}   {_teamB.Name} (ROT {_match.RotationB + 1}/4)\n" +
            $"{_statusLine}\n" +
            $"{_detailLine}";
    }
}
