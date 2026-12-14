#!/bin/bash
# Construit asukey.app (Apple Silicon + Intel) puis asukey-<version>-mac.dmg dans macos/dist.
#
#   scripts/build-app.sh                 signature « ad hoc » (sans compte Apple : Gatekeeper demandera
#                                        « Ouvrir quand même » au premier lancement)
#   DEVELOPER_ID="Developer ID Application: Nom (TEAMID)" NOTARY_PROFILE=coffre scripts/build-app.sh
#                                        signature Developer ID + notarisation Apple (dmg sans avertissement)
#
# Le profil de notarisation se crée une fois :  xcrun notarytool store-credentials coffre --apple-id … --team-id …
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" Resources/Info.plist)
DIST=dist
APP="$DIST/asukey.app"
DMG="$DIST/asukey-$VERSION-mac.dmg"

if [ -d Tests/CoffreKitTests ]; then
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

if [ -n "${DEVELOPER_ID:-}" ] && [ -n "${NOTARY_PROFILE:-}" ]; then
  echo "› Notarisation (quelques minutes)"
  xcrun notarytool submit "$DMG" --keychain-profile "$NOTARY_PROFILE" --wait
  xcrun stapler staple "$DMG"
  spctl -a -t open --context context:primary-signature -v "$DMG" || true
fi

shasum -a 256 "$DMG"
echo "✓ $DMG"
