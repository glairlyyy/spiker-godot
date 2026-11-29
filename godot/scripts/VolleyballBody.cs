using Godot;
using Spiker.Core.Ball;
using Spiker.Core.Court;

namespace Spiker.Godot;

/// <summary>
/// Physical 3D volleyball with Jolt-safe teleporting, Topspin Magnus dip, Float Serve lateral wobble,
/// antenna/net-crossing detection, striped spinning mesh, live ground shadow disc, and motion trail.
/// </summary>
public partial class VolleyballBody : RigidBody3D
{
    public event Action<Vector3, bool, CourtSide>? FloorHit;
    public event Action<Vector3>? NetHit;
    public event Action<Vector3, PlayerAgent, Vector3>? BlockHit;
    public event Action<Vector3, CourtSide>? NetCrossed;
    public event Action<Vector3>? AntennaFault;

    private readonly CourtSpec _spec = CourtSpec.Default4v4;
    private readonly AerodynamicsConfig _aero = AerodynamicsConfig.Default;
    private readonly Random _rng = new();

    private bool _reportedFirstBounce;
    private bool _reportedAntennaFault;
    private double _lastBlockTimeSec = -1.0;
    private double _launchTimeSec = -1.0;
    private Vector3 _prevPos;
    private Vector3 _preImpactVelocity;

    private BallFlightMode _flightMode = BallFlightMode.Standard;
    private float _floatWobbleAccel;
    private float _wobblePhase;
    private float _flightElapsed;

    private Node3D _visualRoot = null!;
    private MeshInstance3D _shadowDisc = null!;
    private MeshInstance3D _trailMeshInstance = null!;
    private StandardMaterial3D _trailMat = null!;
    private readonly Queue<Vector3> _trailPoints = new();
    private const int MaxTrailPoints = 20;

    public override void _Ready()
    {
        Mass = 0.27f;
        ContinuousCd = true;
        ContactMonitor = true;
        MaxContactsReported = 8;
        LinearDampMode = DampMode.Replace;
        LinearDamp = 0.0f;
        AngularDampMode = DampMode.Replace;
        AngularDamp = 0.05f;
        GravityScale = 1.0f;
        CanSleep = false;

        PhysicsMaterialOverride = new PhysicsMaterial
        {
            Bounce = 0.72f,
            Friction = 0.45f
        };

        AddChild(new CollisionShape3D
        {
            Shape = new SphereShape3D { Radius = _spec.BallRadius }
        });

        BuildStripedBallVisual();
        BuildGroundShadow();
        BuildMotionTrail();

        BodyEntered += OnBodyEntered;
    }

    private void BuildStripedBallVisual()
    {
        // Slightly larger visual radius (1.55x physics radius) for crisp broadcast-camera readability
        float visR = _spec.BallRadius * 1.55f;
        _visualRoot = new Node3D { Name = "BallVisual" };
        AddChild(_visualRoot);

        // Bright FIVB-inspired yellow core sphere
        _visualRoot.AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = visR, Height = visR * 2f },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.88f, 0.18f),
                EmissionEnabled = true,
                Emission = new Color(0.25f, 0.20f, 0.02f),
                Roughness = 0.35f
            }
        });

        // Two orthogonal high-contrast stripe rings so spin is immediately visible
        var blueMat = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.30f, 0.85f), Roughness = 0.35f };
        var redMat = new StandardMaterial3D { AlbedoColor = new Color(0.88f, 0.16f, 0.14f), Roughness = 0.35f };

        _visualRoot.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = visR * 0.88f, OuterRadius = visR * 1.03f },
            MaterialOverride = blueMat
        });
        _visualRoot.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = visR * 0.88f, OuterRadius = visR * 1.03f },
            Rotation = new Vector3(Mathf.Pi * 0.5f, 0f, Mathf.Pi * 0.25f),
            MaterialOverride = redMat
        });
    }

    private void BuildGroundShadow()
    {
        // Detach from ball's rotation/Y using TopLevel so it always sits flat on the court floor
        _shadowDisc = new MeshInstance3D
        {
            Name = "BallShadow",
            TopLevel = true,
            Mesh = new CylinderMesh { TopRadius = 0.24f, BottomRadius = 0.24f, Height = 0.01f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0f, 0f, 0f, 0.45f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            }
        };
        AddChild(_shadowDisc);
    }

    private void BuildMotionTrail()
    {
        _trailMat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = Colors.White,
            EmissionEnabled = true,
            Emission = Colors.White
        };
        _trailMeshInstance = new MeshInstance3D
        {
            Name = "BallTrail",
            TopLevel = true,
            MaterialOverride = _trailMat
        };
        AddChild(_trailMeshInstance);
    }

    public void SetTrailColor(Color color)
    {
        _trailMat.AlbedoColor = color;
        _trailMat.Emission = color;
    }

    public void Launch(
        Vector3 startPos,
        Vector3 initialVelocity,
        Vector3? angularVelocity = null,
        Color? trailColor = null,
        BallFlightMode flightMode = BallFlightMode.Standard,
        float extraDownwardAccel = 0f,
        float floatWobbleAccel = 0f)
    {
        Freeze = false;
        Sleeping = false;
        _reportedFirstBounce = false;
        _reportedAntennaFault = false;
        _prevPos = startPos;
        _launchTimeSec = Time.GetTicksMsec() / 1000.0;

        _flightMode = flightMode;
        _floatWobbleAccel = floatWobbleAccel > 0f
            ? floatWobbleAccel
            : (flightMode == BallFlightMode.Float ? _aero.FloatWobbleAccel : 0f);
        GravityScale = (flightMode == BallFlightMode.Topspin && extraDownwardAccel > 0f)
            ? (_spec.Gravity + extraDownwardAccel) / _spec.Gravity
            : 1.0f;
        _flightElapsed = 0f;
        _wobblePhase = (float)(_rng.NextDouble() * Math.PI * 2.0);

        var xform = new Transform3D(Basis.Identity, startPos);
        GlobalTransform = xform;
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.Transform, xform);

        LinearVelocity = initialVelocity;
        _preImpactVelocity = initialVelocity;
        // Float serves have near-zero spin (knuckleball); Topspin shots spin visibly faster
        Vector3 spin = angularVelocity ?? (flightMode == BallFlightMode.Float
            ? Vector3.Zero
            : ComputeNaturalSpin(initialVelocity, flightMode == BallFlightMode.Topspin ? 1.6f : 0.85f));
        AngularVelocity = spin;
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.LinearVelocity, initialVelocity);
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.AngularVelocity, spin);

        if (trailColor.HasValue)
            SetTrailColor(trailColor.Value);

        _trailPoints.Clear();
        _trailPoints.Enqueue(startPos);
    }

    public void ParkAt(Vector3 pos)
    {
        Freeze = true;
        _reportedFirstBounce = false;
        _reportedAntennaFault = false;
        _flightMode = BallFlightMode.Standard;
        _floatWobbleAccel = 0f;
        GravityScale = 1.0f;
        _prevPos = pos;
        _preImpactVelocity = Vector3.Zero;
        var xform = new Transform3D(Basis.Identity, pos);
        GlobalTransform = xform;
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.Transform, xform);
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
        _trailPoints.Clear();
        _trailMeshInstance.Mesh = null;
    }

    public void ApplyDeflection(Vector3 pos, Vector3 outgoingVelocity, Color? trailColor = null)
    {
        Freeze = false;
        Sleeping = false;
        _flightMode = BallFlightMode.Standard;
        _floatWobbleAccel = 0f;
        GravityScale = 1.0f;

        var xform = new Transform3D(Basis.Identity, pos);
        GlobalTransform = xform;
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.Transform, xform);

        LinearVelocity = outgoingVelocity;
        _preImpactVelocity = outgoingVelocity;
        Vector3 spin = ComputeNaturalSpin(outgoingVelocity, 1.15f);
        AngularVelocity = spin;
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.LinearVelocity, outgoingVelocity);
        PhysicsServer3D.BodySetState(GetRid(), PhysicsServer3D.BodyState.AngularVelocity, spin);

        if (trailColor.HasValue)
            SetTrailColor(trailColor.Value);
    }

    private static Vector3 ComputeNaturalSpin(Vector3 vel, float scale = 1.0f)
    {
        Vector3 horiz = new Vector3(vel.X, 0f, vel.Z);
        if (horiz.LengthSquared() < 0.1f)
            return new Vector3(4f * scale, 0f, 0f);
        Vector3 axis = horiz.Normalized().Cross(Vector3.Up).Normalized();
        return axis * Mathf.Clamp(vel.Length() * 1.1f * scale, 4f, 34f);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        Vector3 pos = GlobalPosition;
        float heightScale = Mathf.Clamp(1.15f - pos.Y * 0.12f, 0.45f, 1.15f);
        _shadowDisc.GlobalPosition = new Vector3(pos.X, 0.015f, pos.Z);
        _shadowDisc.Scale = new Vector3(heightScale, 1f, heightScale);

        if (Freeze) return;

        if (!_reportedFirstBounce)
        {
            _flightElapsed += dt;
            if (_flightMode == BallFlightMode.Float && _floatWobbleAccel > 0f)
            {
                Vector3 horiz = new Vector3(LinearVelocity.X, 0f, LinearVelocity.Z);
                if (horiz.LengthSquared() > 1f)
                {
                    Vector3 sideDir = horiz.Normalized().Cross(Vector3.Up).Normalized();
                    float wave = MathF.Sin(_flightElapsed * _aero.FloatWobbleFrequencyRad + _wobblePhase);
                    ApplyCentralForce(sideDir * (Mass * _floatWobbleAccel * wave));
                }
            }
        }

        // Detect crossing the net plane (Z = 0) for Antenna Out and Overpass detection
        if (!_reportedFirstBounce && !_reportedAntennaFault
            && MathF.Abs(_prevPos.Z) > 0.001f && MathF.Abs(pos.Z) > 0.001f
            && MathF.Sign(_prevPos.Z) != MathF.Sign(pos.Z))
        {
            float frac = MathF.Abs(_prevPos.Z) / (MathF.Abs(_prevPos.Z) + MathF.Abs(pos.Z));
            Vector3 crossPos = _prevPos.Lerp(pos, frac);
            if (!_spec.IsBetweenAntennas(crossPos.X))
            {
                _reportedAntennaFault = true;
                AntennaFault?.Invoke(crossPos);
            }
            else
            {
                CourtSide enteredSide = pos.Z < 0f ? CourtSide.TeamA : CourtSide.TeamB;
                NetCrossed?.Invoke(crossPos, enteredSide);
            }
        }
        _prevPos = pos;
        if (LinearVelocity.LengthSquared() > 1f)
            _preImpactVelocity = LinearVelocity;

        _trailPoints.Enqueue(pos);
        while (_trailPoints.Count > MaxTrailPoints)
            _trailPoints.Dequeue();
        RebuildTrailMesh();

        double elapsed = Time.GetTicksMsec() / 1000.0 - _launchTimeSec;
        if (!_reportedFirstBounce && elapsed > 0.12)
        {
            bool touchedFloor = pos.Y <= _spec.BallRadius + 0.05f && LinearVelocity.Y <= 0.8f;
            bool leftArena = pos.Y < -0.5f
                || MathF.Abs(pos.X) > _spec.HalfWidth + 6.5f
                || MathF.Abs(pos.Z) > _spec.HalfLength + 6.5f;

            if (touchedFloor || leftArena)
                TriggerFloorHit(pos);
        }
    }

    private void RebuildTrailMesh()
    {
        if (_trailPoints.Count < 2)
        {
            _trailMeshInstance.Mesh = null;
            return;
        }

        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        foreach (var pt in _trailPoints)
            mesh.SurfaceAddVertex(pt);
        mesh.SurfaceEnd();
        _trailMeshInstance.Mesh = mesh;
    }

    private void TriggerFloorHit(Vector3 pos)
    {
        if (_reportedFirstBounce) return;
        _reportedFirstBounce = true;
        _flightMode = BallFlightMode.Standard;
        _floatWobbleAccel = 0f;
        GravityScale = 1.0f;
        var corePos = pos.ToCore();
        bool isIn = _spec.IsInBounds(corePos);
        var side = _spec.SideOf(corePos);
        FloorHit?.Invoke(pos, isIn, side);
    }

    private void OnBodyEntered(Node body)
    {
        if (body.IsInGroup("block_hands"))
        {
            _flightMode = BallFlightMode.Standard;
            _floatWobbleAccel = 0f;
            GravityScale = 1.0f;
            double now = Time.GetTicksMsec() / 1000.0;
            if (now - _lastBlockTimeSec > 0.15 && body.HasMeta("owner_agent"))
            {
                _lastBlockTimeSec = now;
                var blocker = body.GetMeta("owner_agent").As<PlayerAgent>();
                if (blocker != null)
                {
                    SetTrailColor(new Color(1.0f, 0.85f, 0.15f));
                    BlockHit?.Invoke(GlobalPosition, blocker, _preImpactVelocity);
                }
            }
            return;
        }

        if (body.IsInGroup("court_net"))
        {
            _flightMode = BallFlightMode.Standard;
            _floatWobbleAccel = 0f;
            GravityScale = 1.0f;
            NetHit?.Invoke(GlobalPosition);
            return;
        }

        if (!_reportedFirstBounce && body.IsInGroup("court_floor"))
            TriggerFloorHit(GlobalPosition);
    }
}
