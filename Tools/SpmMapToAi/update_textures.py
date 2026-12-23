"""Rebuild everything the Illustrator files link to from the raw textures in textures/.

Put a higher resolution version of a texture into textures/ (same file name, any whole-number scale,
e.g. 4x), run this script, then in Illustrator choose "Update" when it asks about modified links
(or Window > Links > Update Link). Every derived image is written with a matching ppi, so its size
in the layout stays exactly the same; only the detail increases.

  textures/_pad/<tex>.png    the texture's colour (opaque) with a 2-texel wrap-around border. The tiles
                             link these; the border makes neighbouring tiles overlap with identical
                             pixels, so they join without a seam
  textures/_alpha/<tex>.png  the texture's transparency as grey (white = opaque), same border; used by the
                             opacity masks of see-through surfaces (only for textures that have alpha)
  textures/_pad/<tex>~<n>.png  the same with the tile's own edge repeated on the sides where no other tile continues it
  sheets/<crop>.png        small crops used where a texture is squashed to a line
Only files whose pixels actually change are rewritten.
"""
import json, os, io, numpy as np
from PIL import Image
HERE = os.path.dirname(os.path.abspath(__file__))
PAD = 2   # in original texels

def write_if_changed(path, arr, dpi):
    bio = io.BytesIO(); Image.fromarray(arr, 'RGBA').save(bio, 'PNG', dpi=dpi); data = bio.getvalue()
    if os.path.exists(path):
        try:
            old = Image.open(path); same = old.info.get('dpi', (72, 72)); old = np.asarray(old.convert('RGBA'))
            if old.shape == arr.shape and (old == arr).all() and abs(same[0] - dpi[0]) < 0.01 and abs(same[1] - dpi[1]) < 0.01:
                return False
        except Exception:
            pass
    open(path, 'wb').write(data); return True

orig = json.load(open(os.path.join(HERE, 'textures_orig.json')))
cache, scale = {}, {}
def tex(name):
    if name not in cache:
        p = os.path.join(HERE, 'textures', name + '.png'); im = Image.open(p)
        w, h = im.size; w0, h0 = orig.get(name, (w, h)); scale[name] = (w / w0, h / h0)
        want = (72 * w / w0, 72 * h / h0); have = im.info.get('dpi', (72, 72))
        if abs(have[0] - want[0]) > 0.01 or abs(have[1] - want[1]) > 0.01:
            im.load(); im.save(p, dpi=want)
        cache[name] = np.asarray(im.convert('RGBA'))
    return cache[name]

n_pad = n_crop = 0
for sub in ('_pad', '_alpha'): os.makedirs(os.path.join(HERE, 'textures', sub), exist_ok=True)
os.makedirs(os.path.join(HERE, 'sheets', '_alpha'), exist_ok=True)
for name in orig:
    t = tex(name); th, tw = t.shape[:2]; fx, fy = scale[name]
    px, py = int(round(PAD * fx)), int(round(PAD * fy))
    out = np.ascontiguousarray(t[np.arange(-py, th + py) % th][:, np.arange(-px, tw + px) % tw])
    col = out.copy(); col[..., 3] = 255
    n_pad += write_if_changed(os.path.join(HERE, 'textures', '_pad', name + '.png'), col, (72 * fx, 72 * fy))
    if t[..., 3].min() < 255:
        a = out[..., 3]; grey = np.dstack([a, a, a, np.full_like(a, 255)])
        n_pad += write_if_changed(os.path.join(HERE, 'textures', '_alpha', name + '.png'), grey, (72 * fx, 72 * fy))
# tiles on the edge of a texture placement use copies whose border repeats the tile's own edge on the sides with
# no neighbouring tile (<tex>~<n>.png; n: 1 left, 2 right, 4 top, 8 bottom), listed by svg.py in pad_variants.json
vp = os.path.join(HERE, 'pad_variants.json')
for name, masks in (json.load(open(vp)).items() if os.path.exists(vp) else []):
    t = tex(name); th, tw = t.shape[:2]; fx, fy = scale[name]
    px, py = int(round(PAD * fx)), int(round(PAD * fy))
    for m in masks:
        xs = np.arange(-px, tw + px); ys = np.arange(-py, th + py)
        xs = np.where(xs < 0, 0 if m & 1 else xs % tw, np.where(xs >= tw, tw - 1 if m & 2 else xs % tw, xs))
        ys = np.where(ys < 0, 0 if m & 4 else ys % th, np.where(ys >= th, th - 1 if m & 8 else ys % th, ys))
        out = np.ascontiguousarray(t[ys][:, xs]); col = out.copy(); col[..., 3] = 255
        n_pad += write_if_changed(os.path.join(HERE, 'textures', '_pad', f'{name}~{m}.png'), col, (72 * fx, 72 * fy))
        if t[..., 3].min() < 255:
            a = out[..., 3]
            n_pad += write_if_changed(os.path.join(HERE, 'textures', '_alpha', f'{name}~{m}.png'), np.dstack([a, a, a, np.full_like(a, 255)]), (72 * fx, 72 * fy))
crops = json.load(open(os.path.join(HERE, 'sheets.json')))
for cname, c in crops.items():
    t = tex(c['tex']); th, tw = t.shape[:2]
    fx, fy = tw / c['tw'], th / c['th']
    xs = np.arange(int(round(c['x'] * fx)), int(round((c['x'] + c['w']) * fx))) % tw
    ys = np.arange(int(round(c['y'] * fy)), int(round((c['y'] + c['h']) * fy))) % th
    crop = np.ascontiguousarray(t[ys][:, xs]); col = crop.copy(); col[..., 3] = 255
    n_crop += write_if_changed(os.path.join(HERE, 'sheets', cname + '.png'), col, (72 * fx, 72 * fy))
    if t[..., 3].min() < 255:
        a = crop[..., 3]
        n_crop += write_if_changed(os.path.join(HERE, 'sheets', '_alpha', cname + '.png'), np.dstack([a, a, a, np.full_like(a, 255)]), (72 * fx, 72 * fy))
print('updated', n_pad, 'padded textures and', n_crop, 'crops')
