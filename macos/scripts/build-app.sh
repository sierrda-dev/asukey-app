#!/bin/bash
# Construit asukey.app (Apple Silicon + Intel) puis asukey-<version>-mac.dmg dans macos/dist.
#
#   scripts/build-app.sh
#       signature « ad hoc » (sans compte Apple : Gatekeeper demandera « Ouvrir quand même »)
#
#   DEVELOPER_ID="Developer ID Application: Nom (TEAMID)" NOTARY_PROFILE=asukey scripts/build-app.sh
#       signature Developer ID + notarisation via profil keychain (local Mac)
#
#   DEVELOPER_ID="…" APPLE_API_KEY_ID=… APPLE_API_ISSUER=… APPLE_API_KEY_PATH=/chemin/AuthKey_….p8 \
#       scripts/build-app.sh
#       même chose avec une clé API App Store Connect (CI / GitHub Actions)
#
# Options d'environnement :
#   SKIP_TESTS=1     saute swift test (CI déjà testée ailleurs)
#   SKIP_NOTARY=1    signe Developer ID mais ne soumet pas à Apple
#   NOTARY_TIMEOUT   attente maximale d'Apple avec une clé API (2h par défaut)
#   NOTARY_PROFILE   nom du profil « xcrun notarytool store-credentials » (local)
#
# Voir docs/MAC-PUBLICATION.md pour le compte Apple, les secrets GitHub et le jour de sortie.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" Resources/Info.plist)
DIST=dist
APP="$DIST/asukey.app"
DMG="$DIST/asukey-$VERSION-mac.dmg"

if [ "${SKIP_TESTS:-}" = "1" ]; then
  echo "› Tests : sautés (SKIP_TESTS=1)"
elif [ -d Tests/CoffreKitTests ]; then
  echo "› Tests"
  swift test
else
  echo "› Tests : dossier Tests/CoffreKitTests absent, tests sautés"
fi

echo "› Compilation $VERSION (arm64 + x86_64)"
# Binaire universel : demande Xcode (gratuit, App Store). Avec les seuls outils en ligne de commande,
# on compile pour l'architecture de ce Mac.
if swift build -c release --arch arm64 --arch x86_64; then
  BIN=$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)/asukey
else
  echo "  (binaire universel impossible : compilation pour $(uname -m) seulement)"
  swift build -c release
  BIN=$(swift build -c release --show-bin-path)/asukey
fi

echo "› Assemblage d'asukey.app"
rm -rf "$DIST"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/asukey"
cp Resources/Info.plist "$APP/Contents/Info.plist"
if command -v iconutil >/dev/null; then
  iconutil -c icns Resources/AppIcon.iconset -o "$APP/Contents/Resources/AppIcon.icns"
else
  cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
fi
printf 'APPL????' > "$APP/Contents/PkgInfo"
scripts/app-intents.sh "$APP"

echo "› Signature"
if [ -n "${DEVELOPER_ID:-}" ]; then
  codesign --force --options runtime --timestamp --entitlements Resources/asukey.entitlements --sign "$DEVELOPER_ID" "$APP"
else
  echo "  (pas de DEVELOPER_ID : signature ad hoc)"
  codesign --force --sign - "$APP"
fi
codesign --verify --deep --strict "$APP"

echo "› Image disque"
STAGE=$(mktemp -d)
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
hdiutil create -volname "asukey $VERSION" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null
rm -rf "$STAGE"
[ -n "${DEVELOPER_ID:-}" ] && codesign --force --timestamp --sign "$DEVELOPER_ID" "$DMG"

notarize_dmg() {
  if [ -n "${NOTARY_PROFILE:-}" ]; then
    echo "› Notarisation (profil keychain « $NOTARY_PROFILE »)"
    xcrun notarytool submit "$DMG" --keychain-profile "$NOTARY_PROFILE" --wait
  elif [ -n "${APPLE_API_KEY_ID:-}" ] && [ -n "${APPLE_API_ISSUER:-}" ] && [ -n "${APPLE_API_KEY_PATH:-}" ]; then
    echo "› Notarisation (clé API App Store Connect)"
    if [ ! -f "$APPLE_API_KEY_PATH" ]; then
      echo "APPLE_API_KEY_PATH introuvable : $APPLE_API_KEY_PATH" >&2
      exit 1
    fi
    xcrun notarytool submit "$DMG" \
      --key "$APPLE_API_KEY_PATH" \
      --key-id "$APPLE_API_KEY_ID" \
      --issuer "$APPLE_API_ISSUER" \
      --wait --timeout "${NOTARY_TIMEOUT:-2h}"
  else
    echo "› Notarisation : DEVELOPER_ID présent, mais ni NOTARY_PROFILE ni APPLE_API_* — dmg signé seulement" >&2
    return 0
  fi
  xcrun stapler staple "$DMG"
  spctl -a -t open --context context:primary-signature -v "$DMG" || true
}

if [ -n "${DEVELOPER_ID:-}" ] && [ "${SKIP_NOTARY:-}" != "1" ]; then
  notarize_dmg
elif [ -n "${DEVELOPER_ID:-}" ]; then
  echo "› Notarisation sautée (SKIP_NOTARY=1)"
fi

shasum -a 256 "$DMG"
echo "✓ $DMG"
