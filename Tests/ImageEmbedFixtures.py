"""Build identifiable raster fixtures and check their DWG-derived PDF renderings."""

import argparse
from pathlib import Path
from random import Random
from shutil import copyfile

from PIL import Image, ImageDraw


COLORS = {
    "red": (221, 49, 35),
    "gold": (230, 174, 31),
    "green": (33, 181, 64),
    "blue": (38, 81, 219),
}
PLACEMENTS = (
    ("red", 10, 400, 320 * 80 / 240, 80),
    ("gold", 21 + 320 * 80 / 240, 400, 320 * 80 / 240, 80),
    ("green", 10, 270, 150, 100),
    ("blue", 171, 270, 150, 100),
    ("red", 10, 120, 320 * 35 / 240, 35),
    ("green", 21 + 320 * 35 / 240, 120, 52.5, 35),
    ("gold", 10, 72, 320 * 35 / 240, 35),
)


def fixture(path, size, name, seed):
    width, height = size
    noise = Image.frombytes("L", size, Random(seed).randbytes(width * height))
    channels = [
        noise.point([intensity + value // 7 - 18 for value in range(256)])
        for intensity in COLORS[name]
    ]
    picture = Image.merge("RGB", channels)
    mark = ImageDraw.Draw(picture)
    band = max(1, width // 125)
    mark.rectangle((band, band, width - band - 1, height - band - 1),
                   outline=(24, 24, 24), width=band)
    mark.rectangle((width // 5, height // 5, width * 2 // 5, height * 2 // 5),
                   fill=(247, 247, 247), outline=(24, 24, 24), width=band)
    mark.ellipse((width * 3 // 5, height * 3 // 5, width * 4 // 5, height * 4 // 5),
                 fill=(33, 33, 33))
    if path.suffix == ".jpg":
        picture.save(path, quality=96, subsampling=0)
    else:
        picture.save(path)


def build(root):
    Image.new("RGB", (1, 1), (255, 255, 255)).save(root / "clipboard-placeholder.bmp")
    source = root / "fixtures"
    small, large, mixed, undo = (source / folder for folder in ("small", "large", "mixed", "undo"))
    for path in (small, large, mixed, undo):
        path.mkdir(parents=True, exist_ok=True)
    red, gold = small / "01-red.png", small / "02-gold.bmp"
    green, blue = large / "01-green.tiff", large / "02-blue.jpg"
    fixture(red, (320, 240), "red", 101)
    fixture(gold, (320, 240), "gold", 102)
    fixture(green, (6000, 4000), "green", 103)
    fixture(blue, (6000, 4000), "blue", 104)
    if green.stat().st_size <= 10_000_000:
        raise AssertionError("Expected the large TIFF to exceed 10 MB")
    copyfile(red, mixed / "01-red.png")
    (mixed / "02-corrupt.png").write_bytes(b"not a valid PNG")
    copyfile(green, mixed / "03-green.tiff")
    copyfile(gold, mixed / "04-gold.bmp")
    copyfile(red, undo / "01-red.png")
    copyfile(gold, undo / "02-gold.bmp")
    fixture(undo / "03-green.bmp", (640, 520), "green", 105)
    for path in (red, gold, green, blue):
        with Image.open(path) as picture:
            print(f"{path.name} {picture.width}x{picture.height} {path.stat().st_size:,} bytes")


def mask_color(red, green, blue):
    if red > green + 60 and red > blue + 70:
        return 1
    if red > 170 and green > 105 and red > green + 20 and green > blue + 60:
        return 2
    if green > red + 55 and green > blue + 55:
        return 3
    if blue > red + 60 and blue > green + 55:
        return 4
    return 0


def find_red_anchor(rgb):
    width, height = rgb.size
    mask = bytearray(mask_color(*pixel) == 1 for pixel in rgb.getdata())
    largest = 0
    result = None
    for start, red in enumerate(mask):
        if not red:
            continue
        pending = [start]
        mask[start] = 0
        size = 0
        left = right = start % width
        top = bottom = start // width
        while pending:
            index = pending.pop()
            size += 1
            x = index % width
            y = index // width
            left, right = min(left, x), max(right, x)
            top, bottom = min(top, y), max(bottom, y)
            for neighbor in (
                index - 1 if x else -1,
                index + 1 if x + 1 < width else -1,
                index - width if y else -1,
                index + width if y + 1 < height else -1,
            ):
                if neighbor >= 0 and mask[neighbor]:
                    mask[neighbor] = 0
                    pending.append(neighbor)
        # Ignore thin colored outlines that surround the fixture's own black border.
        if size > largest and size >= (right - left + 1) * (bottom - top + 1) * 0.35:
            largest = size
            result = left, top, right - left + 1, bottom - top + 1
    if result is None or largest < 5000:
        raise AssertionError("Cannot locate the small red reference image in the PDF plot")
    left, top, part_width, part_height = result
    right, bottom = left + part_width - 1, top + part_height - 1
    center_x, center_y = (left + right) // 2, (top + bottom) // 2
    # The outer margin has the original color but the black stroke disconnects it.
    # Recover that margin using row and column intersections through the middle.
    horizontal = [x for x in range(max(0, left - 12), min(width, right + 13))
                  if mask_color(*rgb.getpixel((x, center_y))) == 1]
    vertical = [y for y in range(max(0, top - 12), min(height, bottom + 13))
                if mask_color(*rgb.getpixel((center_x, y))) == 1]
    return min(horizontal), min(vertical), max(horizontal) - min(horizontal) + 1, max(vertical) - min(vertical) + 1


def check_placements(path):
    with Image.open(path) as image:
        rgb = image.convert("RGB")
    anchor_left, anchor_top, anchor_width, anchor_height = find_red_anchor(rgb)
    _, world_left, world_top, world_width, world_height = PLACEMENTS[0]
    scale_x, scale_y = anchor_width / world_width, anchor_height / world_height
    if abs(scale_x / scale_y - 1) > 0.05:
        raise AssertionError(f"{path.name}: plotted images have unexpected aspect ratio")
    codes = {name: index for index, name in enumerate(COLORS, start=1)}
    missing = []
    for name, left, top, width, height in PLACEMENTS:
        samples = [
            (0.12, 0.12, lambda c: mask_color(*c) == codes[name]),
            (0.84, 0.21, lambda c: mask_color(*c) == codes[name]),
            (0.15, 0.84, lambda c: mask_color(*c) == codes[name]),
            (0.87, 0.85, lambda c: mask_color(*c) == codes[name]),
            (0.30, 0.30, lambda c: min(c) > 190),
            (0.70, 0.70, lambda c: max(c) < 90),
        ]
        for x, y, matches in samples:
            pixel_x = round(anchor_left + (left + x * width - world_left) * scale_x)
            pixel_y = round(anchor_top + (world_top - top + y * height) * scale_y)
            points = [rgb.getpixel((pixel_x + dx, pixel_y + dy))
                      for dx in (-1, 0, 1) for dy in (-1, 0, 1)]
            if sum(matches(point) for point in points) < 5:
                missing.append(f"{name} at ({left:.3f}, {top:.3f})")
                break
    if missing:
        raise AssertionError(f"{path.name}: missing or incorrect image contents: {', '.join(missing)}")


def check(root):
    for name in ("model-reopened", "paper-reopened"):
        path = root / f"{name}.png"
        check_placements(path)
        print(f"PASS {path.name}: rendered all seven expected images with their own colors and details")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("build", "check"))
    parser.add_argument("root", type=Path)
    args = parser.parse_args()
    (build if args.mode == "build" else check)(args.root)


if __name__ == "__main__":
    main()
