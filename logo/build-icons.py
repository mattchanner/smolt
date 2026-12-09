"""
Builds the raster icons from smolt-mark.svg: smolt.ico (used for the editor's window,
taskbar and .exe, and for the CLI's .exe) and smolt-256.png.

Needs Microsoft Edge or Google Chrome (to render the SVG) and Pillow (pip install pillow).
Run it from anywhere after changing the SVG:  python logo/build-icons.py
"""

import pathlib
import shutil
import subprocess
import tempfile

from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
BROWSERS = [
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    "msedge", "google-chrome", "chromium",
]
SIZE = 512
ICON_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def browser() -> str:
    for candidate in BROWSERS:
        found = shutil.which(candidate) or (candidate if pathlib.Path(candidate).exists() else None)
        if found:
            return found
    raise SystemExit("Edge or Chrome is needed to render the SVG.")


def render(svg: pathlib.Path, out: pathlib.Path) -> None:
    with tempfile.TemporaryDirectory() as folder:
        page = pathlib.Path(folder) / "render.html"
        page.write_text(
            f'<html><body style="margin:0;background:transparent">'
            f'<img src="{svg.as_uri()}" width="{SIZE}" height="{SIZE}" style="display:block"></body></html>',
            encoding="utf-8")
        subprocess.run([
            browser(), "--headless", "--disable-gpu", "--hide-scrollbars",
            "--default-background-color=00000000", "--force-device-scale-factor=1",
            f"--window-size={SIZE},{SIZE}", f"--screenshot={out}", page.as_uri(),
        ], check=True, capture_output=True)


def main() -> None:
    with tempfile.TemporaryDirectory() as folder:
        master = pathlib.Path(folder) / "mark.png"
        render(HERE / "smolt-mark.svg", master)
        image = Image.open(master).convert("RGBA")

    image.resize((256, 256), Image.LANCZOS).save(HERE / "smolt-256.png")
    image.save(HERE / "smolt.ico", sizes=[(s, s) for s in ICON_SIZES])
    print("Wrote smolt.ico and smolt-256.png")


if __name__ == "__main__":
    main()
