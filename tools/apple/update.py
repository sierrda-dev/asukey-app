#!/usr/bin/env python3
"""Met à jour les règles de mot de passe et les pages « changer le mot de passe » des sites (0.4.0).

Source : https://github.com/apple/password-manager-resources (licence MIT, voir LICENSE-apple-password-manager-resources.md).
Les fichiers sont intégrés à Asukey.Core : asukey ne les télécharge jamais lui-même.
"""
import json, os, urllib.request

ROOT = os.path.join(os.path.dirname(__file__), '..', '..')
BASE = 'https://raw.githubusercontent.com/apple/password-manager-resources/main/'
FILES = {
    'quirks/password-rules.json': 'src/Asukey.Core/Security/password-rules.json',
    'quirks/change-password-URLs.json': 'src/Asukey.Core/Tools/change-password-urls.json',
    'LICENSE.md': 'tools/apple/LICENSE-apple-password-manager-resources.md',
}
for src, dst in FILES.items():
    data = urllib.request.urlopen(BASE + src, timeout=30).read()
    if src.endswith('.json'):
        n = len(json.loads(data))
        if n < 100:
            raise SystemExit(f'{src} : seulement {n} entrées, fichier refusé')
        print(f'{src} : {n} sites')
    with open(os.path.join(ROOT, dst), 'wb') as f:
        f.write(data)
