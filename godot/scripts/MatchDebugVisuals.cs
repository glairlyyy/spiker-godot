using Godot;
using Spiker.Core.Ball;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;

namespace Spiker.Godot;

/// <summary>
/// Owns all 3D match debug overlays and impact VFX:
/// Intended Aim (cyan) vs Actual Path (red) + floor Error Delta (yellow) + expanding impact rings &amp; 3D callouts.
/// </summary>
public partial class MatchDebugVisuals : Node3D
{
    public bool ArcsVisible { get; private set; } = true;
    public bool AiSightVisible { get; private set; } = true;

    private CourtSpec _spec = CourtSpec.Default4v4;
    private MeshInstance3D _actualLine = null!;
    private MeshInstance3D _intendedLine = null!;
    private MeshInstance3D _errorDeltaLine = null!;
    private MeshInstance3D _actualMarker = null!;
    private MeshInstance3D _intendedMarker = null!;
    private MeshInstance3D _perceivedPrimaryMarker = null!;
    private MeshInstance3D _perceivedSecondaryMarker = null!;
    private bool _hasActiveArc;
    private bool _hasPerceivedPrimary;
    private bool _hasPerceivedSecondary;
    private MeshInstance3D _funnelBlockedLines = null!;
    private MeshInstance3D _funnelOpenLine = null!;
    private MeshInstance3D _funnelDiggerMarker = null!;
    private bool _hasFunnelOverlay;
    private MeshInstance3D _humanTargetMarker = null!;

    public void Initialize(CourtSpec spec)
    {
        _spec = spec;
        BuildMeshes();
    }

    public void SetHumanTargetMarker(Vector3? worldSpot, Color color)
    {
        if (_humanTargetMarker == null)
            return;
        if (!worldSpot.HasValue)
        {
            _humanTargetMarker.Visible = false;
            return;
        }
        _humanTargetMarker.Position = new Vector3(worldSpot.Value.X, 0.03f, worldSpot.Value.Z);
        if (_humanTargetMarker.MaterialOverride is StandardMaterial3D mat)
            mat.AlbedoColor = color;
        _humanTargetMarker.Visible = true;
    }

    private void BuildMeshes()
    {
        _actualLine = new MeshInstance3D
        {
            Name = "ActualTrajectoryLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.28f, 0.18f)
            }
        };
        AddChild(_actualLine);

        _intendedLine = new MeshInstance3D
        {
            Name = "IntendedTrajectoryLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.35f, 0.85f, 1.0f, 0.45f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            }
        };
        AddChild(_intendedLine);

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

        _actualMarker = new MeshInstance3D
        {
            Name = "ActualLandingMarker",
            Mesh = new CylinderMesh { TopRadius = 0.26f, BottomRadius = 0.26f, Height = 0.02f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.25f, 0.18f, 0.85f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_actualMarker);

        _intendedMarker = new MeshInstance3D
        {
            Name = "IntendedAimMarker",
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

        // AI Sight [G]: live neon-green ring showing where the receiver currently PERCEIVES the ball landing
        _perceivedPrimaryMarker = new MeshInstance3D
        {
            Name = "PerceivedPrimaryMarker",
            Mesh = new TorusMesh { InnerRadius = 0.24f, OuterRadius = 0.36f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.18f, 0.98f, 0.42f, 0.92f),
                EmissionEnabled = true,
                Emission = new Color(0.18f, 0.98f, 0.42f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_perceivedPrimaryMarker);

        // AI Sight [G]: secondary yellow-green ring when a Seam ball causes two players to chase
        _perceivedSecondaryMarker = new MeshInstance3D
        {
            Name = "PerceivedSecondaryMarker",
            Mesh = new TorusMesh { InnerRadius = 0.18f, OuterRadius = 0.28f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.95f, 0.92f, 0.22f, 0.88f),
                EmissionEnabled = true,
                Emission = new Color(0.95f, 0.92f, 0.22f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_perceivedSecondaryMarker);

        _funnelBlockedLines = new MeshInstance3D
        {
            Name = "FunnelBlockedLines",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.28f, 0.24f, 0.85f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_funnelBlockedLines);

        _funnelOpenLine = new MeshInstance3D
        {
            Name = "FunnelOpenLine",
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.22f, 0.82f, 1.0f, 0.90f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_funnelOpenLine);

        _funnelDiggerMarker = new MeshInstance3D
        {
            Name = "FunnelDiggerMarker",
            Mesh = new TorusMesh { InnerRadius = 0.22f, OuterRadius = 0.34f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.22f, 0.82f, 1.0f, 0.90f),
                EmissionEnabled = true,
                Emission = new Color(0.22f, 0.82f, 1.0f, 0.90f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_funnelDiggerMarker);

        _humanTargetMarker = new MeshInstance3D
        {
            Name = "HumanTargetMarker",
            Mesh = new TorusMesh { InnerRadius = 0.28f, OuterRadius = 0.42f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.24f, 1.0f, 0.52f, 0.95f),
                EmissionEnabled = true,
                Emission = new Color(0.24f, 1.0f, 0.52f, 0.95f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_humanTargetMarker);
    }

    public bool ToggleArcs()
    {
        ArcsVisible = !ArcsVisible;
        SyncVisibility();
        return ArcsVisible;
    }

    public bool ToggleAiSight()
    {
        AiSightVisible = !AiSightVisible;
        SyncVisibility();
        return AiSightVisible;
    }

    public void UpdatePerceivedSpots(Vec3? primarySpot, Vec3? secondarySpot = null)
    {
        _hasPerceivedPrimary = primarySpot.HasValue;
        if (primarySpot.HasValue)
            _perceivedPrimaryMarker.GlobalPosition = new Vector3(primarySpot.Value.X, 0.04f, primarySpot.Value.Z);

        _hasPerceivedSecondary = secondarySpot.HasValue;
        if (secondarySpot.HasValue)
            _perceivedSecondaryMarker.GlobalPosition = new Vector3(secondarySpot.Value.X, 0.045f, secondarySpot.Value.Z);

        SyncVisibility();
    }

    public void ClearPerceivedSpots()
    {
        _hasPerceivedPrimary = false;
        _hasPerceivedSecondary = false;
        _perceivedPrimaryMarker.Visible = false;
        _perceivedSecondaryMarker.Visible = false;
    }

    public void UpdateFunnelOverlay(FunnelOverlayGeometry? geometry)
    {
        if (!geometry.HasValue || geometry.Value.Mode == FunnelMode.Neutral)
        {
            ClearFunnelOverlay();
            return;
        }

        var g = geometry.Value;

        var blockedMesh = new ImmediateMesh();
        blockedMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        blockedMesh.SurfaceAddVertex(g.BlockedLaneStart.ToGodot());
        blockedMesh.SurfaceAddVertex(g.BlockedLaneEnd.ToGodot());
        blockedMesh.SurfaceAddVertex(g.BlockedLaneStart.ToGodot());
        blockedMesh.SurfaceAddVertex(g.BlockedSecondaryEnd.ToGodot());
        blockedMesh.SurfaceAddVertex(g.BlockedLaneEnd.ToGodot());
        blockedMesh.SurfaceAddVertex(g.BlockedSecondaryEnd.ToGodot());
        blockedMesh.SurfaceEnd();
        _funnelBlockedLines.Mesh = blockedMesh;

        var openMesh = new ImmediateMesh();
        openMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        openMesh.SurfaceAddVertex(g.OpenLaneStart.ToGodot());
        openMesh.SurfaceAddVertex(g.OpenLaneEnd.ToGodot());
        openMesh.SurfaceEnd();
        _funnelOpenLine.Mesh = openMesh;

        _funnelDiggerMarker.GlobalPosition = g.DiggerSpot.ToGodot();
        _hasFunnelOverlay = true;
        SyncVisibility();
    }

    public void ClearFunnelOverlay()
    {
        _hasFunnelOverlay = false;
        _funnelBlockedLines.Mesh = null;
        _funnelOpenLine.Mesh = null;
        _funnelBlockedLines.Visible = false;
        _funnelOpenLine.Visible = false;
        _funnelDiggerMarker.Visible = false;
    }

    public void Clear()
    {
        _hasActiveArc = false;
        _actualLine.Mesh = null;
        _intendedLine.Mesh = null;
        _errorDeltaLine.Mesh = null;
        _actualMarker.Visible = false;
        _intendedMarker.Visible = false;
        ClearPerceivedSpots();
        ClearFunnelOverlay();
    }

    public float DrawShotComparison(Vec3 from, ShotResult shot, float targetY, float effectiveGravity = -1f)
    {
        float g = effectiveGravity > 0f ? effectiveGravity : _spec.Gravity;
        _hasActiveArc = true;
        _actualLine.Mesh = BuildArcMesh(from, shot.ActualVelocity, g);
        _intendedLine.Mesh = BuildArcMesh(from, shot.IdealVelocity, g);

        var intendedPred = BallTrajectory.PredictLanding(from, shot.IdealVelocity, targetY, g);
        var actualPred = BallTrajectory.PredictLanding(from, shot.ActualVelocity, targetY, g);

        Vec3 intendedSpot = intendedPred?.Position ?? shot.AimPoint;
        Vec3 actualSpot = actualPred?.Position ?? shot.AimPoint;

        _intendedMarker.GlobalPosition = new Vector3(intendedSpot.X, 0.018f, intendedSpot.Z);
        _actualMarker.GlobalPosition = new Vector3(actualSpot.X, 0.024f, actualSpot.Z);

        var errMesh = new ImmediateMesh();
        errMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        errMesh.SurfaceAddVertex(new Vector3(intendedSpot.X, 0.04f, intendedSpot.Z));
        errMesh.SurfaceAddVertex(new Vector3(actualSpot.X, 0.04f, actualSpot.Z));
        errMesh.SurfaceEnd();
        _errorDeltaLine.Mesh = errMesh;

        SyncVisibility();

        float dx = actualSpot.X - intendedSpot.X;
        float dz = actualSpot.Z - intendedSpot.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    public void DrawActualOnly(Vec3 from, Vec3 actualVel, float effectiveGravity = -1f)
    {
        float g = effectiveGravity > 0f ? effectiveGravity : _spec.Gravity;
        _hasActiveArc = true;
        _actualLine.Mesh = BuildArcMesh(from, actualVel, g);
        _intendedLine.Mesh = null;
        _errorDeltaLine.Mesh = null;
        _intendedMarker.Visible = false;

        var pred = BallTrajectory.PredictLanding(from, actualVel, _spec.BallRadius, g);
        if (pred.HasValue)
            _actualMarker.GlobalPosition = new Vector3(pred.Value.Position.X, 0.024f, pred.Value.Position.Z);

        SyncVisibility();
    }

    public void SpawnImpactEffect(Vector3 worldPos, string text, Color color)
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

    public void SpawnDoubleJumpBurst(Vector3 worldPos)
    {
        var fxRoot = new Node3D { GlobalPosition = new Vector3(worldPos.X, 0.06f, worldPos.Z) };
        AddChild(fxRoot);

        var burstColor = new Color(0.18f, 0.94f, 1.0f);
        var ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.28f, OuterRadius = 0.42f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = burstColor,
                EmissionEnabled = true,
                Emission = burstColor
            }
        };
        fxRoot.AddChild(ring);

        var lbl = new Label3D
        {
            Text = "DOUBLE JUMP!",
            Position = new Vector3(0f, 1.85f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 60,
            OutlineSize = 12,
            Modulate = new Color(1.0f, 0.92f, 0.28f)
        };
        fxRoot.AddChild(lbl);

        var tween = CreateTween().SetParallel(true);
        tween.TweenProperty(ring, "scale", new Vector3(3.4f, 1.0f, 3.4f), 0.36f);
        tween.TweenProperty(lbl, "position:y", 2.75f, 0.95f);
        tween.TweenProperty(lbl, "modulate:a", 0f, 0.95f);
        tween.Chain().TweenCallback(Callable.From(() => fxRoot.QueueFree()));
    }

    private void SyncVisibility()
    {
        bool show = ArcsVisible && _hasActiveArc;
        _actualLine.Visible = show;
        _intendedLine.Visible = show;
        _errorDeltaLine.Visible = show;
        _actualMarker.Visible = show;
        _intendedMarker.Visible = show && _intendedLine.Mesh != null;
        _perceivedPrimaryMarker.Visible = AiSightVisible && _hasPerceivedPrimary;
        _perceivedSecondaryMarker.Visible = AiSightVisible && _hasPerceivedSecondary;
        bool showFunnel = AiSightVisible && _hasFunnelOverlay;
        _funnelBlockedLines.Visible = showFunnel;
        _funnelOpenLine.Visible = showFunnel;
        _funnelDiggerMarker.Visible = showFunnel;
    }

    private static ImmediateMesh BuildArcMesh(Vec3 from, Vec3 vel, float gravity)
    {
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        for (int i = 0; i <= 45; i++)
        {
            var p = BallTrajectory.PredictPosition(from, vel, i * 0.04f, gravity);
            if (p.Y < 0f && i > 0) break;
            mesh.SurfaceAddVertex(p.ToGodot());
        }
        mesh.SurfaceEnd();
        return mesh;
    }
}
