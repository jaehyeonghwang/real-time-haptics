"""Textures of the zombie game that are not taken from a pack.

  python Tools/zombie_game/make_textures.py [project root]

* zg_palette.png  Kenney's Graveyard Kit colour map (CC0) with the unused first row filled with the game's own colours
  (skin of the small and big zombies, glove, night stone ...). One material is enough for everything.
* zg_moon.png     the sleeping moon of the sky.
"""
import os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

root = sys.argv[1] if len(sys.argv) > 1 else '.'
base = os.path.join(root, 'Assets', 'ZombieGame')
out = os.path.join(base, 'Art')
os.makedirs(out, exist_ok=True)

# ---- palette ----------------------------------------------------------------------------------------------------
src = Image.open(os.path.join(base, 'ThirdParty', 'Kenney', 'GraveyardKit', 'colormap.png')).convert('RGB')
a = np.asarray(src).astype(np.float32).copy()
H, W = a.shape[:2]
ROW0 = [  # top colour, bottom colour of cells 0..15 of the first row
    ('b6f5a0', '4fb06a'),  # 0 small zombie: skin
    ('c9a6f7', '7f58c8'),  # 1 big zombie: skin
    ('93e8e2', '3f93ab'),  # 2 aqua skin
    ('6fd3c4', '2f8a90'),  # 3 teal cloth
    ('ffd9e8', 'e58fb4'),  # 4 candy pink
    ('5b62a6', '343a72'),  # 5 night stone
    ('fff8e8', 'e9cfa4'),  # 6 glove
    ('ffe98a', 'f0a93a'),  # 7 gold
    ('8ad67c', '4c9a62'),  # 8 grass
    ('8a6bd0', '54408f'),  # 9 violet cloth
    ('f4f6ff', 'b9c2ea'),  # 10 cloud
    ('7a5a4a', '4d3a3a'),  # 11 soil
    ('ff8f7a', 'd2475c'),  # 12 coral
    ('a7d8ff', '5b8fd6'),  # 13 sky blue cloth
    ('3b3f63', '23264a'),  # 14 ink
    ('ffffff', 'ffffff'),  # 15 plain white (vertex colours, tints)
]
hexrgb = lambda h: np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)], np.float32)
ch, cw = H // 4, W // 16
t = (np.arange(ch, dtype=np.float32) / (ch - 1))[:, None]
for c, (top, bottom) in enumerate(ROW0):
    a[0:ch, c * cw:(c + 1) * cw] = (hexrgb(top) * (1 - t) + hexrgb(bottom) * t)[:, None, :]
Image.fromarray(a.round().clip(0, 255).astype(np.uint8)).save(os.path.join(out, 'zg_palette.png'))

# ---- moon -------------------------------------------------------------------------------------------------------
S = 1024
im = Image.new('RGBA', (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
c, r = S / 2, S * 0.47
yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
rr = np.hypot(xx - c, yy - c) / r
light = np.clip(1.06 - 0.34 * np.hypot(xx - c * 0.72, yy - c * 0.66) / r, 0, 1)
col = hexrgb('fff3c4')[None, None] * light[..., None] + hexrgb('e8b98a')[None, None] * (1 - light[..., None])
alpha = np.clip((1 - rr) * r / 2.0, 0, 1)
im = Image.fromarray(np.dstack([col.clip(0, 255), alpha * 255]).astype(np.uint8), 'RGBA')
lay = Image.new('RGBA', (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(lay)
for x, y, q, k in [(.30, .24, .085, 70), (.70, .20, .05, 60), (.80, .36, .035, 60), (.17, .47, .05, 60), (.24, .74, .07, 60), (.62, .83, .055, 60), (.47, .12, .03, 60)]:
    d.ellipse([S * (x - q), S * (y - q), S * (x + q), S * (y + q)], fill=(222, 170, 120, k))
    d.ellipse([S * (x - q * .8) + 6, S * (y - q * .8) + 8, S * (x + q * .86) + 6, S * (y + q * .86) + 8], fill=(236, 190, 140, k))
ink = (120, 78, 70, 255)
for ex in (.345, .655):  # closed eyes with lashes
    d.arc([S * (ex - .085), S * .41, S * (ex + .085), S * .54], 15, 165, fill=ink, width=16)
    for k, (dx, dy) in enumerate([(-.075, .045), (-.028, .066), (.028, .066), (.075, .045)]):
        d.line([S * (ex + dx * .98), S * (.475 + dy * .95), S * (ex + dx * 1.32), S * (.475 + dy * 1.42)], fill=ink, width=10)
d.arc([S * .43, S * .565, S * .57, S * .665], 20, 160, fill=ink, width=15)  # smile
for ex in (.25, .75):  # cheeks
    d.ellipse([S * (ex - .062), S * .575, S * (ex + .062), S * .655], fill=(255, 140, 130, 120))
lay = lay.filter(ImageFilter.GaussianBlur(1.2))
im = Image.alpha_composite(im, Image.composite(lay, Image.new('RGBA', (S, S), (0, 0, 0, 0)), im.getchannel('A')))
im = im.resize((512, 512), Image.LANCZOS)
im.save(os.path.join(out, 'zg_moon.png'))
print('textures written to', out)
