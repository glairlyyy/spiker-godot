using Godot;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// M2 live 4v4 physical rally controller:
/// Spawns Team A &amp; Team B (Medium vs Medium, High vs High, or Medium vs High) with 3-Core + 1-Flex rosters,
/// runs real-time Serve -> Receive -> Set -> Spike rallies using Spiker.Core's RallyBrain + Error Cone,
/// and lets players physically succeed or miss based on their 5 Body Stats.
/// </summary>
public partial class MatchPocController : Node3D
{
    private enum MatchupPreset { MedVsMed, HighVsHigh, MedVsHigh }
    private enum RallyPhase { Ready, Serving, IncomingBall, Setting, Attacking, PointOver }

    private readonly CourtSpec _spec = CourtSpec.Default4v4;
    private readonly Random _rng = new();

    private VolleyballBody _ball = null!;
    private MeshInstance3D _trajectoryLine = null!;
    private MeshInstance3D _landingMarker = null!;
    private Label _hudLabel = null!;
    private Node3D _agentsRoot = null!;

    private TeamDef _teamA = null!;
    private TeamDef _teamB = null!;
    private readonly List<PlayerAgent> _agentsA = new();
    private readonly List<PlayerAgent> _agentsB = new();

    private MatchupPreset _preset = MatchupPreset.MedVsHigh;
    private TeamComp _teamAComp = TeamComp.Balanced;
    private CourtSide _servingSide = CourtSide.TeamA;
    private CourtSide _activeSide = CourtSide.TeamB;
    private RallyPhase _phase = RallyPhase.Ready;

    private int _scoreA;
    private int _scoreB;
    private int _activePlayerIdx = -1;
    private int _passerIdx = -1;
    private int _setterIdx = -1;
    private int _attackerIdx = -1;
    private AttackTempo _plannedTempo = AttackTempo.ThirdHigh;
    private float _touchCooldown;
    private float _autoNextTimer;
    private bool _showTrajectory = true;
    private bool _slowMo;

    private string _statusLine = "Press [Space] to Serve";
    private string _detailLine = "";

    public override void _Ready()
    {
        _ball = GetNode<VolleyballBody>("../VolleyballBody");
        _ball.FloorHit += OnFloorHit;
        _ball.NetHit += OnNetHit;

        _agentsRoot = new Node3D { Name = "Players" };
        AddChild(_agentsRoot);

        BuildDebugVisuals();
        BuildHud();
        LoadMatchup(_preset);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;

        switch (key.Keycode)
        {
            case Key.Space:
                StartServe();
                break;
            case Key.Key1:
                LoadMatchup(MatchupPreset.MedVsMed);
                break;
            case Key.Key2:
                LoadMatchup(MatchupPreset.HighVsHigh);
                break;
            case Key.Key3:
                LoadMatchup(MatchupPreset.MedVsHigh);
                break;
            case Key.C:
                _teamAComp = (TeamComp)(((int)_teamAComp + 1) % 3);
                LoadMatchup(_preset);
                break;
            case Key.T:
                _showTrajectory = !_showTrajectory;
                _trajectoryLine.Visible = _showTrajectory;
                _landingMarker.Visible = _showTrajectory && _phase != RallyPhase.Ready;
                break;
            case Key.S:
                _slowMo = !_slowMo;
                Engine.TimeScale = _slowMo ? 0.35f : 1.0f;
                UpdateHud();
                break;
        }
    }

    private void LoadMatchup(MatchupPreset preset)
    {
        _preset = preset;
        _scoreA = 0;
        _scoreB = 0;
        _servingSide = CourtSide.TeamA;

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

        SpawnTeams();
        ResetForServe();
    }

    private void SpawnTeams()
    {
        foreach (Node child in _agentsRoot.GetChildren())
            child.QueueFree();
        _agentsA.Clear();
        _agentsB.Clear();

        SpawnTeam(_teamA, _agentsA, new Color(0.18f, 0.56f, 0.92f));
        SpawnTeam(_teamB, _agentsB, new Color(0.90f, 0.28f, 0.22f));
    }

    private void SpawnTeam(TeamDef team, List<PlayerAgent> list, Color color)
    {
        var basePos = Formations.GetBasePositions(team, _spec);
        for (int i = 0; i < team.Roster.Count; i++)
        {
            var agent = new PlayerAgent();
            _agentsRoot.AddChild(agent);
            agent.Initialize(team.Roster[i], team.Side, i, basePos[i].ToGodot(), color, _spec.Gravity);
            list.Add(agent);
        }
    }

    private void ResetForServe()
    {
        _phase = RallyPhase.Ready;
        _autoNextTimer = 0f;
        _touchCooldown = 0f;

        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);

        var servePos = new Vector3(0.6f * (int)_servingSide, 1.5f, (int)_servingSide * (_spec.HalfLength + 0.25f));
        _ball.ParkAt(servePos);
        _landingMarker.Visible = false;
        _trajectoryLine.Mesh = null;

        _statusLine = $"READY — {_servingSide} to serve  (Press [Space])";
        _detailLine = "Watch how Agility/Wit/Flexibility decide who reaches the ball & whether 1st-Tempo Quick unlocks!";
        UpdateHud();
    }

    private void ResetTeamPositions(TeamDef team, List<PlayerAgent> agents)
    {
        var basePos = Formations.GetBasePositions(team, _spec);
        for (int i = 0; i < agents.Count; i++)
            agents[i].TeleportTo(basePos[i].ToGodot());
    }

    private void StartServe()
    {
        ResetTeamPositions(_teamA, _agentsA);
        ResetTeamPositions(_teamB, _agentsB);

        var servingTeam = _servingSide == CourtSide.TeamA ? _teamA : _teamB;
        int serverIdx = RallyBrain.PickServer(servingTeam, _scoreA + _scoreB);
        var server = servingTeam.Roster[serverIdx];
        var from = new Vec3(0.15f * _spec.HalfWidth * (int)_servingSide, _spec.NetHeight, (int)_servingSide * (_spec.HalfLength + _spec.BallRadius * 2.5f));
        var vel = RallyBrain.ComputeServe(server, _servingSide, _spec, _rng);

        _ball.Launch(from.ToGodot(), vel.ToGodot());
        _touchCooldown = 0.25f;

        _activeSide = _servingSide == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;
        _phase = RallyPhase.IncomingBall;
        AssignReceiver(from, vel);

        _statusLine = $"{servingTeam.Name}: {server.Name} SERVES ({vel.Length():F1} m/s)";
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

        if (_phase == RallyPhase.Ready || _touchCooldown > 0f)
            return;

        var ballPos = _ball.GlobalPosition;
        var ballVel = _ball.LinearVelocity;

        switch (_phase)
        {
            case RallyPhase.IncomingBall:
                CheckReceiveContact(ballPos, ballVel);
                break;
            case RallyPhase.Setting:
                CheckSetContact(ballPos, ballVel);
                break;
            case RallyPhase.Attacking:
                CheckAttackContact(ballPos, ballVel);
                break;
        }
    }

    private void AssignReceiver(Vec3 startPos, Vec3 startVel)
    {
        DrawTrajectory(startPos, startVel);
        var pred = BallTrajectory.PredictLanding(startPos, startVel, targetY: 1.05f, gravity: _spec.Gravity);
        if (!pred.HasValue) return;

        var landPos = pred.Value.Position;
        _landingMarker.GlobalPosition = new Vector3(landPos.X, 0.02f, landPos.Z);
        _landingMarker.Visible = _showTrajectory;

        var (team, agents) = GetSide(_activeSide);
        var positions = agents.Select(a => a.GlobalPosition.ToCore()).ToList();
        _activePlayerIdx = RallyBrain.PickReceiver(team, positions, landPos);

        // Only chase if ball is predicted near or inside our court
        agents[_activePlayerIdx].SetMoveTarget(landPos.ToGodot(), applyReactionDelay: true);
        _detailLine = $"{team.Name}: {team.Roster[_activePlayerIdx].Name} chasing receive (ETA {pred.Value.Time:F2}s)";
    }

    private void CheckReceiveContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_activePlayerIdx < 0) return;
        // Ball must be on active side and descending into playable height
        if (_spec.SideOf(ballPos.ToCore()) != _activeSide) return;
        if (ballVel.Y > 1.5f || ballPos.Y > 1.85f || ballPos.Y < 0.25f) return;

        var (team, agents) = GetSide(_activeSide);
        var receiver = agents[_activePlayerIdx];
        float horizDist = HorizontalDist(receiver.GlobalPosition, ballPos);

        if (horizDist <= receiver.Profile.DiveReach * 0.72f)
        {
            _passerIdx = _activePlayerIdx;
            var passVel = RallyBrain.ComputePass(receiver.Def, ballPos.ToCore(), _activeSide, _spec, _rng);
            _ball.Launch(ballPos, passVel.ToGodot());
            _touchCooldown = 0.22f;

            var passPred = BallTrajectory.PredictLanding(ballPos.ToCore(), passVel, targetY: 2.0f, gravity: _spec.Gravity);
            var setSpot = passPred?.Position ?? Formations.SetterTargetZone(_activeSide, _spec);
            bool inSystem = RallyBrain.IsInSystem(setSpot, _activeSide, _spec);

            var positions = agents.Select(a => a.GlobalPosition.ToCore()).ToList();
            _setterIdx = RallyBrain.PickSetter(team, positions, _passerIdx, _spec);
            agents[_setterIdx].SetMoveTarget(setSpot.ToGodot(), applyReactionDelay: true);

            // Pre-select attacker & move them toward approach spot
            (_attackerIdx, _plannedTempo) = RallyBrain.PickAttackerAndTempo(team, _setterIdx, inSystem, _rng);
            var atkSpot = Formations.AttackSpot(team, _attackerIdx, _spec);
            agents[_attackerIdx].SetMoveTarget(atkSpot.ToGodot(), applyReactionDelay: false);

            DrawTrajectory(ballPos.ToCore(), passVel);
            _landingMarker.GlobalPosition = new Vector3(setSpot.X, 0.02f, setSpot.Z);
            _landingMarker.Visible = _showTrajectory;

            _phase = RallyPhase.Setting;
            _statusLine = $"{team.Name}: {receiver.Def.Name} PASS ({(inSystem ? "IN-SYSTEM" : "OUT-OF-SYSTEM")})";
            _detailLine = $"Setter: {team.Roster[_setterIdx].Name} → Target: {team.Roster[_attackerIdx].Name} ({_plannedTempo})";
            UpdateHud();
        }
    }

    private void CheckSetContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_setterIdx < 0) return;
        if (ballVel.Y > 2.0f || ballPos.Y > 2.65f || ballPos.Y < 0.9f) return;

        var (team, agents) = GetSide(_activeSide);
        var setter = agents[_setterIdx];
        float horizDist = HorizontalDist(setter.GlobalPosition, ballPos);

        if (horizDist <= setter.Profile.DiveReach * 0.85f)
        {
            var attacker = agents[_attackerIdx];
            var atkSpot = Formations.AttackSpot(team, _attackerIdx, _spec);
            var (setVel, contactTarget, _) = RallyBrain.ComputeSet(
                setter.Def, attacker.Def, ballPos.ToCore(), atkSpot, _plannedTempo, _spec, _rng);

            _ball.Launch(ballPos, setVel.ToGodot());
            _touchCooldown = 0.22f;

            // Send attacker to the exact predicted contact spot
            var pred = BallTrajectory.PredictLanding(ballPos.ToCore(), setVel, targetY: contactTarget.Y - 0.1f, gravity: _spec.Gravity);
            var intercept = pred?.Position ?? contactTarget;
            attacker.SetMoveTarget(intercept.ToGodot(), applyReactionDelay: false);

            DrawTrajectory(ballPos.ToCore(), setVel);
            _landingMarker.GlobalPosition = new Vector3(intercept.X, 0.02f, intercept.Z);
            _landingMarker.Visible = _showTrajectory;

            _phase = RallyPhase.Attacking;
            _statusLine = $"{team.Name}: {setter.Def.Name} SETS {_plannedTempo} → {attacker.Def.Name}";
            UpdateHud();
        }
    }

    private void CheckAttackContact(Vector3 ballPos, Vector3 ballVel)
    {
        if (_attackerIdx < 0) return;
        var (team, agents) = GetSide(_activeSide);
        var attacker = agents[_attackerIdx];
        float horizDist = HorizontalDist(attacker.GlobalPosition, ballPos);

        // Trigger jump when ball is approaching contact height
        if (attacker.IsGrounded && horizDist < 1.3f && ballPos.Y > 2.2f && ballVel.Y < 2.5f)
            attacker.TriggerJump();

        // Execute spike if attacker physically reaches the ball
        if (horizDist <= 1.05f && ballPos.Y <= attacker.CurrentReachHeight + 0.15f && ballPos.Y >= 1.4f && ballVel.Y <= 1.2f)
        {
            var spikeVel = RallyBrain.ComputeSpike(attacker.Def, ballPos.ToCore(), _activeSide, _spec, _rng);
            _ball.Launch(ballPos, spikeVel.ToGodot());
            _touchCooldown = 0.25f;

            // Return defending team to base while ball crosses net
            ReturnSideToBase(_activeSide);

            // Switch active side to the receiving team
            _activeSide = _activeSide == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;
            _phase = RallyPhase.IncomingBall;
            AssignReceiver(ballPos.ToCore(), spikeVel);

            _statusLine = $"{team.Name}: {attacker.Def.Name} SPIKES! ({spikeVel.Length():F1} m/s, Reach {attacker.CurrentReachHeight:F2}m)";
            UpdateHud();
        }
    }

    private void ReturnSideToBase(CourtSide side)
    {
        var (team, agents) = GetSide(side);
        var basePos = Formations.GetBasePositions(team, _spec);
        for (int i = 0; i < agents.Count; i++)
            agents[i].SetMoveTarget(basePos[i].ToGodot(), applyReactionDelay: false);
    }

    private void OnFloorHit(Vector3 pos, bool isIn, CourtSide landedSide)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver) return;

        // If IN on landedSide -> the OTHER side wins the point.
        // If OUT -> the side that did NOT hit it last (i.e. _activeSide if incoming, else opposite) wins.
        CourtSide winner;
        if (isIn)
            winner = landedSide == CourtSide.TeamA ? CourtSide.TeamB : CourtSide.TeamA;
        else
            winner = _activeSide; // Receiving side wins when opponent hits OUT

        if (winner == CourtSide.TeamA) _scoreA++;
        else _scoreB++;

        _servingSide = winner;
        _phase = RallyPhase.PointOver;
        _autoNextTimer = 2.0f;

        string verdict = isIn ? $"IN on {landedSide}" : "OUT";
        _statusLine = $"POINT {winner}! ({verdict} at {pos.X:F1}, {pos.Z:F1})";
        _detailLine = "Next serve in 2s... (or press [Space] now)";
        UpdateHud();
    }

    private void OnNetHit(Vector3 pos)
    {
        if (_phase == RallyPhase.Ready || _phase == RallyPhase.PointOver) return;
        _detailLine = $"Ball clipped the NET at y={pos.Y:F2}m!";
        UpdateHud();
    }

    private (TeamDef Team, List<PlayerAgent> Agents) GetSide(CourtSide side) =>
        side == CourtSide.TeamA ? (_teamA, _agentsA) : (_teamB, _agentsB);

    private static float HorizontalDist(Vector3 a, Vector3 b)
    {
        float dx = a.X - b.X;
        float dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private void BuildDebugVisuals()
    {
        _trajectoryLine = new MeshInstance3D
        {
            Name = "TrajectoryLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.95f, 0.25f, 0.20f)
            }
        };
        AddChild(_trajectoryLine);

        _landingMarker = new MeshInstance3D
        {
            Name = "LandingMarker",
            Mesh = new CylinderMesh { TopRadius = 0.28f, BottomRadius = 0.28f, Height = 0.02f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.95f, 0.25f, 0.20f, 0.85f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_landingMarker);
    }

    private void DrawTrajectory(Vec3 from, Vec3 vel)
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
        _trajectoryLine.Mesh = mesh;
        _trajectoryLine.Visible = _showTrajectory;
    }

    private void BuildHud()
    {
        var canvas = new CanvasLayer { Name = "HudLayer" };
        var panel = new PanelContainer
        {
            Position = new Vector2(16, 16),
            CustomMinimumSize = new Vector2(680, 0)
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.06f, 0.06f, 0.07f, 0.90f),
            BorderColor = Colors.White,
            BorderWidthBottom = 2,
            BorderWidthTop = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 10,
            ContentMarginBottom = 10
        });

        _hudLabel = new Label();
        _hudLabel.AddThemeColorOverride("font_color", Colors.White);
        panel.AddChild(_hudLabel);
        canvas.AddChild(panel);
        AddChild(canvas);
    }

    private void UpdateHud()
    {
        string speedTag = _slowMo ? "0.35x SLOW-MO" : "1.0x";
        _hudLabel.Text =
            $"SPITE & SPIKE — M2 4v4 PHYSICS RALLY POC   [{speedTag}]\n" +
            $"{_teamA.Name}  {_scoreA}  —  {_scoreB}  {_teamB.Name}\n" +
            $"[Space] Serve  [1] Med vs Med  [2] High vs High  [3] Med vs High  [C] Team A Flex ({_teamAComp})  [S] Slow-Mo  [T] Arc\n" +
            $"{_statusLine}\n" +
            $"{_detailLine}";
    }
}
