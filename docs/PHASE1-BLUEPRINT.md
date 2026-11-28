# Phase 1 Blueprint — Godot 4 Match Physics POC

## Locked Decisions

- **Platform:** Desktop PC (Windows / Linux / macOS) — Godot 4.4 (.NET)
- **Language:** C# (.NET 8) split into `Spiker.Core` (engine-agnostic pure C#) + `Spiker.Godot` (Godot 4 presentation/physics)
- **Physics & RNG:** Godot 3D Physics (Jolt) + **Physical Aim & Error Cone** (no rock-paper-scissors; outs, net hits, stuff blocks, soft touches, and block-outs emerge from real 3D geometry & physics)
- **Match Control:** Tactical + Role Orders (AI runs/jumps/spikes/blocks physically from Stats + Orders; Cards deferred to Phase 2)
- **Phase 1 Visuals:** Capsule/Mannequin + visible Debug Hitboxes (block hand volume, dig reach, ball trajectory) — VRM models come after physics feel is locked

## Core Design Pillar — Grounded Difficulty & Rare Element Impact

- **Advanced tactics are physically hard to earn:** Running a 1st-Tempo Quick, Pipe, Jump Topspin Serve, or tight Read Block is not a free button — it requires an In-system pass, low Error Cone (`def`), fast arrival (`speed`), and tight timing (`wit`). Early/street matches naturally look raw (high 3rd-tempo balls, late blocks); elite squads earn advanced tactics through real stats & team chemistry.
- **Element skills stay rare & high-impact:** Because 95% of the match is grounded, demanding real volleyball physics, Element skills do not need extra gimmick systems — when triggered, they briefly bend a real physical constraint (extreme Magnus spin/drop, block-breaking impulse, zero-delay read/dash) and immediately feel mythic on court.

## Stat → Physics Mapping (Single Layer: 5 Body Stats + 2 Match Bars)

| Body Stat (25–99) | Physical Property |
| --- | --- |
| `Strength` | Spike/Serve launch speed (m/s), jump power, block stiffness (gated by `Flexibility` for full swing & jump load depth) |
| `Agility` | Max run speed (m/s), acceleration (m/s²), dive speed & touch control |
| `Endurance` | Max Stamina pool, sustained pace, block hold |
| `Flexibility` | Unlocks full `Strength` swing/jump depth + narrows **Error Cone** (degrees) + extends Dive Reach |
| `Wit` | Reaction delay (ms) to read setter/ball trajectory + smart aim gap selection |

**Match Bars (2 per player, no separate HP bar):**
- **`Stamina`** (0–100%): drains per sprint/jump/hit; below 40% reduces speed/jump and widens Error Cone.
- **`Morale`** (0–100%): subtle focus/explosiveness swing and drives Zone / rare Element triggers.

## Milestones

- **M1 (Current):** Project scaffold (`Spiker.Core` + `Spiker.Core.Tests` + `Spiker.Godot`) + 4v4 Court + Net + Antennas + Ball physics + Analytical Trajectory & Error Cone + Debug visualizers
- **M2:** 4v4 Capsule players moving to predicted ball intercept, jumping by `jump`, executing physical Serve → Receive → Set → Spike
- **M3:** Real 3D Block hand hitbox + Read/Commit AI + Dig collision (Stuff / One-touch / Block-out / Kill emerging naturally)
- **M4:** Full Rally Loop + Scoring + Minimal Tactical Role Orders HUD + Slow-mo / Debug toggle
