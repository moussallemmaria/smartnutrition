"""
ARCHIVE helper — NOT used by the current Welcome hero.

Welcome now uses food/harvest-vegetable-flatlay.jpg (Minimal Luxury Editorial).
This script only regenerates the retired floating-salad portrait under
assets/images/welcome/ for reference experiments.

Provisional asset — licensing not verified.
"""

from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
ORIGINAL = ROOT / "assets/images/welcome/floating-salad-bowl-original.jpg"
LEGACY_SRC = ROOT / "assets/images/welcome/floating-salad-bowl.jpg"
OUT = ROOT / "assets/images/welcome/floating-salad-bowl.jpg"

# Common tall phone frame (~9:19.5).
CANVAS_W = 1080
CANVAS_H = 2340

# Food composition width relative to the phone canvas (85–90% target).
FOOD_WIDTH_RATIO = 0.88
# Keep a thin beige rim so the bowl edge / shadow is never clipped.
CONTENT_PAD_RATIO = 0.035
# Vertical placement: more empty studio above (copy) than below (buttons).
# 0.0 = all leftover space above the photo; 1.0 = all below.
VERTICAL_BIAS = 0.62
# Backdrop match tolerance when detecting the food silhouette.
BACKDROP_TOLERANCE = 28


def sample_backdrop(img: Image.Image) -> tuple[int, int, int]:
    patch = img.crop((8, 8, 48, 48))
    pixels = list(patch.get_flattened_data()) if hasattr(patch, "get_flattened_data") else list(patch.getdata())
    # RGB flattened: every 3 values, or tuples depending on Pillow API.
    if pixels and isinstance(pixels[0], int):
        count = len(pixels) // 3
        r = sum(pixels[i * 3] for i in range(count)) // count
        g = sum(pixels[i * 3 + 1] for i in range(count)) // count
        b = sum(pixels[i * 3 + 2] for i in range(count)) // count
    else:
        r = sum(p[0] for p in pixels) // len(pixels)
        g = sum(p[1] for p in pixels) // len(pixels)
        b = sum(p[2] for p in pixels) // len(pixels)
    return (r, g, b)


def near_backdrop(pixel: tuple[int, int, int], backdrop: tuple[int, int, int], tol: int) -> bool:
    return (
        abs(pixel[0] - backdrop[0]) <= tol
        and abs(pixel[1] - backdrop[1]) <= tol
        and abs(pixel[2] - backdrop[2]) <= tol
    )


def food_bounding_box(img: Image.Image, backdrop: tuple[int, int, int]) -> tuple[int, int, int, int]:
    """Return (left, top, right, bottom) covering non-backdrop food pixels."""
    # Downsample for a fast silhouette scan, then map bounds back.
    probe = img.resize((max(1, img.width // 4), max(1, img.height // 4)), Image.Resampling.BILINEAR)
    pixels = probe.load()
    left = probe.width
    top = probe.height
    right = 0
    bottom = 0
    found = False
    for y in range(probe.height):
        for x in range(probe.width):
            if near_backdrop(pixels[x, y], backdrop, BACKDROP_TOLERANCE):
                continue
            found = True
            left = min(left, x)
            top = min(top, y)
            right = max(right, x)
            bottom = max(bottom, y)

    if not found:
        return (0, 0, img.width, img.height)

    scale_x = img.width / probe.width
    scale_y = img.height / probe.height
    return (
        int(left * scale_x),
        int(top * scale_y),
        int((right + 1) * scale_x),
        int((bottom + 1) * scale_y),
    )


def tighten_food(img: Image.Image, backdrop: tuple[int, int, int]) -> Image.Image:
    left, top, right, bottom = food_bounding_box(img, backdrop)
    pad_x = int(img.width * CONTENT_PAD_RATIO)
    pad_y = int(img.height * CONTENT_PAD_RATIO)
    box = (
        max(0, left - pad_x),
        max(0, top - pad_y),
        min(img.width, right + pad_x),
        min(img.height, bottom + pad_y),
    )
    return img.crop(box)


def main() -> None:
    if ORIGINAL.exists():
        source_path = ORIGINAL
    elif LEGACY_SRC.exists():
        source_path = LEGACY_SRC
    else:
        raise SystemExit(f"Missing source image at {ORIGINAL}")

    source = Image.open(source_path).convert("RGB")

    # Always keep the true camera crop as the regenerable original.
    if not ORIGINAL.exists() or source_path != ORIGINAL:
        # If the only file left is an older composed portrait, refuse to overwrite original.
        if source.width == CANVAS_W and source.height == CANVAS_H:
            raise SystemExit(
                "floating-salad-bowl-original.jpg is missing and the current jpg looks "
                "like a composed portrait. Restore the original 736×919 source first."
            )
        source.save(ORIGINAL, quality=95, optimize=True)
        source_path = ORIGINAL
        source = Image.open(ORIGINAL).convert("RGB")

    backdrop = sample_backdrop(source)
    food = tighten_food(source, backdrop)

    canvas = Image.new("RGB", (CANVAS_W, CANVAS_H), backdrop)

    target_w = int(CANVAS_W * FOOD_WIDTH_RATIO)
    scale = target_w / food.width
    target_h = int(food.height * scale)

    # If the scaled food is taller than the usable middle band, shrink slightly
    # so top branding (~22%) and bottom CTAs (~18%) stay clear.
    max_food_h = int(CANVAS_H * 0.60)
    if target_h > max_food_h:
        scale = max_food_h / food.height
        target_h = max_food_h
        target_w = int(food.width * scale)

    photo = food.resize((target_w, target_h), Image.Resampling.LANCZOS)
    left = (CANVAS_W - target_w) // 2
    remaining = CANVAS_H - target_h
    top = int(remaining * (1.0 - VERTICAL_BIAS))

    # Clamp so we never push the bowl into the top branding or bottom CTA bands.
    min_top = int(CANVAS_H * 0.20)
    max_top = CANVAS_H - target_h - int(CANVAS_H * 0.16)
    top = max(min_top, min(top, max_top))

    canvas.paste(photo, (left, top))
    canvas.save(OUT, quality=92, optimize=True)

    width_pct = 100.0 * target_w / CANVAS_W
    print(
        f"Wrote {OUT.relative_to(ROOT)} "
        f"({CANVAS_W}x{CANVAS_H}, aspect={CANVAS_W / CANVAS_H:.3f}) "
        f"from {source_path.name} ({source.width}x{source.height}) "
        f"food_crop={food.size} placed={target_w}x{target_h} "
        f"width={width_pct:.1f}% top={top} backdrop={backdrop}"
    )


if __name__ == "__main__":
    main()
