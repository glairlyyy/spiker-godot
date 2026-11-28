using Godot;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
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
    public bool IsFrontRow { get; private set; } = true;
    public float RecoveryRemainingSec => _recoveryTimer;
    public AnimatableBody3D BlockHandsBody { get; private set; } = null!;

    private CollisionShape3D _blockCollider = null!;
    private MeshInstance3D _blockVisual = null!;
    private Node3D _bodyVisualRoot = null!;
    private Label3D _overheadLabel = null!;
    private IReadOnlyList<PlayerAgent>? _teammates;
    private Vector3 _moveTarget;
    private readonly Queue<Vector3> _moveWaypoints = new();
    private float _reactionTimer;
    private float _recoveryTimer;
    private float _gravity = 9.81f;
    private bool _debugHitboxVisible = true;
    private bool _aiSightVisible = true;
    private string _calloutTag = "";
    private float _calloutTimer;
    private BlockTuning _blockTuning = BlockTuning.Default;
    private StaminaTuning _staminaTuning = StaminaTuning.Default;
    private const float MinTeammateSpacingMeters = 1.15f;
    private const float WaypointAdvanceDistMeters = 0.48f;

    public void SetTeammates(IReadOnlyList<PlayerAgent> teammates) => _teammates = teammates;

    public void SetAiSightVisible(bool visible)
    {
        _aiSightVisible = visible;
        RefreshLabel();
    }

    public void SetCalloutTag(string tag, float durationSec = 0.95f)
    {
        _calloutTag = tag;
        _calloutTimer = durationSec;
        RefreshLabel();
    }

    public void ClearCalloutTag()
    {
        if (string.IsNullOrEmpty(_calloutTag)) return;
        _calloutTag = "";
        _calloutTimer = 0f;
        RefreshLabel();
    }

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

    public void SetFrontRow(bool isFrontRow)
    {
        IsFrontRow = isFrontRow;
        RefreshLabel();
    }

    public void TriggerDiveRecovery()
    {
        // Faster recovery for higher Agility & Flexibility (0.38s..0.72s)
        float agiFlexNorm = ((Def.Stats.Agility + Def.Stats.Flexibility) * 0.5f - PlayerStats.MinStat)
            / (PlayerStats.MaxStat - PlayerStats.MinStat);
        _recoveryTimer = Mathf.Clamp(0.72f - 0.34f * agiFlexNorm, 0.35f, 0.75f);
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
        _bodyVisualRoot = new Node3D { Name = "BodyVisual" };
        AddChild(_bodyVisualRoot);

        var body = new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.24f, Height = 1.45f },
            Position = new Vector3(0f, 0.725f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = teamColor, Roughness = 0.6f }
        };
        _bodyVisualRoot.AddChild(body);

        var head = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.17f, Height = 0.34f },
            Position = new Vector3(0f, 1.62f, 0f),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.88f, 0.80f), Roughness = 0.55f }
        };
        _bodyVisualRoot.AddChild(head);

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
        string rowTag = IsFrontRow ? "[F]" : "[B]";
        string diveTag = _recoveryTimer > 0f ? " DIVE" : "";
        string sightTag = (_aiSightVisible && !string.IsNullOrEmpty(_calloutTag)) ? $" [{_calloutTag}]" : "";

        if (LiveState == null)
        {
            _overheadLabel.Text = $"{rowTag} {Def.Name}{diveTag}{sightTag}";
            return;
        }

        int pct = Mathf.RoundToInt(LiveState.StaminaRatio * 100f);
        _overheadLabel.Text = $"{rowTag} {Def.Name} ({pct}%){diveTag}{sightTag}";

        if (!string.IsNullOrEmpty(sightTag))
        {
            _overheadLabel.Modulate = _calloutTag switch
            {
                "MINE!" => new Color(0.24f, 1.0f, 0.48f),
                "DECOY!" => new Color(0.35f, 0.90f, 1.0f),
                "FAKED!" => new Color(1.0f, 0.36f, 0.22f),
                "SEAM?" => new Color(1.0f, 0.92f, 0.28f),
                _ => Colors.White
            };
            return;
        }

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

    public bool IsReacting => _reactionTimer > 0f;

    public void SetMoveTarget(Vector3 target, bool applyReactionDelay, float extraReactionDelaySec = 0f)
    {
        _moveWaypoints.Clear();
        var flatTarget = new Vector3(target.X, 0f, target.Z);
        if (applyReactionDelay && flatTarget.DistanceTo(_moveTarget) > 0.65f)
            _reactionTimer = MathF.Max(_reactionTimer, Profile.ReactionDelaySec + extraReactionDelaySec);
        else if (extraReactionDelaySec > 0f)
            _reactionTimer = MathF.Max(_reactionTimer, extraReactionDelaySec);

        _moveTarget = flatTarget;
    }

    public void SetMoveWaypoints(IReadOnlyList<Vec3> waypoints, bool applyReactionDelay = false)
    {
        _moveWaypoints.Clear();
        if (waypoints == null || waypoints.Count == 0)
            return;

        for (int i = 0; i < waypoints.Count; i++)
            _moveWaypoints.Enqueue(new Vector3(waypoints[i].X, 0f, waypoints[i].Z));

        var first = _moveWaypoints.Dequeue();
        if (applyReactionDelay && first.DistanceTo(_moveTarget) > 0.65f)
            _reactionTimer = MathF.Max(_reactionTimer, Profile.ReactionDelaySec);
        _moveTarget = first;
    }

    public void TriggerJump(bool asBlock = false, float forwardImpulse = 0f)
    {
        if (!IsGrounded) return;
        LiveState?.DrainStamina(_staminaTuning.JumpCost);
        RefreshProfile();
        float zVel = Velocity.Z + -(int)Side * forwardImpulse;
        Velocity = new Vector3(Velocity.X, Profile.JumpVelocity(_gravity), zVel);
        SetBlockActive(asBlock);
    }

    public void TeleportTo(Vector3 pos)
    {
        GlobalPosition = new Vector3(pos.X, 0f, pos.Z);
        _moveTarget = GlobalPosition;
        _moveWaypoints.Clear();
        Velocity = Vector3.Zero;
        _reactionTimer = 0f;
        _recoveryTimer = 0f;
        _calloutTag = "";
        _calloutTimer = 0f;
        if (_bodyVisualRoot != null) _bodyVisualRoot.Rotation = Vector3.Zero;
        SetBlockActive(false);
        RefreshLabel();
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

        if (_calloutTimer > 0f)
        {
            _calloutTimer = MathF.Max(0f, _calloutTimer - dt);
            if (_calloutTimer <= 0f && !string.IsNullOrEmpty(_calloutTag))
            {
                _calloutTag = "";
                RefreshLabel();
            }
        }

        if (_reactionTimer > 0f)
            _reactionTimer = MathF.Max(0f, _reactionTimer - dt);

        if (_recoveryTimer > 0f)
        {
            _recoveryTimer = MathF.Max(0f, _recoveryTimer - dt);
            // Visual dive/roll tilt while recovering on the floor
            float tilt = _recoveryTimer > 0f ? Mathf.DegToRad(58f) * -(int)Side : 0f;
            if (_bodyVisualRoot != null)
                _bodyVisualRoot.Rotation = new Vector3(Mathf.Lerp(_bodyVisualRoot.Rotation.X, tilt, dt * 14f), 0f, 0f);
            if (_recoveryTimer <= 0f)
                RefreshLabel();
        }
        else if (_bodyVisualRoot != null && MathF.Abs(_bodyVisualRoot.Rotation.X) > 0.01f)
        {
            _bodyVisualRoot.Rotation = new Vector3(Mathf.Lerp(_bodyVisualRoot.Rotation.X, 0f, dt * 14f), 0f, 0f);
        }

        Vector3 vel = Velocity;

        if (_reactionTimer <= 0f && _recoveryTimer <= 0f)
        {
            Vector3 toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
            float dist = toTarget.Length();

            while (_moveWaypoints.Count > 0 && dist <= WaypointAdvanceDistMeters)
            {
                _moveTarget = _moveWaypoints.Dequeue();
                toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
                dist = toTarget.Length();
            }

            Vector3 desiredVel = Vector3.Zero;

            if (dist > 0.06f)
            {
                float targetSpeed = _moveWaypoints.Count > 0
                    ? Profile.MaxRunSpeed
                    : MathF.Min(Profile.MaxRunSpeed, MathF.Sqrt(2f * Profile.Acceleration * dist));
                desiredVel = (toTarget / dist) * targetSpeed;
            }

            // Gentle personal-space separation so teammates never stack on top of each other (skipped during net Double Block)
            if (!IsBlocking && _teammates != null)
                desiredVel += ComputeSeparation();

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

    private Vector3 ComputeSeparation()
    {
        if (_teammates == null) return Vector3.Zero;
        Vector3 push = Vector3.Zero;
        foreach (var mate in _teammates)
        {
            if (mate == this) continue;
            Vector3 diff = new Vector3(GlobalPosition.X - mate.GlobalPosition.X, 0f, GlobalPosition.Z - mate.GlobalPosition.Z);
            float d = diff.Length();
            if (d > 0.001f && d < MinTeammateSpacingMeters)
            {
                float strength = (MinTeammateSpacingMeters - d) / MinTeammateSpacingMeters;
                push += (diff / d) * (strength * Profile.MaxRunSpeed * 0.65f);
            }
        }
        return push;
    }
}
