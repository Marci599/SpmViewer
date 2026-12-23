"""Super Paper Mario map -> editable Adobe Illustrator file.

    python spm2ai.py mi2_02 [--game "<...>/DATA/files"] [--out "<folder>"] [--config config/mi2_02.json]

Steps (each one is a plain script in this folder):
  1. unpack  map/<map>.bin (LZ10 + U8)         -> <out>/<map>_ai/_work/map
  2. vis.py       which mapping groups can be seen at all
  3. surfaces.py  surfaces (edge-connected triangles of one texture), texture blocks + tile grid, shading images
  4. update_textures.py  padded tile copies / alpha copies / crops, with the right ppi
  5. svg.py       writes <out>/<name>.svg: layers, linked tiles, exact outlines, clips, opacity masks, multiply
  6. open <out>/<map>_ai/open_svg.jsx in Illustrator (File > Scripts > Other Script...): it opens the SVG,
     turns the top groups into layers, restores the names and saves <name>.ai (images stay linked).
Needs Python 3 with numpy, opencv-python and Pillow.
"""
import os, sys, json, time, argparse, subprocess, struct
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import lz, u8, tpl
ap = argparse.ArgumentParser()
ap.add_argument('map')
ap.add_argument('--game', default=r'C:\Program Files\_Nintendo\Wii\modding\extract\DATA\files')
ap.add_argument('--out', default=os.path.join(os.path.dirname(os.path.dirname(HERE)), 'Temp'))
ap.add_argument('--config')
ap.add_argument('--name')
a = ap.parse_args()
cfg = a.config
if not cfg:   # config/<map>.json, else config/<area>.json (e.g. mi2_03 -> mi2.json), else config/default.json
    for c in (a.map, a.map.split('_')[0], 'default'):
        if os.path.exists(os.path.join(HERE, 'config', c + '.json')): cfg = os.path.join(HERE, 'config', c + '.json'); break
    else:
        cfg = os.path.join(HERE, 'config', 'default.json'); json.dump({}, open(cfg, 'w'))
print('config:', os.path.basename(cfg))
name = a.name or a.map + '_stage_gen'
OUT = os.path.join(a.out, a.map + '_ai'); WORK = os.path.join(OUT, '_work'); MAPDIR = os.path.join(WORK, 'map')
for d in (OUT, WORK, MAPDIR, os.path.join(OUT, 'textures')): os.makedirs(d, exist_ok=True)
t0 = time.time()
def step(s): print(f'[{time.time()-t0:6.1f}s] {s}', flush=True)

step('unpack ' + a.map)
d = open(os.path.join(a.game, 'map', a.map + '.bin'), 'rb').read()
if d[0] == 0x10: d = lz.lz10(d)
files = u8.u8(d)
for k, v in files.items():
    if '/map/' in k: open(os.path.join(MAPDIR, os.path.basename(k)), 'wb').write(v)
# backdrop textures (dvd/bg/<map>_NN.tpl) -> textures/<map>_NN.png
from PIL import Image
orig = {}
for k, v in files.items():
    if '/bg/' in k and k.endswith('.tpl'):
        n = os.path.basename(k)[:-4]
        for i in range(tpl.count(v)):
            im = tpl.decode(v, i); nn = n if i == 0 else f'{n}_{i}'
            p = os.path.join(OUT, 'textures', nn + '.png')
            if not os.path.exists(p): Image.fromarray(im, 'RGBA').save(p, dpi=(72, 72))
            orig[nn] = [int(im.shape[1]), int(im.shape[0])]
env = dict(os.environ, SPM_TOOL=HERE, SPM_MAPDIR=MAPDIR, SPM_OUT=OUT, SPM_WORK=WORK, SPM_CONFIG=cfg, SPM_NAME=name, SPM_MAP=a.map)
def run(script):
    step(script)
    r = subprocess.run([sys.executable, os.path.join(HERE, script)], env=env, cwd=HERE)
    if r.returncode: sys.exit(f'{script} failed')
run('vis.py')
run('surfaces.py')
# texture sizes (needed to keep the layout size when a texture is replaced by a bigger one)
op = os.path.join(OUT, 'textures_orig.json')
o = json.load(open(op)) if os.path.exists(op) else {}
for f in os.listdir(os.path.join(OUT, 'textures')):
    if f.endswith('.png') and f[:-4] not in o:
        w, h = Image.open(os.path.join(OUT, 'textures', f)).size; o[f[:-4]] = [w, h]
o.update({k: v for k, v in orig.items() if k not in o})
json.dump(o, open(op, 'w'), indent=1)
import shutil
shutil.copy(os.path.join(HERE, 'update_textures.py'), OUT)
step('update_textures.py')
subprocess.run([sys.executable, os.path.join(OUT, 'update_textures.py')], check=True)
run('svg.py')
subprocess.run([sys.executable, os.path.join(OUT, 'update_textures.py')], check=True)   # edge-tile copies svg.py asked for
js = open(os.path.join(HERE, 'open_svg_tpl.jsx'), encoding='utf-8').read().replace('%NAME%', name)
open(os.path.join(OUT, 'open_svg.jsx'), 'w', encoding='utf-8').write(js)
step(f'done: {os.path.join(a.out, name)}.svg  ->  run {os.path.join(OUT, "open_svg.jsx")} in Illustrator')
