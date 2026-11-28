using Godot;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// Physical capsule player agent driven directly by Spiker.Core.Players.PhysicalProfile:
/// reaction delay (Wit), run speed &amp; acceleration (Agility/Endurance), jump velocity (Strength/Flexibility),
/// and a real 3D Block Hand Hitbox (AnimatableBody3D) activated when jumping to block.
/// </summary>
public partial class PlayerAgent : Node3D
{
    public PlayerDef Def { get; private set; } = null!;
    public PlayerMatchState? LiveState { get; private set; }
    public PhysicalProfile Profile { get; private set; }
    public CourtSide Side { get; private set; }
    public int RosterIndex { get; private set; }

    public Vector3 Velocity { get; private set; }
    public bool IsGrounded => GlobalPosition.Y <= 0.01f && Velocity.Y <= 0.01f;
    public bool IsBlocking { get; private set; }
    public AnimatableBody3D BlockHandsBody { get; private set; } = null!;

    private CollisionShape3D _blockCollider = null!;
    private MeshInstance3D _blockVisual = null!;
    private Label3D _overheadLabel = null!;
    private Vector3 _moveTarget;
    private float _reactionTimer;
    private float _gravity = 9.81f;
    private bool _debugHitboxVisible = true;
    private BlockTuning _blockTuning = BlockTuning.Default;
    private StaminaTuning _staminaTuning = StaminaTuning.Default;

    public void Initialize(
        PlayerDef def,
        CourtSide side,
        int rosterIndex,
        Vector3 startPos,
        Color teamColor,
        float gravity = 9.81f,
        BlockTuning? blockTuning = null,
        PlayerMatchState? liveState = null,
        StaminaTuning? staminaTuning = null)
    {
        Def = def;
        LiveState = liveState;
        _staminaTuning = staminaTuning ?? StaminaTuning.Default;
        Profile = (LiveState?.LiveStats ?? def.Stats).ToPhysicalProfile();
        Side = side;
        RosterIndex = rosterIndex;
        _gravity = gravity;
        _blockTuning = blockTuning ?? BlockTuning.Default;

        Name = def.Id;
        GlobalPosition = new Vector3(startPos.X, 0f, startPos.Z);
        _moveTarget = GlobalPosition;

        BuildVisuals(teamColor);
        BuildBlockHands(teamColor);
        RefreshLabel();
    }

    public void RefreshProfile()
    {
        if (LiveState == null) return;
        Profile = LiveState.LiveStats.ToPhysicalProfile();
        RefreshLabel();
    }

    public void OnHitBall()
    {
        LiveState?.DrainStamina(_staminaTuning.HitCost);
        RefreshProfile();
    }

    private void BuildVisuals(Color teamColor)
    {
        var body = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.24f, Height = 1.45f },
            Position = new Vector3(0f, 0.725f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = teamColor, Roughness = 0.6f }
        };
        AddChild(body);

        var head = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.17f, Height = 0.34f },
            Position = new Vector3(0f, 1.62f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.88f, 0.80f), Roughness = 0.55f }
        };
        AddChild(head);

        _overheadLabel = new Label3D
        {
            Text = Def.Name,
            Position = new Vector3(0f, 2.12f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            FontSize = 38,
            OutlineSize = 8,
            Modulate = Colors.White
        };
        AddChild(_overheadLabel);
    }

    private void RefreshLabel()
    {
        if (_overheadLabel == null) return;
        if (LiveState == null)
        {
            _overheadLabel.Text = Def.Name;
            return;
        }

        int pct = Mathf.RoundToInt(LiveState.StaminaRatio * 100f);
        _overheadLabel.Text = $"{Def.Name} ({pct}%)";
        _overheadLabel.Modulate = pct <= 35
            ? new Color(1.0f, 0.35f, 0.30f)
            : pct <= 65
                ? new Color(1.0f, 0.86f, 0.35f)
                : Colors.White;
    }

    private void BuildBlockHands(Color teamColor)
    {
        float tiltRad = Mathf.DegToRad(_blockTuning.PressTiltDegrees) * (int)Side;
        float handCenterY = Profile.StandingReach - _blockTuning.HandBoxHeightMeters * 0.25f;
        float forwardOffsetZ = -(int)Side * 0.18f;

        BlockHandsBody = new AnimatableBody3D
        {
            Name = "BlockHands",
            Position = new Vector3(0f, handCenterY, forwardOffsetZ),
            Rotation = new Vector3(tiltRad, 0f, 0f),
            SyncToPhysics = false,
            PhysicsMaterialOverride = new PhysicsMaterial
            {
                Bounce = Profile.BlockStiffness,
                Friction = 0.35f
            }
        };
        BlockHandsBody.AddToGroup("block_hands");
        BlockHandsBody.SetMeta("owner_agent", this);

        var boxSize = new Vector3(
            _blockTuning.HandBoxWidthMeters,
            _blockTuning.HandBoxHeightMeters,
            _blockTuning.HandBoxThicknessMeters
        );

        _blockCollider = new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = boxSize },
            Disabled = true
        };
        BlockHandsBody.AddChild(_blockCollider);

        _blockVisual = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = boxSize },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(teamColor.R, teamColor.G, teamColor.B, 0.42f),
                EmissionEnabled = true,
                Emission = teamColor * 0.45f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        BlockHandsBody.AddChild(_blockVisual);

        AddChild(BlockHandsBody);
    }

    public void SetDebugHitboxVisible(bool visible)
    {
        _debugHitboxVisible = visible;
        _blockVisual.Visible = IsBlocking && _debugHitboxVisible;
    }

    public void SetMoveTarget(Vector3 target, bool applyReactionDelay)
    {
        var flatTarget = new Vector3(target.X, 0f, target.Z);
        if (applyReactionDelay && flatTarget.DistanceTo(_moveTarget) > 0.65f)
            _reactionTimer = Profile.ReactionDelaySec;

        _moveTarget = flatTarget;
    }

    public void TriggerJump(bool asBlock = false)
    {
        if (!IsGrounded) return;
        LiveState?.DrainStamina(_staminaTuning.JumpCost);
        RefreshProfile();
        Velocity = new Vector3(Velocity.X, Profile.JumpVelocity(_gravity), Velocity.Z);
        SetBlockActive(asBlock);
    }

    public void TeleportTo(Vector3 pos)
    {
        GlobalPosition = new Vector3(pos.X, 0f, pos.Z);
        _moveTarget = GlobalPosition;
        Velocity = Vector3.Zero;
        _reactionTimer = 0f;
        SetBlockActive(false);
    }

    private void SetBlockActive(bool active)
    {
        IsBlocking = active;
        _blockCollider.Disabled = !active;
        _blockVisual.Visible = active && _debugHitboxVisible;
    }

    public float CurrentReachHeight => Profile.StandingReach + GlobalPosition.Y;

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;

        if (_reactionTimer > 0f)
            _reactionTimer = MathF.Max(0f, _reactionTimer - dt);

        Vector3 vel = Velocity;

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

        if (!IsGrounded || vel.Y > 0f)
            vel.Y -= _gravity * dt;

        Vector3 nextPos = GlobalPosition + vel * dt;

        float minNetClearance = 0.35f;
        if (Side == CourtSide.TeamA && nextPos.Z > -minNetClearance)
            nextPos.Z = -minNetClearance;
        else if (Side == CourtSide.TeamB && nextPos.Z < minNetClearance)
            nextPos.Z = minNetClearance;

        if (nextPos.Y <= 0f)
        {
            nextPos.Y = 0f;
            vel.Y = 0f;
            if (IsBlocking)
                SetBlockActive(false);
        }

        GlobalPosition = nextPos;
        Velocity = vel;
    }
}
