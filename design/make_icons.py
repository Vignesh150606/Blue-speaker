"""Draws the app icon, a small speaker grille, and writes it everywhere it is needed."""
import math, pathlib
from PIL import Image, ImageDraw

ROOT = pathlib.Path(__file__).resolve().parent.parent
GRILLE, HOLE, PAPER = (35, 72, 199), (14, 29, 99), (247, 249, 255)

def holes(draw, center, radius, color):
    """Nineteen holes in a honeycomb, largest in the middle."""
    step = radius / 2.45
    for row in range(-2, 3):
        for col in range(-2, 3):
            x = (col + (row % 2) / 2) * step
            y = row * step * math.sqrt(3) / 2
            away = math.hypot(x, y) / step
            if away > 2.05: continue
            r = step * (0.42 - 0.075 * away)
            draw.ellipse([center + x - r, center + y - r, center + x + r, center + y + r], fill=color)

def icon(size, shape="rounded", scale=0.40):
    big = size * 8
    image = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    draw = ImageDraw.Draw(image)
    if shape == "rounded": draw.rounded_rectangle([0, 0, big - 1, big - 1], big * 0.22, fill=GRILLE)
    if shape == "circle": draw.ellipse([0, 0, big - 1, big - 1], fill=GRILLE)
    holes(draw, big / 2, big * scale, PAPER)
    return image.resize((size, size), Image.LANCZOS)

res = ROOT / "phone/android/app/src/main/res"
for name, factor in dict(mdpi=1, hdpi=1.5, xhdpi=2, xxhdpi=3, xxxhdpi=4).items():
    folder = res / f"mipmap-{name}"; folder.mkdir(exist_ok=True)
    icon(int(48 * factor)).save(folder / "ic_launcher.png")
    icon(int(108 * factor), "none", 0.23).save(folder / "ic_launcher_foreground.png")
(res / "mipmap-anydpi-v26").mkdir(exist_ok=True)
(res / "mipmap-anydpi-v26/ic_launcher.xml").write_text("""<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
    <background android:drawable="@color/grille"/>
    <foreground android:drawable="@mipmap/ic_launcher_foreground"/>
    <monochrome android:drawable="@mipmap/ic_launcher_foreground"/>
</adaptive-icon>
""", newline="\n")
(res / "values/colors.xml").write_text('<resources>\n    <color name="grille">#2348C7</color>\n</resources>\n', newline="\n")
icon(256).save(ROOT / "laptop/App/icon.ico", sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
(ROOT / "site").mkdir(exist_ok=True)
icon(180).save(ROOT / "site/icon.png")
