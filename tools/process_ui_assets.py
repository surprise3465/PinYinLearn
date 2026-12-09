"""把 gpt-image-2 生成的 UI 素材切成可直接打包的图标、背景、应用图标与启动页。

输入（隔离目录）：
  artifacts/ui-assets/source/
    background_master.png
    icons_tabs_master.png      3 列 × 2 行
    icons_functions_master.png 3 列 × 3 行
    appicon_master.png
    splash_master.png

输出：
  artifacts/ui-assets/icons/tabs/*.png
  artifacts/ui-assets/icons/functions/*.png
  artifacts/ui-assets/background/ui_background.jpg
  artifacts/ui-assets/app/appicon.png / splash.png
  src/PinYinLearn.Child/Resources/Images/*.png|jpg
  src/PinYinLearn.Child/Resources/AppIcon/appicon.png
  src/PinYinLearn.Child/Resources/Splash/splash.png
"""

from pathlib import Path
import shutil

import numpy as np
from PIL import Image, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "artifacts" / "ui-assets" / "source"
OUT = ROOT / "artifacts" / "ui-assets"
TAB_OUT = OUT / "icons" / "tabs"
FUNC_OUT = OUT / "icons" / "functions"
BG_OUT = OUT / "background"
APP_OUT = OUT / "app"

IMAGES = ROOT / "src" / "PinYinLearn.Child" / "Resources" / "Images"
APPICON = ROOT / "src" / "PinYinLearn.Child" / "Resources" / "AppIcon"
SPLASH = ROOT / "src" / "PinYinLearn.Child" / "Resources" / "Splash"

TAB_NAMES = ["tab_story", "tab_cards", "tab_char", "tab_pinyin", "tab_read", "star_tile"]
FUNC_NAMES = [
    "icon_star",
    "icon_arrow_right",
    "icon_play",
    "icon_check",
    "icon_close",
    "icon_speaker",
    "icon_replay",
    "icon_arrow_down",
    "icon_sparkle",
]


def remove_magenta(image: Image.Image) -> Image.Image:
    arr = np.asarray(image.convert("RGBA")).astype(np.float32)
    red, green, blue = arr[..., 0], arr[..., 1], arr[..., 2]
    excess = np.clip(np.minimum(red, blue) - green, 0, None)
    alpha = np.clip(1.0 - (excess - 30.0) / 100.0, 0.0, 1.0)
    spill = np.clip(excess - 30.0, 0, None) * 0.75
    arr[..., 0] = np.clip(red - spill, 0, 255)
    arr[..., 2] = np.clip(blue - spill, 0, 255)
    arr[..., 3] = alpha * 255
    result = Image.fromarray(arr.astype(np.uint8), "RGBA")
    result.putalpha(result.getchannel("A").filter(ImageFilter.GaussianBlur(0.6)))
    return result


def trim_and_pad(image: Image.Image, size: int, padding_ratio: float) -> Image.Image:
    bbox = image.getbbox()
    if bbox:
        image = image.crop(bbox)
    side = max(image.width, image.height)
    padding = max(2, int(side * padding_ratio))
    canvas = Image.new("RGBA", (side + padding * 2, side + padding * 2), (0, 0, 0, 0))
    canvas.paste(image, ((canvas.width - image.width) // 2, (canvas.height - image.height) // 2), image)
    return canvas.resize((size, size), Image.LANCZOS)


def slice_sheet(path: Path, cols: int, rows: int, names: list[str], size: int, out_dir: Path) -> None:
    sheet = Image.open(path).convert("RGBA")
    cell_width, cell_height = sheet.width // cols, sheet.height // rows
    out_dir.mkdir(parents=True, exist_ok=True)
    for index, name in enumerate(names):
        column, row = index % cols, index // cols
        cell = sheet.crop(
            (column * cell_width, row * cell_height, (column + 1) * cell_width, (row + 1) * cell_height)
        )
        icon = trim_and_pad(remove_magenta(cell), size, 0.12)
        icon.save(out_dir / f"{name}.png")
        print(f"icon {name}.png -> {size}px")


def write_white_variants() -> None:
    """主按钮是深青底色，箭头/对勾需要白色版本才看得清。"""
    for name in ("icon_arrow_right", "icon_check"):
        source = FUNC_OUT / f"{name}.png"
        if not source.exists():
            continue
        image = Image.open(source).convert("RGBA")
        array = np.array(image)
        array[..., 0] = 255
        array[..., 1] = 255
        array[..., 2] = 255
        white = Image.fromarray(array, "RGBA")
        white.save(FUNC_OUT / f"{name}_white.png")
        print(f"icon {name}_white.png")


def write_background() -> None:
    source = SRC / "background_master.png"
    if not source.exists():
        raise FileNotFoundError(source)
    BG_OUT.mkdir(parents=True, exist_ok=True)
    background = Image.open(source).convert("RGB").resize((2048, 1280), Image.LANCZOS)
    background.save(BG_OUT / "ui_background.jpg", quality=88, optimize=True)
    print("background -> 2048x1280 jpg")


def write_app_images() -> None:
    APP_OUT.mkdir(parents=True, exist_ok=True)
    appicon_source = SRC / "appicon_master.png"
    splash_source = SRC / "splash_master.png"

    if appicon_source.exists():
        appicon = Image.open(appicon_source).convert("RGB").resize((1024, 1024), Image.LANCZOS)
        APPICON.mkdir(parents=True, exist_ok=True)
        appicon.save(APP_OUT / "appicon.png")
        appicon.save(APPICON / "appicon.png")
        print("appicon -> 1024x1024")
    else:
        print("skip appicon: master not found")

    if splash_source.exists():
        splash = Image.open(splash_source).convert("RGB").resize((1024, 1024), Image.LANCZOS)
        SPLASH.mkdir(parents=True, exist_ok=True)
        splash.save(APP_OUT / "splash.png")
        splash.save(SPLASH / "splash.png")
        print("splash -> 1024x1024")
    else:
        print("skip splash: master not found")


def copy_to_app() -> None:
    IMAGES.mkdir(parents=True, exist_ok=True)
    for folder in (FUNC_OUT, TAB_OUT):
        for file in folder.glob("*.png"):
            shutil.copy2(file, IMAGES / file.name)
    shutil.copy2(BG_OUT / "ui_background.jpg", IMAGES / "ui_background.jpg")
    print(f"copied icons/background -> {IMAGES}")


def main() -> None:
    slice_sheet(SRC / "icons_tabs_master.png", 3, 2, TAB_NAMES, 256, TAB_OUT)
    slice_sheet(SRC / "icons_functions_master.png", 3, 3, FUNC_NAMES, 128, FUNC_OUT)
    write_white_variants()
    write_background()
    write_app_images()
    copy_to_app()


if __name__ == "__main__":
    main()
