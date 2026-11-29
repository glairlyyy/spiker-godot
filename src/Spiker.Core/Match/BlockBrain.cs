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
    Stuff,        // Center of strong hands: pressed downward into attacker's court
    SoftTouch,    // Top fingertip edge: slows & pops ball up for defenders
    ToolEdge,     // Outer side edge: deflects sharply sideways (block-out)
    Breakthrough  // Heavy spike overpowers weak block stiffness and smashes through into defender's court
}

/// <summary>
/// Centralized, data-driven tuning for 3D blocking hitboxes, deflection physics, double-block spacing, and block coverage.
/// </summary>
public sealed record BlockTuning(
    float HandBoxWidthMeters = 0.74f,
    float HandBoxHeightMeters = 0.56f,
    float HandBoxThicknessMeters = 0.14f,
    float PressTiltDegrees = 42f,
    float BlockNetOffsetRatio = 0.055f,
    float DoubleBlockSeamOffsetMeters = 0.78f,
    float CoverageRadiusRatio = 0.48f,
    float DeepCoverageDepthRatio = 0.68f,
    float SoftTouchTopZoneRatio = 0.17f,
    float ToolEdgeZoneRatio = 0.14f,
    float WingBlockThresholdWidthRatio = 0.30f,
    float CommitFakePenaltySec = 0.36f,
    float BreakthroughBaseSpeedThreshold = 26.5f,
    float BreakthroughRetainedSpeedRatio = 0.58f,
    float ToolSidewaysDeflectRatio = 0.56f,
    float ToolForwardCarryRatio = 0.42f,
    float ToolUpwardPopSpeed = 3.2f,
    float SoftTouchHorizDamp = 0.45f,
    float SoftTouchMinUpSpeed = 5.2f,
    float StuffReturnSpeedRatio = 0.74f,
    float MaxBlockersPerAttack = 2
)
{
    public static readonly BlockTuning Default = new();
}

public readonly record struct BlockDeflectionResult(
    BlockContactKind Kind,
    Vec3 OutgoingVelocity
);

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
    /// <summary>
    /// Computes the Commit Decoy fake-out recovery freeze duration from the faked blocker's live Wit, Agility, and Stamina fatigue.
    /// </summary>
    public static float ComputeCommitFakePenaltySec(PlayerStats blockerLiveStats, StatScalingConfig? scaling = null)
    {
        var cfg = scaling ?? StatScalingConfig.Default;
        var s = blockerLiveStats.Clamped();
        float witN = (s.Wit - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
        float agiN = (s.Agility - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
        float fresh = System.Math.Clamp(s.StaminaRatio / MathF.Max(0.01f, cfg.FatigueThreshold), 0f, 1f);
        float raw = (cfg.CommitFakeBasePenaltySec - cfg.CommitFakeSpanPenaltySec * (0.55f * witN + 0.45f * agiN))
            * (1f + cfg.CommitFakeFatiguePenaltyScale * (1f - fresh));
        return System.Math.Clamp(raw, cfg.CommitFakeMinPenaltySec, cfg.CommitFakeMaxPenaltySec);
    }

    internal static float ResolveCommitFakePenaltySec(
        PlayerStats blockerLiveStats,
        BlockTuning? tuning,
        StatScalingConfig? scaling)
    {
        float statPenalty = ComputeCommitFakePenaltySec(blockerLiveStats, scaling);
        if (tuning != null && tuning.CommitFakePenaltySec != BlockTuning.Default.CommitFakePenaltySec)
        {
            float ratio = tuning.CommitFakePenaltySec / MathF.Max(1e-4f, BlockTuning.Default.CommitFakePenaltySec);
            return MathF.Max(0f, statPenalty * ratio);
        }

        return statPenalty;
    }

    public static List<BlockAssignment> PlanBlocks(
        TeamDef defendingTeam,
        IReadOnlyList<Vec3> positions,
        Vec3 attackSpot,
        CourtSpec court,
        BlockOrder mbOrder,
        bool isCommitPhase,
        BlockTuning? tuning = null,
        Func<int, bool>? isFrontRow = null,
        StatScalingConfig? scaling = null)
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
                ? ResolveCommitFakePenaltySec(p.Stats, tuning, scaling)
                : 0f;

            var prof = p.Stats.ToPhysicalProfile(scaling);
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
    public static BlockContactKind ClassifyBlockContact(
        Vec3 localHitOffset,
        BlockTuning? tuning = null,
        float? softTouchTopZoneRatio = null,
        float? toolEdgeZoneRatio = null)
    {
        var cfg = tuning ?? BlockTuning.Default;
        float halfW = cfg.HandBoxWidthMeters * 0.5f;
        float halfH = cfg.HandBoxHeightMeters * 0.5f;
        float softRatio = softTouchTopZoneRatio ?? cfg.SoftTouchTopZoneRatio;
        float toolRatio = toolEdgeZoneRatio ?? cfg.ToolEdgeZoneRatio;

        if (localHitOffset.Y >= halfH * (1f - 2f * softRatio))
            return BlockContactKind.SoftTouch;

        if (MathF.Abs(localHitOffset.X) >= halfW * (1f - 2f * toolRatio))
            return BlockContactKind.ToolEdge;

        return BlockContactKind.Stuff;
    }

    /// <summary>
    /// Computes the outgoing 3D ball velocity after striking a blocker's hands based on contact zone,
    /// incoming spike speed, and the blocker's physical BlockStiffness (Strength + Endurance).
    /// </summary>
    public static BlockDeflectionResult ResolveBlockDeflection(
        Vec3 localHitOffset,
        Vec3 incomingVelocity,
        float blockStiffness,
        CourtSide blockerSide,
        BlockTuning? tuning = null,
        float? pressTiltDegrees = null,
        float? softTouchTopZoneRatio = null,
        float? toolEdgeZoneRatio = null)
    {
        var cfg = tuning ?? BlockTuning.Default;
        var zoneKind = ClassifyBlockContact(localHitOffset, cfg, softTouchTopZoneRatio, toolEdgeZoneRatio);
        float inSpeed = incomingVelocity.Length();
        float intoBlockerCourtZ = (int)blockerSide; // +1 for TeamB, -1 for TeamA

        // 1. Soft Touch (top fingertips): slows ball & pops it high into defender's court
        if (zoneKind == BlockContactKind.SoftTouch)
        {
            var outVel = new Vec3(
                incomingVelocity.X * cfg.SoftTouchHorizDamp,
                MathF.Max(incomingVelocity.Y * 0.3f, cfg.SoftTouchMinUpSpeed),
                intoBlockerCourtZ * MathF.Max(2.2f, MathF.Abs(incomingVelocity.Z) * cfg.SoftTouchHorizDamp)
            );
            return new BlockDeflectionResult(BlockContactKind.SoftTouch, outVel);
        }

        // 2. Sideways Tool / Block-Out (outer edge of hands): deflects sharply sideways off the edge!
        if (zoneKind == BlockContactKind.ToolEdge)
        {
            float sideDir = localHitOffset.X >= 0f ? 1f : -1f;
            float outX = sideDir * MathF.Max(6.5f, inSpeed * cfg.ToolSidewaysDeflectRatio);
            float outZ = intoBlockerCourtZ * MathF.Max(3.0f, MathF.Abs(incomingVelocity.Z) * cfg.ToolForwardCarryRatio);
            var outVel = new Vec3(outX, cfg.ToolUpwardPopSpeed, outZ);
            return new BlockDeflectionResult(BlockContactKind.ToolEdge, outVel);
        }

        // 3. Breakthrough (heavy spike overpowering weak block hands): smashes through into defender's court!
        float stiffness = System.Math.Clamp(blockStiffness, 0.30f, 1.0f);
        float breakThreshold = cfg.BreakthroughBaseSpeedThreshold * stiffness;
        if (inSpeed > breakThreshold)
        {
            float retain = cfg.BreakthroughRetainedSpeedRatio;
            var outVel = new Vec3(
                incomingVelocity.X * retain + localHitOffset.X * 2.5f,
                MathF.Min(-1.8f, incomingVelocity.Y * retain),
                intoBlockerCourtZ * MathF.Max(4.5f, MathF.Abs(incomingVelocity.Z) * retain)
            );
            return new BlockDeflectionResult(BlockContactKind.Breakthrough, outVel);
        }

        // 4. Stuff Block (solid center of strong hands): pressed sharply downward back into attacker's court!
        float backToAttackerZ = -intoBlockerCourtZ;
        float returnSpeed = MathF.Max(5.5f, inSpeed * cfg.StuffReturnSpeedRatio * stiffness);
        float tiltRad = (pressTiltDegrees ?? cfg.PressTiltDegrees) * (MathF.PI / 180f);
        var stuffVel = new Vec3(
            incomingVelocity.X * 0.35f + localHitOffset.X * 3.0f,
            -MathF.Max(3.2f, returnSpeed * MathF.Sin(tiltRad) + 2.2f),
            backToAttackerZ * returnSpeed * MathF.Cos(tiltRad)
        );
        return new BlockDeflectionResult(BlockContactKind.Stuff, stuffVel);
    }

    /// <summary>
    /// Selects the blocking funnel mode (TakeCross, TakeLine, or Neutral) for the current attack location
    /// based on front-row blocker Wit, wing-attack threshold, and tactical funnel order.
    /// </summary>
    public static FunnelDecision ChooseFunnelMode(
        TeamDef defendingTeam,
        Vec3 attackSpot,
        CourtSpec court,
        BlockFunnelOrder order = BlockFunnelOrder.Auto,
        Random? rng = null,
        FunnelTuning? funnelTuning = null,
        Func<int, bool>? isFrontRow = null)
    {
        var fcfg = funnelTuning ?? FunnelTuning.Default;
        bool isWing = MathF.Abs(attackSpot.X) >= court.HalfWidth * fcfg.FunnelWingThresholdRatio;

        float maxFrontWit = 0f;
        for (int i = 0; i < defendingTeam.Roster.Count; i++)
        {
            if (isFrontRow == null || isFrontRow(i))
                maxFrontWit = System.Math.Max(maxFrontWit, defendingTeam.Roster[i].Stats.Wit);
        }

        FunnelMode mode;
        if (order == BlockFunnelOrder.Neutral)
        {
            mode = FunnelMode.Neutral;
        }
        else if (order == BlockFunnelOrder.TakeCross)
        {
            mode = FunnelMode.TakeCross;
        }
        else if (order == BlockFunnelOrder.TakeLine)
        {
            mode = FunnelMode.TakeLine;
        }
        else
        {
            if (!isWing || maxFrontWit < fcfg.FunnelMinBlockerWit)
            {
                mode = FunnelMode.Neutral;
            }
            else
            {
                float wingFrac = System.Math.Clamp(MathF.Abs(attackSpot.X) / MathF.Max(0.1f, court.HalfWidth), 0f, 1f);
                float witN = (PlayerStats.ClampStat(maxFrontWit) - PlayerStats.MinStat) / (PlayerStats.MaxStat - PlayerStats.MinStat);
                var candidates = new[]
                {
                    ActionPolicy.Evaluate(
                        FunnelMode.TakeCross,
                        0.70f + 0.20f * witN,
                        0.24f + 0.10f * (1f - wingFrac),
                        maxFrontWit,
                        rng,
                        "Shut cross-court threat on wing attack"),
                    ActionPolicy.Evaluate(
                        FunnelMode.TakeLine,
                        0.68f + 0.20f * witN,
                        0.27f + 0.08f * wingFrac,
                        maxFrontWit,
                        rng,
                        "Take line and funnel wing attack cross")
                };
                mode = ActionPolicy.Select(candidates, rng).ChosenAction;
            }
        }

        float shiftMag = court.HalfWidth * fcfg.FunnelBlockShiftRatio;
        float wingSign = attackSpot.X >= 0f ? 1f : -1f;
        float blockShiftMeters = mode switch
        {
            FunnelMode.TakeCross => -wingSign * shiftMag,
            FunnelMode.TakeLine => wingSign * shiftMag,
            _ => 0f
        };

        string tag = mode switch
        {
            FunnelMode.TakeCross => "FUNNEL X",
            FunnelMode.TakeLine => "FUNNEL L",
            _ => ""
        };

        return new FunnelDecision(mode, blockShiftMeters, isWing, tag);
    }

    /// <summary>
    /// Builds a coordinated block-plus-backcourt funnel defense plan: shifts blockers to close
    /// the designated lane and positions backcourt diggers in the open channel and tip-cover zone.
    /// </summary>
    public static FunnelDefensePlan PlanFunnelDefense(
        TeamDef defendingTeam,
        IReadOnlyList<Vec3> positions,
        Vec3 attackSpot,
        CourtSpec court,
        BlockOrder mbOrder,
        BlockFunnelOrder funnelOrder = BlockFunnelOrder.Auto,
        Random? rng = null,
        BlockTuning? blockTuning = null,
        FunnelTuning? funnelTuning = null,
        Func<int, bool>? isFrontRow = null)
    {
        var fcfg = funnelTuning ?? FunnelTuning.Default;
        var decision = ChooseFunnelMode(defendingTeam, attackSpot, court, funnelOrder, rng, fcfg, isFrontRow);
        var baseBlocks = PlanBlocks(defendingTeam, positions, attackSpot, court, mbOrder, isCommitPhase: false, blockTuning, isFrontRow);

        float maxBlockX = court.HalfWidth * 0.90f;
        var shiftedBlocks = new List<BlockAssignment>(baseBlocks.Count);
        var blockerIndices = new HashSet<int>();
        for (int i = 0; i < baseBlocks.Count; i++)
        {
            var assignment = baseBlocks[i];
            blockerIndices.Add(assignment.PlayerIndex);
            float effectiveShift = assignment.ExtraReactionDelaySec > 0f
                ? decision.BlockShiftMeters * fcfg.FunnelCommitFakeShiftScale
                : decision.BlockShiftMeters;
            float shiftedX = System.Math.Clamp(assignment.TargetSpot.X + effectiveShift, -maxBlockX, maxBlockX);
            shiftedBlocks.Add(assignment with
            {
                TargetSpot = new Vec3(shiftedX, assignment.TargetSpot.Y, assignment.TargetSpot.Z)
            });
        }

        var nonBlockers = new List<int>();
        for (int i = 0; i < defendingTeam.Roster.Count; i++)
        {
            if (!blockerIndices.Contains(i))
                nonBlockers.Add(i);
        }

        float s = (int)defendingTeam.Side;
        float wingSign = attackSpot.X >= 0f ? 1f : -1f;
        float maxCourtX = court.HalfWidth * 0.95f;
        float minSideZ = s < 0 ? -court.HalfLength * 0.95f : court.HalfLength * 0.05f;
        float maxSideZ = s < 0 ? -court.HalfLength * 0.05f : court.HalfLength * 0.95f;

        float openX = decision.Mode switch
        {
            FunnelMode.TakeCross => wingSign * court.HalfWidth * fcfg.DiggerOpenLaneLateralRatio,
            FunnelMode.TakeLine => -wingSign * court.HalfWidth * fcfg.DiggerOpenLaneLateralRatio,
            _ => -wingSign * court.HalfWidth * (fcfg.DiggerOpenLaneLateralRatio * 0.5f)
        };
        float openZ = decision.Mode == FunnelMode.Neutral
            ? s * court.HalfLength * fcfg.DiggerNeutralDepthRatio
            : s * court.HalfLength * fcfg.DiggerOpenLaneDepthRatio;
        var openSpot = new Vec3(
            System.Math.Clamp(openX, -maxCourtX, maxCourtX),
            0f,
            System.Math.Clamp(openZ, minSideZ, maxSideZ));

        float tipX = decision.Mode == FunnelMode.TakeCross
            ? wingSign * court.HalfWidth * fcfg.DiggerTipCoverLateralRatio * 0.45f
            : wingSign * court.HalfWidth * fcfg.DiggerTipCoverLateralRatio;
        float tipZ = s * court.HalfLength * fcfg.DiggerTipCoverDepthRatio;
        var tipSpot = new Vec3(
            System.Math.Clamp(tipX, -maxCourtX, maxCourtX),
            0f,
            System.Math.Clamp(tipZ, minSideZ, maxSideZ));

        var diggers = new List<DiggerAssignment>(nonBlockers.Count);
        if (nonBlockers.Count > 0)
        {
            int primaryIdx = nonBlockers[0];
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < nonBlockers.Count; i++)
            {
                int idx = nonBlockers[i];
                if (idx >= positions.Count) continue;
                float dx = positions[idx].X - openSpot.X;
                float dz = positions[idx].Z - openSpot.Z;
                float distSq = dx * dx + dz * dz;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    primaryIdx = idx;
                }
            }

            string primaryRole = decision.Mode switch
            {
                FunnelMode.TakeCross => "LINE DIG",
                FunnelMode.TakeLine => "CROSS DIG",
                _ => "DEEP DIG"
            };
            diggers.Add(new DiggerAssignment(primaryIdx, openSpot, primaryRole, ApplyReactionDelay: true));

            int secondaryCount = 0;
            for (int i = 0; i < nonBlockers.Count; i++)
            {
                int idx = nonBlockers[i];
                if (idx == primaryIdx) continue;
                if (secondaryCount == 0)
                {
                    diggers.Add(new DiggerAssignment(idx, tipSpot, "TIP COVER"));
                }
                else
                {
                    var backupSpot = new Vec3(
                        System.Math.Clamp(-openSpot.X * 0.75f, -maxCourtX, maxCourtX),
                        0f,
                        System.Math.Clamp(s * court.HalfLength * fcfg.DiggerNeutralDepthRatio, minSideZ, maxSideZ));
                    diggers.Add(new DiggerAssignment(idx, backupSpot, "DEEP BACKUP"));
                }
                secondaryCount++;
            }
        }

        float y = fcfg.FunnelOverlayYOffsetMeters;
        var attackOrigin = new Vec3(attackSpot.X, y, attackSpot.Z);
        float laneEndZ = System.Math.Clamp(s * court.HalfLength * fcfg.FunnelLineLengthRatio, minSideZ, maxSideZ);
        float coneSpread = court.HalfWidth * fcfg.FunnelClosedConeSpreadRatio;
        float closedCenterX = decision.Mode switch
        {
            FunnelMode.TakeCross => -wingSign * court.HalfWidth * fcfg.DiggerOpenLaneLateralRatio,
            FunnelMode.TakeLine => wingSign * court.HalfWidth * fcfg.DiggerOpenLaneLateralRatio,
            _ => 0f
        };

        var blockedStart = attackOrigin;
        var blockedEnd = new Vec3(System.Math.Clamp(closedCenterX - coneSpread, -maxCourtX, maxCourtX), y, laneEndZ);
        var blockedSecondaryEnd = new Vec3(System.Math.Clamp(closedCenterX + coneSpread, -maxCourtX, maxCourtX), y, laneEndZ);
        var openStart = attackOrigin;
        var openEnd = new Vec3(openSpot.X, y, laneEndZ);
        var diggerSpot = new Vec3(openSpot.X, y, openSpot.Z);

        var overlay = new FunnelOverlayGeometry(
            decision.Mode,
            attackOrigin,
            blockedStart,
            blockedEnd,
            blockedSecondaryEnd,
            openStart,
            openEnd,
            diggerSpot);

        return new FunnelDefensePlan(decision, shiftedBlocks, diggers, overlay);
    }
}
