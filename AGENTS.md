# KILL LINE (Godot 4.7.2 / .NET 10) — Agent Instructions

## Hard Rules (Non-Negotiable)

1. **Dynamic & Data-Driven — Strictly NO Hardcoding (Inviolable Law):**
   - **Never break established rules** in this file or [`docs/GAME-CONCEPT-DESIGN.md`](docs/GAME-CONCEPT-DESIGN.md).
   - **Never hardcode or introduce fixed gameplay, timing, physics, or animation values** inline unless it is either:
     - a **stat-scaling multiplier** centralized in `StatScalingConfig` / `godot/config/balance.json` (or an equivalent serializable tuning record), or
     - a **genuinely static physical/FIVB constant** that does not scale with stats (e.g. `Gravity`, `BallRadius`, `NetHeight`, normalized `CourtSpec` ratios).
   - Derive physical offsets from real geometry/physics first (e.g. rig FK hand apex height, ball flight time to net) rather than magic offsets.
   - Never hardcode roster indices (e.g. `playerIndex == 2` or `roster[0]`). Always resolve players dynamically by `Role`, role ordinal, or live court position.
   - Express spatial court positions as **normalized ratios (`0..1`) relative to `CourtSpec`** (`HalfWidth`, `HalfLength`, `NetHeight`, `AttackLineDistance`) so resizing the court scales everything automatically.
   - Always pass **`LiveState.LiveStats`** (with Stamina fatigue and Morale) into match physics, timing, perception, and recovery logic — never stale base `Def.Stats`.
2. **Summarize & Ask First:**
   - Before implementing any new milestone or structural change, summarize the plan concisely and wait for the owner's confirmation.
3. **Pure Core Architecture:**
   - `src/Spiker.Core/` must have **zero `Godot.*` dependencies** (portable to any C# engine or server).
   - `godot/` (`Spiker.Godot`) only handles 3D rendering, Godot Physics, input, and HUD; all rules, stats, trajectory math, and AI decisions live in `Spiker.Core`.
4. **Build & Test Gate:**
   - Every commit must pass `dotnet build Spiker.sln` (0 warnings, 0 errors) and `dotnet test tests/Spiker.Core.Tests/Spiker.Core.Tests.csproj`.
5. **Single-Layer Stats:**
   - Use the 5 Body Stats (`Strength`, `Agility`, `Endurance`, `Flexibility`, `Wit`) + 2 Match Bars (`Stamina`, `Morale`) directly. Do not reintroduce a legacy `power/def/speed/jump` indirection layer or a separate `HP` bar.
6. **Emergent Techniques + Habit/Proficiency vs. Rare Element Skills:**
   - Normal volleyball techniques (Pipe, 1st-Tempo Quick, Tip, Tool, Jump Serve, Read/Commit) are **never** explicit RPG skill buttons. They emerge from real 3D physics, positioning, Body Stats, and trained **Habits/Proficiency**; the engine **recognizes** successful physical execution (`PIPE KILL!`, `STUFF BLOCK!`, `BLOCK OUT!`, `1ST TEMPO!`) to grant Morale and Element charge.
   - Explicit **"Skills"** are reserved strictly for rare, strictly gated moments (e.g. faked-only Elite `DOUBLE JUMP!`, and Phase 2 life-force-costing **Element** abilities that briefly bend a real physical constraint on court).
7. **Subagent Context Isolation (With Rationale) & Zero-Wait Parallelism:**
   - Every delegated subtask must run in **strictly isolated context**: provide a self-contained, contract-level & line-level spec and an explicit disjoint file list so the subagent reads/edits only its assigned files (no broad repo scanning, no nested subagents).
   - **Never strip implementation rationale ("the why"):** even in isolated context, every subagent prompt MUST include the design/physics intent behind its changes so the worker handles edge cases faithfully without needing to inspect the whole codebase.
   - **No waiting between agents:** subagents must never wait on other subagents, and the master agent must never wait for one subagent to finish just to send instructions to the next subagent. Split work into independent, file-disjoint tracks with pre-locked public contracts and dispatch all workers upfront concurrently.
   - **Single Build Gate:** in a shared workspace, workers do not run concurrent `dotnet build` commands (avoiding MSBuild lock collisions); the master agent owns the single final build, test, verify, and push gate after aggregating worker completions.
8. **Strict One-Way AI Layering (`L0 Perception → L3 Decision → L2 Movement → L1 Foundation`):**
   - All AI code in `src/Spiker.Core/AI/` MUST respect strict one-way namespace dependencies:
     - `Spiker.Core.AI.Perception` (`L0`) MUST NEVER reference `Spiker.Core.AI.Foundation`, `Spiker.Core.AI.Movement`, or `Spiker.Core.AI.Decision`.
     - `Spiker.Core.AI.Foundation` (`L1`) MUST NEVER reference `Spiker.Core.AI.Movement` or `Spiker.Core.AI.Decision`.
     - `Spiker.Core.AI.Movement` (`L2`) MUST NEVER reference `Spiker.Core.AI.Decision`.
     - `Spiker.Core.AI.Decision` (`L3`) is the sole orchestration layer (`AiMatchOrchestrator`) connecting perception, tactics, movement planners, and foundation motor contracts via shared immutable types in `Spiker.Core.AI` (`CourtSnapshot`, `AgentSnapshot`, `AgentIntent`, `DecisionTrace`).
   - `Spiker.Godot` match scripts MUST delegate AI play-calling and intent generation to `AiMatchOrchestrator` rather than embedding ad-hoc tactical branching in Godot nodes.
   - This invariant is enforced automatically by the static architecture guardrail test in `tests/Spiker.Core.Tests/AiLayeredPipelineTests.cs`.
