# KILL LINE — Phase 2 (M2) Fresh-Agent Handover

> **Purpose:** Clean, self-contained onboarding document for starting **Phase 2 (M2)** in a brand-new Agent session with a fresh context window. You do **not** need Phase 1 history, old plans, or debugging logs — treat the current `main` branch as a verified, locked match-engine foundation.

---

## 1. Minimum Bootstrap Reading (Read ONLY These 3 Files First)

1. [`AGENTS.md`](../AGENTS.md) — **8 Non-Negotiable Hard Rules** (Zero Hardcoding / Stat-Scaling Law, Summarize & Ask First, Pure Core, Build & Test Gate, Single-Layer Stats, Emergent Tactics vs. Rare Skills, Subagent Context Isolation + Zero-Wait Parallelism + Single Build Gate, Strict One-Way AI Layering).
2. [`docs/GAME-CONCEPT-DESIGN.md`](GAME-CONCEPT-DESIGN.md) — Canonical stat-to-physics matrix, 3-layer AI contracts, and Section 5 (Phase 2 scope).
3. **This file** (`docs/PHASE2-HANDOVER.md`) — Current baseline, Phase 2 extension seams, and startup checklist.

*(Skip `docs/PHASE1-BLUEPRINT.md`, `docs/P1.8-PLAN.md`, and `docs/VOLLEYBALL-GUIDE.md` unless you explicitly need domain detail later.)*

---

## 2. Current Verified Baseline (Phase 1 Complete)

- **Repository:** `glairlyyy/spiker-godot` (branch `main`, baseline commit `3e447e0`)
- **Stack:** Godot **4.7.2 (.NET)** + **C# .NET 10 LTS** + **Jolt Physics** (Desktop PC)
- **Solution & Gate:**
  ```bash
  dotnet build Spiker.sln && dotnet test tests/Spiker.Core.Tests/Spiker.Core.Tests.csproj --no-build --verbosity minimal
  ```
  - Current status: **0 Warnings, 0 Errors, 131/131 xUnit tests passing** (including automated static AI layer dependency guardrails).
- **What Is Already Built & Working (Do Not Rebuild):**
  - **4v4 Volleyball Engine (`src/Spiker.Core/`):** Zero `Godot.*` dependencies. Full FIVB 2-Front/2-Back Side-Out rotation, 3-touch tracking, real Topspin Magnus dip & Float wobble aerodynamics, 3D Block deflection physics (`Stuff`, `SoftTouch`, `ToolEdge`, `Breakthrough`), 6-tier offense tempo ladder (`Minus` → `Pipe`), Minimax `ActionPolicy`, emergent `PlayRecognizer` + `MatchBoxScore`.
  - **100% Stat-Driven Scaling (`StatScalingConfig.cs` ↔ `godot/config/balance.json`):** 112 hot-tunable parameters driving run speed, jump height, strike velocity, Time-to-Apex jump timing, faked-only Elite `DOUBLE JUMP!`, stamina economy, Wit-vs-Wit perception, 3-mode pro footwork (Forward / Side-Shuffle / Backpedal + Head Look-At), wide-arc outside-sideline wing runways, and kinetic approach momentum.
  - **Strict One-Way AI Architecture (`src/Spiker.Core/AI/`):**
    - `L0 Perception` (`PerceptionLayer`) → `L3 Decision` (`AiMatchOrchestrator`, `ServeDecision`, `ReceiveDecision`, `OffenseDecision`, `BlockDecision`) → `L2 Movement` (`ApproachPlanner`, `JumpController`) → `L1 Foundation` (`FoundationControl`)
    - Communicates via immutable snapshots/intents (`AiContracts.cs`) and logs every phase into `DecisionTrace` (live HUD panel toggled via `[L]`).
  - **Articulated 12-Joint Procedural Rig (`RigPoseSolver.cs` → `ProceduralPlayerRig.cs`):** Real limb-attached Left/Right Jolt Block Hand colliders and Strike/Pass/Set hand contact geometry.
  - **Thin Godot Presentation Bridge (`godot/scripts/`):** `MatchController.cs` (orchestrates snapshots/intents), `PlayerAgent.cs` (executes `AgentIntent` via `FoundationControl`), `VolleyballBody.cs`, `MatchHud.cs`, `MatchDebugVisuals.cs`, `MatchCameraController.cs`, `CourtBuilder.cs`.

---

## 3. Architecture Map & Phase 2 Extension Seams

Every major Phase 2 pillar already has a clean, pre-designed insertion seam. **Plug into these seams — do not bypass them or rewrite Phase 1 physics/AI.**

| Phase 2 Pillar | Clean Extension Seam | Key Files to Extend | Invariant to Preserve |
| --- | --- | --- | --- |
| **A. Human Playable Control & Skill Override** | **`L3 Decision → L2 Movement` (`AgentIntent` boundary)** — introduce `IAgentIntentProvider` / `SkillOverrideSlot` so human input or an active Element skill injects an `AgentIntent` consumed identically by `L2 Movement` & `L1 Foundation`. | `src/Spiker.Core/AI/AiContracts.cs`, `src/Spiker.Core/AI/Decision/AiMatchOrchestrator.cs`, `godot/scripts/MatchController.cs`, `godot/scripts/PlayerAgent.cs` | Never duplicate footwork, jump physics, overlap separation, or net-clamp in Godot input scripts; keep `L0/L1/L2` free of upward dependencies. |
| **B. Elements & Life-Force Skills** | **Match State + `PlayRecognizer` + `StatScalingConfig`** — `PlayRecognizer` already recognizes emergent plays (`PIPE KILL!`, `STUFF BLOCK!`, `BLOCK OUT!`, `1ST TEMPO!`) to feed Morale & Element charge. Add Element/Life-Force state beside `Stamina`/`Morale` and gate rare physical-bending skills cleanly. | `src/Spiker.Core/Players/PlayerStats.cs`, `src/Spiker.Core/Players/StatScalingConfig.cs`, `godot/config/balance.json`, `src/Spiker.Core/Match/MatchState.cs`, `src/Spiker.Core/Match/PlayRecognizer.cs` | Keep Single-Layer **5 Body Stats** (`Strength`, `Agility`, `Endurance`, `Flexibility`, `Wit`); no separate `HP` bar; normal volleyball techniques stay emergent (never skill buttons); all tuning values in `StatScalingConfig` + `balance.json`. |
| **C. Character Height / Anthropometry & Anime 3D Models** | **`PlayerDef` → `RigConfig` → `PlayerRigPose` → `ProceduralPlayerRig`** — parameterize height/limb lengths per character archetype in `RigConfig` & `PhysicalProfile.StandingReach`, and drive rigged anime character meshes/shaders from the existing 12-joint `PlayerRigPose` output. | `src/Spiker.Core/Players/PlayerDef.cs`, `src/Spiker.Core/Players/PlayerStats.cs`, `src/Spiker.Core/Animation/RigContracts.cs`, `src/Spiker.Core/Animation/RigPoseSolver.cs`, `godot/scripts/ProceduralPlayerRig.cs` | Keep `StrikeApexY` derived from `RigPoseSolver.ComputeStrikeHandApexLocalY(...)` and Jolt hand colliders bound to real articulated hand transforms (zero magic height offsets). |
| **D. RPG Roster, Progression, Match Flow & UI** | **Pure Core Models + Godot Scene Layer** — build team builder, training/growth, habit progression, career/tournament loop, save/load, and match menus with all rules/state in `Spiker.Core` and screens/VFX/audio in `godot/`. | `src/Spiker.Core/Players/PlayerDef.cs`, `src/Spiker.Core/Players/PlayerHabits.cs`, `src/Spiker.Core/Match/MatchBoxScore.cs`, `godot/scenes/`, `godot/scripts/` | `Spiker.Core` must stay 100% free of `Godot.*`; resolve players by `Role`/ordinal/court position (never hardcoded roster indices). |

---

## 4. Load-Bearing Technical Invariants (Do Not Accidentally Break)

1. **Always use `LiveState.LiveStats`** (with live `Stamina` fatigue & `Morale`), never stale `Def.Stats`, in any in-match physics, timing, perception, or skill calculation.
2. **1:1 `balance.json` Parity:** Whenever you add a tuning property to `StatScalingConfig.cs`, add the exact matching key to `godot/config/balance.json`.
3. **Jolt ↔ Analytical Trajectory Parity:** `VolleyballBody.cs` sets `LinearDampMode = DampMode.Replace` (`0.0f`), `AngularDampMode = DampMode.Replace`, and models Topspin Magnus dip via exact Jolt `GravityScale`; `godot/project.godot` keeps `3d/default_linear_damp=0.0`. Do **not** re-enable global linear damping or Jolt flight will diverge from `BallTrajectory` (causing serves to drag into the net).
4. **AI Layer Guardrail Test:** `tests/Spiker.Core.Tests/AiLayeredPipelineTests.cs` statically scans `src/Spiker.Core/AI/` for forbidden upward `using` references. Keep `L0 → L3 → L2 → L1` strictly one-way.
5. **No `v*` Git Tags / Releases** unless the user explicitly asks (pushing `v*` tags triggers GitHub Actions Windows build workflows).

---

## 5. First Step for the New Agent (Startup Protocol)

1. Read [`AGENTS.md`](../AGENTS.md), [`docs/GAME-CONCEPT-DESIGN.md`](GAME-CONCEPT-DESIGN.md), and this handover file.
2. Run the verification command in Section 2 once to confirm a clean green baseline.
3. **Do NOT start coding yet** (per `AGENTS.md` Rule 2). Present a short, concise summary of the 4 Phase 2 pillars above and ask the user (or offer `/grill-me`) to lock:
   - Which **Phase 2 pillar** to tackle first (e.g. Human Control vs. Elements & Life-Force vs. Anime Models & Height vs. RPG Progression/UI),
   - Concrete **M2 milestone scope & acceptance criteria** before writing any implementation code.
