#!/bin/bash
# Aligne CFBundleShortVersionString / CFBundleVersion de macos/Resources/Info.plist
# sur Directory.Build.props (version produit Windows / site). À lancer le jour de sortie Mac.
#
#   macos/scripts/sync-version.sh           # applique
#   macos/scripts/sync-version.sh --check   # échoue si désaligné (CI / pré-flight)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
PLIST="$ROOT/macos/Resources/Info.plist"
AUTOFILL="$ROOT/macos/Resources/AutoFill-Info.plist"
PROPS="$ROOT/Directory.Build.props"

VERSION=$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$PROPS" | head -1)
if [ -z "$VERSION" ]; then
  echo "Version introuvable dans Directory.Build.props" >&2
  exit 1
fi

CURRENT=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$PLIST" 2>/dev/null || true)
# Les quatre numéros doivent suivre : tools/release.ps1 refuse un dmg sinon.
ALIGNED=1
for f in "$PLIST" "$AUTOFILL"; do
  for key in CFBundleShortVersionString CFBundleVersion; do
    value=$(/usr/libexec/PlistBuddy -c "Print :$key" "$f" 2>/dev/null || true)
    if [ "$value" != "$VERSION" ]; then
      ALIGNED=0
      echo "$(basename "$f") : $key = ${value:-?}" >&2
    fi
  done
done
if [ "${1:-}" = "--check" ]; then
  if [ "$ALIGNED" != "1" ]; then
    echo "Directory.Build.props = $VERSION" >&2
    echo "Lance macos/scripts/sync-version.sh avant la sortie Mac." >&2
    exit 1
  fi
  echo "Versions alignées : $VERSION"
  exit 0
fi

if [ "$ALIGNED" = "1" ]; then
  echo "Déjà aligné : $VERSION"
  exit 0
fi

# macOS veut la même version pour l'app et son extension.
for f in "$PLIST" "$AUTOFILL"; do
  /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$f"
  /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $VERSION" "$f"
done
echo "Info.plist : $CURRENT → $VERSION"
echo "Ensuite : écris la section de macos/NOTES-VERSION-MAC.md, puis build-app.sh --publication."
