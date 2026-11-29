"""Draws the app's icon and writes assets/icon/app.ico (every Windows size) and assets/icon/app.png (256 px).

    uv run --with pillow python tools/make-icon/make_icon.py

The icon is a rounded square in the colours of the app's title (orange -> magenta -> blue, from Themes/Theme.xaml) with a
white microphone and, from 32 px up, sound arcs on both sides. Sizes up to 24 px use a simplified drawing (no arcs, thicker
strokes), so the icon stays readable in the notification area. The .ico is committed: building the app does not need Python.
"""
from __future__ import annotations

import io
import math
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw

ORANGE, MAGENTA, BLUE = (0xFB, 0x92, 0x3C), (0xE8, 0x79, 0xF9), (0x38, 0xBD, 0xF8)  # Theme.xaml
SIZES = [16, 20, 24, 32, 48, 64, 128, 256]
SIMPLE_UP_TO = 24  # sizes up to this one get the simplified drawing
SS = 4  # supersampling factor

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "assets" / "icon"


def lerp(a: tuple[int, ...], b: tuple[int, ...], t: float) -> tuple[int, ...]:
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def title_gradient(t: float) -> tuple[int, ...]:
    return lerp(ORANGE, MAGENTA, t * 2) if t < 0.5 else lerp(MAGENTA, BLUE, (t - 0.5) * 2)


def gradient(size: int) -> Image.Image:
    """Diagonal gradient, top-left (orange) to bottom-right (blue), drawn as lines across the diagonal."""
    img = Image.new("RGB", (size, size))
    draw = ImageDraw.Draw(img)
    for k in range(2 * size):
        draw.line([(k, 0), (0, k)], fill=title_gradient(k / (2 * size - 1)), width=2)
    return img


def draw_icon(size: int) -> Image.Image:
    """One size of the icon, as RGBA."""
    s = size * SS
    simple = size <= SIMPLE_UP_TO
    base = gradient(s).convert("RGBA")
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=round(s * 0.22), fill=255)
    base.putalpha(mask)

    glyph = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(glyph)
    white = (255, 255, 255, 255)
    cx = s / 2
    body_w = s * (0.30 if simple else 0.22)
    body_top, body_bot = s * (0.14 if simple else 0.17), s * (0.54 if simple else 0.52)
    stroke = s * (0.075 if simple else 0.05)

    # the capsule
    d.rounded_rectangle([cx - body_w / 2, body_top, cx + body_w / 2, body_bot], radius=body_w / 2, fill=white)
    # the U around it
    r = body_w / 2 + s * (0.09 if simple else 0.075)
    cy = body_bot - body_w / 2 - s * 0.02
    d.arc([cx - r, cy - r, cx + r, cy + r], start=0, end=180, fill=white, width=round(stroke))
    # the stem and the base
    stem_top, stem_bot = cy + r, s * (0.80 if simple else 0.79)
    d.line([(cx, stem_top - stroke / 2), (cx, stem_bot)], fill=white, width=round(stroke))
    base_half = s * (0.17 if simple else 0.15)
    d.line([(cx - base_half, stem_bot), (cx + base_half, stem_bot)], fill=white, width=round(stroke))
    if not simple:
        # sound arcs on both sides of the capsule, the outer one fainter
        mid_y = (body_top + body_bot) / 2
        for radius, alpha in ((s * 0.285, 215), (s * 0.375, 130)):
            for side in (-1, 1):
                start, end = (-42, 42) if side == 1 else (138, 222)
                d.arc([cx - radius, mid_y - radius, cx + radius, mid_y + radius], start=start, end=end,
                      fill=(255, 255, 255, alpha), width=round(s * 0.034))
    # the glyph is shaded by a soft shadow so it reads on the orange as well as on the blue
    shadow = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    shadow.paste((0, 0, 0, 70), mask=glyph.split()[3].point(lambda v: 255 if v else 0))
    shadow = shadow.transform((s, s), Image.AFFINE, (1, 0, 0, 0, 1, -s * 0.012))
    base = Image.alpha_composite(base, shadow)
    base = Image.alpha_composite(base, glyph)
    return base.resize((size, size), Image.LANCZOS)


def write_ico(images: list[Image.Image], path: Path) -> None:
    """An .ico with one PNG-compressed entry per image (Windows Vista and later)."""
    blobs = []
    for im in images:
        buf = io.BytesIO()
        im.save(buf, format="PNG")
        blobs.append(buf.getvalue())
    head = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = b""
    for im, blob in zip(images, blobs):
        w = 0 if im.width >= 256 else im.width
        h = 0 if im.height >= 256 else im.height
        entries += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
    path.write_bytes(head + entries + b"".join(blobs))


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    images = [draw_icon(n) for n in SIZES]
    write_ico(images, OUT / "app.ico")
    images[-1].save(OUT / "app.png")
    print(f"wrote {OUT / 'app.ico'} ({', '.join(str(n) for n in SIZES)}) and {OUT / 'app.png'}")


if __name__ == "__main__":
    sys.exit(main())
