#!/usr/bin/env python3
"""
Real Godot 4.7.2 VRM Visual Verification ("VRM Eyes") for KILL LINE.
Builds Spiker.sln, runs VrmPoseCapture.tscn inside xvfb-run + Godot 4.7.2 Mono (OpenGL3/Mesa),
and stitches the 16 live Main_v2.vrm renders (Front + Side) into docs/anim-refs/vrm_sheet_latest.png.
"""
import os
import subprocess
import sys
from pathlib import Path
from PIL import Image, ImageDraw

REPO_ROOT = Path(__file__).resolve().parent.parent
GODOT_BIN = Path(os.environ.get(
    "GODOT_BIN",
    "/home/antigravity/.local/godot/Godot_v4.7.2-stable_mono_linux_x86_64/Godot_v4.7.2-stable_mono_linux.x86_64",
))
FRAMES_DIR = Path(os.environ.get("SPIKER_VRM_OUT_DIR", "/tmp/spiker_vrm_frames"))
OUT_PNG = Path(sys.argv[1]) if len(sys.argv) > 1 else REPO_ROOT / "docs" / "anim-refs" / "vrm_sheet_latest.png"


def main() -> None:
    if not GODOT_BIN.exists():
        print(f"Godot binary not found at {GODOT_BIN}", file=sys.stderr)
        sys.exit(1)

    FRAMES_DIR.mkdir(parents=True, exist_ok=True)
    for old in FRAMES_DIR.glob("*.png"):
        old.unlink()

    build = subprocess.run(["dotnet", "build", "Spiker.sln", "--nologo", "-v", "quiet"], cwd=REPO_ROOT)
    if build.returncode != 0:
        sys.exit(build.returncode)

    env = os.environ.copy()
    env["SPIKER_VRM_OUT_DIR"] = str(FRAMES_DIR)
    env["LIBGL_ALWAYS_SOFTWARE"] = "1"

    cmd = [
        "xvfb-run", "-a", "-s", "-screen 0 480x360x24",
        str(GODOT_BIN),
        "--path", str(REPO_ROOT / "godot"),
        "--rendering-driver", "opengl3",
        "--windowed",
        "--resolution", "480x360",
        "res://VrmPoseCapture.tscn",
    ]
    res = subprocess.run(cmd, cwd=REPO_ROOT, env=env, capture_output=True, text=True, timeout=120)
    if res.returncode != 0:
        print(res.stdout, res.stderr, file=sys.stderr)
        sys.exit(res.returncode)

    frames = sorted(FRAMES_DIR.glob("*.png"))
    if not frames:
        print("No VRM frames captured!", res.stdout, res.stderr, file=sys.stderr)
        sys.exit(1)

    sample = Image.open(frames[0])
    cw, ch = sample.size
    cols = 4
    rows = (len(frames) + cols - 1) // cols
    sheet = Image.new("RGB", (cols * cw, rows * ch + 28), (16, 18, 24))
    draw = ImageDraw.Draw(sheet)
    draw.text((10, 6), "KILL LINE — LIVE GODOT 4.7.2 VRM (Main_v2.vrm + Cel Shader + Outline) Contact Sheet [FRONT | SIDE +Z>]", fill=(235, 240, 248))

    for idx, fpath in enumerate(frames):
        r, c = divmod(idx, cols)
        x0, y0 = c * cw, r * ch + 28
        tile = Image.open(fpath)
        sheet.paste(tile, (x0, y0))
        label = fpath.stem.split("_", 1)[1].replace("_", " ")
        draw.rectangle([x0, y0, x0 + cw - 1, y0 + 20], fill=(16, 18, 24))
        draw.text((x0 + 6, y0 + 4), label, fill=(245, 248, 255))
        draw.rectangle([x0, y0, x0 + cw - 1, y0 + ch - 1], outline=(70, 78, 94))

    OUT_PNG.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(OUT_PNG)
    print(f"Rendered {len(frames)} live Godot VRM poses -> {OUT_PNG}")


if __name__ == "__main__":
    main()
