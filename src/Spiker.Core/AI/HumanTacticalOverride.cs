using System;
using Spiker.Core.Court;
using Spiker.Core.Match;
using Spiker.Core.Math;

namespace Spiker.Core.AI;

/// <summary>
/// Human serve call overriding target placement on the opposing court and optional Jump/Float choice.
/// Still obeys live server Error Cone and aerodynamics.
/// </summary>
public readonly record struct HumanServeOverride(
    Vec3 TargetSpotXZ,
    bool? ForceJumpServe = null);

/// <summary>
/// Human offensive call overriding the set target spiker (or Setter Dump) and/or desired spike landing spot.
/// </summary>
public readonly record struct HumanOffenseOverride(
    int? PreferredAttackerIndex = null,
    bool ForceSetterDump = false,
    Vec3? PreferredSpikeSpotXZ = null);

/// <summary>
/// Human defensive block call overriding Read vs Commit and optionally naming the opponent attacker to commit on.
/// </summary>
public readonly record struct HumanBlockOverride(
    BlockOrder Order,
    int? CommitTargetAttackerIndex = null);

/// <summary>
/// Pure geometry helpers for clamping human court clicks safely inside the opponent's legal court bounds.
/// </summary>
public static class HumanTacticalOverride
{
    public static Vec3 ClampToOpponentCourt(
        Vec3 worldSpot,
        CourtSide activeSide,
        CourtSpec court,
        float marginRatio = 0.08f)
    {
        float oppSign = -(int)activeSide;
        float maxX = court.HalfWidth * (1f - marginRatio);
        float minZ = court.BallRadius * 3f;
        float maxZ = court.HalfLength * (1f - marginRatio);

        float clampedX = System.Math.Clamp(worldSpot.X, -maxX, maxX);
        float depth = System.Math.Clamp(worldSpot.Z * oppSign, minZ, maxZ);
        return new Vec3(clampedX, court.BallRadius, oppSign * depth);
    }
}
