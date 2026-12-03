using Godot;
using Spiker.Core.AI;
using Spiker.Core.AI.Foundation;
using Spiker.Core.Animation;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// High-level idle posture state for an agent when not actively moving or performing a skill.
/// </summary>
public enum AgentIdleStance
{
    Ready = 0,
    Relaxed = 1,
    BetweenRally = 2
}

/// <summary>
/// Physical player agent driven directly by Spiker.Core.Players.PhysicalProfile, Layer-1 FoundationControl,
/// and Spiker.Core.Animation.RigPoseSolver: articulated 12-joint arms/legs, pro footwork gaits,
/// head look-at ball tracking, progressive Block arm spread with dual Jolt Block Hand hitboxes,
/// and kinetic approach momentum jump/strike transfer.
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
    public bool CanJump => IsGrounded && _jumpCooldownTimer <= 0f && _recoveryTimer <= 0f && (_actionDelayTimer <= 0f || CanDoubleJumpNow);
    public bool IsBlocking { get; private set; }
    public bool IsFrontRow { get; private set; } = true;
    public bool WasFakedOut => _wasFakedOut;
    public bool CanDoubleJumpNow => _wasFakedOut && !_usedDoubleJumpThisRally && Profile.CanQuickRejump;
    public float TakeoffMomentum01 { get; private set; }
    public float CurrentApproachMomentum01 => JumpTiming.ComputeApproachMomentum01(
        new Vec3(Velocity.X, 0f, Velocity.Z), Side, Profile, _isCurvedApproach);
    public float RecoveryRemainingSec
    {
        get
        {
            if (!IsGrounded && !_isSplitStepping)
            {
                float g = MathF.Max(0.1f, _gravity);
                float h = MathF.Max(0f, GlobalPosition.Y);
                float disc = Velocity.Y * Velocity.Y + 2f * g * h;
                float tAir = (Velocity.Y + MathF.Sqrt(MathF.Max(0f, disc))) / g;
                return tAir + Profile.LandingRecoverySec * _statScaling.LandingActionLockoutFraction;
            }
            return MathF.Max(_recoveryTimer, _actionDelayTimer);
        }
    }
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
    private bool _isWalkingBack;
    private AgentIdleStance _idleStance = AgentIdleStance.Relaxed;
    private bool _isSplitStepping;
    private float _pendingSplitStepDelaySec;
    private Vector3 _prevHorizVel;
    private float _smoothedLocalFwdAccel;
    private float _smoothedLocalLeftAccel;
    private float _totalTimeSec;
    private float _idlePhaseOffsetRad;
    private FootworkDecision _lastFootwork;
    private readonly Queue<Vector3> _moveWaypoints = new();
    private float _reactionTimer;
    private float _recoveryTimer;
    private float _actionDelayTimer;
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
    private const float WaypointAdvanceDistMeters = 0.48f;
    private const float QuickRejumpWindowSec = 0.90f;

    public void SetTeammates(IReadOnlyList<PlayerAgent> teammates) => _teammates = teammates;
    public void SetLookTarget(Vector3 ballWorldPos) => _lookTargetPos = ballWorldPos;
    public void SetCurvedApproach(bool isCurved) => _isCurvedApproach = isCurved;
    public void SetIdleStance(AgentIdleStance stance) => _idleStance = stance;

    public void SetWalkTarget(Vector3 target)
    {
        _moveWaypoints.Clear();
        _isCurvedApproach = false;
        _isWalkingBack = true;
        _idleStance = AgentIdleStance.BetweenRally;
        _moveTarget = new Vector3(target.X, 0f, target.Z);
    }

    public bool IsAtMoveTarget(float toleranceMeters)
    {
        float dx = _moveTarget.X - GlobalPosition.X;
        float dz = _moveTarget.Z - GlobalPosition.Z;
        return dx * dx + dz * dz <= toleranceMeters * toleranceMeters;
    }

    public void TriggerSplitStep(int seed)
    {
        if (!IsGrounded || _recoveryTimer > 0f || _actionDelayTimer > 0f || IsBlocking || _isWalkingBack || _isSplitStepping)
            return;

        RefreshProfile();
        var liveStats = LiveState?.LiveStats ?? Def.Stats;
        var plan = FoundationControl.ComputeSplitStep(liveStats, _gravity, seed, _statScaling);
        Velocity = new Vector3(Velocity.X * 0.5f, plan.HopVelocityY, Velocity.Z * 0.5f);
        _isSplitStepping = true;
        _pendingSplitStepDelaySec = plan.PostLandReactionDelaySec;
        SetPoseAction(PlayerPoseAction.SplitStep, plan.FlightDurationSec);
    }

    /// <summary>
    /// Captures a read-only Layer-0 snapshot of this agent for the pure C# AI pipeline.
    /// </summary>
    public AgentSnapshot ToSnapshot() => new(
        RosterIndex: RosterIndex,
        LiveDef: Def with { Stats = LiveState?.LiveStats ?? Def.Stats },
        Profile: Profile,
        Position: GlobalPosition.ToCore(),
        Velocity: Velocity.ToCore(),
        IsGrounded: IsGrounded,
        IsFrontRow: IsFrontRow,
        IsBlocking: IsBlocking,
        IsReacting: IsReacting,
        RecoveryRemainingSec: RecoveryRemainingSec,
        CurrentApproachMomentum01: CurrentApproachMomentum01,
        TakeoffMomentum01: TakeoffMomentum01,
        CanJump: CanJump,
        CanDoubleJumpNow: CanDoubleJumpNow,
        RigConfig: RigConfig);

    /// <summary>
    /// Executes a structured Layer-2/Layer-3 AgentIntent on this physical agent.
    /// Returns true if the intent triggered the faked-only DOUBLE JUMP! special skill.
    /// </summary>
    public bool ApplyIntent(AgentIntent intent)
    {
        bool triggeredDoubleJump = false;
        switch (intent.Kind)
        {
            case AgentIntentKind.MoveTo:
                SetCurvedApproach(intent.IsCurvedApproach);
                SetMoveTarget(intent.TargetSpot.ToGodot(), intent.ApplyReactionDelay, intent.ExtraReactionDelaySec);
                break;
            case AgentIntentKind.FollowWaypoints:
                SetCurvedApproach(intent.IsCurvedApproach);
                if (intent.Waypoints != null && intent.Waypoints.Count > 0)
                    SetMoveWaypoints(intent.Waypoints, intent.ApplyReactionDelay);
                else
                    SetMoveTarget(intent.TargetSpot.ToGodot(), intent.ApplyReactionDelay, intent.ExtraReactionDelaySec);
                break;
            case AgentIntentKind.JumpAttack:
                triggeredDoubleJump = TriggerJump(asBlock: false, forwardImpulse: intent.ForwardImpulse);
                break;
            case AgentIntentKind.JumpBlock:
                triggeredDoubleJump = TriggerJump(asBlock: true);
                break;
            case AgentIntentKind.JumpLoad:
                TriggerJumpLoad();
                break;
            case AgentIntentKind.Swing:
                TriggerSpikeSwing();
                break;
            case AgentIntentKind.Dive:
                TriggerDiveRecovery(intent.TargetSpot.ToGodot());
                break;
        }

        if (!string.IsNullOrEmpty(intent.CalloutTag) && !triggeredDoubleJump)
            SetCalloutTag(intent.CalloutTag, intent.CalloutDurationSec);
        return triggeredDoubleJump;
    }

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
        RigConfig = rigConfig ?? RigConfig.FromBodyProfile(def.EffectiveBody, _statScaling);
        Profile = (LiveState?.LiveStats ?? def.Stats).ToPhysicalProfile(_statScaling, def.EffectiveBody);
        Side = side;
        RosterIndex = rosterIndex;
        _gravity = gravity;
        _blockTuning = blockTuning ?? BlockTuning.Default;
        _facingYawRad = DefaultNetFacingYaw();
        _idlePhaseOffsetRad = ((int)side * 3 + rosterIndex) * 1.37f;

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

    public void TriggerPassPose(Vector3 towardBallPos, float incomingBallSpeedMps = 0f)
    {
        RefreshProfile();
        FaceToward(towardBallPos);
        float delay = Profile.ComputeReceiveRecoverySec(incomingBallSpeedMps, _statScaling);
        _actionDelayTimer = MathF.Max(_actionDelayTimer, delay);
        SetPoseAction(PlayerPoseAction.PassPlatform, MathF.Max(0.24f, delay));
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
        Profile = LiveState.LiveStats.ToPhysicalProfile(_statScaling, Def.EffectiveBody);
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
        _rig.Initialize(this, teamColor, Profile.BlockStiffness, RigConfig, Def);
        _rig.Rotation = new Vector3(0f, _facingYawRad, 0f);
        _rig.SetDebugHitboxVisible(_debugHitboxVisible);

        float labelY = RigConfig.HipsHeightMeters + RigConfig.TorsoLengthMeters + RigConfig.HeadRadiusMeters * 2.4f + 0.38f;
        _overheadLabel = new Label3D
        {
            Text = Def.Name,
            Position = new Vector3(0f, labelY, 0f),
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
        int heightCm = Mathf.RoundToInt(Def.EffectiveBody.HeightMeters * 100f);
        string diveTag = _recoveryTimer > 0f ? " DIVE" : "";
        string sightTag = (_aiSightVisible && !string.IsNullOrEmpty(_calloutTag)) ? $" [{_calloutTag}]" : "";

        if (LiveState == null)
        {
            _overheadLabel.Text = $"{rowTag} {Def.Name} {heightCm}cm{diveTag}{sightTag}";
            return;
        }

        int pct = Mathf.RoundToInt(LiveState.StaminaRatio * 100f);
        _overheadLabel.Text = $"{rowTag} {Def.Name} {heightCm}cm ({pct}%){diveTag}{sightTag}";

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
        _isWalkingBack = false;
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
        _isWalkingBack = false;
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
        _isWalkingBack = false;
        _isSplitStepping = false;
        _pendingSplitStepDelaySec = 0f;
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
        _prevHorizVel = Vector3.Zero;
        _smoothedLocalFwdAccel = 0f;
        _smoothedLocalLeftAccel = 0f;
        _reactionTimer = 0f;
        _recoveryTimer = 0f;
        _actionDelayTimer = 0f;
        _jumpCooldownTimer = 0f;
        _timeSinceLastLanding = 99f;
        _wasAirborne = false;
        _wasFakedOut = false;
        _usedDoubleJumpThisRally = false;
        _isCurvedApproach = false;
        _isWalkingBack = false;
        _isSplitStepping = false;
        _pendingSplitStepDelaySec = 0f;
        TakeoffMomentum01 = 0f;
        _poseHoldTimer = 0f;
        _actionTimer = 0f;
        _calloutTag = "";
        _calloutTimer = 0f;
        _facingYawRad = DefaultNetFacingYaw();
        PoseAction = _idleStance == AgentIdleStance.Ready ? PlayerPoseAction.Idle : PlayerPoseAction.RelaxedIdle;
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

        if (_actionDelayTimer > 0f)
            _actionDelayTimer = MathF.Max(0f, _actionDelayTimer - dt);

        if (_jumpCooldownTimer > 0f)
            _jumpCooldownTimer = MathF.Max(0f, _jumpCooldownTimer - dt);

        if (IsGrounded)
            _timeSinceLastLanding = MathF.Min(99f, _timeSinceLastLanding + dt);

        if (_poseHoldTimer > 0f)
            _poseHoldTimer = MathF.Max(0f, _poseHoldTimer - dt);

        _totalTimeSec += dt;

        Vector3 vel = Velocity;
        Vector3 toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
        float dist = toTarget.Length();

        var mateList = BuildTeammatePositions();
        if (IsGrounded)
        {
            if (_reactionTimer <= 0f && _recoveryTimer <= 0f && _actionDelayTimer <= 0f)
            {
                while (_moveWaypoints.Count > 0 && dist <= WaypointAdvanceDistMeters)
                {
                    _moveTarget = _moveWaypoints.Dequeue();
                    toTarget = new Vector3(_moveTarget.X - GlobalPosition.X, 0f, _moveTarget.Z - GlobalPosition.Z);
                    dist = toTarget.Length();
                }

                Vec3? nextWp = _moveWaypoints.Count > 0 ? _moveWaypoints.Peek().ToCore() : null;

                // Delegate all Layer-1 grounded footwork, corner rounding, accel/decel, and teammate separation to pure C# FoundationControl
                var motion = FoundationControl.StepGroundedMotion(
                    agentPos: GlobalPosition.ToCore(),
                    currentVel: vel.ToCore(),
                    targetPos: _moveTarget.ToCore(),
                    hasMoreWaypoints: _moveWaypoints.Count > 0,
                    ballPos: _lookTargetPos.ToCore(),
                    rosterIndex: RosterIndex,
                    side: Side,
                    isBlocking: IsBlocking,
                    isCurvedApproach: _isCurvedApproach,
                    dt: dt,
                    court: _court,
                    profile: Profile,
                    teammates: mateList,
                    scaling: _statScaling,
                    nextWaypoint: nextWp,
                    previousGait: _lastFootwork.Gait,
                    rigConfig: RigConfig,
                    isWalking: _isWalkingBack);

                _lastFootwork = motion.Footwork;
                vel.X = motion.DesiredVelocity.X;
                vel.Z = motion.DesiredVelocity.Z;
            }
            else
            {
                _lastFootwork = FoundationControl.EvaluateFootwork(
                    GlobalPosition.ToCore(), Vec3.Zero, 0f, _lookTargetPos.ToCore(),
                    Side, IsBlocking, false, _court, Profile, _statScaling,
                    _lastFootwork.Gait, RigConfig, _isWalkingBack);
                vel.X = Mathf.MoveToward(vel.X, 0f, Profile.Deceleration * dt);
                vel.Z = Mathf.MoveToward(vel.Z, 0f, Profile.Deceleration * dt);
            }
        }
        else
        {
            // Keep head look-at tracking the live ball while preserving ballistic mid-air horizontal carry
            _lastFootwork = FoundationControl.EvaluateFootwork(
                GlobalPosition.ToCore(), Vec3.Zero, 0f, _lookTargetPos.ToCore(),
                Side, IsBlocking, false, _court, Profile, _statScaling,
                _lastFootwork.Gait, RigConfig, false);
        }

        if (!IsGrounded || vel.Y > 0f)
            vel.Y -= _gravity * dt;

        Vector3 nextPos = FoundationControl.ResolveBodyOverlapAndNetClamp(
            (GlobalPosition + vel * dt).ToCore(), RosterIndex, Side, mateList).ToGodot();

        if (nextPos.Y > 0.05f && !_isSplitStepping)
            _wasAirborne = true;

        if (nextPos.Y <= 0f)
        {
            nextPos.Y = 0f;
            vel.Y = 0f;
            if (IsBlocking)
                SetBlockActive(false);

            if (_isSplitStepping)
            {
                _isSplitStepping = false;
                if (_pendingSplitStepDelaySec > 0f)
                {
                    _reactionTimer = MathF.Max(_reactionTimer, _pendingSplitStepDelaySec);
                    _pendingSplitStepDelaySec = 0f;
                }
            }
            else if (_wasAirborne)
            {
                _wasAirborne = false;
                TakeoffMomentum01 = 0f;
                // Normal landings enforce full stat-scaled LandingRecoverySec; only a faked-out fresh Elite triggers instant reflex crouch!
                float cooldown = CanDoubleJumpNow ? Profile.ReflexRejumpRecoverySec : Profile.LandingRecoverySec;
                _jumpCooldownTimer = cooldown;
                _actionDelayTimer = MathF.Max(_actionDelayTimer, cooldown * _statScaling.LandingActionLockoutFraction);
                _timeSinceLastLanding = 0f;
                if (_recoveryTimer <= 0f)
                    SetPoseAction(PlayerPoseAction.SplitStep, MathF.Min(Profile.JumpLoadLeadSec, cooldown * 0.65f));
            }
        }

        // Keep subtle breathing/weight-shift alive during tactical slow-mo so players never look frozen solid
        if (Engine.TimeScale < 0.20f)
            _totalTimeSec += dt / MathF.Max(0.005f, (float)Engine.TimeScale) * 0.35f;

        // Compute character-local horizontal acceleration for physically-driven lean/banking
        Vector3 curHoriz = new Vector3(vel.X, 0f, vel.Z);
        if (dt > 1e-4f)
        {
            Vector3 worldAccel = (curHoriz - _prevHorizVel) / dt;
            float fwdX = MathF.Sin(_facingYawRad);
            float fwdZ = MathF.Cos(_facingYawRad);
            float leftX = MathF.Cos(_facingYawRad);
            float leftZ = -MathF.Sin(_facingYawRad);
            float localFwd = worldAccel.X * fwdX + worldAccel.Z * fwdZ;
            float localLeft = worldAccel.X * leftX + worldAccel.Z * leftZ;
            float alpha = MathF.Min(1f, dt * 10f);
            _smoothedLocalFwdAccel = Mathf.Lerp(_smoothedLocalFwdAccel, localFwd, alpha);
            _smoothedLocalLeftAccel = Mathf.Lerp(_smoothedLocalLeftAccel, localLeft, alpha);
        }
        _prevHorizVel = curHoriz;

        GlobalPosition = nextPos;
        Velocity = vel;

        UpdateRigPose(dt);
    }

    private IReadOnlyList<(int RosterIndex, Vec3 Position)> BuildTeammatePositions()
    {
        if (_teammates == null || _teammates.Count == 0)
            return Array.Empty<(int, Vec3)>();
        var list = new List<(int, Vec3)>(_teammates.Count);
        for (int i = 0; i < _teammates.Count; i++)
            list.Add((_teammates[i].RosterIndex, _teammates[i].GlobalPosition.ToCore()));
        return list;
    }

    private static float MoveTowardAngle(float currentRad, float targetRad, float maxDeltaRad)
    {
        float diff = LocomotionSolver.WrapAngle(targetRad - currentRad);
        if (MathF.Abs(diff) <= maxDeltaRad)
            return targetRad;
        return LocomotionSolver.WrapAngle(currentRad + MathF.Sign(diff) * maxDeltaRad);
    }

    private void UpdateRigPose(float dt)
    {
        if (_rig == null) return;

        float horizSpeed = MathF.Sqrt(Velocity.X * Velocity.X + Velocity.Z * Velocity.Z);
        _actionTimer += dt;
        _moveCyclePhase += RigPoseSolver.ComputeStridePhaseDelta(horizSpeed, dt, RigConfig, _statScaling);

        bool wasMovingPose = PoseAction is PlayerPoseAction.Run or PlayerPoseAction.Walk
            or PlayerPoseAction.Backpedal or PlayerPoseAction.SideShuffleLeft or PlayerPoseAction.SideShuffleRight;
        float moveSpeedThreshold = wasMovingPose ? _statScaling.MovePoseExitSpeedMps : _statScaling.MovePoseEnterSpeedMps;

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
        else if (_isSplitStepping)
        {
            if (PoseAction != PlayerPoseAction.SplitStep)
                SetPoseAction(PlayerPoseAction.SplitStep, 0f);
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
        else if (horizSpeed > moveSpeedThreshold)
        {
            var movePose = _lastFootwork.Gait switch
            {
                MovementGait.Walk => PlayerPoseAction.Walk,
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
            var idlePose = _idleStance == AgentIdleStance.Ready
                ? PlayerPoseAction.Idle
                : PlayerPoseAction.RelaxedIdle;
            if (PoseAction != idlePose)
                SetPoseAction(idlePose, 0f);
        }

        // Smooth pro facing yaw driven by Agility-scaled TurnRateRadPerSec
        float targetYaw = DefaultNetFacingYaw();
        if (PoseAction == PlayerPoseAction.DiveReach || PoseAction == PlayerPoseAction.PassPlatform)
            targetYaw = _facingYawRad;
        else if (PoseAction is PlayerPoseAction.Idle or PlayerPoseAction.RelaxedIdle or PlayerPoseAction.SplitStep
            or PlayerPoseAction.Run or PlayerPoseAction.Walk or PlayerPoseAction.Backpedal
            or PlayerPoseAction.SideShuffleLeft or PlayerPoseAction.SideShuffleRight or PlayerPoseAction.JumpLoad)
            targetYaw = _lastFootwork.TargetFacingYawRad;

        if (dt > 0f)
            _facingYawRad = MoveTowardAngle(_facingYawRad, targetYaw, Profile.TurnRateRadPerSec * dt);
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
            IsRightHanded: Def.EffectiveBody.IsRightHanded,
            BlockSpreadDurationSec: Profile.BlockSpreadDurationSec,
            SwingStrikeDurationSec: Profile.SwingStrikeDurationSec,
            SwingWindupDurationSec: Profile.SwingWindupDurationSec,
            SwingFollowDurationSec: Profile.SwingFollowDurationSec,
            DiveExtendDurationSec: Profile.DiveExtendDurationSec,
            HeadLookYawRad: _lastFootwork.HeadLookYawRad,
            HeadLookPitchRad: _lastFootwork.HeadLookPitchRad,
            LocalForwardAccel: _smoothedLocalFwdAccel,
            LocalLeftAccel: _smoothedLocalLeftAccel,
            IdlePhaseOffsetRad: _idlePhaseOffsetRad,
            TotalTimeSec: _totalTimeSec,
            Scaling: _statScaling
        );
        var pose = RigPoseSolver.Solve(poseInput, RigConfig);
        _rig.ApplyPose(pose, PoseAction, Profile.BlockPressTiltDeg, dt);
    }
}
