# Spite & Spike — Godot 4 (.NET / C#)

4v4 physics-driven anime volleyball RPG built in **Godot 4.4 (.NET)** + **C# (.NET 8)**.
Evolved from the JS/Three.js prototype (`glairlyyy/spiker`).

## Architecture

- **`src/Spiker.Core/`** — Pure C# (.NET 8) library with **zero Godot dependencies**. Owns court geometry, player stats → physical profiles, analytical 3D ball trajectory + Error Cone, AI decisions, and rules. Fully portable to any C# engine or dedicated server.
- **`tests/Spiker.Core.Tests/`** — Headless xUnit tests (`dotnet test`).
- **`godot/`** — Godot 4.4 (.NET) presentation & 3D physics layer (Jolt Physics, 3D court, debug hitboxes, camera, HUD). References `Spiker.Core`.
- **`docs/`** — [VOLLEYBALL-GUIDE.md](docs/VOLLEYBALL-GUIDE.md) and [PHASE1-BLUEPRINT.md](docs/PHASE1-BLUEPRINT.md).

## Quickstart (บนเครื่องของคุณ)

1. **ติดตั้งเครื่องมือ (ครั้งเดียว):**
   - ดาวน์โหลด **Godot Engine 4.4 (.NET version)** (เลือกตัวที่มีคำว่า **.NET**): https://godotengine.org/download/
   - ติดตั้ง **.NET 8 SDK**: https://dotnet.microsoft.com/en-us/download/dotnet/8.0
2. **เปิดโปรเจกต์:**
   ```bash
   git clone https://github.com/glairlyyy/spiker-godot.git
   ```
   เปิด Godot 4.4 (.NET) → กด **Import** → เลือกไฟล์ `spiker-godot/godot/project.godot` → กด **Run (F5)**.

## M1 Controls (Interactive Court & Ball Physics Testbed)

- **`1`** — Test Float Serve (low spin, moderate speed)
- **`2`** — Test High Set (in-system set toward left wing)
- **`3`** — Test Spike (high-speed cross-court spike with Error Cone)
- **`Space`** — Reset ball
- **`T`** — Toggle debug trajectory line

## CLI Commands (Build & Test)

```bash
# Run headless Core unit tests (no Godot required)
dotnet test tests/Spiker.Core.Tests/Spiker.Core.Tests.csproj

# Build both Core and Godot C# assemblies
dotnet build Spiker.sln
```
