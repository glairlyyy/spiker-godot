# KILL LINE — Godot 4.7.2 (.NET / C#)

4v4 physics-driven anime volleyball RPG built in **Godot 4.7.2 (.NET)** + **C# (.NET 10 LTS)**.
Evolved from the JS/Three.js prototype (`glairlyyy/spiker`).

## Architecture

- **`src/Spiker.Core/`** — Pure C# (.NET 10) library with **zero Godot dependencies**. Owns court geometry, 5 Body Stats → physical profiles, analytical 3D ball trajectory + Error Cone, AI decisions, and rules. Fully portable to any C# engine or dedicated server.
- **`tests/Spiker.Core.Tests/`** — Headless xUnit tests (`dotnet test`).
- **`godot/`** — Godot 4.7.2 (.NET) presentation & 3D physics layer (Jolt Physics, 3D court, debug hitboxes, camera, VoiceBox HUD). References `Spiker.Core`.
- **`docs/`** — [VOLLEYBALL-GUIDE.md](docs/VOLLEYBALL-GUIDE.md) and [PHASE1-BLUEPRINT.md](docs/PHASE1-BLUEPRINT.md).

## Quickstart (บนเครื่องของคุณ)

- **เล่นเร็วสุด (ไม่ต้องลงอะไรเลย):** เข้าหน้า **Actions** ของ repo → ดาวน์โหลด Artifact `KillLine-Windows` → แตกไฟล์แล้วดับเบิลคลิก `KillLine.exe`
- **เปิดแก้ไขใน Godot Editor:**
  1. ดาวน์โหลด **Godot Engine 4.7.2 (.NET version)**: https://godotengine.org/download/
  2. ติดตั้ง **.NET 10 SDK**: https://dotnet.microsoft.com/en-us/download/dotnet/10.0
  3. `git clone https://github.com/glairlyyy/spiker-godot.git` → เปิด `godot/project.godot` → กด **F5**

## Phase 1 Controls (4v4 Physics Volleyball + 3D Block + VoiceBox HUD)

- **Clickable VoiceBox Bar (bottom-left):** Serve, Block Drill, Serve Order (`Auto/Float/Jump`), Spike Aim (`Auto/Cross/Line/Tip`), MB Block (`Read/Commit/StayBack`), Speed (`1.0x/0.5x/0.25x`), Camera (`Broadcast/BehindTeamA/NetSide/FreeOrbit`), Hitbox, Arc, AI Sight, and Rematch
- **`Space`** — Start serve / next rally / rematch
- **`1` / `2` / `3`** — Matchups: **Med vs Med** / **High vs High** / **Med vs High**
- **`4`** — **Block Drill** (immediate set vs Double Block at the net)
- **`C`** — Cycle Team A's 4th Flex Role (`Balanced: 2 WS` / `TwinTowers: 2 MB` / `TwinSetter: 2 S`)
- **`V`** — Cycle Camera Mode (`FreeOrbit` [default: Right-drag + Scroll zoom] / `Broadcast` / `BehindTeamA` / `NetSide`)
- **`B`** — Cycle MB Block Order (`Read` / `Commit` / `StayBack`)
- **`H`** — Toggle 3D Limb Debug Hitboxes (dual Left/Right Block Hands, Strike Hand, and Dive/Pass Platform)
- **`S`** — Cycle Speed (`1.0x` / `0.5x` / `0.25x`)
- **`T`** — Toggle Intended (cyan) vs Actual (red) Aim Arcs + Error Delta line
- **`G`** — Toggle **AI Sight** (live Perceived Landing Ring, floor **Block Funnel** closed-cone/open-lane lines, and overhead tags: `MINE!`, `SEAM?`, `DECOY!`, `FAKED!`, `MINUS!`, `WHIFF!`, `SLIDE!`, `SYNC!`, `DUMP!`, `TOOL!`, `FUNNEL X/L`, `SEAM!/WEAK!/SHORT!`)

## CLI Commands (Build & Test)

```bash
# Run headless Core unit tests (no Godot required)
dotnet test tests/Spiker.Core.Tests/Spiker.Core.Tests.csproj

# Build both Core and Godot C# assemblies
dotnet build Spiker.sln
```
