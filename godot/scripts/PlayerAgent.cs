using Godot;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// Physical player agent driven directly by Spiker.Core.Players.PhysicalProfile and Spiker.Core.Animation.RigPoseSolver:
/// articulated 12-joint arms/legs, SwingFactor backswing, LoadDepthFactor jump crouch, progressive Block arm spread
/// with dual Left/Right Jolt Block Hand hitboxes, and outstretched Dive/Pass/Strike limb contact points.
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
    public bool CanJump => IsGrounded && _jumpCooldownTimer <= 0f && _recoveryTimer <= 0f;
    public bool IsBlocking { get; private set; }
    public bool IsFrontRow { get; private set; } = true;
    public bool WasFakedOut => _wasFakedOut;
    public bool CanDoubleJumpNow => _wasFakedOut && !_usedDoubleJumpThisRally && Profile.CanQuickRejump;
    public float TakeoffMomentum01 { get; private set; }
    public float CurrentApproachMomentum01 => JumpTiming.ComputeApproachMomentum01(
        new Vec3(Velocity.X, 0f, Velocity.Z), Side, Profile, _isCurvedApproach);
    public float RecoveryRemainingSec => _recoveryTimer;
    public PlayerPoseAction PoseAction { get; private set; } = PlayerPoseAction.Idle;
    public bool IsSwingActive => PoseAction == PlayerPoseAction.SpikeSwing;
    public bool HasSwingFinished => PoseAction == PlayerPoseAction.SpikeFollowThrough;
    public RigConfig RigConfig { get; private set; } = RigConfig.Default;

    public AnimatableBody3D BlockHandsBody => _rig.LeftBlockHandBody;
    public Vector3 StrikeHandWorldPos => _rig.GetStrikeHandWorldPos();
    public Vector3 PassPlatformWorldPos => _rig.GetPassPlatformWorldPos();
    public Vector3 SetHandsWorldPos => _rig.GetSetHandsWorldPos();
    public Vector3 BlockWallCenterWorldPos => _rig.GetBlockWallCenterWorldPos();

    private ProceduralPlayerRig _rig = null!;
    private Label3D _overheadLabel = null!;
    private IReadOnlyList<PlayerAgent>? _teammates;
    private Vector3 _moveTarget;
    private Vector3 _lookTargetPos = new(0f, 2.4f, 0f);
    private bool _isCurvedApproach;
    private FootworkDecision _lastFootwork;
    private readonly Queue<Vector3> _moveWaypoints = new();
    private float _reactionTimer;
    private float _recoveryTimer;
    private float _jumpCooldownTimer;
    private float _timeSinceLastLanding = 99f;
    private bool _wasAirborne;
    private bool _wasFakedOut;
    private bool _usedDoubleJumpThisRally;
    private float _poseHoldTimer;
    private float _actionTimer;
    private float _moveCyclePhase;
    private float _facingYawRad;
    private float _gravity = 9.81f;
    private bool _debugHitboxVisible = true;
    private bool _aiSightVisible = true;
    private string _calloutTag = "";
    private float _calloutTimer;
    private CourtSpec _court = CourtSpec.Default4v4;
    private BlockTuning _blockTuning = BlockTuning.Default;
    private StaminaTuning _staminaTuning = StaminaTuning.Default;
    private StatScalingConfig _statScaling = StatScalingConfig.Default;
    private const float MinTeammateSpacingMeters = 1.15f;
    private const float HardBodySpacingMeters = 0.64f;
    private const float SidestepAvoidRadiusMeters = 1.35f;
    private const float WaypointAdvanceDistMeters = 0.48f;
    private const float QuickRejumpWindowSec = 0.90f;

    public void SetTeammates(IReadOnlyList<PlayerAgent> teammates) => _teammates = teammates;
    public void SetLookTarget(Vector3 ballWorldPos) => _lookTargetPos = ballWorldPos;
    public void SetCurvedApproach(bool isCurved) => _isCurvedApproach = isCurved;

    public void MarkFakedOut()
    {
        _wasFakedOut = true;
        if (IsGrounded && CanDoubleJumpNow && _jumpCooldownTimer > Profile.ReflexRejumpRecoverySec)
            _jumpCooldownTimer = Profile.ReflexRejumpRecoverySec;
    }

    public void ResetRallyJumpFlags()
    {
        _wasFakedOut = false;
        _usedDoubleJumpThisRally = false;
        _isCurvedApproach = false;
        TakeoffMomentum01 = 0f;
    }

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
        StaminaTuning? staminaTuning = null,
        RigConfig? rigConfig = null,
        StatScalingConfig? statScaling = null)
    {
        Def = def;
        LiveState = liveState;
        _staminaTuning = staminaTuning ?? StaminaTuning.Default;
        _statScaling = statScaling ?? StatScalingConfig.Default;
        RigConfig = rigConfig ?? RigConfig.Default;
        Profile = (LiveState?.LiveStats ?? def.Stats).ToPhysicalProfile(_statScaling);
        Side = side;
        RosterIndex = rosterIndex;
        _gravity = gravity;
        _blockTuning = blockTuning ?? BlockTuning.Default;
        _facingYawRad = DefaultNetFacingYaw();

        Name = def.Id;
        GlobalPosition = new Vector3(startPos.X, 0f, startPos.Z);
        _moveTarget = GlobalPosition;

        BuildVisuals(teamColor);
        RefreshLabel();
        UpdateRigPose(0f);
    }

    private float DefaultNetFacingYaw() => Side == CourtSide.TeamA ? 0f : MathF.PI;

    public void SetFrontRow(bool isFrontRow)
    {
        IsFrontRow = isFrontRow;
        RefreshLabel();
    }

    public void TriggerDiveRecovery(Vector3? towardBallPos = null)
    {
        // Driven strictly by LiveState.LiveStats (Agility + Flexibility + Stamina fatigue) via StatScalingConfig
        RefreshProfile();
        _recoveryTimer = Profile.DiveRecoverySec;
        if (towardBallPos.HasValue)
            FaceToward(towardBallPos.Value);

        SetPoseAction(PlayerPoseAction.DiveReach, _recoveryTimer);
        RefreshLabel();
    }

    public void TriggerPassPose(Vector3 towardBallPos)
    {
        FaceToward(towardBallPos);
        SetPoseAction(PlayerPoseAction.PassPlatform, 0.28f);
    }

    public void TriggerSetPose()
    {
        _facingYawRad = DefaultNetFacingYaw();
        SetPoseAction(PlayerPoseAction.SetHands, 0.30f);
    }

    public void TriggerJumpLoad()
    {
        if (!IsGrounded || _recoveryTimer > 0f) return;
        SetPoseAction(PlayerPoseAction.JumpLoad, Profile.JumpLoadLeadSec);
    }

    public void TriggerSpikeSwing()
    {
        _facingYawRad = DefaultNetFacingYaw();
        SetPoseAction(PlayerPoseAction.SpikeSwing, Profile.SwingStrikeDurationSec + Profile.SwingFollowDurationSec);
    }

    public Vector3 GetBlockWallLocalHit(Vector3 worldHitPos)
    {
        // Transform hit point into character-local space centered on the spread dual-hand block wall
        Vector3 wallCenterLocal = (_rig.LeftBlockHandBody.Position + _rig.RightBlockHandBody.Position) * 0.5f;
        Vector3 hitLocal = _rig.ToLocal(worldHitPos);
        return hitLocal - wallCenterLocal;
    }

    public void RefreshProfile()
    {
        if (LiveState == null) return;
        Profile = LiveState.LiveStats.ToPhysicalProfile(_statScaling);
        RefreshLabel();
    }

    public void OnHitBall()
    {
        LiveState?.DrainActionStamina(_staminaTuning.HitCost);
        RefreshProfile();
    }

    private void BuildVisuals(Color teamColor)
    {
        _rig = new ProceduralPlayerRig { Name = "PlayerRig" };
        AddChild(_rig);
        _rig.Initialize(this, teamColor, Profile.BlockStiffness, RigConfig);
        _rig.Rotation = new Vector3(0f, _facingYawRad, 0f);
        _rig.SetDebugHitboxVisible(_debugHitboxVisible);

        _overheadLabel = new Label3D
        {
            Text = Def.Name,
            Position = new Vector3(0f, 2.22f, 0f),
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
                "MINUS!" => new Color(1.0f, 0.88f, 0.18f),
                "WHIFF!" => new Color(1.0f, 0.30f, 0.20f),
                "SLIDE!" => new Color(0.95f, 0.45f, 1.0f),
                "DUMP!" => new Color(1.0f, 0.78f, 0.16f),
                "TOOL!" => new Color(1.0f, 0.72f, 0.22f),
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

    public void SetDebugHitboxVisible(bool visible)
    {
        _debugHitboxVisible = visible;
        _rig?.SetDebugHitboxVisible(visible);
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

    public bool TriggerJump(bool asBlock = false, float forwardImpulse = 0f)
    {
        if (!CanJump) return false;

        bool isDoubleJump = _timeSinceLastLanding < QuickRejumpWindowSec && CanDoubleJumpNow;
        float costMult = isDoubleJump ? Profile.ReflexRejumpStaminaCostMult : 1.0f;
        LiveState?.DrainActionStamina(_staminaTuning.JumpCost * costMult);
        RefreshProfile();

        // Real kinetic approach momentum -> vertical jump height transfer (blockers jump from standing vertical)
        float mom01 = asBlock ? 0f : CurrentApproachMomentum01;
        TakeoffMomentum01 = mom01;
        float velScale = isDoubleJump ? MathF.Sqrt(Profile.ReflexRejumpHeightScale) : 1.0f;
        float jumpVelY = JumpTiming.ComputeEffectiveJumpVelocity(Profile, mom01, _gravity) * velScale;

        float xVel;
        float zVel;
        if (asBlock)
        {
            xVel = Velocity.X * 0.25f;
            zVel = Velocity.Z * 0.15f;
        }
        else if (forwardImpulse > 0f)
        {
            // Legal FIVB Back-Row Pipe athletic broad jump carrying forward across the 3m line
            xVel = Velocity.X * 0.55f;
            float netDir = -(int)Side;
            zVel = netDir * MathF.Max(MathF.Abs(Velocity.Z), forwardImpulse);
        }
        else
        {
            // Front-Row athletic forward momentum carry (clamped safely from crossing the net in _PhysicsProcess)
            xVel = Velocity.X * 0.45f;
            zVel = Velocity.Z * _statScaling.FrontRowAirCarryScale;
        }

        Velocity = new Vector3(xVel, jumpVelY, zVel);
        _wasAirborne = true;
        _isCurvedApproach = false;
        _facingYawRad = DefaultNetFacingYaw();
        SetBlockActive(asBlock);
        SetPoseAction(asBlock ? PlayerPoseAction.BlockReach : PlayerPoseAction.SpikeWindup, 0f);
        if (isDoubleJump)
        {
            _usedDoubleJumpThisRally = true;
            _wasFakedOut = false;
            SetCalloutTag("DOUBLE JUMP!", 1.15f);
        }
        return isDoubleJump;
    }

    public void TeleportTo(Vector3 pos)
    {
        GlobalPosition = new Vector3(pos.X, 0f, pos.Z);
        _moveTarget = GlobalPosition;
        _moveWaypoints.Clear();
        Velocity = Vector3.Zero;
        _reactionTimer = 0f;
        _recoveryTimer = 0f;
        _jumpCooldownTimer = 0f;
        _timeSinceLastLanding = 99f;
        _wasAirborne = false;
        _wasFakedOut = false;
        _usedDoubleJumpThisRally = false;
        _isCurvedApproach = false;
        TakeoffMomentum01 = 0f;
        _poseHoldTimer = 0f;
        _actionTimer = 0f;
        _calloutTag = "";
        _calloutTimer = 0f;
        _facingYawRad = DefaultNetFacingYaw();
        PoseAction = PlayerPoseAction.Idle;
        SetBlockActive(false);
        RefreshLabel();
        UpdateRigPose(0f);
    }

    private void SetPoseAction(PlayerPoseAction action, float holdDurationSec)
    {
        PoseAction = action;
        _actionTimer = 0f;
        _poseHoldTimer = holdDurationSec;
    }

    private void FaceToward(Vector3 worldPos)
    {
        float dx = worldPos.X - GlobalPosition.X;
        float dz = worldPos.Z - GlobalPosition.Z;
        if (dx * dx + dz * dz > 0.01f)
            _facingYawRad = MathF.Atan2(dx, dz);
    }

    private void SetBlockActive(bool active)
    {
        IsBlocking = active;
        _rig?.SetBlockActive(active);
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
            if (_recoveryTimer <= 0f)
                RefreshLabel();
        }

        if (_jumpCooldownTimer > 0f)
            _jumpCooldownTimer = MathF.Max(0f, _jumpCooldownTimer - dt);

        if (IsGrounded)
            _timeSinceLastLanding = MathF.Min(99f, _timeSinceLastLanding + dt);

        if (_poseHoldTimer > 0f)
            _poseHoldTimer = MathF.Max(0f, _poseHoldTimer - dt);

        Vector3 vel = Velocity;
        Vector3 toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
        float dist = toTarget.Length();

        if (IsGrounded)
        {
            if (_reactionTimer <= 0f && _recoveryTimer <= 0f)
            {
                while (_moveWaypoints.Count > 0 && dist <= WaypointAdvanceDistMeters)
                {
                    _moveTarget = _moveWaypoints.Dequeue();
                    toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
                    dist = toTarget.Length();
                }

                Vector3 moveDir = dist > 0.06f ? toTarget / dist : Vector3.Zero;
                _lastFootwork = LocomotionSolver.EvaluateFootwork(
                    GlobalPosition.ToCore(),
                    moveDir.ToCore(),
                    dist,
                    _lookTargetPos.ToCore(),
                    Side,
                    IsBlocking,
                    _isCurvedApproach,
                    _court,
                    Profile,
                    _statScaling);

                Vector3 desiredVel = Vector3.Zero;
                if (dist > 0.06f)
                {
                    float maxGaitSpeed = Profile.MaxRunSpeed * _lastFootwork.SpeedMultiplier;
                    float targetSpeed = _moveWaypoints.Count > 0
                        ? maxGaitSpeed
                        : MathF.Min(maxGaitSpeed, MathF.Sqrt(2f * Profile.Acceleration * dist));
                    desiredVel = moveDir * targetSpeed;
                }

                // Predictive tangential sidestep + personal-space separation so teammates smoothly walk around each other
                if (!IsBlocking && _teammates != null)
                    desiredVel += ComputeSeparation(desiredVel, isNearTarget: dist <= 0.18f);

                Vector3 horizVel = new Vector3(vel.X, 0f, vel.Z);
                Vector3 nextHoriz = horizVel.MoveToward(desiredVel, Profile.Acceleration * dt);
                vel.X = nextHoriz.X;
                vel.Z = nextHoriz.Z;
            }
            else
            {
                _lastFootwork = LocomotionSolver.EvaluateFootwork(
                    GlobalPosition.ToCore(), Vec3.Zero, 0f, _lookTargetPos.ToCore(),
                    Side, IsBlocking, false, _court, Profile, _statScaling);
                vel.X = Mathf.MoveToward(vel.X, 0f, Profile.Acceleration * dt);
                vel.Z = Mathf.MoveToward(vel.Z, 0f, Profile.Acceleration * dt);
            }
        }
        else
        {
            // Keep head look-at tracking the live ball while preserving ballistic mid-air horizontal carry
            _lastFootwork = LocomotionSolver.EvaluateFootwork(
                GlobalPosition.ToCore(), Vec3.Zero, 0f, _lookTargetPos.ToCore(),
                Side, IsBlocking, false, _court, Profile, _statScaling);
        }

        if (!IsGrounded || vel.Y > 0f)
            vel.Y -= _gravity * dt;

        Vector3 nextPos = GlobalPosition + vel * dt;

        // Hard shoulder-to-shoulder non-overlap guarantee so two agents never clip through each other at the net
        if (_teammates != null)
            nextPos = ResolveBodyOverlap(nextPos);

        float minNetClearance = 0.35f;
        if (Side == CourtSide.TeamA && nextPos.Z > -minNetClearance)
            nextPos.Z = -minNetClearance;
        else if (Side == CourtSide.TeamB && nextPos.Z < minNetClearance)
            nextPos.Z = minNetClearance;

        if (nextPos.Y > 0.05f)
            _wasAirborne = true;

        if (nextPos.Y <= 0f)
        {
            nextPos.Y = 0f;
            vel.Y = 0f;
            if (IsBlocking)
                SetBlockActive(false);

            if (_wasAirborne)
            {
                _wasAirborne = false;
                TakeoffMomentum01 = 0f;
                // Normal landings enforce full stat-scaled LandingRecoverySec; only a faked-out fresh Elite triggers instant reflex crouch!
                float cooldown = CanDoubleJumpNow ? Profile.ReflexRejumpRecoverySec : Profile.LandingRecoverySec;
                _jumpCooldownTimer = cooldown;
                _timeSinceLastLanding = 0f;
                if (_recoveryTimer <= 0f)
                    SetPoseAction(PlayerPoseAction.JumpLoad, MathF.Min(Profile.JumpLoadLeadSec, cooldown * 0.85f));
            }
        }

        GlobalPosition = nextPos;
        Velocity = vel;

        UpdateRigPose(dt);
    }

    private void UpdateRigPose(float dt)
    {
        if (_rig == null) return;

        float horizSpeed = MathF.Sqrt(Velocity.X * Velocity.X + Velocity.Z * Velocity.Z);
        _actionTimer += dt;
        _moveCyclePhase += dt * RigConfig.RunStrideFreqRad * System.Math.Clamp(horizSpeed / RigConfig.MinMaxRunSpeedRef, 0.2f, 1.35f);

        // State machine transitions driven by live physical motion + Pro Footwork gait
        if (_recoveryTimer > 0f)
        {
            if (PoseAction != PlayerPoseAction.DiveReach)
                SetPoseAction(PlayerPoseAction.DiveReach, _recoveryTimer);
        }
        else if (IsBlocking)
        {
            if (PoseAction != PlayerPoseAction.BlockReach)
                SetPoseAction(PlayerPoseAction.BlockReach, 0f);
        }
        else if (PoseAction == PlayerPoseAction.SpikeSwing)
        {
            if (_actionTimer >= Profile.SwingStrikeDurationSec)
                SetPoseAction(PlayerPoseAction.SpikeFollowThrough, Profile.SwingFollowDurationSec);
        }
        else if (PoseAction == PlayerPoseAction.SpikeFollowThrough && _poseHoldTimer > 0f)
        {
            // Hold follow-through briefly after contact
        }
        else if (!IsGrounded)
        {
            if (PoseAction != PlayerPoseAction.SpikeWindup && PoseAction != PlayerPoseAction.Airborne)
                SetPoseAction(PlayerPoseAction.Airborne, 0f);
        }
        else if (_poseHoldTimer > 0f && (PoseAction == PlayerPoseAction.PassPlatform || PoseAction == PlayerPoseAction.SetHands || PoseAction == PlayerPoseAction.JumpLoad))
        {
            // Hold active ground skill pose
        }
        else if (horizSpeed > 0.40f)
        {
            var movePose = _lastFootwork.Gait switch
            {
                MovementGait.Backpedal => PlayerPoseAction.Backpedal,
                MovementGait.SideShuffleLeft => PlayerPoseAction.SideShuffleLeft,
                MovementGait.SideShuffleRight => PlayerPoseAction.SideShuffleRight,
                _ => PlayerPoseAction.Run
            };
            if (PoseAction != movePose)
                SetPoseAction(movePose, 0f);
        }
        else
        {
            if (PoseAction != PlayerPoseAction.Idle)
                SetPoseAction(PlayerPoseAction.Idle, 0f);
        }

        // Smooth pro facing yaw: watch ball/court via LocomotionSolver (never turn back during normal transitions!)
        float targetYaw = DefaultNetFacingYaw();
        if (PoseAction == PlayerPoseAction.DiveReach || PoseAction == PlayerPoseAction.PassPlatform)
            targetYaw = _facingYawRad;
        else if (PoseAction is PlayerPoseAction.Idle or PlayerPoseAction.Run or PlayerPoseAction.Backpedal
            or PlayerPoseAction.SideShuffleLeft or PlayerPoseAction.SideShuffleRight or PlayerPoseAction.JumpLoad)
            targetYaw = _lastFootwork.TargetFacingYawRad;

        if (dt > 0f)
            _facingYawRad = Mathf.LerpAngle(_facingYawRad, targetYaw, MathF.Min(1f, dt * 14f));
        else
            _facingYawRad = targetYaw;

        _rig.Rotation = new Vector3(0f, _facingYawRad, 0f);

        var poseInput = new RigPoseInput(
            Action: PoseAction,
            ActionElapsedSec: _actionTimer,
            MoveCyclePhase: _moveCyclePhase,
            HorizontalSpeed: horizSpeed,
            VerticalVelocity: Velocity.Y,
            FacingYawRad: _facingYawRad,
            SwingFactor: Profile.SwingFactor,
            LoadDepthFactor: Profile.LoadDepthFactor,
            DiveReachMeters: Profile.DiveReach,
            BlockPressTiltDeg: Profile.BlockPressTiltDeg,
            IsRightHanded: (RosterIndex % 2 == 0),
            BlockSpreadDurationSec: Profile.BlockSpreadDurationSec,
            SwingStrikeDurationSec: Profile.SwingStrikeDurationSec,
            SwingWindupDurationSec: Profile.SwingWindupDurationSec,
            SwingFollowDurationSec: Profile.SwingFollowDurationSec,
            DiveExtendDurationSec: Profile.DiveExtendDurationSec,
            HeadLookYawRad: _lastFootwork.HeadLookYawRad,
            HeadLookPitchRad: _lastFootwork.HeadLookPitchRad
        );
        var pose = RigPoseSolver.Solve(poseInput, RigConfig);
        _rig.ApplyPose(pose, PoseAction, Profile.BlockPressTiltDeg);
    }

    private Vector3 ComputeSeparation(Vector3 desiredVel, bool isNearTarget)
    {
        if (_teammates == null) return Vector3.Zero;
        Vector3 steer = Vector3.Zero;
        foreach (var mate in _teammates)
        {
            if (mate == this) continue;
            Vector3 diff = new Vector3(GlobalPosition.X - mate.GlobalPosition.X, 0f, GlobalPosition.Z - mate.GlobalPosition.Z);
            float d = diff.Length();
            if (d >= SidestepAvoidRadiusMeters) continue;

            Vector3 normal = d > 0.001f
                ? diff / d
                : new Vector3(RosterIndex < mate.RosterIndex ? -1f : 1f, 0f, 0f);

            // 1. Predictive tangential sidestep when walking toward a teammate (avoids head-on chest bumps at the net!)
            float closingSpeed = desiredVel.Dot(-normal);
            if (closingSpeed > 0.25f)
            {
                float avoidFactor = (SidestepAvoidRadiusMeters - d) / SidestepAvoidRadiusMeters;
                Vector3 tangent = new Vector3(-normal.Z, 0f, normal.X);
                // Deterministic pass-side choice: step away from the net if both are near the net, else split by RosterIndex
                float awayFromNetZ = (int)Side; // -1 for TeamA, +1 for TeamB
                float sideSign = MathF.Abs(tangent.Z) > 0.25f
                    ? (tangent.Z * awayFromNetZ >= 0f ? 1f : -1f)
                    : (RosterIndex < mate.RosterIndex ? 1f : -1f);
                steer += tangent * (sideSign * avoidFactor * MathF.Min(Profile.MaxRunSpeed * 0.85f, closingSpeed * 1.15f));
            }

            // 2. Smooth radial personal space (damped once safely outside HardBodySpacing while idle so players don't jitter)
            float radialLimit = isNearTarget ? HardBodySpacingMeters * 1.25f : MinTeammateSpacingMeters;
            if (d < radialLimit)
            {
                float strength = (radialLimit - d) / radialLimit;
                float weight = isNearTarget ? 0.45f : 0.65f;
                steer += normal * (strength * Profile.MaxRunSpeed * weight);
            }
        }
        return steer;
    }

    private Vector3 ResolveBodyOverlap(Vector3 candidatePos)
    {
        if (_teammates == null) return candidatePos;
        Vector3 pos = candidatePos;
        foreach (var mate in _teammates)
        {
            if (mate == this) continue;
            if (MathF.Abs(pos.Y - mate.GlobalPosition.Y) > 1.25f) continue;

            float dx = pos.X - mate.GlobalPosition.X;
            float dz = pos.Z - mate.GlobalPosition.Z;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d < HardBodySpacingMeters)
            {
                float nx = d > 0.001f ? dx / d : (RosterIndex < mate.RosterIndex ? -1f : 1f);
                float nz = d > 0.001f ? dz / d : 0f;
                float push = (HardBodySpacingMeters - d) * 0.52f;
                pos.X += nx * push;
                pos.Z += nz * push;
            }
        }
        return pos;
    }
}
