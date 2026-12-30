#!/usr/bin/env python3
"""Draws the program's icon and writes assets/icon.ico and assets/icon.png.

The picture is the home row in miniature: three cards on a dark field, the middle one stepping forward.
It is drawn here, by this script, so that it can be changed and drawn again. Needs Pillow.
"""
from PIL import Image, ImageDraw, ImageFilter
import os

def draw(size: int) -> Image.Image:
    scale = 4  # drawn large and reduced, for smooth edges
    s = size * scale
    image = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    # The field: a rounded tile, dark blue running into violet.
    field = Image.new("RGBA", (s, s))
    pixels = field.load()
    for y in range(s):
        for x in range(s):
            t = (x * 0.35 + y * 0.65) / s
            pixels[x, y] = (int(16 + 46 * t), int(20 + 8 * t), int(48 + 62 * t), 255)
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=int(s * 0.22), fill=255)
    image.paste(field, (0, 0), mask)

    def card(cx, w, h, color, glow=0.0):
        box = [cx - w / 2, s * 0.52 - h / 2, cx + w / 2, s * 0.52 + h / 2]
        if glow > 0:
            halo = Image.new("RGBA", (s, s), (0, 0, 0, 0))
            ImageDraw.Draw(halo).rounded_rectangle(box, radius=w * 0.2, fill=(255, 190, 120, int(255 * glow)))
            halo = halo.filter(ImageFilter.GaussianBlur(s * 0.05))
            image.alpha_composite(Image.composite(halo, Image.new("RGBA", (s, s), (0, 0, 0, 0)), mask))
        ImageDraw.Draw(image).rounded_rectangle(box, radius=w * 0.2, fill=color)

    card(s * 0.235, s * 0.17, s * 0.40, (104, 96, 178, 255))
    card(s * 0.765, s * 0.17, s * 0.40, (104, 96, 178, 255))
    card(s * 0.50, s * 0.25, s * 0.58, (255, 214, 150, 255), glow=0.55)
    return image.resize((size, size), Image.LANCZOS)

here = os.path.dirname(os.path.abspath(__file__))
assets = os.path.join(here, "..", "assets")
os.makedirs(assets, exist_ok=True)
sizes = [16, 24, 32, 48, 64, 128, 256]
images = [draw(size) for size in sizes]
images[-1].save(os.path.join(assets, "icon.ico"), sizes=[(size, size) for size in sizes], append_images=images[:-1])
draw(512).save(os.path.join(assets, "icon.png"))
print("wrote assets/icon.ico and assets/icon.png")
