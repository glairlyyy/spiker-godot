using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Spiker.Core.Animation;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// Headless/offscreen Godot studio scene that loads the live <see cref="ProceduralPlayerRig"/>
/// (including <c>Main_v2.vrm</c>, cel shader, and anime outline), poses two rigs side-by-side
/// (FRONT + SIDE) across all 16 <see cref="PlayerPoseAction"/> states, and saves PNG frames for visual verification.
/// </summary>
public partial class VrmPoseCapture : Node3D
{
    private ProceduralPlayerRig _frontRig = null!;
    private ProceduralPlayerRig _sideRig = null!;
    private RigConfig _cfg = RigConfig.Default;
    private string _outDir = "/tmp/spiker_vrm_frames";

    private readonly List<(string FileTag, RigPoseInput Input)> _samples = new()
    {
        ("00_Idle_Ready", new(PlayerPoseAction.Idle, 0.2f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("01_RelaxedIdle", new(PlayerPoseAction.RelaxedIdle, 0.2f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("02_Walk", new(PlayerPoseAction.Walk, 0.2f, 1.1f, 2.0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("03_Run_Stride", new(PlayerPoseAction.Run, 0.2f, 1.2f, 5.5f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f, LocalForwardAccel: 8f)),
        ("04_Backpedal", new(PlayerPoseAction.Backpedal, 0.2f, 1.2f, 4.2f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("05_SideShuffleL", new(PlayerPoseAction.SideShuffleLeft, 0.2f, 1.0f, 4.5f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("06_SplitStep", new(PlayerPoseAction.SplitStep, 0.1f, 0f, 0.5f, 0.6f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("07_JumpLoad", new(PlayerPoseAction.JumpLoad, 0.15f, 0f, 0f, 0f, 0f, 0.9f, 0.95f, 1.4f, 40f)),
        ("08_Airborne", new(PlayerPoseAction.Airborne, 0.2f, 0f, 1.5f, 1.5f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("09_SpikeWindup", new(PlayerPoseAction.SpikeWindup, 0.18f, 0f, 1.5f, 0.5f, 0f, 0.95f, 0.9f, 1.4f, 40f)),
        ("10_SpikeSwing", new(PlayerPoseAction.SpikeSwing, 0.07f, 0f, 1.5f, 0f, 0f, 0.95f, 0.9f, 1.4f, 40f)),
        ("11_SpikeFollow", new(PlayerPoseAction.SpikeFollowThrough, 0.15f, 0f, 1.5f, -1.5f, 0f, 0.95f, 0.9f, 1.4f, 40f)),
        ("12_BlockReach", new(PlayerPoseAction.BlockReach, 0.20f, 0f, 0f, 0.2f, 0f, 0.9f, 0.9f, 1.4f, 42f)),
        ("13_PassPlatform", new(PlayerPoseAction.PassPlatform, 0.15f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("14_SetHands", new(PlayerPoseAction.SetHands, 0.15f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
        ("15_DiveReach", new(PlayerPoseAction.DiveReach, 0.22f, 0f, 3.0f, 0f, 0f, 0.9f, 0.9f, 1.6f, 40f))
    };

    public override void _Ready()
    {
        string? envOut = System.Environment.GetEnvironmentVariable("SPIKER_VRM_OUT_DIR");
        if (!string.IsNullOrWhiteSpace(envOut))
            _outDir = envOut;
        Directory.CreateDirectory(_outDir);

        SetupStudio();
        SetupRigs();
        CaptureAllAsync();
    }

    private void SetupStudio()
    {
        var env = new global::Godot.Environment
        {
            BackgroundMode = global::Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.11f, 0.13f, 0.17f),
            AmbientLightSource = global::Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.85f, 0.88f, 0.95f),
            AmbientLightEnergy = 0.75f
        };
        AddChild(new WorldEnvironment { Environment = env });

        var keyLight = new DirectionalLight3D
        {
            LightEnergy = 1.15f,
            RotationDegrees = new Vector3(-35f, 25f, 0f)
        };
        AddChild(keyLight);

        var fillLight = new DirectionalLight3D
        {
            LightEnergy = 0.45f,
            RotationDegrees = new Vector3(-20f, -135f, 0f)
        };
        AddChild(fillLight);

        var floor = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(6f, 4f) },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.18f, 0.21f, 0.27f),
                Roughness = 0.95f
            }
        };
        AddChild(floor);

        var cam = new Camera3D
        {
            Position = new Vector3(0f, 1.10f, 3.75f),
            Fov = 38f
        };
        AddChild(cam);
        cam.LookAt(new Vector3(0f, 0.95f, 0f), Vector3.Up);
        cam.MakeCurrent();
    }

    private void SetupRigs()
    {
        var dummyAgent = new PlayerAgent();
        var def = new PlayerDef(
            "vrm_test", "VRM", Role.WingSpiker,
            new PlayerStats(75f, 75f, 75f, 75f, 75f),
            Body: BodyProfile.Default);
        _cfg = RigConfig.FromBodyProfile(def.EffectiveBody);

        _frontRig = new ProceduralPlayerRig
        {
            Name = "FrontRig",
            Position = new Vector3(-0.78f, 0f, 0f),
            Rotation = new Vector3(0f, 0f, 0f)
        };
        AddChild(_frontRig);
        _frontRig.Initialize(dummyAgent, new Color(0.22f, 0.55f, 0.95f), 0.75f, _cfg, def);
        _frontRig.SetDebugHitboxVisible(false);

        _sideRig = new ProceduralPlayerRig
        {
            Name = "SideRig",
            Position = new Vector3(0.78f, 0f, 0f),
            Rotation = new Vector3(0f, MathF.PI * 0.5f, 0f)
        };
        AddChild(_sideRig);
        _sideRig.Initialize(dummyAgent, new Color(0.22f, 0.55f, 0.95f), 0.75f, _cfg, def);
        _sideRig.SetDebugHitboxVisible(false);
    }

    private async void CaptureAllAsync()
    {
        // Let initial scene/material shaders warm up
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        foreach (var (tag, input) in _samples)
        {
            var pose = RigPoseSolver.Solve(input, _cfg);
            _frontRig.ApplyPose(pose, input.Action, input.BlockPressTiltDeg, dt: 0f);
            _sideRig.ApplyPose(pose, input.Action, input.BlockPressTiltDeg, dt: 0f);

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            var img = GetViewport().GetTexture().GetImage();
            string path = Path.Combine(_outDir, $"{tag}.png");
            img.SavePng(path);
        }

        GD.Print($"VrmPoseCapture: saved {_samples.Count} frames to {_outDir}");
        GetTree().Quit(0);
    }
}
