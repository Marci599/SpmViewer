# SpmMapToAi – Super Paper Mario pálya → szerkeszthető Illustrator fájl

```
python spm2ai.py mi2_02
```
(alapból a `...\modding\extract\DATA\files` játékfájlokból olvas, és a `SpmViewer\Temp` mappába ír;
`--game`, `--out`, `--config`, `--name` kapcsolókkal átállítható.)

Kb. 15–30 mp, utána Illustratorban: **File > Scripts > Other Script… → `Temp\<pálya>_ai\open_svg.jsx`**
(kb. 2 perc). Ez megnyitja a generált SVG-t, rétegekké alakítja, visszaírja a neveket, és elmenti
`Temp\<pálya>_stage_gen.ai` néven. A képek linkelve maradnak.

Kell hozzá: Python 3 + `numpy`, `opencv-python`, `Pillow`.

## Beállítások pályánként (nem kötelező)
A program sorban keresi: `config\<pálya>.json` → `config\<terület>.json` (pl. `mi2_03` → `mi2.json`) → `config\default.json`.
- `layer_names`: játékbeli objektumnév → rétegnév (pl. `"curtain": "Függöny"`). Ami nincs benne, az a játékbeli nevén marad.
- `order`: a rétegek sorrendje hátulról előre. Ha nincs megadva, a program a mélység alapján rakja sorba, és a több
  síkban álló csoportokat (pl. hátsó fal + előtte egy erkély) „(hátul)” / „(elöl)” rétegekre bontja.
- `backdrop`: a játék hátterének mérete/helye. Ha nincs megadva, a pálya saját háttérképeit a mi2_02-n bevált méretben teszi be.

## Mi kerül a fájlba
- Rétegenként a pálya részei (a nevek a `config\<pálya>.json`-ból jönnek; config nélkül a játékbeli objektumnevek).
- Felületenként egy csoport: pontos körvonal (vágómaszk), alatta a textúra **rácsba rakott, linkelt csempékként**,
  felette az árnyékolás (vertex color) egy saját PNG-ben vagy sima színként, Multiply módban.
- Átlátszó textúráknál átlátszósági maszk (opacity mask) a textúra saját alfájából – ugyanúgy keverve, mint a játékban.
- A pálya saját háttere (bg) a legalsó rétegben, ha a config megadja a helyét.

## Textúra cseréje / felskálázása
1. Írd felül a képet a `Temp\<pálya>_ai\textures\` mappában (ugyanaz a név, bármilyen egész szorzós nagyítás).
2. Futtasd a `Temp\<pálya>_ai\update_textures.py`-t.
3. Illustratorban: Update links. A méret a layoutban nem változik, csak a részletesség.

## Fájlok
| fájl | feladat |
|---|---|
| `spm2ai.py` | a teljes folyamat |
| `lz.py`, `u8.py`, `tpl.py`, `mapdat.py`, `mapren.py` | játékfájlok olvasása (tömörítés, archívum, textúrák, map.dat) |
| `layers.py`, `elements.py` | objektumok → rétegek, háromszögek → leképezési csoportok |
| `vis.py` | mely csoportok látszanak egyáltalán |
| `prep.py`, `grow.py`, `surfaces.py` | felületek, textúrablokkok, csempe-rács, árnyékolás-képek |
| `update_textures.py` | csempe-másolatok (2 texeles körbefutó szegéllyel), alfa-másolatok, kivágások |
| `svg.py` | az SVG megírása |
| `open_svg_tpl.jsx` | az Illustrator-lépés sablonja |
