#!/usr/bin/env python3
"""Liste les textes T("…") de l'application Windows sans traduction anglaise ou espagnole (Strings.Data.cs, Strings.Es.cs)."""
import glob, os, re
root = os.path.join(os.path.dirname(__file__), '..', '..')
def table(name):
    data = open(os.path.join(root, 'src/Asukey.Core/L10n', name), encoding='utf-8').read()
    return set(re.findall(r'^\s*\["((?:[^"\\]|\\.)*)"\]', data, re.M))
known = table('Strings.Data.cs') & table('Strings.Es.cs')
missing = []
for f in glob.glob(os.path.join(root, 'src/Asukey.App/**/*.cs'), recursive=True):
    for k in re.findall(r'\bT\(\s*"((?:[^"\\]|\\.)*)"', open(f, encoding='utf-8').read()):
        if k not in known and k not in missing: missing.append(k)
print('\n'.join(f'["{k}"] = "",' for k in missing) or 'Toutes les chaînes sont traduites.')
