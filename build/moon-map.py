#!/usr/bin/env python3
"""Writes the moon's near side into 3DEngine/Shaders/moon, as the day sky draws it.

    build/moon-map.py <lroc_color_2k.jpg>

The file is the 2048 by 1024 map of NASA's CGI Moon Kit, https://svs.gsfc.nasa.gov/4720/, whose
link on that page names it, and another file is refused by its checksum. The map is laid out by
longitude and latitude with the near side in its middle. The picture is the moon's disc as seen
from far off, its north up and its east to the right, one gray byte a pixel. Each pixel is the mean
over 25 points of the map's luminance as linear light, divided by its mean over the disc, with
MEAN the byte that mean is kept at (DaySky.MoonMapMean). Past the disc's edge the picture holds
that mean, so filtered at the edge or in its smaller levels it takes in nothing darker or brighter.
Needs Pillow.
"""
import hashlib
import math
import os
import sys

from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "3DEngine", "Shaders", "moon", "near_side.png")
SHA256 = "f7130a1822681fa7512d7dcfd40db8c10b9ba4f06777910348698260ed7a2170"
SIZE, POINTS, MEAN = 512, 5, 110


def linear(byte):
    value = byte / 255
    return value / 12.92 if value <= 0.04045 else ((value + 0.055) / 1.055) ** 2.4


def main():
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    with open(sys.argv[1], "rb") as file:
        if hashlib.sha256(file.read()).hexdigest() != SHA256:
            sys.exit(f"{sys.argv[1]} is not the map the picture is made from.")
    image = Image.open(sys.argv[1]).convert("RGB")
    width, height = image.size
    light = [linear(byte) for byte in range(256)]
    data = image.tobytes()
    map_ = [0.2126 * light[data[i]] + 0.7152 * light[data[i + 1]] + 0.0722 * light[data[i + 2]]
            for i in range(0, len(data), 3)]

    def at(x, y):
        # The map's luminance at a point of the disc, x east and y north in its radii.
        longitude, latitude = math.atan2(x, math.sqrt(1 - x * x - y * y)), math.asin(y)
        u = (longitude / math.tau + 0.5) * width - 0.5
        v = min(max((0.5 - latitude / math.pi) * height - 0.5, 0), height - 1.001)
        left, top = math.floor(u), math.floor(v)
        across, down = u - left, v - top
        row, below = top * width, (top + 1) * width
        return ((map_[row + left] * (1 - across) + map_[row + left + 1] * across) * (1 - down)
                + (map_[below + left] * (1 - across) + map_[below + left + 1] * across) * down)

    step = 2 / SIZE
    offsets = [(i + 0.5) / POINTS for i in range(POINTS)]
    pixels = []
    total = weight = 0
    for row in range(SIZE):
        for column in range(SIZE):
            points = [((column + dx) * step - 1, 1 - (row + dy) * step) for dy in offsets for dx in offsets]
            seen = [at(x, y) for x, y in points if x * x + y * y < 1]
            total, weight = total + sum(seen), weight + len(seen)
            pixels.append(sum(seen) / len(seen) if seen else None)
    mean = total / weight
    disc = [value for value in pixels if value is not None]
    picture = Image.new("L", (SIZE, SIZE))
    picture.putdata([MEAN if value is None else min(round(value / mean * MEAN), 255) for value in pixels])
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    picture.save(OUT, optimize=True)
    print(f"{OUT}: {os.path.getsize(OUT)} bytes, the brightest {max(disc) / mean:.2f} and the darkest"
          f" {min(disc) / mean:.2f} of the disc's mean, {sum(value / mean * MEAN > 255 for value in disc)} pixels held at 255")


main()
