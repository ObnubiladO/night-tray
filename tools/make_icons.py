#!/usr/bin/env python3
"""Generates Night Tray's application icon. The tray icon itself is drawn at runtime in GDI+."""
from __future__ import annotations

import argparse
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "src" / "NightTray" / "Assets"
ARTIFACTS = ROOT / "artifacts"


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def hex_rgb(value: str) -> tuple[int, int, int]:
    value = value.lstrip("#")
    return tuple(int(value[i : i + 2], 16) for i in (0, 2, 4))


def vertical_gradient(size: int, top: str, bottom: str, left: str | None = None, right: str | None = None) -> Image.Image:
    """Diagonal gradient: blends top->bottom and left->right."""
    c_top = hex_rgb(top)
    c_bottom = hex_rgb(bottom)
    c_left = hex_rgb(left or top)
    c_right = hex_rgb(right or bottom)
    img = Image.new("RGBA", (size, size))
    px = img.load()
    denom = max(1, size - 1)
    for y in range(size):
        vertical = tuple(lerp(c_top[i], c_bottom[i], y / denom) for i in range(3))
        for x in range(size):
            tx = x / denom
            # Blend a horizontal and vertical gradient for depth.
            col = tuple(round((vertical[i] + lerp(c_left[i], c_right[i], tx)) / 2) for i in range(3))
            px[x, y] = (*col, 255)
    return img


def rounded_mask(size: int, radius: int, inset: int = 0) -> Image.Image:
    mask = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(mask)
    d.rounded_rectangle((inset, inset, size - inset - 1, size - inset - 1), radius=radius, fill=255)
    return mask


def star_points(cx: float, cy: float, outer: float, inner: float, points: int = 4) -> list[tuple[float, float]]:
    result = []
    for i in range(points * 2):
        angle = -math.pi / 2 + i * math.pi / points
        r = outer if i % 2 == 0 else inner
        result.append((cx + math.cos(angle) * r, cy + math.sin(angle) * r))
    return result


def render_master(size: int = 1024) -> Image.Image:
    s = size
    # Rounded tile with a deep indigo-to-plum gradient.
    base = vertical_gradient(s, "#0B1026", "#241436", "#101A36", "#2B1B46")
    mask = rounded_mask(s, radius=int(s * 0.225), inset=int(s * 0.035))
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    img.paste(base, (0, 0), mask)

    # Subtle inner stroke around the tile.
    stroke = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sd = ImageDraw.Draw(stroke)
    inset = int(s * 0.035)
    sd.rounded_rectangle(
        (inset + 2, inset + 2, s - inset - 3, s - inset - 3),
        radius=int(s * 0.225),
        outline=(255, 255, 255, 34),
        width=max(2, int(s * 0.005)),
    )
    img = Image.alpha_composite(img, Image.composite(stroke, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))

    # Soft warm glow behind the moon, clipped to the tile.
    glow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gx, gy, gr = int(s * 0.45), int(s * 0.50), int(s * 0.36)
    for i in range(10, 0, -1):
        alpha = int(6 + (10 - i) * 2.2)
        radius = int(gr * i / 10)
        gd.ellipse((gx - radius, gy - radius, gx + radius, gy + radius), fill=(255, 184, 92, alpha))
    glow = glow.filter(ImageFilter.GaussianBlur(s * 0.045))
    img = Image.alpha_composite(img, Image.composite(glow, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))

    # Crescent moon: full disk minus an offset disk, filled with a warm gradient.
    moon_mask = Image.new("L", (s, s), 0)
    md = ImageDraw.Draw(moon_mask)
    cx, cy, radius = s * 0.455, s * 0.525, s * 0.275
    md.ellipse((cx - radius, cy - radius, cx + radius, cy + radius), fill=255)
    cutx, cuty, cutr = s * 0.575, s * 0.405, s * 0.245
    md.ellipse((cutx - cutr, cuty - cutr, cutx + cutr, cuty + cutr), fill=0)

    moon_color = vertical_gradient(s, "#FFE7B3", "#FFAE4F", "#FFD18A", "#FFB45A")

    # Give the moon a subtle drop shadow for separation.
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    shadow_mask = moon_mask.filter(ImageFilter.GaussianBlur(s * 0.018))
    shadow_layer = Image.new("RGBA", (s, s), (5, 7, 20, 180))
    shadow.paste(shadow_layer, (int(s * 0.012), int(s * 0.022)), shadow_mask)
    img = Image.alpha_composite(img, shadow)
    moon_layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    moon_layer.paste(moon_color, (0, 0), moon_mask)
    img = Image.alpha_composite(img, moon_layer)

    # A warm rim light on the crescent's lit edge.
    rim = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    rd = ImageDraw.Draw(rim)
    rd.arc(
        (cx - radius + s * 0.006, cy - radius + s * 0.006, cx + radius - s * 0.006, cy + radius - s * 0.006),
        start=95,
        end=255,
        fill=(255, 248, 220, 130),
        width=max(2, int(s * 0.007)),
    )
    rim.putalpha(Image.composite(rim.getchannel("A"), Image.new("L", (s, s), 0), moon_mask))
    img = Image.alpha_composite(img, rim)

    # Two warm sparkles.
    spark = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    sdraw = ImageDraw.Draw(spark)
    for (fx, fy, outer, inner, alpha) in [
        (0.735, 0.305, 0.070, 0.018, 245),
        (0.815, 0.755, 0.052, 0.018, 210),
    ]:
        pts = star_points(s * fx, s * fy, s * outer, s * inner, points=4)
        sdraw.polygon(pts, fill=(255, 236, 196, alpha))
        sdraw.ellipse(
            (
                s * fx - s * inner * 0.9,
                s * fy - s * inner * 0.9,
                s * fx + s * inner * 0.9,
                s * fy + s * inner * 0.9,
            ),
            fill=(255, 250, 235, alpha),
        )
    spark = spark.filter(ImageFilter.GaussianBlur(s * 0.002))
    img = Image.alpha_composite(img, spark)

    return img


def make_preview(master: Image.Image, path: Path) -> None:
    # Contact sheet of the icon at real and enlarged sizes on dark and light backgrounds.
    cell = 320
    sheet = Image.new("RGBA", (cell * 2, cell * 2), (0, 0, 0, 255))
    for row, bg in enumerate([(24, 24, 28, 255), (242, 242, 245, 255)]):
        panel = Image.new("RGBA", (cell * 2, cell), bg)
        x = 24
        for px in (16, 32, 64, 128):
            small = master.resize((px, px), Image.LANCZOS)
            panel.alpha_composite(small, (x, (cell - px) // 2))
            x += max(px, 48) + 18
        big = master.resize((256, 256), Image.LANCZOS)
        panel.alpha_composite(big, (cell * 2 - 280, 32))
        sheet.alpha_composite(panel, (0, row * cell))
    path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(path)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--preview", type=Path, default=ARTIFACTS / "icon-preview.png")
    args = parser.parse_args()
    ASSETS.mkdir(parents=True, exist_ok=True)
    master = render_master(1024)
    make_preview(master, args.preview)
    master.resize((512, 512), Image.LANCZOS).save(ASSETS / "night-tray.png")
    sizes = [(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)]
    master.save(ASSETS / "night-tray.ico", format="ICO", sizes=sizes)
    print("Wrote", ASSETS / "night-tray.ico")


if __name__ == "__main__":
    main()
