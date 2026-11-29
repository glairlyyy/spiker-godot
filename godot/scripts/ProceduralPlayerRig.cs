using Godot;
using Spiker.Core.Animation;
using Spiker.Core.Match;
using Spiker.Core.Math;

namespace Spiker.Godot;

/// <summary>
/// Articulated 12-joint procedural 3D volleyball character rig driven by <see cref="PlayerRigPose"/>
/// with real limb-attached Jolt Physics colliders (dual Left &amp; Right Block Hand hitboxes)
/// and visual debug hitboxes for Block Hands, Strike Hand, and Dive/Pass Platform ([H]).
/// </summary>
public partial class ProceduralPlayerRig : Node3D
{
    public AnimatableBody3D LeftBlockHandBody { get; private set; } = null!;
    public AnimatableBody3D RightBlockHandBody { get; private set; } = null!;

    private RigConfig _cfg = RigConfig.Default;
    private Node3D _hips = null!;
    private Node3D _torso = null!;
    private Node3D _head = null!;
    private Node3D _leftShoulder = null!;
    private Node3D _leftElbow = null!;
    private Node3D _rightShoulder = null!;
    private Node3D _rightElbow = null!;
    private Node3D _leftHip = null!;
    private Node3D _leftKnee = null!;
    private Node3D _rightHip = null!;
    private Node3D _rightKnee = null!;

    private CollisionShape3D _leftBlockCollider = null!;
    private CollisionShape3D _rightBlockCollider = null!;
    private MeshInstance3D _leftBlockVisual = null!;
    private MeshInstance3D _rightBlockVisual = null!;
    private MeshInstance3D _strikeHitboxVisual = null!;
    private MeshInstance3D _platformHitboxVisual = null!;

    private bool _isBlocking;
    private bool _debugHitboxesVisible = true;
    private PlayerRigPose _currentPose;

    public PlayerRigPose CurrentPose => _currentPose;

    public void Initialize(
        PlayerAgent ownerAgent,
        Color jerseyColor,
        float blockStiffness,
        RigConfig? config = null)
    {
        _cfg = config ?? RigConfig.Default;

        var jerseyMat = new StandardMaterial3D { AlbedoColor = jerseyColor, Roughness = 0.55f };
        var shortsMat = new StandardMaterial3D { AlbedoColor = jerseyColor.Darkened(0.45f), Roughness = 0.65f };
        var skinMat = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.85f, 0.76f), Roughness = 0.55f };
        var padMat = new StandardMaterial3D { AlbedoColor = new Color(0.14f, 0.14f, 0.18f), Roughness = 0.70f };
        var accentMat = new StandardMaterial3D { AlbedoColor = Colors.White, Roughness = 0.45f };

        // Hips root (pelvis)
        _hips = new Node3D { Name = "Hips", Position = new Vector3(0f, _cfg.HipsHeightMeters, 0f) };
        AddChild(_hips);
        _hips.AddChild(MakeBox("PelvisMesh", new Vector3(0.30f, 0.16f, 0.20f), Vector3.Zero, shortsMat));

        // Torso -> Chest + Head
        _torso = new Node3D { Name = "Torso", Position = new Vector3(0f, 0.08f, 0f) };
        _hips.AddChild(_torso);
        _torso.AddChild(MakeBox("ChestMesh", new Vector3(0.34f, _cfg.TorsoLengthMeters, 0.21f), new Vector3(0f, _cfg.TorsoLengthMeters * 0.5f, 0f), jerseyMat));
        // Subtle front jersey stripe so character facing direction is unmistakable
        _torso.AddChild(MakeBox("FrontStripe", new Vector3(0.24f, 0.08f, 0.03f), new Vector3(0f, _cfg.TorsoLengthMeters * 0.68f, 0.105f), accentMat));

        _head = new Node3D { Name = "Head", Position = new Vector3(0f, _cfg.TorsoLengthMeters + _cfg.HeadRadiusMeters * 0.95f, 0f) };
        _torso.AddChild(_head);
        _head.AddChild(new MeshInstance3D
        {
            Name = "HeadSphere",
            Mesh = new SphereMesh { Radius = _cfg.HeadRadiusMeters, Height = _cfg.HeadRadiusMeters * 2f },
            MaterialOverride = skinMat
        });
        // Headband / visor facing +Z for crisp orientation read
        _head.AddChild(MakeBox("Headband", new Vector3(0.26f, 0.055f, 0.14f), new Vector3(0f, 0.045f, 0.08f), jerseyMat));

        // Arms (Left = +X, Right = -X in right-handed +Z forward frame)
        (_leftShoulder, _leftElbow) = BuildArm("Left", +_cfg.ShoulderHalfWidthMeters, skinMat, jerseyMat, accentMat);
        (_rightShoulder, _rightElbow) = BuildArm("Right", -_cfg.ShoulderHalfWidthMeters, skinMat, jerseyMat, accentMat);

        // Legs (Left = +X, Right = -X)
        (_leftHip, _leftKnee) = BuildLeg("Left", +_cfg.HipHalfWidthMeters, shortsMat, skinMat, padMat, accentMat);
        (_rightHip, _rightKnee) = BuildLeg("Right", -_cfg.HipHalfWidthMeters, shortsMat, skinMat, padMat, accentMat);

        // Dual real 3D Jolt Block Hand Colliders attached directly to limb FK hand anchors
        (LeftBlockHandBody, _leftBlockCollider, _leftBlockVisual) = BuildBlockHandCollider("LeftBlockHand", ownerAgent, jerseyColor, blockStiffness);
        (RightBlockHandBody, _rightBlockCollider, _rightBlockVisual) = BuildBlockHandCollider("RightBlockHand", ownerAgent, jerseyColor, blockStiffness);

        // Debug hitbox spheres for Strike Hand (gold) and Receive/Dive Platform (cyan)
        _strikeHitboxVisual = new MeshInstance3D
        {
            Name = "StrikeHandHitbox",
            Mesh = new SphereMesh { Radius = _cfg.SpikeHandHitRadiusMeters * 0.42f, Height = _cfg.SpikeHandHitRadiusMeters * 0.84f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1.0f, 0.82f, 0.16f, 0.38f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_strikeHitboxVisual);

        _platformHitboxVisual = new MeshInstance3D
        {
            Name = "PlatformHitbox",
            Mesh = new SphereMesh { Radius = _cfg.PassPlatformHitRadiusMeters * 0.45f, Height = _cfg.PassPlatformHitRadiusMeters * 0.90f },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0.25f, 0.88f, 1.0f, 0.34f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        AddChild(_platformHitboxVisual);
    }

    private (Node3D Shoulder, Node3D Elbow) BuildArm(string sideName, float xOffset, Material skinMat, Material sleeveMat, Material wristMat)
    {
        var shoulder = new Node3D
        {
            Name = $"{sideName}Shoulder",
            Position = new Vector3(xOffset, _cfg.TorsoLengthMeters - 0.05f, 0f)
        };
        _torso.AddChild(shoulder);

        shoulder.AddChild(MakeCapsule($"{sideName}UpperArm", 0.055f, _cfg.UpperArmLengthMeters, new Vector3(0f, -_cfg.UpperArmLengthMeters * 0.5f, 0f), sleeveMat));

        var elbow = new Node3D
        {
            Name = $"{sideName}Elbow",
            Position = new Vector3(0f, -_cfg.UpperArmLengthMeters, 0f)
        };
        shoulder.AddChild(elbow);

        elbow.AddChild(MakeCapsule($"{sideName}Forearm", 0.048f, _cfg.ForearmLengthMeters, new Vector3(0f, -_cfg.ForearmLengthMeters * 0.5f, 0f), skinMat));
        elbow.AddChild(MakeBox($"{sideName}WristTape", new Vector3(0.085f, 0.045f, 0.085f), new Vector3(0f, -_cfg.ForearmLengthMeters + 0.02f, 0f), wristMat));
        elbow.AddChild(MakeBox($"{sideName}Hand", new Vector3(0.10f, _cfg.HandLengthMeters, 0.045f), new Vector3(0f, -_cfg.ForearmLengthMeters - _cfg.HandLengthMeters * 0.45f, 0f), skinMat));

        return (shoulder, elbow);
    }

    private (Node3D Hip, Node3D Knee) BuildLeg(string sideName, float xOffset, Material shortsMat, Material skinMat, Material padMat, Material shoeMat)
    {
        var hip = new Node3D
        {
            Name = $"{sideName}Hip",
            Position = new Vector3(xOffset, -0.04f, 0f)
        };
        _hips.AddChild(hip);

        hip.AddChild(MakeCapsule($"{sideName}Thigh", 0.072f, _cfg.ThighLengthMeters, new Vector3(0f, -_cfg.ThighLengthMeters * 0.5f, 0f), shortsMat));

        var knee = new Node3D
        {
            Name = $"{sideName}Knee",
            Position = new Vector3(0f, -_cfg.ThighLengthMeters, 0f)
        };
        hip.AddChild(knee);

        knee.AddChild(MakeBox($"{sideName}KneePad", new Vector3(0.11f, 0.10f, 0.12f), new Vector3(0f, -0.02f, 0.02f), padMat));
        knee.AddChild(MakeCapsule($"{sideName}Shin", 0.056f, _cfg.ShinLengthMeters, new Vector3(0f, -_cfg.ShinLengthMeters * 0.5f, 0f), skinMat));
        knee.AddChild(MakeBox($"{sideName}Shoe", new Vector3(0.11f, 0.08f, 0.22f), new Vector3(0f, -_cfg.ShinLengthMeters + 0.02f, 0.05f), shoeMat));

        return (hip, knee);
    }

    private (AnimatableBody3D Body, CollisionShape3D Collider, MeshInstance3D Visual) BuildBlockHandCollider(
        string name,
        PlayerAgent ownerAgent,
        Color teamColor,
        float blockStiffness)
    {
        var body = new AnimatableBody3D
        {
            Name = name,
            SyncToPhysics = false,
            PhysicsMaterialOverride = new PhysicsMaterial
            {
                Bounce = blockStiffness,
                Friction = 0.35f
            }
        };
        body.AddToGroup("block_hands");
        body.SetMeta("owner_agent", ownerAgent);

        var size = new Vector3(_cfg.BlockHandWidthMeters, _cfg.BlockHandHeightMeters, _cfg.BlockHandThicknessMeters);
        var collider = new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = size },
            Disabled = true
        };
        body.AddChild(collider);

        var visual = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(teamColor.R, teamColor.G, teamColor.B, 0.45f),
                EmissionEnabled = true,
                Emission = teamColor * 0.5f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha
            },
            Visible = false
        };
        body.AddChild(visual);

        AddChild(body);
        return (body, collider, visual);
    }

    public void ApplyPose(PlayerRigPose pose, PlayerPoseAction action, float blockPressTiltDeg)
    {
        _currentPose = pose;

        _hips.Position = pose.HipsOffset.ToGodot();
        _hips.Rotation = pose.HipsEulerRad.ToGodot();
        _torso.Rotation = pose.TorsoEulerRad.ToGodot();
        _head.Rotation = pose.HeadEulerRad.ToGodot();

        _leftShoulder.Rotation = pose.LeftShoulderEulerRad.ToGodot();
        _leftElbow.Rotation = pose.LeftElbowEulerRad.ToGodot();
        _rightShoulder.Rotation = pose.RightShoulderEulerRad.ToGodot();
        _rightElbow.Rotation = pose.RightElbowEulerRad.ToGodot();

        _leftHip.Rotation = pose.LeftHipEulerRad.ToGodot();
        _leftKnee.Rotation = pose.LeftKneeEulerRad.ToGodot();
        _rightHip.Rotation = pose.RightHipEulerRad.ToGodot();
        _rightKnee.Rotation = pose.RightKneeEulerRad.ToGodot();

        // Sync real dual Block Hand Jolt colliders directly to actual raised/spread hand positions!
        float pressTiltRad = Mathf.DegToRad(blockPressTiltDeg) * 0.5f * pose.BlockSpreadProgress;
        LeftBlockHandBody.Position = pose.LeftBlockHandLocalPos.ToGodot();
        LeftBlockHandBody.Rotation = new Vector3(pressTiltRad, 0f, 0f);
        RightBlockHandBody.Position = pose.RightBlockHandLocalPos.ToGodot();
        RightBlockHandBody.Rotation = new Vector3(pressTiltRad, 0f, 0f);

        // Position debug hitboxes for active strike hand and dive/pass forearm platform
        _strikeHitboxVisual.Position = pose.StrikeHandLocalPos.ToGodot();
        _platformHitboxVisual.Position = pose.PassPlatformLocalPos.ToGodot();

        _strikeHitboxVisual.Visible = _debugHitboxesVisible && (action == PlayerPoseAction.SpikeWindup || action == PlayerPoseAction.SpikeSwing);
        _platformHitboxVisual.Visible = _debugHitboxesVisible && (action == PlayerPoseAction.PassPlatform || action == PlayerPoseAction.DiveReach);
    }

    public void SetBlockActive(bool active)
    {
        _isBlocking = active;
        _leftBlockCollider.Disabled = !active;
        _rightBlockCollider.Disabled = !active;
        _leftBlockVisual.Visible = active && _debugHitboxesVisible;
        _rightBlockVisual.Visible = active && _debugHitboxesVisible;
    }

    public void SetDebugHitboxVisible(bool visible)
    {
        _debugHitboxesVisible = visible;
        _leftBlockVisual.Visible = _isBlocking && _debugHitboxesVisible;
        _rightBlockVisual.Visible = _isBlocking && _debugHitboxesVisible;
        if (!visible)
        {
            _strikeHitboxVisual.Visible = false;
            _platformHitboxVisual.Visible = false;
        }
    }

    public Vector3 GetStrikeHandWorldPos() => ToGlobal(_currentPose.StrikeHandLocalPos.ToGodot());
    public Vector3 GetPassPlatformWorldPos() => ToGlobal(_currentPose.PassPlatformLocalPos.ToGodot());
    public Vector3 GetSetHandsWorldPos() => ToGlobal(_currentPose.SetHandsLocalPos.ToGodot());
    public Vector3 GetBlockWallCenterWorldPos() =>
        (LeftBlockHandBody.GlobalPosition + RightBlockHandBody.GlobalPosition) * 0.5f;

    private static MeshInstance3D MakeBox(string name, Vector3 size, Vector3 pos, Material mat) => new()
    {
        Name = name,
        Mesh = new BoxMesh { Size = size },
        Position = pos,
        MaterialOverride = mat
    };

    private static MeshInstance3D MakeCapsule(string name, float radius, float length, Vector3 pos, Material mat) => new()
    {
        Name = name,
        Mesh = new CapsuleMesh { Radius = radius, Height = MathF.Max(radius * 2.02f, length) },
        Position = pos,
        MaterialOverride = mat
    };
}
