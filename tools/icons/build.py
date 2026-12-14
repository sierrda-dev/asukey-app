"""
Refait src/Asukey.App/Assets/Fonts/asukey-icons.ttf (0.3.1) : icônes Lucide (lucide-static, licence ISC) placées sur les
codes de Segoe Fluent Icons utilisés par asukey (table dans map.py).

    pip install fonttools
    python tools/icons/build.py chemin/vers/lucide-static/font

Pour une nouvelle icône : ajoute « 0xE???: "nom-lucide" » dans map.py (noms sur https://lucide.dev/icons), puis relance.
Un code absent de map.py s'affiche avec Segoe Fluent Icons (repli de Theme.Icons).
"""
import json, os, sys
from fontTools.ttLib import TTFont
from fontTools import subset

here = os.path.dirname(os.path.abspath(__file__))
src = sys.argv[1]
exec(open(os.path.join(here, "map.py"), encoding="utf-8").read())
MAP.pop(0xE735, None)  # étoile pleine (favori) : Lucide n'a que des contours, on garde celle de Segoe
codes = json.load(open(os.path.join(src, "codepoints.json"), encoding="utf-8"))
font = TTFont(os.path.join(src, "lucide.ttf"))
for tag in ("GSUB", "GPOS", "GDEF"):  # ligatures inutiles ici (et illisibles par fontTools dans certaines versions)
    font.reader.tables.pop(tag, None)
cmap = font.getBestCmap()
glyphs = {seg: cmap[codes[name]] for seg, name in MAP.items()}
opts = subset.Options(); opts.glyph_names = True; opts.notdef_outline = True; opts.name_IDs = ["*"]; opts.layout_features = []
opts.drop_tables += ["GSUB", "GPOS", "GDEF"]
sub = subset.Subsetter(opts); sub.populate(glyphs=sorted(set(glyphs.values()))); sub.subset(font)
for t in font["cmap"].tables:
    t.cmap = dict(glyphs)
for r in font["name"].names:
    if r.nameID in (1, 4, 16): r.string = "asukey icons"
    if r.nameID == 6: r.string = "asukey-icons"
out = os.path.join(here, "..", "..", "src", "Asukey.App", "Assets", "Fonts", "asukey-icons.ttf")
font.save(out)
print(f"{len(glyphs)} icônes → {os.path.normpath(out)}")
