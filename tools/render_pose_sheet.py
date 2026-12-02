#!/usr/bin/env python3
"""
Headless Animation Eyes for KILL LINE (Spiker.Core).
Runs PoseSheetExportTests with SPIKER_DUMP_POSES=1 and renders Front + Side orthographic
FK skeleton contact sheets so agents can visually inspect every RigPoseSolver pose via view_file.
"""
import json
import os
import subprocess
import sys
from pathlib import Path
from PIL import Image, ImageDraw

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_JSON = Path(os.environ.get("SPIKER_POSE_OUT", "/tmp/spiker_pose_dump.json"))
OUT_PNG = Path(sys.argv[1]) if len(sys.argv) > 1 else REPO_ROOT / "docs" / "anim-refs" / "pose_sheet_latest.png"


def export_poses() -> list[dict]:
    env = os.environ.copy()
    env["SPIKER_DUMP_POSES"] = "1"
    env["SPIKER_POSE_OUT"] = str(OUT_JSON)
    cmd = [
        "dotnet", "test",
        str(REPO_ROOT / "tests" / "Spiker.Core.Tests" / "Spiker.Core.Tests.csproj"),
        "--filter", "FullyQualifiedName~PoseSheetExportTests",
        "--nologo", "-v", "quiet",
    ]
    res = subprocess.run(cmd, cwd=REPO_ROOT, env=env, capture_output=True, text=True)
    if res.returncode != 0:
        print(res.stdout, res.stderr, file=sys.stderr)
        sys.exit(res.returncode)
    return json.loads(OUT_JSON.read_text())


def draw_panel(draw: ImageDraw.ImageDraw, frame: dict, x0: int, y0: int, w: int, h: int) -> None:
    # Panel border & header
    draw.rectangle([x0, y0, x0 + w - 1, y0 + h - 1], fill=(24, 27, 34), outline=(65, 72, 86))
    header = f"{frame['Name']} | T:{frame['TorsoPitchDeg']}d K:{frame['LeftKneeDeg']}d E:{frame['LeftElbowDeg']}d"
    draw.text((x0 + 6, y0 + 5), header, fill=(235, 240, 248))

    # Two sub-views: Front (X-Y) on left half, Side (Z-Y) on right half
    half_w = w // 2
    scale = 92.0  # pixels per meter
    floor_y = y0 + h - 24

    for mode, cx in (("front", x0 + half_w // 2), ("side", x0 + half_w + half_w // 2)):
        # Floor line & net height reference (2.43m clipped if needed)
        draw.line([(cx - half_w // 2 + 6, floor_y), (cx + half_w // 2 - 6, floor_y)], fill=(90, 100, 118), width=2)
        draw.text((cx - 18, floor_y + 4), "FRONT" if mode == "front" else "SIDE +Z>", fill=(140, 150, 170))

        def proj(pt: dict) -> tuple[float, float]:
            horiz = pt["X"] if mode == "front" else pt["Z"]
            return (cx + horiz * scale, floor_y - pt["Y"] * scale)

        bones = [
            ("Pelvis", "Chest", (240, 240, 245), 4),
            ("Chest", "Head", (240, 240, 245), 3),
            ("Chest", "LeftShoulder", (110, 195, 255), 3),
            ("LeftShoulder", "LeftElbow", (110, 195, 255), 3),
            ("LeftElbow", "LeftHand", (150, 220, 255), 3),
            ("Chest", "RightShoulder", (255, 165, 95), 3),
            ("RightShoulder", "RightElbow", (255, 165, 95), 3),
            ("RightElbow", "RightHand", (255, 200, 130), 3),
            ("Pelvis", "LeftHip", (120, 220, 160), 3),
            ("LeftHip", "LeftKnee", (120, 220, 160), 3),
            ("LeftKnee", "LeftFoot", (160, 240, 190), 3),
            ("Pelvis", "RightHip", (235, 115, 155), 3),
            ("RightHip", "RightKnee", (235, 115, 155), 3),
            ("RightKnee", "RightFoot", (250, 155, 185), 3),
        ]
        for a, b, col, width in bones:
            draw.line([proj(frame[a]), proj(frame[b])], fill=col, width=width)

        # Head circle
        hx, hy = proj(frame["Head"])
        r = 11
        draw.ellipse([hx - r, hy - r, hx + r, hy + r], outline=(245, 245, 255), width=2)

        # Joint dots
        for j in ("Pelvis", "LeftElbow", "RightElbow", "LeftKnee", "RightKnee", "LeftFoot", "RightFoot"):
            jx, jy = proj(frame[j])
            draw.ellipse([jx - 3, jy - 3, jx + 3, jy + 3], fill=(255, 255, 255))


def main() -> None:
    frames = export_poses()
    cols = 4
    rows = (len(frames) + cols - 1) // cols
    cell_w, cell_h = 300, 250
    img = Image.new("RGB", (cols * cell_w, rows * cell_h + 28), (16, 18, 24))
    draw = ImageDraw.Draw(img)
    draw.text((10, 6), "KILL LINE — RigPoseSolver FK Contact Sheet (Blue=Left Arm, Orange=Right Arm, Green=Left Leg, Pink=Right Leg)", fill=(220, 230, 245))

    for idx, frame in enumerate(frames):
        r, c = divmod(idx, cols)
        draw_panel(draw, frame, c * cell_w, r * cell_h + 28, cell_w, cell_h)

    OUT_PNG.parent.mkdir(parents=True, exist_ok=True)
    img.save(OUT_PNG)
    print(f"Rendered {len(frames)} poses -> {OUT_PNG}")


if __name__ == "__main__":
    main()
