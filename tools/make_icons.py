#!/usr/bin/env python3
"""Generates Night Tray's application icon (T3 Direct Tray Mirror bedside lamp).
The tray icon itself is drawn at runtime in GDI+."""
from __future__ import annotations

import argparse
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


def diagonal_gradient(size: int, top: str, bottom: str) -> Image.Image:
    """Smooth diagonal gradient (~55 deg) matching NightArt.DrawAppTile."""
    c0 = hex_rgb(top)
    c1 = hex_rgb(bottom)
    img = Image.new("RGBA", (size, size))
    px = img.load()
    denom = max(1, size - 1)
    for y in range(size):
        ty = y / denom
        for x in range(size):
            tx = x / denom
            t = max(0.0, min(1.0, 0.35 * tx + 0.65 * ty))
            px[x, y] = (
                round(lerp(c0[0], c1[0], t)),
                round(lerp(c0[1], c1[1], t)),
                round(lerp(c0[2], c1[2], t)),
                255,
            )
    return img


def three_stop_vertical_gradient(
    size: int,
    y0: float,
    y1: float,
    top: str,
    mid: str,
    bottom: str,
    mid_stop: float = 0.60,
) -> Image.Image:
    c_top = hex_rgb(top)
    c_mid = hex_rgb(mid)
    c_bot = hex_rgb(bottom)
    img = Image.new("RGBA", (size, size))
    draw = ImageDraw.Draw(img)
    span = max(1.0, y1 - y0)
    for y in range(size):
        t = max(0.0, min(1.0, (y - y0) / span))
        if t <= mid_stop:
            u = t / mid_stop if mid_stop > 0 else 1.0
            col = tuple(round(lerp(c_top[i], c_mid[i], u)) for i in range(3))
        else:
            u = (t - mid_stop) / (1.0 - mid_stop) if mid_stop < 1.0 else 1.0
            col = tuple(round(lerp(c_mid[i], c_bot[i], u)) for i in range(3))
        draw.line((0, y, size - 1, y), fill=(*col, 255))
    return img


def rounded_mask(size: int, radius: int, inset: int = 0) -> Image.Image:
    mask = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(mask)
    d.rounded_rectangle((inset, inset, size - inset - 1, size - inset - 1), radius=radius, fill=255)
    return mask


def cubic_bezier(
    p0: tuple[float, float],
    p1: tuple[float, float],
    p2: tuple[float, float],
    p3: tuple[float, float],
    steps: int = 24,
) -> list[tuple[float, float]]:
    pts: list[tuple[float, float]] = []
    for i in range(steps + 1):
        t = i / steps
        mt = 1.0 - t
        x = (mt**3) * p0[0] + 3 * (mt**2) * t * p1[0] + 3 * mt * (t**2) * p2[0] + (t**3) * p3[0]
        y = (mt**3) * p0[1] + 3 * (mt**2) * t * p1[1] + 3 * mt * (t**2) * p2[1] + (t**3) * p3[1]
        pts.append((x, y))
    return pts


def shade_polygon(s: float) -> list[tuple[float, float]]:
    """Normalized 64x64 rounded-trapezoid lampshade matching NightArt.BuildTileShadeFillPath."""
    u = s / 64.0

    def p(x: float, y: float) -> tuple[float, float]:
        return (x * u, y * u)

    pts: list[tuple[float, float]] = []
    pts.append(p(22.8, 13.5))
    pts.extend(cubic_bezier(p(41.2, 13.5), p(42.3, 13.5), p(43.2, 14.2), p(43.6, 15.2)))
    pts.extend(cubic_bezier(p(50.4, 33.4), p(50.9, 34.7), p(49.9, 36.0), p(48.5, 36.0)))
    pts.extend(cubic_bezier(p(15.5, 36.0), p(14.1, 36.0), p(13.1, 34.7), p(13.6, 33.4)))
    pts.extend(cubic_bezier(p(20.4, 15.2), p(20.8, 14.2), p(21.7, 13.5), p(22.8, 13.5)))
    return pts


def draw_rounded_segment(
    draw: ImageDraw.ImageDraw,
    x0: float,
    y0: float,
    x1: float,
    y1: float,
    width: float,
    fill: int | tuple[int, int, int, int],
) -> None:
    r = width * 0.5
    draw.line((x0, y0, x1, y1), fill=fill, width=max(1, round(width)))
    draw.ellipse((x0 - r, y0 - r, x0 + r, y0 + r), fill=fill)
    draw.ellipse((x1 - r, y1 - r, x1 + r, y1 + r), fill=fill)


def render_master(size: int = 1024) -> Image.Image:
    s = size
    u = s / 64.0
    inset = round(s * (2.0 / 64.0))
    radius = round(s * (14.5 / 64.0))

    # T3 Direct Tray Mirror: dark studio rounded tile.
    base = diagonal_gradient(s, "#262321", "#191716")
    mask = rounded_mask(s, radius=radius, inset=inset)
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    img.paste(base, (0, 0), mask)

    # Soft warm radial bloom behind the lampshade, clipped to the tile.
    glow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gx, gy, gr = 32.0 * u, 28.0 * u, 28.0 * u
    for i in range(12, 0, -1):
        alpha = round(6 + (12 - i) * 1.4)
        rad = gr * i / 12.0
        gd.ellipse((gx - rad, gy - rad, gx + rad, gy + rad), fill=(255, 185, 90, alpha))
    glow = glow.filter(ImageFilter.GaussianBlur(s * 0.055))
    img = Image.alpha_composite(img, Image.composite(glow, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))

    # Build supersampled masks (2x) for razor-smooth lamp stand and lampshade.
    ss = s * 2
    su = ss / 64.0

    stand_mask_hi = Image.new("L", (ss, ss), 0)
    sd_hi = ImageDraw.Draw(stand_mask_hi)
    draw_rounded_segment(sd_hi, 32.0 * su, 35.0 * su, 32.0 * su, 51.2 * su, 4.4 * su, 255)
    draw_rounded_segment(sd_hi, 21.5 * su, 51.6 * su, 42.5 * su, 51.6 * su, 4.6 * su, 255)
    stand_mask = stand_mask_hi.resize((s, s), Image.LANCZOS)

    shade_mask_hi = Image.new("L", (ss, ss), 0)
    shd_hi = ImageDraw.Draw(shade_mask_hi)
    shd_hi.polygon(shade_polygon(ss), fill=255)
    shade_mask = shade_mask_hi.resize((s, s), Image.LANCZOS)

    # Subtle drop shadow behind the lamp for depth at large Start Menu sizes.
    combined_mask = Image.new("L", (s, s), 0)
    combined_mask.paste(stand_mask, (0, 0), stand_mask)
    combined_mask.paste(shade_mask, (0, 0), shade_mask)
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    shadow_blur = combined_mask.filter(ImageFilter.GaussianBlur(s * 0.018))
    shadow.paste(Image.new("RGBA", (s, s), (6, 5, 5, 155)), (0, round(s * 0.018)), shadow_blur)
    img = Image.alpha_composite(img, Image.composite(shadow, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))

    # Neutral metal stand beneath the shade.
    stand_layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    stand_layer.paste(Image.new("RGBA", (s, s), (0xD4, 0xD8, 0xE0, 255)), (0, 0), stand_mask)
    img = Image.alpha_composite(img, stand_layer)

    # Lit warm amber lampshade.
    shade_color = three_stop_vertical_gradient(
        s,
        y0=13.5 * u,
        y1=36.0 * u,
        top="#FF9732",
        mid="#FFD784",
        bottom="#FFF3CC",
        mid_stop=0.60,
    )
    shade_layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    shade_layer.paste(shade_color, (0, 0), shade_mask)
    img = Image.alpha_composite(img, shade_layer)

    # Subtle hairline border just inside the rounded tile edge.
    stroke = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    st_draw = ImageDraw.Draw(stroke)
    st_draw.rounded_rectangle(
        (inset + 2, inset + 2, s - inset - 3, s - inset - 3),
        radius=radius,
        outline=(255, 255, 255, 42),
        width=max(2, round(s * 0.006)),
    )
    img = Image.alpha_composite(img, Image.composite(stroke, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))

    return img


def make_preview(master: Image.Image, path: Path) -> None:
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
