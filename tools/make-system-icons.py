"""Generate the six pixel-art icons used by the default "系统工具" category.

Pure in-project artwork: 32x32 logical pixels, 4x nearest-neighbour upscale to
128x128 RGBA with a transparent background. Run from the repo root:

    python -I tools/make-system-icons.py
"""

from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
OUT_DIR = ROOT / "src" / "DeskBox" / "Assets" / "AppIcons"
PREVIEW = Path(__import__("tempfile").gettempdir()) / "deskbox-system-icons-preview.png"

SIZE = 32
SCALE = 4
OUT_SIZE = SIZE * SCALE

DARK = (43, 35, 51, 255)
LIGHT = (233, 238, 245, 255)
WHITE = (255, 255, 255, 255)
BLUE = (90, 169, 255, 255)
BLUE_DARK = (31, 111, 235, 255)
TEAL = (61, 220, 151, 255)
YELLOW = (255, 202, 95, 255)
ORANGE = (239, 144, 18, 255)
PINK = (255, 125, 156, 255)
GRAY = (148, 163, 184, 255)
GRAY_LIGHT = (226, 232, 240, 255)
NAVY = (31, 41, 55, 255)
STEEL = (61, 74, 92, 255)


def new_canvas():
    return Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))


def box(d, x0, y0, x1, y1, fill, outline=DARK):
    """Filled rectangle with a one-pixel hard outline (inclusive coords)."""
    d.rectangle((x0, y0, x1, y1), fill=outline)
    if x1 - x0 >= 2 and y1 - y0 >= 2:
        d.rectangle((x0 + 1, y0 + 1, x1 - 1, y1 - 1), fill=fill)


def solid(d, x0, y0, x1, y1, fill):
    d.rectangle((x0, y0, x1, y1), fill=fill)


def draw_taskmgr():
    im = new_canvas()
    d = ImageDraw.Draw(im)
    box(d, 3, 4, 28, 27, LIGHT)
    solid(d, 4, 5, 27, 9, BLUE_DARK)
    solid(d, 6, 6, 7, 7, WHITE)
    solid(d, 9, 6, 10, 7, TEAL)
    solid(d, 12, 6, 13, 7, YELLOW)
    solid(d, 7, 22, 11, 25, TEAL)
    solid(d, 14, 17, 18, 25, YELLOW)
    solid(d, 21, 12, 25, 25, PINK)
    solid(d, 5, 26, 27, 26, GRAY)
    return im


def draw_controlpanel():
    im = new_canvas()
    d = ImageDraw.Draw(im)
    box(d, 3, 5, 28, 26, STEEL)
    solid(d, 4, 6, 27, 7, BLUE)
    for y, knob, color in ((11, 12, TEAL), (17, 19, YELLOW), (23, 9, PINK)):
        solid(d, 7, y, 24, y + 1, NAVY)
        box(d, knob - 2, y - 2, knob + 2, y + 3, color)
    return im


def draw_services():
    im = new_canvas()
    d = ImageDraw.Draw(im)
    # Gear body + teeth.
    solid(d, 5, 11, 12, 18, BLUE_DARK)
    solid(d, 7, 8, 10, 11, BLUE_DARK)
    solid(d, 7, 18, 10, 21, BLUE_DARK)
    solid(d, 2, 13, 5, 16, BLUE_DARK)
    solid(d, 12, 13, 15, 16, BLUE_DARK)
    solid(d, 3, 9, 6, 12, BLUE_DARK)
    solid(d, 11, 9, 14, 12, BLUE_DARK)
    solid(d, 3, 17, 6, 20, BLUE_DARK)
    solid(d, 11, 17, 14, 20, BLUE_DARK)
    solid(d, 7, 13, 10, 16, (0, 0, 0, 0))
    # Service list rows.
    for y in (8, 13, 18, 23):
        box(d, 17, y, 28, y + 3, LIGHT)
    return im


def draw_devicemanager():
    im = new_canvas()
    d = ImageDraw.Draw(im)
    box(d, 3, 5, 28, 21, NAVY)
    solid(d, 4, 6, 27, 19, STEEL)
    box(d, 12, 8, 19, 17, YELLOW)
    solid(d, 14, 10, 17, 15, ORANGE)
    for x in (10, 21):
        solid(d, x, 11, x + 1, 14, YELLOW)
    for x in (10, 21):
        solid(d, x, 15, x + 1, 15, YELLOW)
    solid(d, 14, 20, 17, 24, GRAY)
    box(d, 9, 24, 22, 26, GRAY_LIGHT)
    return im


def draw_diskmanagement():
    im = new_canvas()
    d = ImageDraw.Draw(im)
    box(d, 4, 5, 27, 13, GRAY)
    solid(d, 5, 6, 26, 7, GRAY_LIGHT)
    solid(d, 24, 9, 25, 10, TEAL)
    box(d, 4, 16, 27, 25, GRAY)
    solid(d, 6, 18, 11, 21, TEAL)
    solid(d, 12, 18, 18, 21, BLUE)
    solid(d, 19, 18, 24, 21, YELLOW)
    solid(d, 6, 23, 24, 23, STEEL)
    return im


def draw_snippingtool():
    im = new_canvas()
    d = ImageDraw.Draw(im)
    # Dashed selection border.
    for x in range(3, 30, 4):
        solid(d, x, 3, min(x + 2, 29), 4, BLUE)
        solid(d, x, 28, min(x + 2, 29), 29, BLUE)
    for y in range(3, 30, 4):
        solid(d, 3, y, 4, min(y + 2, 29), BLUE)
        solid(d, 28, y, 29, min(y + 2, 29), BLUE)
    # Crossed blades with dark edge, then handles.
    d.line((11, 9, 22, 25), fill=DARK, width=4)
    d.line((21, 9, 10, 25), fill=DARK, width=4)
    d.line((11, 9, 22, 25), fill=GRAY_LIGHT, width=2)
    d.line((21, 9, 10, 25), fill=GRAY_LIGHT, width=2)
    d.ellipse((6, 23, 12, 29), outline=DARK, width=1, fill=PINK)
    d.ellipse((20, 23, 26, 29), outline=DARK, width=1, fill=PINK)
    solid(d, 15, 15, 17, 17, DARK)
    solid(d, 15, 15, 16, 16, YELLOW)
    return im


ICONS = {
    "taskmgr": draw_taskmgr,
    "controlpanel": draw_controlpanel,
    "services": draw_services,
    "devicemanager": draw_devicemanager,
    "diskmgmt": draw_diskmanagement,
    "snippingtool": draw_snippingtool,
}


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    rendered = []
    for name, draw in ICONS.items():
        image = draw()
        big = image.resize((OUT_SIZE, OUT_SIZE), Image.Resampling.NEAREST)
        alpha = big.getchannel("A")
        assert set(alpha.getdata()) <= {0, 255}, f"{name}: alpha must be binary"
        assert big.getpixel((0, 0))[3] == 0, f"{name}: corner is not transparent"
        path = OUT_DIR / f"{name}.png"
        big.save(path)
        rendered.append(big)
        print(f"wrote {path}")

    sheet = Image.new("RGBA", (OUT_SIZE * len(rendered), OUT_SIZE), (0, 0, 0, 0))
    for i, image in enumerate(rendered):
        sheet.paste(image, (i * OUT_SIZE, 0), image)
    sheet.save(PREVIEW)
    print(f"preview {PREVIEW}")


if __name__ == "__main__":
    main()
