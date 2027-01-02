#!/usr/bin/env python3
"""Textes des apps Mac, iPhone et iPad (macos/Sources, ios) : chaque L("…") et N(…) doit avoir sa traduction anglaise et espagnole.

    python3 tools/l10n/check-mac.py            liste ce qui manque (code de sortie 1), et les phrases françaises sans L(…)
"""
import glob, json, os, re, sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'macos', 'Sources')
# Textes français voulus : mots reconnus dans une demande, licences, captures, page d'envoi, phrases lues par Xcode.
APART = {'Captures.swift', 'Intents.swift', 'SukiAsk.swift', 'ThirdPartyNotices.swift', 'ServiceCatalog+Data.swift', 'SecureSend.swift'}
KEPT = {'importé', 'catégorie:', 'categoría:', '…', 'numéro', 'clé privée', 'clé publique', 'nom du réseau', 'mot de passe du réseau sans fil', 'COFFRE1-…', 'C7-…', 'Aucune',
        'prénom', 'mot de passe', 'identifiant', 'catégorie', 'Mis de côté', '« {0} »'}


def strings(src):
    """(début, morceaux) de chaque chaîne Swift ; les morceaux impairs sont les interpolations."""
    def read(i, hashes, multi):
        end = ('"""' if multi else '"') + '#' * hashes; esc = '\\' + '#' * hashes
        parts, buf = [], ''
        while not src.startswith(end, i):
            if src.startswith(esc + '(', i):
                j = s = i + len(esc) + 1; depth = 1
                while depth:
                    if src[j] == '"':
                        m = src.startswith('"""', j); j, _ = read(j + (3 if m else 1), 0, m); continue
                    depth += {'(': 1, ')': -1}.get(src[j], 0); j += 1
                parts += [buf, (s, j - 1)]; buf = ''; i = j
            elif src.startswith(esc, i): buf += src[i:i + len(esc) + 1]; i += len(esc) + 1
            else: buf += src[i]; i += 1
        return i + len(end), parts + [buf]
    out = []
    def scan(i, stop):
        while i < stop:
            if src.startswith('//', i): i = src.find('\n', i); i = stop if i < 0 else i; continue
            if src.startswith('/*', i): i = src.find('*/', i) + 2; continue
            m = re.match(r'(#*)("""|")', src[i:i + 8])
            if not m: i += 1; continue
            start = i; i, parts = read(i + len(m[0]), len(m[1]), m[2] == '"""'); out.append((start, parts))
            for p in parts[1::2]: scan(*p)
    scan(0, len(src))
    return out


def key(parts): return ''.join(p if i % 2 == 0 else '{%d}' % (i // 2) for i, p in enumerate(parts))


def table(name):
    src = open(os.path.join(ROOT, 'CoffreKit', name), encoding='utf-8').read()
    def once(pairs):
        seen = {}
        for k, v in pairs:
            if k in seen: sys.exit(f'{name} : « {k} » est écrit deux fois.')
            seen[k] = v
        return seen
    return json.loads(src.split('#"""\n')[1].split('\n"""#')[0], object_pairs_hook=once)


def holes(s): return sorted(set(re.findall(r'\{\d\}', s)))


def main():
    en, es = table('L10n+En.swift'), table('L10n+Es.swift')
    used, bad = set(), 0
    for folder in ('CoffreKit', 'CoffreMac', 'CoffreAutoFill', '../../ios/Shared', '../../ios/asukey', '../../ios/AutoFill'):
        for path in sorted(glob.glob(os.path.join(ROOT, folder, '*.swift'))):
            name = os.path.basename(path)
            if name.startswith('L10n'): continue
            src = open(path, encoding='utf-8').read()
            # N(nombre, "un", "plusieurs") : les deux textes qui suivent sont des clés.
            plural, found = set(), strings(src)
            for m in re.finditer(r'\bN\(', src):
                plural.update([s for s, _ in found if s > m.start()][:2])
            for start, parts in found:
                raw = key(parts); line = src.count('\n', 0, start) + 1
                if start in plural or re.search(r'\bL\($', src[:start][-40:].rstrip()):
                    k = json.loads('"' + raw + '"'); used.add(k)
                    for code, t in (('anglais', en), ('espagnol', es)):
                        if k not in t: print(f'{name}:{line} sans {code} : {raw}'); bad += 1
                        elif not set(holes(t[k])) <= set(holes(k)): print(f'{name}:{line} {code}, {{n}} en trop : {raw}'); bad += 1
                elif name not in APART and raw not in KEPT and re.search(r"[éèêàùçœ…«]|[a-z]{2,} [a-z']{2,} [a-z]", raw) and '://' not in raw:
                    if re.search(r'[éèêàùçœ…«]| (de|le|la|les|un|une|ton|ta|tes|est|pour|dans|sur) ', raw): print(f'{name}:{line} sans L(…) : {raw[:90]}'); bad += 1
    print(f'{len(used)} textes, {len(set(en) - used)} traductions en réserve.' if not bad else f'{bad} à revoir.')
    return 1 if bad else 0


if __name__ == '__main__': sys.exit(main())
