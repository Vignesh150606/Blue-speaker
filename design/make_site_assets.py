"""Writes the website's small web fonts and the QR code that opens it on a phone.
Needs fonttools, brotli and opencv-python."""
import pathlib, sys
import cv2, numpy as np
from fontTools import subset

ROOT = pathlib.Path(__file__).resolve().parent.parent
ADDRESS = sys.argv[1]

for font in (ROOT / "design/fonts").glob("*.ttf"):
    subset.main([str(font), "--unicodes=U+0020-007E,U+00A0,U+00E9,U+2013,U+2018-201D,U+2026", "--layout-features=*",
                 "--flavor=woff2", f"--output-file={ROOT / 'site/fonts' / (font.stem + '.woff2')}"])

params = cv2.QRCodeEncoder_Params()
params.correction_level = cv2.QRCodeEncoder_CORRECT_LEVEL_M
image = cv2.QRCodeEncoder.create(params).encode(ADDRESS)
ys, xs = np.where(image == 0)
dark = image[ys.min():ys.max() + 1, xs.min():xs.max() + 1] == 0
n = len(dark)
corners = [(0, 0), (0, n - 7), (n - 7, 0)]
parts = []
for y, x in corners:
    parts.append(f'<path d="M{x} {y}h7v7h-7zM{x+1} {y+1}v5h5v-5zM{x+2} {y+2}h3v3h-3z" fill-rule="evenodd"/>')
for y in range(n):
    for x in range(n):
        if dark[y, x] and not any(cy <= y < cy + 7 and cx <= x < cx + 7 for cy, cx in corners):
            parts.append(f'<circle cx="{x + .5}" cy="{y + .5}" r=".5"/>')
(ROOT / "site/qr.svg").write_text(
    f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-4 -4 {n + 8} {n + 8}"><path fill="#F7F9FF" d="M-4-4h{n + 8}v{n + 8}h-{n + 8}z"/>'
    f'<g fill="#0E1D63">{"".join(parts)}</g></svg>\n', newline="\n")
print("QR code", n, "x", n)
