#!/usr/bin/env python3
"""Met à jour les règles de mot de passe et les pages « changer le mot de passe » des sites (0.4.0).

Source : https://github.com/apple/password-manager-resources (licence MIT, voir LICENSE-apple-password-manager-resources.md).
Les fichiers sont intégrés à Asukey.Core (la liste des pages aussi à CoffreKit, pour le Mac) : asukey ne les télécharge jamais lui-même.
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

# Même liste pour le Mac et l'iPhone (CoffreKit, 0.4.1) : recopiée dans une source Swift, sans fichier de ressources
# (asukey.app est assemblé à la main par scripts/build-app.sh, sans paquet de ressources SwiftPM).
mac = os.path.join(ROOT, 'macos/Sources/CoffreKit/ChangePasswordURLs.swift')
with open(os.path.join(ROOT, FILES['quirks/change-password-URLs.json']), encoding='utf-8') as f:
    compact = json.dumps(json.load(f), ensure_ascii=False, separators=(',', ':'), sort_keys=True)
if '"#' in compact:
    raise SystemExit('change-password-URLs.json : séquence "# inattendue')
with open(mac, 'w', encoding='utf-8') as f:
    f.write('// Fichier produit par tools/apple/update.py : ne pas modifier à la main.\n')
    f.write('// Source : apple/password-manager-resources, quirks/change-password-URLs.json (licence MIT).\n')
    f.write('enum ChangePasswordURLs {\n    static let json = #"' + compact + '"#\n}\n')
print(f'{mac} : écrit')
