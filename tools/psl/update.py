#!/usr/bin/env python3
"""Met à jour la liste des suffixes publics (publicsuffix.org, MPL 2.0) dans asukey.

    python tools/psl/update.py              # télécharge la dernière liste
    python tools/psl/update.py liste.dat    # ou utilise un fichier déjà téléchargé

Écrit :
  src/Asukey.Core/Bridge/public_suffix_list.dat   (intégrée à l'application, lue par PublicSuffixList.cs)
  extension/psl.js                                (même liste pour l'extension, en ASCII/punycode)
À lancer de temps en temps (avant une version), puis compiler et lancer les tests.
"""
import json
import os
import sys
import urllib.request

URL = "https://raw.githubusercontent.com/publicsuffix/list/main/public_suffix_list.dat"
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))


def to_ascii(rule: str) -> str:
    labels = []
    for label in rule.lower().split("."):
        if label == "*" or label.isascii():
            labels.append(label)
        else:
            labels.append("xn--" + label.encode("punycode").decode("ascii"))
    return ".".join(labels)


def main() -> None:
    if len(sys.argv) > 1:
        with open(sys.argv[1], encoding="utf-8") as f:
            text = f.read()
    else:
        with urllib.request.urlopen(URL, timeout=60) as r:
            text = r.read().decode("utf-8")
    if "===BEGIN ICANN DOMAINS===" not in text or "===BEGIN PRIVATE DOMAINS===" not in text:
        raise SystemExit("Ce fichier n'est pas la liste des suffixes publics.")

    exact, wildcard, exception = [], [], []
    for raw in text.splitlines():
        line = raw.strip().split()[0] if raw.strip() else ""
        if not line or line.startswith("//"):
            continue
        if line.startswith("!"):
            exception.append(to_ascii(line[1:]))
        elif line.startswith("*."):
            wildcard.append(to_ascii(line[2:]))
        else:
            exact.append(to_ascii(line))
    if len(exact) < 5000:
        raise SystemExit(f"Liste trop courte ({len(exact)} règles) : téléchargement incomplet ?")

    dat = os.path.join(ROOT, "src", "Asukey.Core", "Bridge", "public_suffix_list.dat")
    with open(dat, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)

    js = os.path.join(ROOT, "extension", "psl.js")
    with open(js, "w", encoding="utf-8", newline="\n") as f:
        f.write("// asukey — liste des suffixes publics (https://publicsuffix.org, MPL 2.0).\n")
        f.write("// Généré par tools/psl/update.py : ne pas modifier à la main.\n")
        f.write("// Même règle que l'application (PublicSuffixList.cs) : deux sites sont « le même » s'ils ont le même domaine\n")
        f.write("// enregistrable (exemple.co.uk, boutique.myshopify.com) ; un suffixe public seul ne correspond qu'à lui-même.\n")
        f.write("(function (g) {\n  'use strict';\n")
        f.write(f"  const EXACT = new Set({json.dumps(','.join(exact))}.split(','));\n")
        f.write(f"  const WILD = new Set({json.dumps(','.join(wildcard))}.split(','));\n")
        f.write(f"  const EXC = new Set({json.dumps(','.join(exception))}.split(','));\n")
        f.write(r"""  const isIp = h => /^\d{1,3}(\.\d{1,3}){3}$/.test(h) || h.includes(':');
  function suffixLength(labels) {
    let best = 1;
    for (let n = 1; n <= labels.length; n++) {
      const c = labels.slice(-n).join('.');
      if (EXC.has(c)) return n - 1;
      if (EXACT.has(c)) best = Math.max(best, n);
      if (n < labels.length && WILD.has(c)) best = Math.max(best, n + 1);
    }
    return best;
  }
  // Domaine enregistrable, ou null (suffixe public seul, IP, nom sans point). Hôte attendu en ASCII (URL.hostname).
  function registrable(host) {
    const h = String(host || '').toLowerCase().replace(/\.$/, '');
    if (!h || !h.includes('.') || isIp(h)) return null;
    const labels = h.split('.');
    if (labels.some(l => !l)) return null;
    const s = suffixLength(labels);
    return s >= labels.length ? null : labels.slice(-(s + 1)).join('.');
  }
  const site = host => { const h = String(host || '').toLowerCase().replace(/\.$/, '').replace(/^www\./, ''); return registrable(h) || h; };
  const sameSite = (a, b) => !!a && !!b && site(a) === site(b);
  g.AsukeyPSL = Object.freeze({ registrable, site, sameSite, size: EXACT.size + WILD.size + EXC.size });
})(typeof globalThis !== 'undefined' ? globalThis : self);
""")
    print(f"Liste des suffixes publics : {len(exact)} règles, {len(wildcard)} jokers, {len(exception)} exceptions")
    print(" ->", os.path.relpath(dat, ROOT))
    print(" ->", os.path.relpath(js, ROOT))


if __name__ == "__main__":
    main()
