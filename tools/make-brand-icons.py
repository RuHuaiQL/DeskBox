"""Prepare the five owner-supplied brand icons as default app icons.

Sources are kept in reference/ (local only, git-ignored). Outputs are
128x128 transparent PNGs in src/DeskBox/Assets/AppIcons/ and are packed
by the existing csproj wildcard.

    python -I tools/make-brand-icons.py
"""

from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "reference"
OUT = ROOT / "src" / "DeskBox" / "Assets" / "AppIcons"
PREVIEW = Path(__import__("tempfile").gettempdir()) / "deskbox-brand-icons-preview.png"


def rounded_mask(size: int, inset: int, radius: int) -> Image.Image:
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        (inset, inset, size - 1 - inset, size - 1 - inset),
        radius=radius,
        fill=255,
    )
    return mask


def square_pad(image: Image.Image) -> Image.Image:
    side = max(image.size)
    canvas = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    canvas.paste(image, ((side - image.width) // 2, (side - image.height) // 2), image)
    return canvas


def finish(name: str, image: Image.Image) -> None:
    image = square_pad(image).resize((128, 128), Image.Resampling.LANCZOS)
    for corner in ((0, 0), (127, 0), (0, 127), (127, 127)):
        assert image.getpixel(corner)[3] == 0, f"{name}: corner {corner} is opaque"
    path = OUT / f"{name}.png"
    image.save(path)
    print(f"wrote {path}")


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)

    # QQ 是白底白卡片，按整图加圆角遮罩，保留白色卡片。
    qq = Image.open(SRC / "QQ.png").convert("RGBA")
    qq.putalpha(rounded_mask(qq.width, 30, 190))
    finish("qq", qq)

    # 抖音是白底黑色圆角卡片，裁到卡片并加圆角遮罩。
    douyin = Image.open(SRC / "抖音.png").convert("RGBA").crop((87, 86, 1166, 1165))
    douyin.putalpha(rounded_mask(douyin.width, 0, int(douyin.width * 0.17)))
    finish("douyin", douyin)

    # 另外三个已经带透明背景，按 alpha 最近边界裁切即可。
    for source, name in (
        ("bilibili.png", "bilibili"),
        ("微信.png", "wechat"),
        ("网易云音乐.png", "cloudmusic"),
    ):
        image = Image.open(SRC / source).convert("RGBA")
        image = image.crop(image.getchannel("A").getbbox())
        finish(name, image)

    names = ["qq", "bilibili", "wechat", "douyin", "cloudmusic"]
    for bg_name, background in (
        ("dark", (40, 40, 40, 255)),
        ("light", (245, 245, 245, 255)),
    ):
        sheet = Image.new("RGBA", (160 * len(names), 160), background)
        for index, name in enumerate(names):
            icon = Image.open(OUT / f"{name}.png").convert("RGBA")
            sheet.alpha_composite(icon, (index * 160 + 16, 16))
        path = PREVIEW.with_name(f"deskbox-brand-icons-{bg_name}.png")
        sheet.save(path)
        print(f"preview {path}")


if __name__ == "__main__":
    main()
