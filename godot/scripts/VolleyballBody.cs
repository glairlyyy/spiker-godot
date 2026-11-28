using Godot;
using Spiker.Core.Court;

namespace Spiker.Godot;

/// <summary>
/// Physical 3D volleyball (FIVB mass 0.27 kg, radius 0.105 m) with CCD enabled so high-speed spikes
/// never tunnel through the net or block hands. Emits FloorHit, NetHit, and BlockHit events.
/// </summary>
public partial class VolleyballBody : RigidBody3D
{
    public event Action<Vector3, bool, CourtSide>? FloorHit;
    public event Action<Vector3>? NetHit;
    public event Action<Vector3, PlayerAgent>? BlockHit;

    private readonly CourtSpec _spec = CourtSpec.Default4v4;
    private bool _reportedFirstBounce;
    private double _lastBlockTimeSec = -1.0;

    public override void _Ready()
    {
        Mass = 0.27f;
        ContinuousCd = true;
        ContactMonitor = true;
        MaxContactsReported = 8;
        LinearDamp = 0.08f;
        AngularDamp = 0.1f;

        PhysicsMaterialOverride = new PhysicsMaterial
        {
            Bounce = 0.72f,
            Friction = 0.45f
        };

        AddChild(new CollisionShape3D
        {
            Shape = new SphereShape3D { Radius = _spec.BallRadius }
        });

        AddChild(new MeshInstance3D
        {
            Mesh = new SphereMesh
            {
                Radius = _spec.BallRadius,
                Height = _spec.BallRadius * 2f
            },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.98f, 0.96f, 0.85f),
                Roughness = 0.45f
            }
        });

        BodyEntered += OnBodyEntered;
    }

    public void Launch(Vector3 startPos, Vector3 initialVelocity, Vector3? angularVelocity = null)
    {
        Freeze = false;
        _reportedFirstBounce = false;
        GlobalPosition = startPos;
        LinearVelocity = initialVelocity;
        AngularVelocity = angularVelocity ?? Vector3.Zero;
    }

    public void ParkAt(Vector3 pos)
    {
        Freeze = true;
        _reportedFirstBounce = false;
        GlobalPosition = pos;
        LinearVelocity = Vector3.Zero;
        AngularVelocity = Vector3.Zero;
    }

    private void OnBodyEntered(Node body)
    {
        if (body.IsInGroup("block_hands"))
        {
            double now = Time.GetTicksMsec() / 1000.0;
            if (now - _lastBlockTimeSec > 0.15 && body.HasMeta("owner_agent"))
            {
                _lastBlockTimeSec = now;
                var blocker = body.GetMeta("owner_agent").As<PlayerAgent>();
                if (blocker != null)
                    BlockHit?.Invoke(GlobalPosition, blocker);
            }
            return;
        }

        if (body.IsInGroup("court_net"))
        {
            NetHit?.Invoke(GlobalPosition);
            return;
        }

        if (!_reportedFirstBounce && body.IsInGroup("court_floor"))
        {
            _reportedFirstBounce = true;
            var corePos = GlobalPosition.ToCore();
            bool isIn = _spec.IsInBounds(corePos);
            var side = _spec.SideOf(corePos);
            FloorHit?.Invoke(GlobalPosition, isIn, side);
        }
    }
}
