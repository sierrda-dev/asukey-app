#!/bin/bash
# Construit asukey.app (Apple Silicon + Intel) puis un dmg dans macos/dist.
#
#   scripts/build-app.sh
#       essai : signature « ad hoc » (sans compte Apple : Gatekeeper demandera « Ouvrir quand même »)
#
#   DEVELOPER_ID="…" NOTARY_PROFILE=asukey PROFILE_APP=… PROFILE_AUTOFILL=… scripts/build-app.sh --publication
#       publication : asukey-<version>-mac.dmg, le seul nom que tools/release.ps1 accepte. Échoue s'il manque
#       Developer ID, un profil, la notarisation, l'architecture universelle, la bonne version ou l'accord de spctl.
#
# Sans --publication (ou PUBLICATION=1), le dmg s'appelle asukey-<version>-mac-essai.dmg et ne peut pas être publié.
#
#   DEVELOPER_ID="Developer ID Application: Nom (TEAMID)" NOTARY_PROFILE=asukey scripts/build-app.sh
#       signature Developer ID + notarisation via profil keychain (local Mac)
#
#   DEVELOPER_ID="…" APPLE_API_KEY_ID=… APPLE_API_ISSUER=… APPLE_API_KEY_PATH=/chemin/AuthKey_….p8 \
#       scripts/build-app.sh
#       même chose avec une clé API App Store Connect (CI / GitHub Actions)
#
# Remplissage dans Safari et les apps (docs/MAC-AUTOFILL.md), avec DEVELOPER_ID seulement :
#   PROFILE_APP=…/app.provisionprofile PROFILE_AUTOFILL=…/remplissage.provisionprofile
#   Sans ces deux profils, l'app est construite sans l'extension.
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

RELEASE="${PUBLICATION:-}"
case "${1:-}" in
  --publication) RELEASE=1 ;;
  "") ;;
  *) echo "Option inconnue : $1 (seule --publication existe)" >&2; exit 1 ;;
esac
refuse() { echo "Publication Mac refusée : $1" >&2; exit 1; }

VERSION=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" Resources/Info.plist)
DIST=dist
APP="$DIST/asukey.app"
FINAL="$DIST/asukey-$VERSION-mac.dmg"
DMG="$DIST/asukey-$VERSION-mac-essai.dmg"
if [ "$RELEASE" = "1" ]; then
  # Le nom publiable n'est donné qu'après la notarisation et spctl.
  DMG="$DIST/asukey-$VERSION-mac-attente.dmg"
  [ -n "${DEVELOPER_ID:-}" ] || refuse "DEVELOPER_ID manque."
  [ -n "${PROFILE_APP:-}" ] && [ -f "$PROFILE_APP" ] || refuse "PROFILE_APP manque ou est introuvable."
  [ -n "${PROFILE_AUTOFILL:-}" ] && [ -f "$PROFILE_AUTOFILL" ] || refuse "PROFILE_AUTOFILL manque ou est introuvable."
  [ "${SKIP_NOTARY:-}" != "1" ] || refuse "SKIP_NOTARY=1 est incompatible avec --publication."
  if [ -z "${NOTARY_PROFILE:-}" ]; then
    [ -n "${APPLE_API_KEY_ID:-}" ] && [ -n "${APPLE_API_ISSUER:-}" ] && [ -f "${APPLE_API_KEY_PATH:-}" ] \
      || refuse "notarisation impossible : ni NOTARY_PROFILE ni APPLE_API_KEY_ID, APPLE_API_ISSUER et APPLE_API_KEY_PATH."
  fi
  PRODUCT=$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' ../Directory.Build.props | head -1)
  [ -n "$PRODUCT" ] || refuse "version introuvable dans Directory.Build.props."
  for f in Resources/Info.plist Resources/AutoFill-Info.plist; do
    for key in CFBundleShortVersionString CFBundleVersion; do
      value=$(/usr/libexec/PlistBuddy -c "Print :$key" "$f" 2>/dev/null || true)
      [ "$value" = "$PRODUCT" ] || refuse "$f : $key vaut « $value », Directory.Build.props vaut $PRODUCT."
    done
  done
fi

if [ "${SKIP_TESTS:-}" = "1" ]; then
  echo "› Tests : sautés (SKIP_TESTS=1)"
elif [ -d Tests/CoffreKitTests ]; then
  echo "› Tests"
  swift test
elif [ "$RELEASE" = "1" ]; then
  refuse "dossier Tests/CoffreKitTests absent."
else
  echo "› Tests : dossier Tests/CoffreKitTests absent, tests sautés"
fi

echo "› Compilation $VERSION (arm64 + x86_64)"
# Binaire universel : demande Xcode (gratuit, App Store). Avec les seuls outils en ligne de commande,
# on compile pour l'architecture de ce Mac.
if swift build -c release --arch arm64 --arch x86_64; then
  BINDIR=$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)
elif [ "$RELEASE" = "1" ]; then
  refuse "binaire universel (arm64 + x86_64) impossible. Installe Xcode."
else
  echo "  (binaire universel impossible : compilation pour $(uname -m) seulement)"
  swift build -c release
  BINDIR=$(swift build -c release --show-bin-path)
fi

echo "› Assemblage d'asukey.app"
rm -rf "$DIST"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BINDIR/asukey" "$APP/Contents/MacOS/asukey"
cp Resources/Info.plist "$APP/Contents/Info.plist"
if command -v iconutil >/dev/null; then
  iconutil -c icns Resources/AppIcon.iconset -o "$APP/Contents/Resources/AppIcon.icns"
else
  cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
fi
printf 'APPL????' > "$APP/Contents/PkgInfo"
# Français : textes du code et d'Info.plist. Les dossiers .lproj déclarent aussi les langues à macOS (menus, autorisations).
mkdir -p "$APP/Contents/Resources/fr.lproj"
for lang in en es; do cp -R "Resources/$lang.lproj" "$APP/Contents/Resources/"; done
python3 ../tools/l10n/check-mac.py
scripts/app-intents.sh "$APP"

# Le profil doit être celui d'une distribution Developer ID, pour le bon identifiant, avec le droit de remplissage :
# sinon macOS refuserait de lancer l'app, sans dire pourquoi.
check_profile() {
  local file="$1" id="$2" plist="$WORK/profil.plist"
  security cms -D -i "$file" > "$plist" 2>/dev/null || { echo "Profil illisible : $file" >&2; exit 1; }
  local app; app=$(/usr/libexec/PlistBuddy -c "Print :Entitlements:com.apple.application-identifier" "$plist" 2>/dev/null || true)
  [ "$app" = "$TEAM.$id" ] || { echo "Profil pour « ${app:-?} », attendu « $TEAM.$id »." >&2; exit 1; }
  [ "$(/usr/libexec/PlistBuddy -c "Print :Entitlements:com.apple.developer.authentication-services.autofill-credential-provider" "$plist" 2>/dev/null)" = "true" ] \
    || { echo "Profil de $id sans « AutoFill Credential Provider » : coche-le dans l'identifiant, puis recrée le profil." >&2; exit 1; }
  [ "$(/usr/libexec/PlistBuddy -c "Print :ProvisionsAllDevices" "$plist" 2>/dev/null)" = "true" ] \
    || { echo "Profil de $id : choisis le type « Developer ID » (Distribution)." >&2; exit 1; }
}

echo "› Signature"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
if [ -n "${DEVELOPER_ID:-}" ] && [ -n "${PROFILE_APP:-}" ] && [ -n "${PROFILE_AUTOFILL:-}" ]; then
  TEAM=$(printf '%s' "$DEVELOPER_ID" | sed -n 's/.*(\([A-Z0-9]\{10\}\))$/\1/p')
  [ -n "$TEAM" ] || { echo "Équipe introuvable à la fin de DEVELOPER_ID (« … (ABCDE12345) »)." >&2; exit 1; }
  check_profile "$PROFILE_APP" dev.sierrda.asukey
  check_profile "$PROFILE_AUTOFILL" dev.sierrda.asukey.autofill

  echo "› Extension de remplissage"
  EXT="$APP/Contents/PlugIns/asukey-autofill.appex"
  mkdir -p "$EXT/Contents/MacOS" "$EXT/Contents/Resources"
  cp "$BINDIR/asukey-autofill" "$EXT/Contents/MacOS/asukey-autofill"
  cp Resources/AutoFill-Info.plist "$EXT/Contents/Info.plist"
  cp "$APP/Contents/Resources/AppIcon.icns" "$EXT/Contents/Resources/AppIcon.icns"
  cp "$PROFILE_AUTOFILL" "$EXT/Contents/embedded.provisionprofile"
  cp "$PROFILE_APP" "$APP/Contents/embedded.provisionprofile"
  for plist in "$APP/Contents/Info.plist" "$EXT/Contents/Info.plist"; do
    /usr/libexec/PlistBuddy -c "Add :AsukeyAutoFillGroup string $TEAM.dev.sierrda.asukey.partage" "$plist"
  done
  for f in AutoFill asukey-autofill; do
    sed "s/__TEAM__/$TEAM/g" "Resources/$f.entitlements" > "$WORK/$f.entitlements"
  done
  # De l'intérieur vers l'extérieur : la signature de l'app couvre celle de l'extension.
  codesign --force --options runtime --timestamp --entitlements "$WORK/AutoFill.entitlements" --sign "$DEVELOPER_ID" "$EXT"
  codesign --force --options runtime --timestamp --entitlements "$WORK/asukey-autofill.entitlements" --sign "$DEVELOPER_ID" "$APP"
elif [ -n "${DEVELOPER_ID:-}" ]; then
  echo "  (pas de profils : app signée, sans remplissage dans Safari)"
  codesign --force --options runtime --timestamp --entitlements Resources/asukey.entitlements --sign "$DEVELOPER_ID" "$APP"
else
  echo "  (pas de DEVELOPER_ID : signature ad hoc)"
  codesign --force --sign - "$APP"
fi
codesign --verify --deep --strict "$APP"
if [ "$RELEASE" = "1" ]; then scripts/check-publication.sh app "$APP" "$VERSION"; fi

echo "› Image disque"
STAGE=$(mktemp -d)
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
hdiutil create -volname "asukey $VERSION" -srcfolder "$STAGE" -ov -format UDZO "$DMG" >/dev/null
rm -rf "$STAGE"
if [ -n "${DEVELOPER_ID:-}" ]; then
  # tools/release.ps1 relit cet identifiant : seul le mode publication porte « asukey-<version>-mac-publication ».
  ID="asukey-$VERSION-mac-essai"
  if [ "$RELEASE" = "1" ]; then ID="asukey-$VERSION-mac-publication"; fi
  codesign --force --timestamp --identifier "$ID" --sign "$DEVELOPER_ID" "$DMG"
fi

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
  if [ "$RELEASE" = "1" ]; then
    scripts/check-publication.sh notary "$DMG" "$VERSION"
  else
    spctl -a -t open --context context:primary-signature -v "$DMG" || echo "  (spctl refuse ce dmg d'essai)" >&2
  fi
}

if [ -n "${DEVELOPER_ID:-}" ] && [ "${SKIP_NOTARY:-}" != "1" ]; then
  notarize_dmg
elif [ -n "${DEVELOPER_ID:-}" ]; then
  echo "› Notarisation sautée (SKIP_NOTARY=1)"
fi

if [ "$RELEASE" = "1" ]; then
  mv "$DMG" "$FINAL"
  DMG="$FINAL"
else
  echo "› dmg d'essai : il ne peut pas être publié. Pour une sortie : scripts/build-app.sh --publication"
fi
shasum -a 256 "$DMG"
echo "✓ $DMG"
