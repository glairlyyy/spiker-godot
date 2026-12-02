using System;
using System.Collections.Generic;
using Godot;
using Spiker.Core.Animation;
using Spiker.Core.Match;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// Hybrid articulated 12-joint 3D volleyball character rig driven by <see cref="PlayerRigPose"/>.
/// Renders either a loaded .vrm/.glb <see cref="Skeleton3D"/> model or a cel-shaded procedural anime rig
/// scaled to the player's <see cref="BodyProfile"/>, while keeping dual Jolt Block Hand colliders
/// and FK hitboxes strictly synced to Core geometry.
/// </summary>
public partial class ProceduralPlayerRig : Node3D
{
    private const string DefaultVrmModelPath = "res://assets/models/Main_v2.vrm";
    private const string CelShaderPath = "res://shaders/anime_cel.gdshader";
    private const string OutlineShaderPath = "res://shaders/anime_outline.gdshader";

    public AnimatableBody3D LeftBlockHandBody { get; private set; } = null!;
    public AnimatableBody3D RightBlockHandBody { get; private set; } = null!;

    private RigConfig _cfg = RigConfig.Default;
    private BodyProfile _body = BodyProfile.Default;
    private AppearanceProfile _appearance = AppearanceProfile.Default;

    // Procedural fallback joints
    private Node3D? _hips;
    private Node3D? _torso;
    private Node3D? _head;
    private Node3D? _leftShoulder;
    private Node3D? _leftElbow;
    private Node3D? _rightShoulder;
    private Node3D? _rightElbow;
    private Node3D? _leftHip;
    private Node3D? _leftKnee;
    private Node3D? _rightHip;
    private Node3D? _rightKnee;

    // Optional external .vrm / .glb Skeleton3D adapter
    private Node3D? _externalModelRoot;
    private Skeleton3D? _externalSkeleton;
    private readonly Dictionary<string, int> _boneMap = new();
    private readonly Dictionary<int, Quaternion> _boneRestRotations = new();
    private Vector3 _hipsRestPos = Vector3.Zero;
    private float _externalModelScale = 1f;

    private CollisionShape3D _leftBlockCollider = null!;
    private CollisionShape3D _rightBlockCollider = null!;
    private MeshInstance3D _leftBlockVisual = null!;
    private MeshInstance3D _rightBlockVisual = null!;
    private MeshInstance3D _strikeHitboxVisual = null!;
    private MeshInstance3D _platformHitboxVisual = null!;

    private Shader? _celShader;
    private Shader? _outlineShader;

    private bool _isBlocking;
    private bool _debugHitboxesVisible = true;
    private PlayerRigPose _currentPose;

    public PlayerRigPose CurrentPose => _currentPose;

    public void Initialize(
        PlayerAgent ownerAgent,
        Color jerseyColor,
        float blockStiffness,
        RigConfig? config = null,
        PlayerDef? def = null)
    {
        _cfg = config ?? RigConfig.Default;
        _body = def?.EffectiveBody ?? BodyProfile.Default;
        _appearance = def?.EffectiveAppearance ?? AppearanceProfile.Default;

        _celShader = ResourceLoader.Exists(CelShaderPath) ? ResourceLoader.Load<Shader>(CelShaderPath) : null;
        _outlineShader = ResourceLoader.Exists(OutlineShaderPath) ? ResourceLoader.Load<Shader>(OutlineShaderPath) : null;

        // Try loading external .vrm / .glb model first; otherwise build cel-shaded procedural anime rig
        string candidateModelPath = !string.IsNullOrWhiteSpace(_appearance.ModelPath)
            ? _appearance.ModelPath
            : (global::Godot.FileAccess.FileExists(DefaultVrmModelPath) ? DefaultVrmModelPath : "");

        if (!string.IsNullOrWhiteSpace(candidateModelPath) && TryAttachExternalModel(candidateModelPath, jerseyColor))
        {
            // External Skeleton3D attached and scaled to _body.HeightMeters
        }
        else
        {
            BuildProceduralAnimeRig(jerseyColor);
        }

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

    private void BuildProceduralAnimeRig(Color jerseyColor)
    {
        float widthScale = _cfg.ShoulderHalfWidthMeters / RigConfig.Default.ShoulderHalfWidthMeters;
        float heightScale = _cfg.HipsHeightMeters / RigConfig.Default.HipsHeightMeters;

        Color skinColor = ParseHexColor(_appearance.SkinToneHex, new Color(0.95f, 0.85f, 0.76f));
        Color hairColor = ParseHexColor(_appearance.HairColorHex, new Color(0.14f, 0.15f, 0.21f));

        var jerseyMat = CreateCelMaterial(jerseyColor);
        var shortsMat = CreateCelMaterial(jerseyColor.Darkened(0.45f));
        var skinMat = CreateCelMaterial(skinColor);
        var hairMat = CreateCelMaterial(hairColor);
        var padMat = CreateCelMaterial(new Color(0.14f, 0.14f, 0.18f));
        var accentMat = CreateCelMaterial(Colors.White);

        // Hips root (pelvis)
        _hips = new Node3D { Name = "Hips", Position = new Vector3(0f, _cfg.HipsHeightMeters, 0f) };
        AddChild(_hips);
        _hips.AddChild(MakeBox("PelvisMesh", new Vector3(0.29f * widthScale, 0.16f * heightScale, 0.20f * widthScale), Vector3.Zero, shortsMat));

        // Torso -> Chest + Jersey Numbers + Head
        _torso = new Node3D { Name = "Torso", Position = new Vector3(0f, 0.08f * heightScale, 0f) };
        _hips.AddChild(_torso);

        float chestW = 0.34f * widthScale;
        float chestD = 0.21f * widthScale;
        _torso.AddChild(MakeBox("ChestMesh", new Vector3(chestW, _cfg.TorsoLengthMeters, chestD), new Vector3(0f, _cfg.TorsoLengthMeters * 0.5f, 0f), jerseyMat));
        _torso.AddChild(MakeBox("FrontStripe", new Vector3(chestW * 0.72f, 0.07f * heightScale, 0.025f), new Vector3(0f, _cfg.TorsoLengthMeters * 0.72f, chestD * 0.5f + 0.006f), accentMat));

        // Front and back jersey numbers
        string numText = _appearance.JerseyNumber.ToString();
        _torso.AddChild(new Label3D
        {
            Name = "FrontJerseyNumber",
            Text = numText,
            Position = new Vector3(0f, _cfg.TorsoLengthMeters * 0.44f, chestD * 0.5f + 0.012f),
            FontSize = 36,
            OutlineSize = 6,
            Modulate = Colors.White,
            PixelSize = 0.0045f * heightScale
        });
        _torso.AddChild(new Label3D
        {
            Name = "BackJerseyNumber",
            Text = numText,
            Position = new Vector3(0f, _cfg.TorsoLengthMeters * 0.50f, -(chestD * 0.5f + 0.012f)),
            Rotation = new Vector3(0f, MathF.PI, 0f),
            FontSize = 44,
            OutlineSize = 7,
            Modulate = Colors.White,
            PixelSize = 0.0052f * heightScale
        });

        _head = new Node3D { Name = "Head", Position = new Vector3(0f, _cfg.TorsoLengthMeters + _cfg.HeadRadiusMeters * 0.95f, 0f) };
        _torso.AddChild(_head);
        _head.AddChild(new MeshInstance3D
        {
            Name = "HeadSphere",
            Mesh = new SphereMesh { Radius = _cfg.HeadRadiusMeters, Height = _cfg.HeadRadiusMeters * 2f },
            MaterialOverride = skinMat
        });
        BuildHairSilhouette(_head, _cfg.HeadRadiusMeters, _appearance.HairStyle, hairMat, jerseyMat);

        // Arms (Left = +X, Right = -X in right-handed +Z forward frame)
        (_leftShoulder, _leftElbow) = BuildArm("Left", +_cfg.ShoulderHalfWidthMeters, widthScale, skinMat, jerseyMat, accentMat);
        (_rightShoulder, _rightElbow) = BuildArm("Right", -_cfg.ShoulderHalfWidthMeters, widthScale, skinMat, jerseyMat, accentMat);

        // Legs (Left = +X, Right = -X)
        (_leftHip, _leftKnee) = BuildLeg("Left", +_cfg.HipHalfWidthMeters, widthScale, shortsMat, skinMat, padMat, accentMat);
        (_rightHip, _rightKnee) = BuildLeg("Right", -_cfg.HipHalfWidthMeters, widthScale, shortsMat, skinMat, padMat, accentMat);
    }

    private static void BuildHairSilhouette(Node3D head, float r, HairStyle style, Material hairMat, Material bandMat)
    {
        // Crown cap
        head.AddChild(new MeshInstance3D
        {
            Name = "HairCap",
            Mesh = new SphereMesh { Radius = r * 1.07f, Height = r * 1.45f },
            Position = new Vector3(0f, r * 0.24f, -r * 0.08f),
            MaterialOverride = hairMat
        });
        // Subtle front bangs cue for facing readability
        head.AddChild(MakeBox("HairBangs", new Vector3(r * 1.55f, r * 0.42f, r * 0.45f), new Vector3(0f, r * 0.48f, r * 0.72f), hairMat));

        switch (style)
        {
            case HairStyle.Ponytail:
                head.AddChild(MakeBox("HairTie", new Vector3(r * 0.36f, r * 0.22f, r * 0.22f), new Vector3(0f, r * 0.22f, -r * 1.05f), bandMat));
                head.AddChild(MakeCapsule("Ponytail", r * 0.26f, r * 1.55f, new Vector3(0f, -r * 0.22f, -r * 1.32f), hairMat));
                break;
            case HairStyle.Bob:
                head.AddChild(MakeBox("BobLeft", new Vector3(r * 0.36f, r * 1.25f, r * 1.15f), new Vector3(r * 0.88f, -r * 0.12f, -r * 0.12f), hairMat));
                head.AddChild(MakeBox("BobRight", new Vector3(r * 0.36f, r * 1.25f, r * 1.15f), new Vector3(-r * 0.88f, -r * 0.12f, -r * 0.12f), hairMat));
                break;
            case HairStyle.Messy:
                head.AddChild(MakeBox("SpikeL", new Vector3(r * 0.45f, r * 0.45f, r * 0.55f), new Vector3(r * 0.55f, r * 0.85f, -r * 0.10f), hairMat));
                head.AddChild(MakeBox("SpikeR", new Vector3(r * 0.45f, r * 0.45f, r * 0.55f), new Vector3(-r * 0.55f, r * 0.85f, -r * 0.10f), hairMat));
                break;
            case HairStyle.Swept:
                head.AddChild(MakeBox("SweptBack", new Vector3(r * 1.35f, r * 0.55f, r * 1.15f), new Vector3(0f, r * 0.62f, -r * 0.35f), hairMat));
                break;
            default: // ShortSpiky
                head.AddChild(MakeBox("TopSpike", new Vector3(r * 0.65f, r * 0.48f, r * 0.90f), new Vector3(0f, r * 0.92f, 0f), hairMat));
                break;
        }
    }

    private bool TryAttachExternalModel(string modelPath, Color jerseyColor)
    {
        Node? loadedScene = null;
        if (modelPath.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase))
        {
            string absPath = ProjectSettings.GlobalizePath(modelPath);
            if (!System.IO.File.Exists(absPath))
                return false;

            var gltf = new GltfDocument();
            var state = new GltfState();
            Error err = gltf.AppendFromFile(absPath, state);
            if (err != Error.Ok)
                return false;
            loadedScene = gltf.GenerateScene(state);
        }
        else if (ResourceLoader.Exists(modelPath))
        {
            var packed = ResourceLoader.Load<PackedScene>(modelPath);
            loadedScene = packed?.Instantiate();
        }

        if (loadedScene is not Node3D modelNode)
        {
            loadedScene?.QueueFree();
            return false;
        }

        var skeleton = FindFirstSkeleton(modelNode);
        if (skeleton == null)
        {
            modelNode.QueueFree();
            return false;
        }

        _externalModelRoot = new Node3D { Name = "ExternalAnimeModel" };
        AddChild(_externalModelRoot);
        _externalModelRoot.AddChild(modelNode);
        _externalSkeleton = skeleton;

        CacheExternalBones(skeleton);

        // Auto-scale loaded model height to exact BodyProfile.HeightMeters
        float measuredHeight = EstimateSkeletonHeight(skeleton);
        _externalModelScale = measuredHeight > 0.5f ? (_body.HeightMeters / measuredHeight) : 1f;
        _externalModelRoot.Scale = Vector3.One * _externalModelScale;

        // Auto-detect VRM 0.x (-Z forward, LeftUpperArm at -X) vs VRM 1.0 (+Z forward, LeftUpperArm at +X)
        if (_boneMap.TryGetValue("LeftShoulder", out int lShIdx)
            && skeleton.GetBoneGlobalRest(lShIdx).Origin.X < 0f)
        {
            modelNode.Rotation = new Vector3(0f, MathF.PI, 0f);
        }

        ApplyCelShaderToExternalMeshes(modelNode);
        return true;
    }

    private static Skeleton3D? FindFirstSkeleton(Node root)
    {
        if (root is Skeleton3D s) return s;
        foreach (Node child in root.GetChildren())
        {
            var found = FindFirstSkeleton(child);
            if (found != null) return found;
        }
        return null;
    }

    private void CacheExternalBones(Skeleton3D skel)
    {
        _boneMap.Clear();
        _boneRestRotations.Clear();

        void Bind(string key, params string[] candidates)
        {
            foreach (string name in candidates)
            {
                int idx = skel.FindBone(name);
                if (idx >= 0)
                {
                    _boneMap[key] = idx;
                    _boneRestRotations[idx] = skel.GetBoneRest(idx).Basis.GetRotationQuaternion();
                    return;
                }
            }
        }

        Bind("Hips", "Hips", "J_Bip_C_Hips", "mixamorig:Hips");
        Bind("Torso", "Chest", "Spine", "J_Bip_C_Chest", "J_Bip_C_Spine", "mixamorig:Spine1");
        Bind("Head", "Head", "J_Bip_C_Head", "mixamorig:Head");
        Bind("LeftShoulder", "LeftUpperArm", "J_Bip_L_UpperArm", "mixamorig:LeftArm");
        Bind("LeftElbow", "LeftLowerArm", "J_Bip_L_LowerArm", "mixamorig:LeftForeArm");
        Bind("RightShoulder", "RightUpperArm", "J_Bip_R_UpperArm", "mixamorig:RightArm");
        Bind("RightElbow", "RightLowerArm", "J_Bip_R_LowerArm", "mixamorig:RightForeArm");
        Bind("LeftHip", "LeftUpperLeg", "J_Bip_L_UpperLeg", "mixamorig:LeftUpLeg");
        Bind("LeftKnee", "LeftLowerLeg", "J_Bip_L_LowerLeg", "mixamorig:LeftLeg");
        Bind("RightHip", "RightUpperLeg", "J_Bip_R_UpperLeg", "mixamorig:RightUpLeg");
        Bind("RightKnee", "RightLowerLeg", "J_Bip_R_LowerLeg", "mixamorig:RightLeg");

        if (_boneMap.TryGetValue("Hips", out int hipsIdx))
            _hipsRestPos = skel.GetBoneRest(hipsIdx).Origin;
    }

    private float EstimateSkeletonHeight(Skeleton3D skel)
    {
        if (_boneMap.TryGetValue("Head", out int headIdx))
        {
            float headY = skel.GetBoneGlobalRest(headIdx).Origin.Y;
            if (headY > 0.6f)
                return headY + 0.18f;
        }
        return 1.65f;
    }

    private void ApplyCelShaderToExternalMeshes(Node root)
    {
        if (_outlineShader == null) return;

        if (root is MeshInstance3D mi && mi.Mesh != null)
        {
            int surfaceCount = mi.Mesh.GetSurfaceCount();
            for (int i = 0; i < surfaceCount; i++)
            {
                if (mi.GetActiveMaterial(i) is not BaseMaterial3D baseMat)
                    continue;
                if (baseMat.Transparency == BaseMaterial3D.TransparencyEnum.Alpha)
                    continue;

                // Skip delicate facial detail cards (eyes, brows, lashes, mouth) so outlines never muddy the face
                string matName = baseMat.ResourceName ?? "";
                if (matName.Contains("Eye", StringComparison.OrdinalIgnoreCase)
                    || matName.Contains("Brow", StringComparison.OrdinalIgnoreCase)
                    || matName.Contains("Mouth", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var cloned = (BaseMaterial3D)baseMat.Duplicate();
                var outline = new ShaderMaterial { Shader = _outlineShader };
                outline.SetShaderParameter("outline_width", 0.0045f);
                cloned.NextPass = outline;
                mi.SetSurfaceOverrideMaterial(i, cloned);
            }
        }

        foreach (Node child in root.GetChildren())
            ApplyCelShaderToExternalMeshes(child);
    }

    private Material CreateCelMaterial(Color albedo, Texture2D? albedoTexture = null)
    {
        if (_celShader == null)
            return new StandardMaterial3D { AlbedoColor = albedo, AlbedoTexture = albedoTexture, Roughness = 0.6f };

        var mat = new ShaderMaterial { Shader = _celShader };
        mat.SetShaderParameter("albedo_color", albedo);
        mat.SetShaderParameter("use_albedo_texture", albedoTexture != null);
        if (albedoTexture != null)
            mat.SetShaderParameter("albedo_texture", albedoTexture);

        if (_outlineShader != null)
            mat.NextPass = new ShaderMaterial { Shader = _outlineShader };

        return mat;
    }

    private static Color ParseHexColor(string hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return Color.FromHtml(hex); }
        catch { return fallback; }
    }

    private (Node3D Shoulder, Node3D Elbow) BuildArm(string sideName, float xOffset, float widthScale, Material skinMat, Material sleeveMat, Material wristMat)
    {
        var shoulder = new Node3D
        {
            Name = $"{sideName}Shoulder",
            Position = new Vector3(xOffset, _cfg.TorsoLengthMeters - 0.05f, 0f)
        };
        _torso!.AddChild(shoulder);

        float limbRadiusScale = 0.55f + 0.45f * widthScale;
        shoulder.AddChild(MakeCapsule($"{sideName}UpperArm", 0.055f * limbRadiusScale, _cfg.UpperArmLengthMeters, new Vector3(0f, -_cfg.UpperArmLengthMeters * 0.5f, 0f), sleeveMat));

        var elbow = new Node3D
        {
            Name = $"{sideName}Elbow",
            Position = new Vector3(0f, -_cfg.UpperArmLengthMeters, 0f)
        };
        shoulder.AddChild(elbow);

        elbow.AddChild(MakeCapsule($"{sideName}Forearm", 0.048f * limbRadiusScale, _cfg.ForearmLengthMeters, new Vector3(0f, -_cfg.ForearmLengthMeters * 0.5f, 0f), skinMat));
        elbow.AddChild(MakeBox($"{sideName}WristTape", new Vector3(0.085f * limbRadiusScale, 0.045f, 0.085f * limbRadiusScale), new Vector3(0f, -_cfg.ForearmLengthMeters + 0.02f, 0f), wristMat));
        elbow.AddChild(MakeBox($"{sideName}Hand", new Vector3(0.10f * limbRadiusScale, _cfg.HandLengthMeters, 0.045f), new Vector3(0f, -_cfg.ForearmLengthMeters - _cfg.HandLengthMeters * 0.45f, 0f), skinMat));

        return (shoulder, elbow);
    }

    private (Node3D Hip, Node3D Knee) BuildLeg(string sideName, float xOffset, float widthScale, Material shortsMat, Material skinMat, Material padMat, Material shoeMat)
    {
        var hip = new Node3D
        {
            Name = $"{sideName}Hip",
            Position = new Vector3(xOffset, -0.04f, 0f)
        };
        _hips!.AddChild(hip);

        float limbRadiusScale = 0.55f + 0.45f * widthScale;
        hip.AddChild(MakeCapsule($"{sideName}Thigh", 0.072f * limbRadiusScale, _cfg.ThighLengthMeters, new Vector3(0f, -_cfg.ThighLengthMeters * 0.5f, 0f), shortsMat));

        var knee = new Node3D
        {
            Name = $"{sideName}Knee",
            Position = new Vector3(0f, -_cfg.ThighLengthMeters, 0f)
        };
        hip.AddChild(knee);

        knee.AddChild(MakeBox($"{sideName}KneePad", new Vector3(0.11f * limbRadiusScale, 0.10f, 0.12f * limbRadiusScale), new Vector3(0f, -0.02f, 0.02f), padMat));
        knee.AddChild(MakeCapsule($"{sideName}Shin", 0.056f * limbRadiusScale, _cfg.ShinLengthMeters, new Vector3(0f, -_cfg.ShinLengthMeters * 0.5f, 0f), skinMat));
        knee.AddChild(MakeBox($"{sideName}Shoe", new Vector3(0.11f * limbRadiusScale, 0.08f, 0.22f), new Vector3(0f, -_cfg.ShinLengthMeters + 0.02f, 0.05f), shoeMat));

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

    private readonly Dictionary<int, Quaternion> _smoothedBoneRots = new();
    private Vector3 _smoothedHipsPos;
    private bool _hasSmoothedPose;

    public void ApplyPose(PlayerRigPose pose, PlayerPoseAction action, float blockPressTiltDeg, float dt = 0f)
    {
        _currentPose = pose;

        // Snappier blend for explosive contacts (swing/block/dive), smoother athletic transition for idle/pass/run
        float blendRate = action is PlayerPoseAction.SpikeSwing or PlayerPoseAction.BlockReach or PlayerPoseAction.DiveReach
            ? 20f
            : 11f;
        float t = (!_hasSmoothedPose || dt <= 0f) ? 1f : 1f - MathF.Exp(-blendRate * dt);
        _hasSmoothedPose = true;

        if (_externalSkeleton != null)
        {
            ApplyPoseToExternalSkeleton(pose, t);
        }
        else if (_hips != null)
        {
            _hips.Position = _hips.Position.Lerp(pose.HipsOffset.ToGodot(), t);
            _hips.Rotation = LerpEuler(_hips.Rotation, pose.HipsEulerRad.ToGodot(), t);
            _torso!.Rotation = LerpEuler(_torso.Rotation, pose.TorsoEulerRad.ToGodot(), t);
            _head!.Rotation = LerpEuler(_head.Rotation, pose.HeadEulerRad.ToGodot(), t);

            _leftShoulder!.Rotation = LerpEuler(_leftShoulder.Rotation, pose.LeftShoulderEulerRad.ToGodot(), t);
            _leftElbow!.Rotation = LerpEuler(_leftElbow.Rotation, pose.LeftElbowEulerRad.ToGodot(), t);
            _rightShoulder!.Rotation = LerpEuler(_rightShoulder.Rotation, pose.RightShoulderEulerRad.ToGodot(), t);
            _rightElbow!.Rotation = LerpEuler(_rightElbow.Rotation, pose.RightElbowEulerRad.ToGodot(), t);

            _leftHip!.Rotation = LerpEuler(_leftHip.Rotation, pose.LeftHipEulerRad.ToGodot(), t);
            _leftKnee!.Rotation = LerpEuler(_leftKnee.Rotation, pose.LeftKneeEulerRad.ToGodot(), t);
            _rightHip!.Rotation = LerpEuler(_rightHip.Rotation, pose.RightHipEulerRad.ToGodot(), t);
            _rightKnee!.Rotation = LerpEuler(_rightKnee.Rotation, pose.RightKneeEulerRad.ToGodot(), t);
        }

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

    private static Vector3 LerpEuler(Vector3 from, Vector3 to, float t) => new(
        Mathf.LerpAngle(from.X, to.X, t),
        Mathf.LerpAngle(from.Y, to.Y, t),
        Mathf.LerpAngle(from.Z, to.Z, t));

    private void ApplyPoseToExternalSkeleton(PlayerRigPose pose, float t)
    {
        var skel = _externalSkeleton!;
        if (_boneMap.TryGetValue("Hips", out int hipsIdx))
        {
            float crouchDeltaY = (pose.HipsOffset.Y - _cfg.HipsHeightMeters) / MathF.Max(0.1f, _externalModelScale);
            Vector3 targetHips = _hipsRestPos + new Vector3(0f, crouchDeltaY, 0f);
            if (t >= 1f || !_smoothedHipsPos.IsFinite())
                _smoothedHipsPos = targetHips;
            else
                _smoothedHipsPos = _smoothedHipsPos.Lerp(targetHips, t);
            skel.SetBonePosePosition(hipsIdx, _smoothedHipsPos);
        }

        ApplyBoneEuler(skel, "Hips", pose.HipsEulerRad, t);
        ApplyBoneEuler(skel, "Torso", pose.TorsoEulerRad, t);
        ApplyBoneEuler(skel, "Head", pose.HeadEulerRad, t);

        // VRM 1.0 arms rest in T-pose (+X left, -X right) while Core pose assumes arms hanging down (-Y):
        // bring arms down by -(PI/2 - 0.14) / +(PI/2 - 0.14) around Z (natural ~8deg ribcage clearance), then apply Core rotations.
        const float vrmDownOffsetZ = Mathf.Pi * 0.5f - 0.14f;
        ApplyBoneQuat(skel, "LeftShoulder",
            Quaternion.FromEuler(pose.LeftShoulderEulerRad.ToGodot()) * Quaternion.FromEuler(new Vector3(0f, 0f, -vrmDownOffsetZ)), t);
        ApplyBoneQuat(skel, "RightShoulder",
            Quaternion.FromEuler(pose.RightShoulderEulerRad.ToGodot()) * Quaternion.FromEuler(new Vector3(0f, 0f, +vrmDownOffsetZ)), t);
        ApplyBoneQuat(skel, "LeftElbow", Quaternion.FromEuler(new Vector3(0f, +pose.LeftElbowEulerRad.X, 0f)), t);
        ApplyBoneQuat(skel, "RightElbow", Quaternion.FromEuler(new Vector3(0f, -pose.RightElbowEulerRad.X, 0f)), t);

        ApplyBoneEuler(skel, "LeftHip", pose.LeftHipEulerRad, t);
        ApplyBoneEuler(skel, "LeftKnee", pose.LeftKneeEulerRad, t);
        ApplyBoneEuler(skel, "RightHip", pose.RightHipEulerRad, t);
        ApplyBoneEuler(skel, "RightKnee", pose.RightKneeEulerRad, t);
    }

    private void ApplyBoneEuler(Skeleton3D skel, string key, Vec3 eulerRad, float t) =>
        ApplyBoneQuat(skel, key, Quaternion.FromEuler(eulerRad.ToGodot()), t);

    private void ApplyBoneQuat(Skeleton3D skel, string key, Quaternion delta, float t)
    {
        if (!_boneMap.TryGetValue(key, out int idx))
            return;
        Quaternion target = (_boneRestRotations[idx] * delta).Normalized();
        if (!target.IsFinite() || target.LengthSquared() < 1e-6f)
            target = _boneRestRotations[idx].Normalized();

        Quaternion next;
        if (t >= 1f || !_smoothedBoneRots.TryGetValue(idx, out Quaternion prev) || !prev.IsFinite() || prev.LengthSquared() < 1e-6f)
        {
            next = target;
        }
        else
        {
            prev = prev.Normalized();
            float dot = MathF.Abs(prev.Dot(target));
            next = dot >= 0.9999f ? target : prev.Slerp(target, Mathf.Clamp(t, 0f, 1f)).Normalized();
            if (!next.IsFinite() || next.LengthSquared() < 1e-6f)
                next = target;
        }

        _smoothedBoneRots[idx] = next;
        skel.SetBonePoseRotation(idx, next);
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
