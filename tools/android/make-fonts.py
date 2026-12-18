#!/usr/bin/env python3
"""Fabrique les polices de l'app Android à partir de Google Sans Flex (SIL OFL 1.1).

La police variable complète pèse 3,9 Mo (5 axes, des dizaines d'écritures). L'app n'en garde que
quatre graisses fixes (400, 500, 600, 700), en largeur normale, pour l'alphabet latin et la ponctuation
courante : environ 4 × 60 Ko.

    pip install fonttools
    python3 tools/android/make-fonts.py <GoogleSansFlex[...].ttf> <GoogleSansCode[wght].ttf>

Sources : https://github.com/google/fonts/tree/main/ofl/googlesansflex et .../ofl/googlesanscode
Google Sans Code (chasse fixe, mots de passe et codes 2FA) : une seule graisse, 400.
"""
import sys
from pathlib import Path

from fontTools.subset import Options, Subsetter
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

OUT = Path(__file__).resolve().parents[2] / "android/Asukey.Android/Resources/font"
WEIGHTS = {400: "regular", 500: "medium", 600: "semibold", 700: "bold"}
# Latin de base, Latin-1, Latin étendu A et B, ponctuation générale, €, ™, flèches, signe moins, points.
UNICODES = [*range(0x20, 0x7F), *range(0xA0, 0x250), *range(0x2000, 0x2070), 0x20AC, 0x2122,
            *range(0x2190, 0x2200), 0x2212, 0x2022, 0x2026, 0x25CF]


def subset(font: TTFont) -> None:
    opts = Options()
    opts.layout_features = ["kern", "liga", "calt", "ccmp", "locl", "mark", "mkmk", "tnum", "case"]
    opts.name_IDs = ["*"]
    opts.notdef_outline = True
    sub = Subsetter(opts)
    sub.populate(unicodes=UNICODES)
    sub.subset(font)


def main(src: str, code: str) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    for weight, name in WEIGHTS.items():
        font = TTFont(src)
        # Taille optique 18 (texte courant), arrondi 0, pas d'italique, largeur 100 : la Google Sans d'Android.
        instantiateVariableFont(font, {"wght": weight, "opsz": 18, "wdth": 100, "ROND": 0, "slnt": 0},
                                inplace=True, updateFontNames=True)
        subset(font)
        path = OUT / f"google_sans_flex_{name}.ttf"
        font.save(path)
        print(path, path.stat().st_size // 1024, "Ko")
    font = TTFont(code)
    instantiateVariableFont(font, {"wght": 400}, inplace=True, updateFontNames=True)
    subset(font)
    path = OUT / "google_sans_code.ttf"
    font.save(path)
    print(path, path.stat().st_size // 1024, "Ko")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
