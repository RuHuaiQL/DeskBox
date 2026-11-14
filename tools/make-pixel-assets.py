#!/usr/bin/env python3
"""Generate DeskBox pixel assets from 软件图标.png / 软件图标2.png.

Run with: python -I tools/make-pixel-assets.py
Requires Pillow. Does not execute or depend on any files besides the two images.
"""

from __future__ import annotations

import io
import struct
from collections import deque
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
ASSETS = ROOT / "src" / "DeskBox" / "Assets"
APP_ICON_SRC = ROOT / "软件图标.png"
APP_ICON_SHEET = ROOT / "软件图标2.png"

# 4 columns x 2 rows, reading order.
ICON_NAMES = [
    "calculator",
    "explorer",
    "settings",
    "edge",
    "recyclebin",
    "text",
    "image",
    "terminal",
]

# Measured dark-pixel bounding boxes in 软件图标2.png (inclusive-ish).
ICON_BOXES = [
    (90, 236, 314, 496),
    (424, 246, 678, 494),
    (770, 232, 1026, 500),
    (1120, 232, 1374, 500),
    (80, 605, 326, 875),
    (442, 605, 660, 881),
    (768, 607, 1034, 877),
    (1120, 619, 1380, 869),
]


def color_distance(a: tuple[int, int, int], b: tuple[int, int, int]) -> int:
    return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs(a[2] - b[2]))


def remove_background_from_border(
    image: Image.Image, tolerance: int = 20, enclosed_tolerance: int = 4
) -> Image.Image:
    """Flood-fill the background from all four borders, then clear enclosed
    near-background pixels (e.g. the gear's centre hole) with a tight tolerance.
    """
    image = image.convert("RGBA")
    width, height = image.size
    pixels = image.load()
    sample = pixels[0, 0][:3]

    visited = bytearray(width * height)
    queue: deque[tuple[int, int]] = deque()

    def push(x: int, y: int) -> None:
        idx = y * width + x
        if visited[idx]:
            return
        visited[idx] = 1
        r, g, b, _ = pixels[x, y]
        if color_distance((r, g, b), sample) <= tolerance:
            queue.append((x, y))

    for x in range(width):
        push(x, 0)
        push(x, height - 1)
    for y in range(height):
        push(0, y)
        push(width - 1, y)

    while queue:
        x, y = queue.popleft()
        r, g, b, _ = pixels[x, y]
        pixels[x, y] = (r, g, b, 0)
        for nx, ny in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
            if 0 <= nx < width and 0 <= ny < height:
                idx = ny * width + nx
                if not visited[idx]:
                    visited[idx] = 1
                    nr, ng, nb, _ = pixels[nx, ny]
                    if color_distance((nr, ng, nb), sample) <= tolerance:
                        queue.append((nx, ny))

    # Enclosed regions that still match the tile colour (gear hole, gaps).
    for y in range(height):
        for x in range(width):
            r, g, b, a = pixels[x, y]
            if a and color_distance((r, g, b), sample) <= enclosed_tolerance:
                pixels[x, y] = (r, g, b, 0)

    return image


def crop_to_alpha(image: Image.Image, padding: int = 4) -> Image.Image:
    alpha = image.getchannel("A")
    box = alpha.getbbox()
    if not box:
        return image
    left, top, right, bottom = box
    left = max(0, left - padding)
    top = max(0, top - padding)
    right = min(image.width, right + padding)
    bottom = min(image.height, bottom + padding)
    return image.crop((left, top, right, bottom))


def square_canvas(image: Image.Image, margin_ratio: float = 0.06) -> Image.Image:
    side = max(image.width, image.height)
    margin = max(1, int(side * margin_ratio))
    canvas = Image.new("RGBA", (side + margin * 2, side + margin * 2), (0, 0, 0, 0))
    canvas.paste(
        image,
        ((canvas.width - image.width) // 2, (canvas.height - image.height) // 2),
    )
    return canvas


def write_ico(path: Path, master: Image.Image, sizes: list[int]) -> None:
    """Write an ICO with nearest-neighbour frames and PNG compression.

    Windows Vista+ (including Windows 10/11) supports PNG frames for all sizes.
    """
    frames: list[tuple[int, bytes]] = []
    for size in sizes:
        frame = master.resize((size, size), Image.Resampling.NEAREST)
        buffer = io.BytesIO()
        frame.save(buffer, format="PNG")
        frames.append((size, buffer.getvalue()))

    count = len(frames)
    header = struct.pack("<HHH", 0, 1, count)
    directory = bytearray()
    offset = 6 + 16 * count
    for size, data in frames:
        directory += struct.pack(
            "<BBBBHHII",
            0 if size >= 256 else size,
            0 if size >= 256 else size,
            0,
            0,
            1,
            32,
            len(data),
            offset,
        )
        offset += len(data)

    with path.open("wb") as handle:
        handle.write(header)
        handle.write(directory)
        for _, data in frames:
            handle.write(data)


def main() -> None:
    ASSETS.mkdir(parents=True, exist_ok=True)
    app_icons_dir = ASSETS / "AppIcons"
    app_icons_dir.mkdir(parents=True, exist_ok=True)

    # ---------- app icon ----------
    app = Image.open(APP_ICON_SRC).convert("RGBA")
    app = remove_background_from_border(app, tolerance=14, enclosed_tolerance=0)
    app = square_canvas(crop_to_alpha(app, padding=8), margin_ratio=0.04)
    master = app.resize((512, 512), Image.Resampling.NEAREST)
    master.save(ASSETS / "DeskBox.png")
    write_ico(
        ASSETS / "DeskBox.ico",
        master,
        [16, 20, 24, 32, 48, 64, 128, 256],
    )
    print("app icon:", ASSETS / "DeskBox.ico")

    # ---------- app icons ----------
    sheet = Image.open(APP_ICON_SHEET).convert("RGBA")
    sheet_rgb = sheet.convert("RGB")

    for name, box in zip(ICON_NAMES, ICON_BOXES):
        # 18 px padding includes the tile background for border flood-fill.
        left, top, right, bottom = box
        pad = 18
        crop_box = (
            max(0, left - pad),
            max(0, top - pad),
            min(sheet.width, right + pad),
            min(sheet.height, bottom + pad),
        )
        crop = sheet.crop(crop_box)
        # The sheet's tile/page background is sampled from the crop corner.
        cleaned = remove_background_from_border(
            crop, tolerance=22, enclosed_tolerance=4
        )
        cleaned = crop_to_alpha(cleaned, padding=4)
        cleaned = square_canvas(cleaned, margin_ratio=0.04)
        icon = cleaned.resize((128, 128), Image.Resampling.NEAREST)
        icon.save(app_icons_dir / f"{name}.png")
        print("icon:", app_icons_dir / f"{name}.png", icon.size, "corner alpha", icon.getpixel((0, 0))[3])

    # Contact sheet for a quick visual check (dark/light backgrounds).
    preview = Image.new("RGB", (128 * 8, 128 * 2), (24, 24, 28))
    light = Image.new("RGB", (128 * 8, 128), (245, 242, 244))
    preview.paste(light, (0, 128))
    for i, name in enumerate(ICON_NAMES):
        icon = Image.open(app_icons_dir / f"{name}.png")
        preview.paste(icon, (i * 128, 0), icon)
        preview.paste(icon, (i * 128, 128), icon)
    preview_path = Path.home() / "AppData" / "Local" / "Temp" / "deskbox-pixel-preview.png"
    preview.save(preview_path)
    print("preview:", preview_path)

    # A very small tray sanity image.
    tray = master.resize((16, 16), Image.Resampling.NEAREST)
    tray_path = Path.home() / "AppData" / "Local" / "Temp" / "deskbox-tray-16-preview.png"
    tray.resize((128, 128), Image.Resampling.NEAREST).save(tray_path)
    print("tray preview:", tray_path)


if __name__ == "__main__":
    main()
