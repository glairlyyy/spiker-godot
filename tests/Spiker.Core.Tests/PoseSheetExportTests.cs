using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Spiker.Core.Animation;
using Spiker.Core.Math;
using Spiker.Core.Players;
using Xunit;

namespace Spiker.Core.Tests;

/// <summary>
/// Anatomical sanity guardrails for all <see cref="PlayerPoseAction"/> states, plus optional
/// FK skeleton JSON export (<c>SPIKER_DUMP_POSES=1</c>) consumed by <c>tools/render_pose_sheet.py</c>
/// so agents can visually inspect every solved pose before shipping animation changes.
/// </summary>
public sealed class PoseSheetExportTests
{
    private readonly record struct Vec3Dto(float X, float Y, float Z);

    private readonly record struct PoseFrameDto(
        string Name,
        float HipsY,
        Vec3Dto Pelvis,
        Vec3Dto Chest,
        Vec3Dto Head,
        Vec3Dto LeftShoulder,
        Vec3Dto LeftElbow,
        Vec3Dto LeftHand,
        Vec3Dto RightShoulder,
        Vec3Dto RightElbow,
        Vec3Dto RightHand,
        Vec3Dto LeftHip,
        Vec3Dto LeftKnee,
        Vec3Dto LeftFoot,
        Vec3Dto RightHip,
        Vec3Dto RightKnee,
        Vec3Dto RightFoot,
        Vec3Dto StrikeHandAnchor,
        Vec3Dto PassPlatformAnchor,
        float TorsoPitchDeg,
        float LeftKneeDeg,
        float RightKneeDeg,
        float LeftElbowDeg,
        float RightElbowDeg);

    private static Vec3 RotateEulerXYZ(Vec3 v, Vec3 euler)
    {
        // Matches Godot default YXZ / local joint composition closely enough for visual FK inspection
        float cx = MathF.Cos(euler.X), sx = MathF.Sin(euler.X);
        float cy = MathF.Cos(euler.Y), sy = MathF.Sin(euler.Y);
        float cz = MathF.Cos(euler.Z), sz = MathF.Sin(euler.Z);

        // X rotation
        float y1 = v.Y * cx - v.Z * sx;
        float z1 = v.Y * sx + v.Z * cx;
        float x1 = v.X;
        // Y rotation
        float x2 = x1 * cy + z1 * sy;
        float z2 = -x1 * sy + z1 * cy;
        float y2 = y1;
        // Z rotation
        float x3 = x2 * cz - y2 * sz;
        float y3 = x2 * sz + y2 * cz;
        float z3 = z2;
        return new Vec3(x3, y3, z3);
    }

    private static Vec3Dto ToDto(Vec3 v) => new(
        MathF.Round(v.X, 4),
        MathF.Round(v.Y, 4),
        MathF.Round(v.Z, 4));

    private static PoseFrameDto BuildFrame(string name, RigPoseInput input, RigConfig cfg)
    {
        var p = RigPoseSolver.Solve(input, cfg);
        var pelvis = p.HipsOffset;
        var spineEuler = new Vec3(p.HipsEulerRad.X + p.TorsoEulerRad.X, p.HipsEulerRad.Y + p.TorsoEulerRad.Y, p.HipsEulerRad.Z + p.TorsoEulerRad.Z);
        var chest = pelvis + RotateEulerXYZ(new Vec3(0f, cfg.TorsoLengthMeters, 0f), spineEuler);
        var head = chest + RotateEulerXYZ(new Vec3(0f, cfg.HeadRadiusMeters * 1.4f, 0f), spineEuler + p.HeadEulerRad);

        // Shoulders (+X left, -X right)
        var lSh = chest + RotateEulerXYZ(new Vec3(cfg.ShoulderHalfWidthMeters, 0f, 0f), spineEuler);
        var rSh = chest + RotateEulerXYZ(new Vec3(-cfg.ShoulderHalfWidthMeters, 0f, 0f), spineEuler);

        // Arms hang down (-Y) in rest pose
        var lUpperDir = RotateEulerXYZ(new Vec3(0f, -cfg.UpperArmLengthMeters, 0f), spineEuler + p.LeftShoulderEulerRad);
        var lElb = lSh + lUpperDir;
        var lForeDir = RotateEulerXYZ(new Vec3(0f, -(cfg.ForearmLengthMeters + cfg.HandLengthMeters * 0.5f), 0f), spineEuler + p.LeftShoulderEulerRad + p.LeftElbowEulerRad);
        var lHand = lElb + lForeDir;

        var rUpperDir = RotateEulerXYZ(new Vec3(0f, -cfg.UpperArmLengthMeters, 0f), spineEuler + p.RightShoulderEulerRad);
        var rElb = rSh + rUpperDir;
        var rForeDir = RotateEulerXYZ(new Vec3(0f, -(cfg.ForearmLengthMeters + cfg.HandLengthMeters * 0.5f), 0f), spineEuler + p.RightShoulderEulerRad + p.RightElbowEulerRad);
        var rHand = rElb + rForeDir;

        // Legs hang down (-Y) from hips
        var lHip = pelvis + RotateEulerXYZ(new Vec3(cfg.HipHalfWidthMeters, 0f, 0f), p.HipsEulerRad);
        var rHip = pelvis + RotateEulerXYZ(new Vec3(-cfg.HipHalfWidthMeters, 0f, 0f), p.HipsEulerRad);

        var lKnee = lHip + RotateEulerXYZ(new Vec3(0f, -cfg.ThighLengthMeters, 0f), p.HipsEulerRad + p.LeftHipEulerRad);
        var lFoot = lKnee + RotateEulerXYZ(new Vec3(0f, -cfg.ShinLengthMeters, 0f), p.HipsEulerRad + p.LeftHipEulerRad + p.LeftKneeEulerRad);

        var rKnee = rHip + RotateEulerXYZ(new Vec3(0f, -cfg.ThighLengthMeters, 0f), p.HipsEulerRad + p.RightHipEulerRad);
        var rFoot = rKnee + RotateEulerXYZ(new Vec3(0f, -cfg.ShinLengthMeters, 0f), p.HipsEulerRad + p.RightHipEulerRad + p.RightKneeEulerRad);

        const float radToDeg = 180f / MathF.PI;
        return new PoseFrameDto(
            Name: name,
            HipsY: MathF.Round(p.HipsOffset.Y, 3),
            Pelvis: ToDto(pelvis),
            Chest: ToDto(chest),
            Head: ToDto(head),
            LeftShoulder: ToDto(lSh),
            LeftElbow: ToDto(lElb),
            LeftHand: ToDto(lHand),
            RightShoulder: ToDto(rSh),
            RightElbow: ToDto(rElb),
            RightHand: ToDto(rHand),
            LeftHip: ToDto(lHip),
            LeftKnee: ToDto(lKnee),
            LeftFoot: ToDto(lFoot),
            RightHip: ToDto(rHip),
            RightKnee: ToDto(rKnee),
            RightFoot: ToDto(rFoot),
            StrikeHandAnchor: ToDto(p.StrikeHandLocalPos),
            PassPlatformAnchor: ToDto(p.PassPlatformLocalPos),
            TorsoPitchDeg: MathF.Round(p.TorsoEulerRad.X * radToDeg, 1),
            LeftKneeDeg: MathF.Round(p.LeftKneeEulerRad.X * radToDeg, 1),
            RightKneeDeg: MathF.Round(p.RightKneeEulerRad.X * radToDeg, 1),
            LeftElbowDeg: MathF.Round(p.LeftElbowEulerRad.X * radToDeg, 1),
            RightElbowDeg: MathF.Round(p.RightElbowEulerRad.X * radToDeg, 1));
    }

    [Fact]
    public void AllPoses_PassAnatomicalSanity_AndOptionallyExportPoseSheetJson()
    {
        var cfg = RigConfig.Default;
        var samples = new List<(string Name, RigPoseInput Input)>
        {
            ("Idle (Ready)", new(PlayerPoseAction.Idle, 0.2f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("RelaxedIdle", new(PlayerPoseAction.RelaxedIdle, 0.2f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("Walk", new(PlayerPoseAction.Walk, 0.2f, 1.1f, 2.0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("Run (Stride)", new(PlayerPoseAction.Run, 0.2f, 1.2f, 5.5f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f, LocalForwardAccel: 8f)),
            ("Backpedal", new(PlayerPoseAction.Backpedal, 0.2f, 1.2f, 4.2f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("SideShuffleL", new(PlayerPoseAction.SideShuffleLeft, 0.2f, 1.0f, 4.5f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("SplitStep", new(PlayerPoseAction.SplitStep, 0.1f, 0f, 0.5f, 0.6f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("JumpLoad", new(PlayerPoseAction.JumpLoad, 0.15f, 0f, 0f, 0f, 0f, 0.9f, 0.95f, 1.4f, 40f)),
            ("Airborne", new(PlayerPoseAction.Airborne, 0.2f, 0f, 1.5f, 1.5f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("SpikeWindup", new(PlayerPoseAction.SpikeWindup, 0.18f, 0f, 1.5f, 0.5f, 0f, 0.95f, 0.9f, 1.4f, 40f)),
            ("SpikeSwing", new(PlayerPoseAction.SpikeSwing, 0.07f, 0f, 1.5f, 0f, 0f, 0.95f, 0.9f, 1.4f, 40f)),
            ("SpikeFollow", new(PlayerPoseAction.SpikeFollowThrough, 0.15f, 0f, 1.5f, -1.5f, 0f, 0.95f, 0.9f, 1.4f, 40f)),
            ("BlockReach", new(PlayerPoseAction.BlockReach, 0.20f, 0f, 0f, 0.2f, 0f, 0.9f, 0.9f, 1.4f, 42f)),
            ("PassPlatform", new(PlayerPoseAction.PassPlatform, 0.15f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("SetHands", new(PlayerPoseAction.SetHands, 0.15f, 0f, 0f, 0f, 0f, 0.9f, 0.9f, 1.4f, 40f)),
            ("DiveReach", new(PlayerPoseAction.DiveReach, 0.22f, 0f, 3.0f, 0f, 0f, 0.9f, 0.9f, 1.6f, 40f))
        };

        var frames = new List<PoseFrameDto>(samples.Count);
        foreach (var (name, input) in samples)
        {
            var pose = RigPoseSolver.Solve(input, cfg);
            Assert.False(float.IsNaN(pose.HipsOffset.Y), $"{name}: NaN hips");
            Assert.True(pose.HipsOffset.Y > 0.10f, $"{name}: hips below ground ({pose.HipsOffset.Y:F2}m)");
            // Anatomical joint guardrails: knees bend backward only (>= 0 rad), elbows bend forward only (<= 0.15 rad)
            Assert.True(pose.LeftKneeEulerRad.X >= -0.05f && pose.RightKneeEulerRad.X >= -0.05f,
                $"{name}: knee inverted (L={pose.LeftKneeEulerRad.X:F2}, R={pose.RightKneeEulerRad.X:F2})");
            Assert.True(pose.LeftElbowEulerRad.X <= 0.15f && pose.RightElbowEulerRad.X <= 0.15f,
                $"{name}: elbow inverted (L={pose.LeftElbowEulerRad.X:F2}, R={pose.RightElbowEulerRad.X:F2})");

            frames.Add(BuildFrame(name, input, cfg));
        }

        if (Environment.GetEnvironmentVariable("SPIKER_DUMP_POSES") == "1")
        {
            string outPath = Environment.GetEnvironmentVariable("SPIKER_POSE_OUT")
                ?? Path.Combine(Path.GetTempPath(), "spiker_pose_dump.json");
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            File.WriteAllText(outPath, JsonSerializer.Serialize(frames, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
