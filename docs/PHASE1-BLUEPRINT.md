# Phase 1 Blueprint — KILL LINE (Godot 4.7.2 / .NET 10 Match Physics POC)

## Locked Decisions

- **Title:** **KILL LINE**
- **Platform:** Desktop PC (Windows / Linux / macOS) — Godot 4.7.2 (.NET) + .NET 10 LTS
- **Language & Architecture:** Pure C# `Spiker.Core` (zero Godot dependencies) + modular `Spiker.Godot` (`MatchController`, `MatchHud`, `MatchDebugVisuals`, `MatchCameraController`, `PlayerAgent`, `VolleyballBody`, `CourtBuilder`)
- **Physics & RNG:** Godot 3D Physics (Jolt) + **Physical Aim & Error Cone** + **Real Aerodynamics** (Topspin Magnus dip + Float Serve lateral wobble)
- **4v4 Roster & Rotation:** 3 Core Roles (`S`, `MB`, `WS`) + 1 Flex (`Balanced` / `TwinTowers` / `TwinSetter`) with opposite-pair seeding and FIVB 2-Front / 2-Back Side-out rotation + legal Back-Row Pipe (Broad Jump behind 3m line)
- **Emergent Techniques vs. Rare Elements:** Normal techniques (Quick, Pipe, Jump Serve, Tip, Tool) are emergent behaviors scaled by `PlayerHabits` (`0..1`) and recognized post-facto by `PlayRecognizer`. Explicit "Skills" are reserved strictly for rare, life-force-costing Element abilities (Phase 2).

## Stat → Physics Mapping (Single Layer: 5 Body Stats + 2 Match Bars)

| Body Stat (25–99) | Physical Property |
| --- | --- |
| `Strength` | Spike/Serve speed (m/s), jump power, block stiffness (gated by `Flexibility` for swing & jump load depth) |
| `Agility` | Max run speed (m/s), kinematic acceleration/braking (m/s²), dive recovery speed |
| `Endurance` | Max Stamina pool, sustained pace, block hold |
| `Flexibility` | Unlocks full `Strength` swing/jump depth + narrows **Error Cone** + extends Dive Reach |
| `Wit` | Reaction delay (ms), blocker gap selection (`Cross/Line/Tip`), OUT-ball leave judgment |

## Phase 1 Completion Status

- **M1–M4:** Core 4v4 court, Jolt ball, 5 Body Stats, 3D Block Hand Hitbox, 2-Front/2-Back Rotation, VoiceBox HUD — **DONE**
- **P1.1:** Modular split (`MatchController` / `MatchHud` / `MatchDebugVisuals`) + 4-mode `MatchCameraController` (`Broadcast`, `BehindTeamA`, `NetSide`, `FreeOrbit`) — **DONE**
- **P1.2:** FIVB `RallyTouchTracker` (3-touch / 4-hits / double-contact / block exemption), Overpass, Emergency Free Ball, Antenna Out — **DONE**
- **P1.3:** Real Aerodynamics (`Topspin` Magnus drop + `Float` lateral wobble) synced with analytical `SolvePassingThroughNet` — **DONE**
- **P1.4:** `PlayerHabits` (`0..1`), `Commit` fake-out penalty, reaction-gated block jump, `Wit`-based blocker gap aiming — **DONE**
- **P1.5:** Emergent `PlayRecognizer` + live `MatchBoxScore` (`K / B / A / D / E`) on HUD — **DONE**
- **P1.6:** Real 3D Block Deflection Physics (`Stuff`, `SoftTouch`, sideways `ToolEdge`, and power-vs-`BlockStiffness` `Breakthrough`) — **DONE**
- **P1.7:** Real-Input Perception AI (`Wit`-sampled live trajectory reading fooled by Magnus dip & Float wobble, `MINE!` / `SEAM?` receiver coordination, real MB `DECOY!` runs vs `Read`/`Commit` live-ball-velocity blockers, and `AI Sight [G]` overlay) — **DONE**
- **P1.8:** Emergent Advanced Tactics + Full 6-Tier Tempo Ladder (`Minus Tempo` pre-touch MB jump + fast flat set + real `WHIFF!` on setter error, `FirstQuick` A/B/C zones, curved `Slide`, `Back-Set`, `Sync` multi-attacker approaches, `Block Funnel` `TakeCross`/`TakeLine` + digger shifts + floor lines under `[G]`, tactical `Seam`/`Weak`/`Short` serves, Touch-2 Front-Row `Setter Dump`, intentional `ToolEdge` block-out aiming) + Minimax `ActionPolicy` decision layer — **DONE**
- **P1.9:** Articulated 12-Joint Procedural Rigging (`RigPoseSolver` + `ProceduralPlayerRig`: `SwingFactor` arm windup/whip, `LoadDepthFactor` jump crouch, progressive `BlockReach` arm spread, full-body `DiveReach`) + real limb-attached dual Left/Right Jolt Block Hand colliders & Strike/Pass/Set hand contact hitboxes — **DONE (Phase 1 Complete!)**
