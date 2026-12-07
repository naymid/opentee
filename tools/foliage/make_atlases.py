"""Builds the tree card textures in game/assets/foliage from CC0 sources.

    python tools/foliage/make_atlases.py <folder with LeafSet009_1K-PNG_Color.png and _Opacity.png>

leaves_broad.png  2x2 atlas of leafy twig clusters made from the ambientCG LeafSet009 leaves (CC0)
needles.png       2x1 atlas of pine sprays, drawn procedurally
Colour is bled into the transparent parts so mipmaps don't fringe the cards dark or white.
"""
import math
import random
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = Path(__file__).resolve().parents[2] / "game" / "assets" / "foliage"


def extract_leaves(src: Path):
    col = Image.open(src / "LeafSet009_1K-PNG_Color.png").convert("RGB")
    op = Image.open(src / "LeafSet009_1K-PNG_Opacity.png").convert("L")
    a = np.asarray(op) > 127
    # Connected components by flood fill on a coarse grid (the sheet holds a few well separated leaves).
    h, w = a.shape
    seen = np.zeros_like(a)
    leaves = []
    for y in range(0, h, 4):
        for x in range(0, w, 4):
            if not a[y, x] or seen[y, x]:
                continue
            stack = [(y, x)]
            seen[y, x] = True
            ys, xs = [], []
            while stack:
                cy, cx = stack.pop()
                ys.append(cy); xs.append(cx)
                for ny, nx in ((cy + 1, cx), (cy - 1, cx), (cy, cx + 1), (cy, cx - 1)):
                    if 0 <= ny < h and 0 <= nx < w and a[ny, nx] and not seen[ny, nx]:
                        seen[ny, nx] = True
                        stack.append((ny, nx))
            if len(ys) < 2000:
                continue
            box = (min(xs), min(ys), max(xs) + 1, max(ys) + 1)
            rgba = col.crop(box).convert("RGBA")
            rgba.putalpha(op.crop(box))
            leaves.append(rgba)
    return leaves


def tint(img: Image.Image, mul, rng):
    arr = np.asarray(img).astype(np.float32)
    rgb = arr[..., :3] / 255.0
    lum = rgb.mean(axis=2, keepdims=True)
    # Pull the pale yellow-green scans toward a summer canopy green, keeping the leaf's own detail.
    target = np.array(mul, np.float32) * (0.85 + 0.3 * rng.random())
    out = (lum / max(lum.mean(), 1e-3)) * target
    out = np.clip(out, 0, 1)
    arr[..., :3] = out * 255
    return Image.fromarray(arr.astype(np.uint8), "RGBA")


def cluster(leaves, size, seed):
    """A rounded leafy clump on a few twigs, rooted at the bottom centre of the card."""
    rng = random.Random(seed)
    nrng = np.random.default_rng(seed)
    card = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(card)
    cx, cy, base = size / 2, size * 0.42, size * 0.98
    rx, ry = size * 0.36, size * 0.32
    for i in range(6):
        ang = math.radians(-90 + rng.uniform(-38, 38))
        length = size * rng.uniform(0.45, 0.75)
        draw.line((cx, base, cx + math.cos(ang) * length, base + math.sin(ang) * length),
                  fill=(64, 48, 33, 255), width=max(2, size // 170))
    greens = [(0.20, 0.36, 0.11), (0.17, 0.31, 0.09), (0.24, 0.40, 0.12), (0.15, 0.27, 0.08)]
    # Back layer darker, front layer lighter: reads as depth inside the card.
    for shade, count in ((0.55, 110), (0.78, 110), (1.0, 90)):
        for _ in range(count):
            r = math.sqrt(rng.random())
            a = rng.uniform(0, math.tau)
            px = cx + math.cos(a) * rx * r
            py = cy + math.sin(a) * ry * r
            leaf = rng.choice(leaves)
            s = size * rng.uniform(0.065, 0.10) / max(leaf.size)
            lf = leaf.resize((max(2, int(leaf.width * s)), max(2, int(leaf.height * s))), Image.LANCZOS)
            lf = lf.rotate(rng.uniform(0, 360), expand=True, resample=Image.BICUBIC)
            g = rng.choice(greens)
            lf = tint(lf, tuple(c * shade for c in g), nrng)
            card.alpha_composite(lf, (int(px - lf.width / 2), int(py - lf.height / 2)))
    return card


def pine_spray(size, seed):
    rng = random.Random(seed)
    card = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(card)
    cx = size / 2
    d.line((cx, size * 0.98, cx, size * 0.05), fill=(72, 54, 38, 255), width=max(2, size // 128))
    for _ in range(1800):
        t = rng.uniform(0.05, 0.97)
        y = size * 0.98 - t * size * 0.93
        side = rng.choice((-1, 1))
        width = size * 0.42 * (1 - 0.55 * t) * rng.uniform(0.4, 1.0)
        ang = math.radians(rng.uniform(20, 70))
        x0 = cx + side * rng.uniform(0, 4)
        x1 = x0 + side * math.sin(ang) * width
        y1 = y - math.cos(ang) * width * 0.6
        g = rng.uniform(0.7, 1.15)
        col = (int(32 * g), int(62 * g), int(34 * g), 255)
        d.line((x0, y, x1, y1), fill=col, width=max(2, size // 200))
    return card


def bleed(img: Image.Image) -> Image.Image:
    """Fill transparent pixels with the colour of nearby opaque ones."""
    rgb = img.convert("RGB")
    alpha = img.getchannel("A")
    mask = alpha.point(lambda v: 255 if v > 8 else 0)
    filled = rgb
    for r in (2, 4, 8, 16, 32):
        blur = Image.composite(rgb, Image.new("RGB", rgb.size), mask).filter(ImageFilter.GaussianBlur(r))
        wts = mask.filter(ImageFilter.GaussianBlur(r))
        b = np.asarray(blur).astype(np.float32)
        w = np.asarray(wts).astype(np.float32)[..., None] / 255.0
        avg = np.where(w > 1e-3, b / np.maximum(w, 1e-3), 0)
        f = np.asarray(filled).astype(np.float32)
        hole = (np.asarray(mask) == 0)[..., None] & (f.sum(axis=2, keepdims=True) == 0) | (np.asarray(mask) == 0)[..., None]
        filled = Image.fromarray(np.where(hole, np.clip(avg, 0, 255), f).astype(np.uint8))
        rgb = filled
        mask = Image.fromarray(np.full(mask.size[::-1], 255, np.uint8)) if r == 32 else mask
    out = filled.convert("RGBA")
    out.putalpha(alpha)
    return out


def main():
    src = Path(sys.argv[1])
    OUT.mkdir(parents=True, exist_ok=True)
    leaves = extract_leaves(src)
    print(f"{len(leaves)} leaves extracted")
    atlas = Image.new("RGBA", (1024, 1024), (0, 0, 0, 0))
    for i in range(4):
        atlas.alpha_composite(cluster(leaves, 512, 100 + i), ((i % 2) * 512, (i // 2) * 512))
    bleed(atlas).save(OUT / "leaves_broad.png")
    needles = Image.new("RGBA", (1024, 512), (0, 0, 0, 0))
    for i in range(2):
        needles.alpha_composite(pine_spray(512, 200 + i), (i * 512, 0))
    bleed(needles).save(OUT / "needles.png")
    print("written to", OUT)


if __name__ == "__main__":
    main()
