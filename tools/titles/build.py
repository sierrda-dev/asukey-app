"""
Refait src/Asukey.App/Assets/Fonts/asukey-titres.ttf (1.0.1) : Unbounded SemiBold (SIL OFL 1.1), ses lettres en capsule
vont avec les pilules d'asukey. Sert aux titres des pages et aux codes 2FA épinglés, jamais aux données de l'utilisateur.

    pip install fonttools brotli
    npm pack @fontsource/unbounded
    python tools/titles/build.py chemin/vers/unbounded-latin-600-normal.woff2
"""
import os, sys
from fontTools.ttLib import TTFont

font = TTFont(sys.argv[1])
font.flavor = None
for r in font["name"].names:
    if r.nameID in (1, 4, 16): r.string = "asukey titres"
    if r.nameID in (2, 17): r.string = "Regular"
    if r.nameID == 6: r.string = "asukey-titres"
font["OS/2"].usWeightClass = 600
out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "src", "Asukey.App", "Assets", "Fonts", "asukey-titres.ttf")
font.save(out)
cmap = font.getBestCmap()
print([c for c in "ÀÂÇÉÈÊËÎÏÔŒÙÛàâçéèêëîïôœùû’«»…?!\u00a0\u202f0123456789•" if ord(c) not in cmap], os.path.getsize(out))
