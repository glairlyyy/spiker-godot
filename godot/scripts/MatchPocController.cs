using Godot;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// M1 interactive testbed: spawns test serves, sets, and spikes using Spiker.Core's analytical
/// trajectory solver + physical Error Cone, draws the predicted 3D arc & landing marker,
/// and reports real-time IN / OUT / NET physics outcomes.
/// </summary>
public partial class MatchPocController : Node3D
{
    private CourtSpec _spec = CourtSpec.Default4v4;
    private VolleyballBody _ball = null!;
    private MeshInstance3D _trajectoryLine = null!;
    private MeshInstance3D _landingMarker = null!;
    private Label _hudLabel = null!;
    private readonly Random _rng = new();

    private bool _showTrajectory = true;
    private string _lastShotInfo = "Press [1] Float Serve  [2] High Set  [3] Cross Spike  [Space] Reset  [T] Toggle Arc";
    private string _lastOutcome = "READY";

    private readonly PhysicalProfile _samplePlayer =
        new PlayerStats(Strength: 82, Agility: 78, Endurance: 76, Flexibility: 74, Wit: 75).ToPhysicalProfile();

    public override void _Ready()
    {
        _ball = GetNode<VolleyballBody>("../VolleyballBody");
        _ball.FloorHit += OnFloorHit;
        _ball.NetHit += OnNetHit;

        BuildDebugVisuals();
        BuildHud();
        ResetBall();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;

        switch (key.Keycode)
        {
            case Key.Key1:
                FireFloatServe();
                break;
            case Key.Key2:
                FireHighSet();
                break;
            case Key.Key3:
                FireCrossSpike();
                break;
            case Key.Space:
                ResetBall();
                break;
            case Key.T:
                _showTrajectory = !_showTrajectory;
                _trajectoryLine.Visible = _showTrajectory;
                _landingMarker.Visible = _showTrajectory;
                break;
        }
    }

    private void ResetBall()
    {
        _ball.ParkAt(new Vector3(0f, 1.5f, -6.5f));
        _landingMarker.Visible = false;
        ClearTrajectory();
        _lastOutcome = "READY";
        UpdateHud();
    }

    private void FireFloatServe()
    {
        var from = new Vec3(0.8f, 2.35f, -_spec.HalfLength - 0.3f);
        var aim = new Vec3(-1.8f, _spec.BallRadius, 5.2f);
        var (idealVel, _) = BallTrajectory.SolveForApexHeight(from, aim, apexHeight: 3.4f, gravity: _spec.Gravity);
        LaunchWithCone("FLOAT SERVE", from, idealVel, _samplePlayer.ErrorConeDeg * 0.8f);
    }

    private void FireHighSet()
    {
        var from = new Vec3(0.5f, 2.25f, -1.2f);
        var aim = new Vec3(-3.3f, 2.9f, -0.55f);
        var (idealVel, _) = BallTrajectory.SolveForApexHeight(from, aim, apexHeight: 4.8f, gravity: _spec.Gravity);
        LaunchWithCone("HIGH SET (3rd Tempo)", from, idealVel, _samplePlayer.ErrorConeDeg * 0.5f);
    }

    private void FireCrossSpike()
    {
        var from = new Vec3(-3.1f, _samplePlayer.MaxReachHeight - 0.1f, -0.65f);
        var aim = new Vec3(2.8f, _spec.BallRadius, 5.6f);
        // Fast cross-court spike (~0.45s flight time)
        var idealVel = BallTrajectory.SolveForFlightTime(from, aim, flightTime: 0.48f, gravity: _spec.Gravity);
        LaunchWithCone("CROSS SPIKE", from, idealVel, _samplePlayer.ErrorConeDeg);
    }

    private void LaunchWithCone(string name, Vec3 from, Vec3 idealVel, float coneDeg)
    {
        var actualVel = BallTrajectory.ApplyErrorCone(idealVel, coneDeg, _rng);
        _ball.Launch(from.ToGodot(), actualVel.ToGodot());

        DrawTrajectory(from, actualVel);

        var pred = BallTrajectory.PredictLanding(from, actualVel, _spec.BallRadius, _spec.Gravity);
        if (pred.HasValue)
        {
            _landingMarker.GlobalPosition = new Vector3(pred.Value.Position.X, 0.02f, pred.Value.Position.Z);
            _landingMarker.Visible = _showTrajectory;
        }

        _lastShotInfo = $"{name} | Speed {actualVel.Length():F1} m/s | Error Cone ±{coneDeg:F1}°";
        _lastOutcome = "IN FLIGHT...";
        UpdateHud();
    }

    private void OnFloorHit(Vector3 pos, bool isIn, CourtSide side)
    {
        string verdict = isIn ? $"IN ({side})" : "OUT";
        _lastOutcome = $"{verdict} at ({pos.X:F2}, {pos.Z:F2})";
        UpdateHud();
    }

    private void OnNetHit(Vector3 pos)
    {
        _lastOutcome = $"NET HIT at ({pos.X:F2}, y={pos.Y:F2})";
        UpdateHud();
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
        const int steps = 40;
        const float dt = 0.04f;
        for (int i = 0; i <= steps; i++)
        {
            var p = BallTrajectory.PredictPosition(from, vel, i * dt, _spec.Gravity);
            if (p.Y < 0f && i > 0)
                break;
            mesh.SurfaceAddVertex(p.ToGodot());
        }
        mesh.SurfaceEnd();
        _trajectoryLine.Mesh = mesh;
        _trajectoryLine.Visible = _showTrajectory;
    }

    private void ClearTrajectory()
    {
        _trajectoryLine.Mesh = null;
    }

    private void BuildHud()
    {
        var canvas = new CanvasLayer { Name = "HudLayer" };
        var panel = new PanelContainer
        {
            Position = new Vector2(16, 16),
            CustomMinimumSize = new Vector2(560, 0)
        };

        var style = new StyleBoxFlat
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
        };
        panel.AddThemeStyleboxOverride("panel", style);

        _hudLabel = new Label
        {
            Text = ""
        };
        _hudLabel.AddThemeColorOverride("font_color", Colors.White);
        panel.AddChild(_hudLabel);
        canvas.AddChild(panel);
        AddChild(canvas);
    }

    private void UpdateHud()
    {
        _hudLabel.Text =
            "SPIKE & SPITE — M1 COURT & BALL PHYSICS POC\n" +
            "[1] Float Serve   [2] High Set   [3] Cross Spike   [Space] Reset   [T] Arc\n" +
            $"{_lastShotInfo}\n" +
            $"RESULT: {_lastOutcome}";
    }
}
