using Spiker.Core.Court;
using Spiker.Core.Math;
using Spiker.Core.Players;

namespace Spiker.Core.Match;

public enum BlockOrder
{
    Read,     // Wait until ball leaves setter's hands, then react by Wit + sprint by Agility
    Commit,   // Lock onto middle attacker early (beats 1st-Tempo Quick, leaves wing open)
    StayBack  // Do not jump at the net; defend backcourt
}

public enum BlockContactKind
{
    Stuff,     // Center of hands: pressed downward into attacker's court
    SoftTouch, // Top fingertip edge: slows & pops ball up for defenders
    ToolEdge   // Outer side edge: deflects off-angle / block-out
}

/// <summary>
/// Centralized, data-driven tuning for 3D blocking hitboxes, double-block spacing, and block coverage.
/// </summary>
public sealed record BlockTuning(
    float HandBoxWidthMeters = 0.74f,
    float HandBoxHeightMeters = 0.56f,
    float HandBoxThicknessMeters = 0.14f,
    float PressTiltDegrees = 18f,
    float BlockNetOffsetRatio = 0.055f,
    float DoubleBlockSeamOffsetMeters = 0.78f,
    float CoverageRadiusRatio = 0.48f,
    float DeepCoverageDepthRatio = 0.68f,
    float SoftTouchTopZoneRatio = 0.25f,
    float ToolEdgeZoneRatio = 0.22f,
    float WingBlockThresholdWidthRatio = 0.30f,
    float CommitFakePenaltySec = 0.36f,
    float MaxBlockersPerAttack = 2
)
{
    public static readonly BlockTuning Default = new();
}

public readonly record struct BlockAssignment(
    int PlayerIndex,
    Vec3 TargetSpot,
    bool ApplyReactionDelay,
    float ExtraReactionDelaySec = 0f
);

/// <summary>
/// Pure C# blocker positioning, Read/Commit scheduling (with real fake-out penalty), Block Coverage, and 3D hand-zone classification.
/// </summary>
public static class BlockBrain
{
    public static List<BlockAssignment> PlanBlocks(
        TeamDef defendingTeam,
        IReadOnlyList<Vec3> positions,
        Vec3 attackSpot,
        CourtSpec court,
        BlockOrder mbOrder,
        bool isCommitPhase,
        BlockTuning? tuning = null,
        Func<int, bool>? isFrontRow = null)
    {
        var cfg = tuning ?? BlockTuning.Default;
        var result = new List<BlockAssignment>();
        float s = (int)defendingTeam.Side;
        float blockZ = s * court.HalfLength * cfg.BlockNetOffsetRatio;
        float clampedX = System.Math.Clamp(attackSpot.X, -court.HalfWidth * 0.85f, court.HalfWidth * 0.85f);
        bool Front(int idx) => isFrontRow == null || isFrontRow(idx);

        if (isCommitPhase)
        {
            if (mbOrder != BlockOrder.Commit)
                return result;

            int mbOrd = 0;
            for (int i = 0; i < defendingTeam.Roster.Count; i++)
            {
                if (!Front(i) || defendingTeam.Roster[i].Role != Role.MiddleBlocker) continue;
                float offset = mbOrd == 0 ? 0f : (mbOrd % 2 == 1 ? cfg.DoubleBlockSeamOffsetMeters : -cfg.DoubleBlockSeamOffsetMeters);
                float x = System.Math.Clamp(offset, -court.HalfWidth * 0.8f, court.HalfWidth * 0.8f);
                result.Add(new BlockAssignment(i, new Vec3(x, 0f, blockZ), ApplyReactionDelay: false));
                mbOrd++;
                if (result.Count >= cfg.MaxBlockersPerAttack) break;
            }
            return result;
        }

        bool isWingAttack = MathF.Abs(clampedX) >= court.HalfWidth * cfg.WingBlockThresholdWidthRatio;
        var candidates = new List<(int Index, float Eta, int Priority, float FakePenalty)>();

        for (int i = 0; i < defendingTeam.Roster.Count; i++)
        {
            if (!Front(i)) continue;

            var p = defendingTeam.Roster[i];
            if (p.Role == Role.MiddleBlocker && mbOrder == BlockOrder.StayBack)
                continue;
            if (p.Role == Role.Setter && !isWingAttack && isFrontRow == null)
                continue;

            // Real Commit risk: if MB committed to the middle and the setter went outside, they suffer a fake-out freeze penalty!
            float fakePenalty = (p.Role == Role.MiddleBlocker && mbOrder == BlockOrder.Commit && isWingAttack)
                ? cfg.CommitFakePenaltySec
                : 0f;

            var prof = p.Stats.ToPhysicalProfile();
            float dx = clampedX - positions[i].X;
            float dz = blockZ - positions[i].Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            float eta = prof.ReactionDelaySec + fakePenalty + dist / prof.MaxRunSpeed;

            int priority = p.Role == Role.MiddleBlocker ? 0
                         : p.Role == Role.WingSpiker ? 1
                         : 2;

            candidates.Add((i, eta, priority, fakePenalty));
        }

        candidates.Sort((a, b) =>
        {
            int pCmp = a.Priority.CompareTo(b.Priority);
            return pCmp != 0 ? pCmp : a.Eta.CompareTo(b.Eta);
        });

        int count = System.Math.Min((int)cfg.MaxBlockersPerAttack, candidates.Count);
        for (int k = 0; k < count; k++)
        {
            int idx = candidates[k].Index;
            float seamShift = 0f;
            if (k == 1)
            {
                float insideDir = clampedX >= 0f ? -1f : 1f;
                seamShift = insideDir * cfg.DoubleBlockSeamOffsetMeters;
            }
            float targetX = System.Math.Clamp(clampedX + seamShift, -court.HalfWidth * 0.88f, court.HalfWidth * 0.88f);
            bool needsReaction = !(defendingTeam.Roster[idx].Role == Role.MiddleBlocker && mbOrder == BlockOrder.Commit && !isWingAttack);
            result.Add(new BlockAssignment(idx, new Vec3(targetX, 0f, blockZ), ApplyReactionDelay: needsReaction, ExtraReactionDelaySec: candidates[k].FakePenalty));
        }

        return result;
    }

    /// <summary>
    /// Computes Block Coverage positions for non-attacking teammates tightening around their attacker
    /// to dig potential Stuff Blocks.
    /// </summary>
    public static Dictionary<int, Vec3> PlanCoverage(
        TeamDef attackingTeam,
        int attackerIndex,
        Vec3 attackSpot,
        CourtSpec court,
        BlockTuning? tuning = null)
    {
        var cfg = tuning ?? BlockTuning.Default;
        var map = new Dictionary<int, Vec3>();
        float s = (int)attackingTeam.Side;
        float radius = court.HalfWidth * cfg.CoverageRadiusRatio;

        var others = new List<int>();
        for (int i = 0; i < attackingTeam.Roster.Count; i++)
        {
            if (i != attackerIndex) others.Add(i);
        }

        // Place first 2 teammates in a wide coverage arc around the attacker; keep the 3rd deep for long rebounds
        for (int k = 0; k < others.Count; k++)
        {
            if (k == others.Count - 1 && others.Count >= 3)
            {
                float deepX = System.Math.Clamp(-attackSpot.X * 0.45f, -court.HalfWidth * 0.75f, court.HalfWidth * 0.75f);
                float deepZ = s * court.HalfLength * cfg.DeepCoverageDepthRatio;
                map[others[k]] = new Vec3(deepX, 0f, deepZ);
                continue;
            }

            float angle = k == 0 ? -0.85f : 0.85f;
            float x = System.Math.Clamp(attackSpot.X + MathF.Sin(angle) * radius, -court.HalfWidth * 0.88f, court.HalfWidth * 0.88f);
            float z = System.Math.Clamp(
                attackSpot.Z + s * (MathF.Cos(angle) * radius + court.HalfLength * 0.14f),
                s < 0 ? -court.HalfLength * 0.90f : court.HalfLength * 0.14f,
                s < 0 ? -court.HalfLength * 0.14f : court.HalfLength * 0.90f
            );
            map[others[k]] = new Vec3(x, 0f, z);
        }

        return map;
    }

    /// <summary>
    /// Classifies where on the 3D block hand box the ball struck (in local box coordinates centered at 0,0,0).
    /// </summary>
    public static BlockContactKind ClassifyBlockContact(Vec3 localHitOffset, BlockTuning? tuning = null)
    {
        var cfg = tuning ?? BlockTuning.Default;
        float halfW = cfg.HandBoxWidthMeters * 0.5f;
        float halfH = cfg.HandBoxHeightMeters * 0.5f;

        if (localHitOffset.Y >= halfH * (1f - 2f * cfg.SoftTouchTopZoneRatio))
            return BlockContactKind.SoftTouch;

        if (MathF.Abs(localHitOffset.X) >= halfW * (1f - 2f * cfg.ToolEdgeZoneRatio))
            return BlockContactKind.ToolEdge;

        return BlockContactKind.Stuff;
    }
}
