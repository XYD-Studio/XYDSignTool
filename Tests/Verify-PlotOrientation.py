import math
import sys
from pathlib import Path

from PIL import Image, ImageChops, ImageFilter


def normalized_ink(path):
    with Image.open(path) as raster:
        ink = raster.convert("L").point(lambda value: 255 if value < 180 else 0)
    return normalize_mask(ink, path.name)


def normalize_mask(ink, name):
    bounds = ink.getbbox()
    if not bounds:
        raise ValueError(f"{name}: PDF is blank")
    width = bounds[2] - bounds[0]
    height = bounds[3] - bounds[1]
    target = (400, round(height * 400 / width))
    mask = ink.crop(bounds).resize(target, Image.Resampling.BILINEAR).point(
        lambda value: 255 if value >= 48 else 0
    )
    return width / height, mask


def mismatch(actual, expected):
    near_expected = expected.filter(ImageFilter.MaxFilter(5))
    absent_ink = ImageChops.subtract(actual, near_expected).histogram()[255]
    return absent_ink / max(1, actual.histogram()[255])


def verify(directory, name, aspect, expected):
    output_aspect, output = normalized_ink(directory / f"{name}.pgm")
    if abs(output_aspect / aspect - 1) > 0.025:
        raise ValueError(f"{name}: frame aspect changed ({output_aspect:.3f} vs {aspect:.3f})")
    output = output.resize(expected.size, Image.Resampling.NEAREST)
    if max(mismatch(output, expected), mismatch(expected, output)) > 0.08:
        raise ValueError(f"{name}: frame or asymmetric interior marks changed orientation or were clipped")


def main(directory):
    aspect, baseline = normalized_ink(directory / "baseline.pgm")
    for name in ("rotated-model", "paper-from-model", "paper-active"):
        verify(directory, name, aspect, baseline)
        print(f"PASS {name}: upright frame and matching interior marks")

    tilted = baseline.rotate(math.degrees(-0.47), resample=Image.Resampling.BILINEAR, expand=True)
    tilted_aspect, tilted_mask = normalize_mask(tilted, "reference paper orientation")
    verify(directory, "oblique-paper", tilted_aspect, tilted_mask)
    print("PASS oblique-paper: original paper angle and interior marks preserved")


if __name__ == "__main__":
    main(Path(sys.argv[1]))
