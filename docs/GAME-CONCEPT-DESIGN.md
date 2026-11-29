# KILL LINE — Game Concept Design & Stat-Driven Architecture

> **Canonical Source of Truth** for core game design, stat-driven physics rules, and non-negotiable engineering invariants across Phase 1 and all future phases (Phase 2+ Elements, Life-Force, RPG Progression, Anime Character Rigging).

---

## 1. Core Identity & Pillars

**KILL LINE** is a 4v4 **physics-driven anime volleyball RPG** built in **Godot 4.7.2 (.NET) + C# .NET 10 LTS + Jolt Physics**.

1. **Physics First, Anime Through Physics:** Every rally outcome (aces, shanks, stuff blocks, soft touches, block-outs/tools, breakthroughs, mid-air whiffs, double jumps) emerges from real 3D trajectories, articulated limb hitboxes, and physical player stats — never scripted RNG dice rolls overriding physics.
2. **Single-Layer Stats (`5 Body Stats + 2 Match Bars`):**
   - **Body Stats (25–99):** `Strength`, `Agility`, `Endurance`, `Flexibility`, `Wit`.
   - **Match Bars (0–1):** `Stamina` (depletes on sprint/jump/hit, degrades all physical output below 40%), `Morale` (shifts on points/blocks, modulates explosiveness and control precision).
   - **LiveStats Everywhere:** Every in-match physical calculation, trajectory error cone, timing error, perception delay, and recovery duration MUST read `LiveState.LiveStats` (base stats modified by live `Stamina` and `Morale`), never stale base `Def.Stats`.
3. **Emergent Tactics vs. Rare Special Skills:**
   - Standard volleyball plays (`Minus Tempo`, `1st-Tempo Quick`, `Slide`, `Back-Row Pipe`, `Setter Dump`, `Intentional Tool`, `Block Funneling`, `Jump/Float Serve`) emerge from positioning, Body Stats, Habits/Proficiency, and the Minimax `ActionPolicy` layer.
   - Explicit named **Skills** (e.g., faked-only Elite `DOUBLE JUMP!`, and Phase 2 Element / Life-Force abilities) are rare, strictly gated, resource-costing moments that feel iconic and readable on court.

---

## 2. Inviolable Future Law — Zero Hardcoding & Stat-Driven Scaling

> **HARD RULE (NEVER BREAK IN ANY FUTURE PHASE):**
> 1. **Never break established gameplay/architecture rules** in [`AGENTS.md`](../AGENTS.md) or this document.
> 2. **Never hardcode or introduce fixed gameplay, timing, physics, or animation values** inside logic unless it falls into one of two strictly allowed categories:
>    - **Category A — Centralized Stat-Scaling Multipliers:** Stored in [`StatScalingConfig`](../src/Spiker.Core/Players/StatScalingConfig.cs) and externalized to [`godot/config/balance.json`](../godot/config/balance.json) (using built-in `System.Text.Json`) so balance passes tune every curve without editing C# logic.
>    - **Category B — Genuinely Static / Physical Constants:** Universal physics or FIVB court rules that do not depend on player stats (e.g. `Gravity = 9.81 m/s²`, `BallRadius = 0.105 m`, `NetHeight = 2.43 m`, normalized `CourtSpec` geometry, or anthropometry prior to Phase 2 Height/Body-Type modeling).
> 3. **Derive from Geometry & Physics First:** Whenever a value has a real physical definition (such as attacker strike height from `JumpHeight + RigPoseSolver.ComputeStrikeHandApexLocalY(SwingFactor)`, or blocker read lag from ball flight time `distToNet / expectedSpikeSpeed`), **compute it from physics and rig geometry** — never substitute a magic offset like `-0.10m` or `+0.06s`.

---

## 3. Complete Stat-to-Physics Matrix (`LiveStats` + `StatScalingConfig`)

All curves below read from `LiveState.LiveStats` (including `Stamina` fatigue and `Morale`) and source every multiplier from `StatScalingConfig` / `balance.json`.

### 3.1 Locomotion, Jump & Strike Fundamentals
| Physical Capability | Driving Stats | Fatigue / Morale Effect |
| --- | --- | --- |
| `MaxRunSpeed` & `Acceleration` | `Agility` + `Endurance` | Scales down under fatigue; Morale nudge |
| `JumpHeight` & `JumpVelocity` | `Strength` (gated by `LoadDepthFactor`) + `Agility` | Scales down under fatigue; Morale nudge |
| `MaxSpikeSpeed` & `MaxServeSpeed` | `Strength` (gated by `SwingFactor`) + `Agility` | Scales down under fatigue; Morale nudge |
| `PipeBroadJumpImpulse` | `Strength` + `Agility` + `LoadDepthFactor` | Scales down under fatigue |
| `ErrorConeDeg` | `Flexibility` + `Agility` | Widens under fatigue; **tightens with high Morale (Zone) / widens with low Morale (Tilt)** |
| `DiveReach` | `Flexibility` + `Agility` | Scales down under fatigue |
| `ReactionDelaySec` | `Wit` | Slows under fatigue |

### 3.2 Time-to-Apex Jump Timing (Zero Magic Offsets)
- **Attacker Target Contact Height:**
  $$\text{StrikeApexY} = \text{JumpHeight} + \text{RigPoseSolver.ComputeStrikeHandApexLocalY}(\text{SwingFactor})$$
  $$\text{targetY} = \min(\text{StrikeApexY},\; \text{setApexY})$$
- **Attacker Takeoff Sync:** Compare time-to-peak $t_{\text{peak}} = v_{\text{jump}} / g$ against predicted ball time to reach `targetY` ($t_{\text{ball}}$). Auto-trigger `JumpLoad` crouch ahead of takeoff by stat-derived `JumpLoadLeadSec` (`LoadDepthFactor` + `Agility` + fatigue).
- **Hybrid Blocker Sync:**
  - **`Read` Blockers:** Sync to $t_{\text{ball}} + t_{\text{toNet}}$, where $t_{\text{toNet}} = \max\!\left(0,\; \frac{|z_{\text{attack}}| - z_{\text{blockWall}}}{v_{\text{expectedSpike}}}\right)$. Back-row Pipes naturally wait for ball flight to the net; 1st-Tempo Quicks jump almost simultaneously.
  - **`Commit` Blockers:** Still launch early on middle/quick cues and stay genuinely vulnerable to Decoy fake-outs.
- **Single-Sample Timing Error:** Sampled **once per set** from `Wit` + `Stamina` fatigue + `Tempo` speed. Consequences are **100% physical** (early → falling arms / `SoftTouch` / low contact; late → rising arms / `Breakthrough` / mid-air `WHIFF!`).
- **Diegetic Readability Only:** Do **NOT** render `EARLY` / `LATE` text labels under `AI Sight [G]`; players read timing visually from limb extension and vertical apex.

### 3.3 Landing Recovery & `DOUBLE JUMP!` Special Skill
- **Normal Jumps:** Every player (including Elites) enforces full stat- & fatigue-scaled `LandingRecoverySec` on normal landings — eliminates pogo-stick double jumping.
- **`DOUBLE JUMP!` (Faked-Only Elite Special Skill):**
  - **Strict Gate:** Triggers **ONLY** when the blocker was genuinely faked out by a Decoy/Commit (`WasFakedOut`), meets fresh Elite thresholds (`Agility >= 80`, `Flexibility >= 76`, `StaminaRatio >= 0.45` — all in `StatScalingConfig`), and has **not yet used `DOUBLE JUMP!` in the current rally (max 1/rally)**.
  - **Physics & Cost:** Instant reflex rebound crouch (`~0.10–0.14s`), second-jump height `82–90%` of full jump, `1.5x` jump Stamina drain.
  - **Feedback:** Displays **`DOUBLE JUMP!`** overhead callout tag + burst ring VFX on takeoff.

### 3.4 Ball Aerodynamics
- **Topspin Magnus Dip (Jump Serve & Heavy Spike):** Scaled by `Strength + SwingFactor` (+ fatigue) via `Profile.TopspinScale` — weak hitters no longer produce elite-level vertical drop.
- **Float Serve Lateral Wobble:** Scaled by `Flexibility + Wit` (+ fatigue) via `Profile.FloatWobbleScale` — skilled float servers produce nastier mid-air drift.

### 3.5 Block Physics & Articulated Rig Durations
- **Block Stiffness:** `Strength + Endurance` (+ fatigue) governs Breakthrough threshold and Stuff return velocity.
- **Block Press Tilt (`PressTiltDegrees`):** Scaled by `Strength + Flexibility` (+ fatigue) — stronger/suppler hands press steeper downward into the attacker's court.
- **Block Hand Zones (`ToolEdgeZoneRatio`, `SoftTouchTopZoneRatio`):** Modulated by `Wit + Flexibility` (+ fatigue) — disciplined blockers seal outer tool edges tighter and control soft touches better.
- **All Rig Phase Durations (`LiveStats`):**
  - `BlockSpreadDurationSec` ← `Agility + Strength` + fatigue
  - `SwingStrikeDurationSec` ← `Agility + SwingFactor` + fatigue
  - `SwingWindupDurationSec`, `SwingFollowDurationSec`, `DiveExtendDurationSec` ← `Agility + Flexibility` + fatigue
  - `DiveRecoverySec` ← `Agility + Flexibility` + fatigue (via `LiveState.LiveStats`)

### 3.6 Mental Contests (Wit-vs-Wit) & Perception
- **Set Read Delay (`_setReadTimer`):** Head-to-head `Setter.Wit vs Defending Blockers' Wit` (+ fatigue) — elite Setters disguise hand release longer.
- **Setter Dump Deception Delay:** Head-to-head `Setter.Wit vs Defending Team Wit` (+ fatigue).
- **Commit Fake-Out Recovery Penalty (`CommitFakePenaltySec`):** Scaled by the faked blocker's `Wit + Agility` (+ fatigue) — sharper, nimbler MBs recover faster when fooled by a Decoy.
- **Receiver Seam Coordination (`MINE!` / `SEAM?`):** Uses `LiveState.LiveStats` so tired defenders accurately reflect degraded run speed and reaction time.

### 3.7 Stamina Economy & Endurance
- **Max Stamina Pool:** Driven by `Endurance`.
- **Between-Rally Recovery (`RallyRecovery`):** Scaled by `Endurance` (`Profile.StaminaRecoveryScale`) so high-Endurance athletes recover noticeably more gas between points.
- **Action Drain Efficiency (`JumpCost`, `HitCost`, `SprintCostPerSec`):** Scaled inversely by `Endurance` (`Profile.StaminaDrainScale`) so stamina-specialist athletes sustain peak form deep into 15-point sets.

### 3.8 Pro Volleyball Footwork, Head Look-At, Wide-Arc Runway & Kinetic Approach Momentum
- **3-Mode Footwork (Backpedal, Side-Shuffle, Turn-Sprint):** Pro players keep their torso open to the court instead of turning their backs unnecessarily. **Backpedal** (`0.70–0.88x` forward speed via `Profile.BackpedalSpeedRatio`) and **Side-Shuffle** (`0.76–0.92x` via `Profile.SideShuffleSpeedRatio`) scale with `Agility + Flexibility` (+ fatigue). Players only turn into a full forward sprint on long emergency chases (`dist > HalfLength * TurnSprintDistanceThresholdRatio`, default `0.52`) or curved attacking approaches.
- **Head Look-At Tracking:** Independently of torso heading during backpedals, lateral shuffles, or curved runways, players orient their head/gaze toward the live ball or setter cues for authentic court awareness and readable body language.
- **Wide-Arc Outside-Sideline Wing Runway:** High-`Agility` wing spikers flare outside the sideline (`1.08–1.25x HalfWidth` via `Profile.WideArcApproachWidthRatio`, scaled by `Agility` + fatigue) to carve a longer diagonal approach runway and enter the net at full kinetic momentum.
- **Penultimate-Step Momentum → Jump Height:** Standing leaps produce `82–88%` of peak `JumpHeight` (`Profile.StandingJumpRatio`, scaled by `Strength`). A full running approach converts horizontal momentum through the penultimate step into `+14%..+24%` extra vertical lift (`Profile.ApproachJumpBonusRatio`, scaled by `Agility + LoadDepthFactor` + fatigue), allowing runway attackers to soar to `100–106%` over stationary blockers while retaining a controlled `FrontRowAirCarryScale` (`0.42`) of forward mid-air carry.
- **Kinetic Approach → Spike Impact:** Standing or off-balance swings deliver `85–89%` of `MaxSpikeSpeed` (`Profile.StandingSpikeSpeedRatio`, scaled by `Strength`), whereas full-momentum approaches add `+13%..+21%` (`Profile.ApproachSpikeBonusRatio`, scaled by `Strength + SwingFactor + Agility` + fatigue) to reach `100–108%` peak strike velocity.

---

## 4. Structured 3-Layer AI Architecture

To keep tactical AI deterministic, explainable, and cleanly extensible for human-controlled players and Phase 2 Element abilities, all AI logic in `src/Spiker.Core/AI/` follows a **strict one-way 4-layer pipeline** (`L0 Perception → L3 Decision → L2 Movement → L1 Foundation`) communicating through shared immutable contracts in `Spiker.Core.AI` (`CourtSnapshot`, `AgentSnapshot`, `AgentIntent`, `AgentIntentKind`, `FoundationMotionResult`, `DecisionTrace`, `TraceStep`, `AiLayer`).

### 4.1 Layer Responsibilities & Strict Dependency Boundaries

| Layer | Namespace | Responsibility | Allowed AI Dependencies | Forbidden AI Dependencies |
| --- | --- | --- | --- | --- |
| **L0 — Perception** | `Spiker.Core.AI.Perception` | Read-only court sensing (`PerceptionLayer`: `SampleIncomingBall`, `ComputeSetReadDelay`, `ComputeSetterDumpDeception`, `SampleBlockerSight`) using `LiveState.LiveStats`. | `Spiker.Core.AI` (shared contracts) | `Foundation`, `Movement`, `Decision` |
| **L1 — Foundation** | `Spiker.Core.AI.Foundation` | Grounded motor execution (`FoundationControl`, `FoundationConfig`): 3-mode footwork (`EvaluateFootwork`, `StepGroundedMotion`), tangential `ComputeTeammateSeparation`, and `ResolveBodyOverlapAndNetClamp` (body spacing & net-plane clamp). | `Spiker.Core.AI`, `Perception` | `Movement`, `Decision` |
| **L2 — Movement** | `Spiker.Core.AI.Movement` | Tactical locomotion & jump timing (`ApproachPlanner`: `BuildApproachIntents`, `ComputeWideArcRunwayStart`, `BuildBaseTransitionIntents`; `JumpController`: `SampleSetTimingError`, `ComputeStrikeApexY`, `EvaluateAttackAndBlockJumps`, including faked-only Elite `DOUBLE JUMP!`). | `Spiker.Core.AI`, `Perception`, `Foundation` | `Decision` |
| **L3 — Decision** | `Spiker.Core.AI.Decision` | Strategic play-calling & rally orchestration (`AiMatchOrchestrator`, `ServeDecision`, `ReceiveDecision`, `OffenseDecision`, `BlockDecision`) combining Minimax `ActionPolicy`, habits, and momentum into `AgentIntent`s and `DecisionTrace` logs. | `Spiker.Core.AI`, `Perception`, `Foundation`, `Movement` | None (top orchestration layer) |

### 4.2 End-to-End Rally Pipeline (`AiMatchOrchestrator`)
Every rally phase flows through `AiMatchOrchestrator` in strict sequence:
`Serve (DecideServe)` → `Receive (DecideReceiveTracking)` → `Post-Pass Offense (DecidePostPassOffense)` → `Pre-Set Commit (DecidePreSetCommit)` → `Set Execution (DecideSetExecution)` → `Post-Set Read & Funnel (DecidePostSetReadAndFunnel)` → `Jump Timing (EvaluateJumpTiming)` → `Attack Strike (DecideAttackStrike)`.

- **Human/AI Symmetry:** Because `L3 Decision` emits pure `AgentIntent` commands consumed by `L2 Movement` and `L1 Foundation`, future human input or Phase 2 Element overrides can inject intents at the same boundary without duplicating footwork, jump physics, separation, or net-clamp logic.
- **Explainable `DecisionTrace`:** Each orchestrator phase records `TraceStep` entries tagged with `AiLayer` inside `DecisionTrace` (accessible via `LastTrace`, `RecentTraces`, `ToCompactLine()`, `ToMultilineReport()`, and `FormatRecentTracesReport()`), making every AI read, commit fake-out, Minimax choice, and `DOUBLE JUMP!` inspectable without polluting physics logic.
- **Automated Architecture Guardrail:** `tests/Spiker.Core.Tests/AiLayeredPipelineTests.cs` statically scans `src/Spiker.Core/AI/` to guarantee that no upward namespace references ever creep into `Perception`, `Foundation`, or `Movement`.

---

## 5. Explicitly Deferred to Phase 2+
- **Anthropometry & Character Height:** `StandingReach` and per-character limb segment lengths (`RigConfig`) remain uniform until Phase 2 introduces individual RPG character body heights/archetypes.
- **Elements, Life-Force & Anime 3D Models:** Rare physical-bending Element skills, Life-Force trade-offs, and stylized anime meshes/shaders belong to Phase 2.
