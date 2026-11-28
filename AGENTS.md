# KILL LINE (Godot 4.7.2 / .NET 10) — Agent Instructions

## Hard Rules (Non-Negotiable)

1. **Dynamic & Data-Driven — Strictly NO Hardcoding:**
   - Never scatter magic numbers (e.g. `0.85f`, `4.2f`, `72f`) inline inside logic or formation methods.
   - Never hardcode roster indices (e.g. `playerIndex == 2` or `roster[0]`). Always resolve players dynamically by `Role`, role ordinal, or live court position.
   - Express spatial court positions as **normalized ratios (`0..1`) relative to `CourtSpec`** (`HalfWidth`, `HalfLength`, `NetHeight`, `AttackLineDistance`) so resizing the court scales everything automatically.
   - Keep all gameplay, AI, and physics tuning parameters in centralized, serializable config records (`FormationConfig`, `MatchTuning`, `PhysicsTuning`, etc.) so they can be tweaked or loaded from JSON without editing logic.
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
   - Explicit **"Skills"** are reserved strictly for rare, life-force-costing **Element** abilities that briefly bend a real physical constraint on court.
7. **Subagent Context Isolation & Zero-Wait Parallelism:**
   - Every delegated subtask must run in **strictly isolated context**: provide a self-contained, line-level spec and an explicit disjoint file list so the subagent reads/edits only its assigned files (no broad repo scanning, no nested subagents).
   - **No waiting between agents:** subagents must never wait on other subagents, and the master agent must never wait for one subagent to finish just to send instructions to the next subagent. Split work into independent, file-disjoint tracks and dispatch them upfront without serial handoff delays.
   - **Only allowed waits:** waiting at the end to aggregate/summarize final results, or waiting on the final verify/push step.
