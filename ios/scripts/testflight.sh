#!/bin/bash
# Archive l'app avec son remplissage, puis l'envoie à TestFlight. Lancé par le workflow « TestFlight ».
#
#   BUILD=12 scripts/testflight.sh             archive seulement, et vérifie son contenu
#   BUILD=12 TEAM_ID=… API_KEY_ID=… API_ISSUER=… API_KEY_PATH=… scripts/testflight.sh envoi
#
# L'archive est signée « ad hoc », sans certificat : elle garde ainsi ses droits (groupe d'apps, remplissage). L'export la
# signe ensuite pour l'App Store avec le certificat qu'Apple garde dans le nuage : la clé API doit avoir le rôle Admin.
set -euo pipefail
cd "$(dirname "$0")/.."

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
ARCHIVE="$WORK/asukey.xcarchive"

xcodebuild -project asukey.xcodeproj -scheme 'asukey + remplissage' -configuration Release -destination 'generic/platform=iOS' \
  -archivePath "$ARCHIVE" CURRENT_PROJECT_VERSION="${BUILD:?numéro de construction}" DEVELOPMENT_TEAM="${TEAM_ID:-}" \
  CODE_SIGN_STYLE=Manual CODE_SIGN_IDENTITY=- AD_HOC_CODE_SIGNING_ALLOWED=YES CODE_SIGNING_REQUIRED=NO PROVISIONING_PROFILE_SPECIFIER= \
  -quiet archive

APP=$(find "$ARCHIVE/Products/Applications" -maxdepth 1 -name '*.app')
EXT=$(find "$APP/PlugIns" -maxdepth 1 -name '*.appex')
for bundle in "$APP" "$EXT"; do
  echo "$(basename "$bundle") : $(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' -c 'Print CFBundleVersion' "$bundle/Info.plist" | xargs)"
  RIGHTS=$(codesign -d --entitlements - --xml "$bundle" 2>/dev/null)
  # Apple refuse l'envoi si l'app n'a pas, comme son extension, le droit de remplir les mots de passe.
  for right in group.dev.sierrda.asukey autofill-credential-provider; do
    [[ "$RIGHTS" == *"$right"* ]] || { echo "::error::Droit $right absent : $bundle"; exit 1; }
  done
  [ -f "$bundle/PrivacyInfo.xcprivacy" ] || { echo "::error::Déclaration de confidentialité absente : $bundle"; exit 1; }
done
[ "${1:-}" = envoi ] || exit 0

cat > "$WORK/export.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyLists-1.0.dtd">
<plist version="1.0">
<dict>
	<key>method</key><string>app-store-connect</string>
	<key>destination</key><string>upload</string>
	<key>signingStyle</key><string>automatic</string>
	<key>teamID</key><string>${TEAM_ID:?}</string>
	<key>manageAppVersionAndBuildNumber</key><false/>
</dict>
</plist>
PLIST
xcodebuild -exportArchive -archivePath "$ARCHIVE" -exportOptionsPlist "$WORK/export.plist" -exportPath "$WORK/export" \
  -allowProvisioningUpdates -authenticationKeyPath "${API_KEY_PATH:?}" -authenticationKeyID "${API_KEY_ID:?}" -authenticationKeyIssuerID "${API_ISSUER:?}"
echo "Envoyé à TestFlight : version visible dans App Store Connect après le traitement par Apple."
