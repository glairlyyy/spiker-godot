using System;
using Spiker.Core.Animation;
using Spiker.Core.Math;
using Xunit;

namespace Spiker.Core.Tests;

public class RigPoseSolverTests
{
    private static RigPoseInput MakeInput(
        PlayerPoseAction action,
        float elapsedSec = 0f,
        float swingFactor = 0.85f,
        float loadDepthFactor = 0.85f,
        float diveReachMeters = 1.6f,
        float facingYawRad = 0f,
        bool isRightHanded = true) =>
        new(
            Action: action,
            ActionElapsedSec: elapsedSec,
            MoveCyclePhase: 0f,
            HorizontalSpeed: 0f,
            VerticalVelocity: 0f,
            FacingYawRad: facingYawRad,
            SwingFactor: swingFactor,
            LoadDepthFactor: loadDepthFactor,
            DiveReachMeters: diveReachMeters,
            BlockPressTiltDeg: 10f,
            IsRightHanded: isRightHanded);

    [Fact]
    public void JumpLoad_CrouchDepthScalesWithLoadDepthFactor()
    {
        var shallow = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.JumpLoad, loadDepthFactor: 0.60f));
        var deep = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.JumpLoad, loadDepthFactor: 1.00f));

        Assert.True(deep.HipsOffset.Y < shallow.HipsOffset.Y);
        Assert.True(deep.LeftKneeEulerRad.X > shallow.LeftKneeEulerRad.X);
        Assert.True(deep.RightKneeEulerRad.X > shallow.RightKneeEulerRad.X);
    }

    [Fact]
    public void SpikeWindup_BackswingAndTorsoTwistScaleWithSwingFactor()
    {
        float fullWindup = RigConfig.Default.SwingWindupDurationSec;
        var stiff = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.SpikeWindup, elapsedSec: fullWindup, swingFactor: 0.55f));
        var flexible = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.SpikeWindup, elapsedSec: fullWindup, swingFactor: 1.00f));

        Assert.True(flexible.RightShoulderEulerRad.X < stiff.RightShoulderEulerRad.X);
        Assert.True(MathF.Abs(flexible.TorsoEulerRad.Y) > MathF.Abs(stiff.TorsoEulerRad.Y));
    }

    [Fact]
    public void BlockReach_ArmsRiseAndSpreadProgressivelyOverTime()
    {
        float spreadDur = RigConfig.Default.BlockSpreadDurationSec;
        var start = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.BlockReach, elapsedSec: 0f));
        var full = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.BlockReach, elapsedSec: spreadDur));

        Assert.Equal(0f, start.BlockSpreadProgress, precision: 4);
        Assert.Equal(1f, full.BlockSpreadProgress, precision: 4);
        Assert.True(full.EffectiveBlockReachHeight > start.EffectiveBlockReachHeight);

        float startWidth = start.LeftBlockHandLocalPos.X - start.RightBlockHandLocalPos.X;
        float fullWidth = full.LeftBlockHandLocalPos.X - full.RightBlockHandLocalPos.X;
        Assert.True(fullWidth > startWidth);
    }

    [Fact]
    public void DiveReach_ExtendsPassPlatformForwardAndDropsHips()
    {
        var standingPass = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.PassPlatform));
        var fullDive = RigPoseSolver.Solve(MakeInput(
            PlayerPoseAction.DiveReach,
            elapsedSec: RigConfig.Default.DiveExtendDurationSec,
            diveReachMeters: 1.6f));

        Assert.True(fullDive.HipsOffset.Y < standingPass.HipsOffset.Y);
        Assert.True(fullDive.HipsEulerRad.X > 0.8f);
        Assert.True(fullDive.EffectiveDiveReachDist > standingPass.EffectiveDiveReachDist + 0.4f);
    }

    [Fact]
    public void SpikeSwing_StrikeHandReachesAboveStandingShoulderAtApex()
    {
        var midSwing = RigPoseSolver.Solve(MakeInput(PlayerPoseAction.SpikeSwing, elapsedSec: 0.07f));

        Assert.True(midSwing.StrikeHandLocalPos.Y > 2.0f);
        Assert.True(midSwing.StrikeHandLocalPos.Z > 0f);
    }

    [Fact]
    public void LocalToWorld_RotatesForwardVectorForTeamAAndTeamB()
    {
        var localForward = new Vec3(0f, 0f, 1f);
        var origin = Vec3.Zero;

        var teamA = RigPoseSolver.LocalToWorld(localForward, origin, 0f);
        var teamB = RigPoseSolver.LocalToWorld(localForward, origin, MathF.PI);

        Assert.Equal(0f, teamA.X, precision: 4);
        Assert.Equal(1f, teamA.Z, precision: 4);
        Assert.Equal(0f, teamB.X, precision: 4);
        Assert.Equal(-1f, teamB.Z, precision: 4);
    }

    [Fact]
    public void EvaluateAirborneSwing_CommitsAndHitsWhenBallIntersectsSwingingHand()
    {
        var attackerPos = new Vec3(-2.4f, 0.85f, -0.9f);
        var strikeHand = new Vec3(-2.55f, 2.95f, -0.75f);
        var ballPos = new Vec3(-2.45f, 3.00f, -0.78f);
        var ballVel = new Vec3(0f, -0.5f, 0f);

        var eval = RigPoseSolver.EvaluateAirborneSwing(
            strikeHand, ballPos, ballVel, attackerPos, currentReachHeight: 3.05f,
            isAirborne: true, hasCommittedSwing: false, isSwingActive: false, swingFinishedWithoutHit: false,
            tempoHitWindowHorizMeters: 1.15f, maxContactVelY: 1.2f);

        Assert.True(eval.ShouldCommitSwing);
        Assert.True(eval.IsHandContact);
        Assert.False(eval.IsMidAirWhiff);
    }

    [Fact]
    public void EvaluateAirborneSwing_WhiffsMidAirWhenSwingFinishesOutOfHandReach()
    {
        var attackerPos = new Vec3(-2.4f, 0.85f, -0.9f);
        var strikeHand = new Vec3(-2.55f, 2.95f, -0.75f);
        // Ball drifted 1.1m past the swinging hand -> misses during active swing, then WHIFFS on follow-through!
        var driftedBall = new Vec3(-1.45f, 2.95f, -0.75f);
        var ballVel = new Vec3(0.4f, -1.2f, 0f);

        var midSwing = RigPoseSolver.EvaluateAirborneSwing(
            strikeHand, driftedBall, ballVel, attackerPos, currentReachHeight: 3.05f,
            isAirborne: true, hasCommittedSwing: true, isSwingActive: true, swingFinishedWithoutHit: false,
            tempoHitWindowHorizMeters: 1.15f, maxContactVelY: 1.2f);
        Assert.False(midSwing.IsHandContact);
        Assert.False(midSwing.IsMidAirWhiff);

        var finished = RigPoseSolver.EvaluateAirborneSwing(
            strikeHand, driftedBall, ballVel, attackerPos, currentReachHeight: 3.05f,
            isAirborne: true, hasCommittedSwing: true, isSwingActive: false, swingFinishedWithoutHit: true,
            tempoHitWindowHorizMeters: 1.15f, maxContactVelY: 1.2f);
        Assert.False(finished.IsHandContact);
        Assert.True(finished.IsMidAirWhiff);
    }
}
