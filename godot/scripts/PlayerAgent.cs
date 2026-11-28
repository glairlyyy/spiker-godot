using Godot;
using Spiker.Core.Court;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// M2 physical capsule player agent driven directly by Spiker.Core.Players.PhysicalProfile:
/// reaction delay (Wit), run speed &amp; acceleration (Agility/Endurance), and jump velocity (Strength/Flexibility).
/// </summary>
public partial class PlayerAgent : Node3D
{
    public PlayerDef Def { get; private set; } = null!;
    public PhysicalProfile Profile { get; private set; }
    public CourtSide Side { get; private set; }
    public int RosterIndex { get; private set; }

    public Vector3 Velocity { get; private set; }
    public bool IsGrounded => GlobalPosition.Y <= 0.01f && Velocity.Y <= 0.01f;

    private Vector3 _moveTarget;
    private float _reactionTimer;
    private float _gravity = 9.81f;

    public void Initialize(PlayerDef def, CourtSide side, int rosterIndex, Vector3 startPos, Color teamColor, float gravity = 9.81f)
    {
        Def = def;
        Profile = def.Stats.ToPhysicalProfile();
        Side = side;
        RosterIndex = rosterIndex;
        _gravity = gravity;

        Name = def.Id;
        GlobalPosition = new Vector3(startPos.X, 0f, startPos.Z);
        _moveTarget = GlobalPosition;

        BuildVisuals(teamColor);
    }

    private void BuildVisuals(Color teamColor)
    {
        // Capsule body (~1.75m tall)
        var body = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.24f, Height = 1.45f },
            Position = new Vector3(0f, 0.725f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = teamColor, Roughness = 0.6f }
        };
        AddChild(body);

        // Head sphere
        var head = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.17f, Height = 0.34f },
            Position = new Vector3(0f, 1.62f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.88f, 0.80f), Roughness = 0.55f }
        };
        AddChild(head);

        // Role label above head
        var label = new Label3D
        {
            Text = Def.Name,
            Position = new Vector3(0f, 2.08f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 42,
            OutlineSize = 8,
            Modulate = Colors.White
        };
        AddChild(label);
    }

    /// <summary>
    /// Assigns a new ground target XZ. Applies Wit-based reaction delay if the target moved significantly.
    /// </summary>
    public void SetMoveTarget(Vector3 target, bool applyReactionDelay)
    {
        var flatTarget = new Vector3(target.X, 0f, target.Z);
        if (applyReactionDelay && flatTarget.DistanceTo(_moveTarget) > 0.65f)
            _reactionTimer = Profile.ReactionDelaySec;

        _moveTarget = flatTarget;
    }

    /// <summary>
    /// Triggers a physical jump using JumpVelocity derived from Strength + Flexibility.
    /// </summary>
    public void TriggerJump()
    {
        if (!IsGrounded) return;
        Velocity = new Vector3(Velocity.X, Profile.JumpVelocity(_gravity), Velocity.Z);
    }

    public void TeleportTo(Vector3 pos)
    {
        GlobalPosition = new Vector3(pos.X, 0f, pos.Z);
        _moveTarget = GlobalPosition;
        Velocity = Vector3.Zero;
        _reactionTimer = 0f;
    }

    /// <summary>
    /// Current vertical contact reach (standing reach + current jump height).
    /// </summary>
    public float CurrentReachHeight => Profile.StandingReach + GlobalPosition.Y;

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;

        if (_reactionTimer > 0f)
            _reactionTimer = MathF.Max(0f, _reactionTimer - dt);

        Vector3 vel = Velocity;

        // Horizontal movement toward _moveTarget (only after reaction delay expires)
        if (_reactionTimer <= 0f)
        {
            Vector3 toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
            float dist = toTarget.Length();
            if (dist > 0.08f)
            {
                Vector3 desiredVel = (toTarget / dist) * MathF.Min(Profile.MaxRunSpeed, dist / MathF.Max(dt, 0.05f));
                Vector3 horizVel = new Vector3(vel.X, 0f, vel.Z);
                Vector3 nextHoriz = horizVel.MoveToward(desiredVel, Profile.Acceleration * dt);
                vel.X = nextHoriz.X;
                vel.Z = nextHoriz.Z;
            }
            else
            {
                vel.X = Mathf.MoveToward(vel.X, 0f, Profile.Acceleration * dt);
                vel.Z = Mathf.MoveToward(vel.Z, 0f, Profile.Acceleration * dt);
            }
        }

        // Vertical jump physics
        if (!IsGrounded || vel.Y > 0f)
            vel.Y -= _gravity * dt;

        Vector3 nextPos = GlobalPosition + vel * dt;

        // Keep player on their own side of the net (no crossing center line)
        float minNetClearance = 0.35f;
        if (Side == CourtSide.TeamA && nextPos.Z > -minNetClearance)
            nextPos.Z = -minNetClearance;
        else if (Side == CourtSide.TeamB && nextPos.Z < minNetClearance)
            nextPos.Z = minNetClearance;

        if (nextPos.Y <= 0f)
        {
            nextPos.Y = 0f;
            vel.Y = 0f;
        }

        GlobalPosition = nextPos;
        Velocity = vel;
    }
}
