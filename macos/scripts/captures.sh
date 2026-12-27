#!/bin/bash
# Captures des écrans de l'app Mac, en clair et en sombre, avec le coffre d'exemple (données inventées).
#
#   scripts/captures.sh [dossier]     (par défaut : dist/captures)
#
# L'app est compilée avec -DCAPTURES dans un dossier à part (.build-captures) : ce mode n'existe pas dans l'app distribuée.
# Sur ton Mac, le Terminal doit avoir l'autorisation « Enregistrement de l'écran ».
set -euo pipefail
cd "$(dirname "$0")/.."

OUT="${1:-dist/captures}"
mkdir -p "$OUT"
OUT=$(cd "$OUT" && pwd)
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

swift build --scratch-path .build-captures --product asukey -Xswiftc -DCAPTURES
BIN=$(swift build --scratch-path .build-captures --show-bin-path)/asukey

swift build --scratch-path .build-captures --product asukey-autofill -Xswiftc -DCAPTURES

# Vrai paquet .app : icône, nom et fenêtre Réglages comme dans la version distribuée, mais un identifiant à part
# pour ne pas toucher aux réglages de l'app installée.
APP="$WORK/asukey.app"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/asukey"
cp Resources/Info.plist "$APP/Contents/Info.plist"
cp Resources/AppIcon.icns "$APP/Contents/Resources/AppIcon.icns"
/usr/libexec/PlistBuddy -c "Set :CFBundleIdentifier dev.sierrda.asukey.captures" "$APP/Contents/Info.plist"
codesign --force --sign - "$APP"

cp -R Tests/Captures/. "$WORK/coffre"
defaults delete dev.sierrda.asukey.captures 2>/dev/null || true
defaults write dev.sierrda.asukey.captures updatesCheck -bool false
defaults write dev.sierrda.asukey.captures autoBackup -bool false
defaults write dev.sierrda.asukey.captures AppleShowScrollBars -string WhenScrolling

STATUS=0
ASUKEY_CAPTURES="$OUT" ASUKEY_VAULT="$WORK/coffre/asukey-demo.vault" ASUKEY_PASSWORD="Lavande-Phare-Mistral-2026" \
  "$APP/Contents/MacOS/asukey" || STATUS=$?
if [ "$STATUS" -gt 128 ]; then
  # Plantage : le rapport de macOS dit où. Il met quelques secondes à s'écrire.
  sleep 20
  find ~/Library/Logs/DiagnosticReports -name 'asukey-*.ips' -mmin -5 -exec cp {} "$OUT/" \;
fi
[ "$STATUS" -eq 0 ] || exit "$STATUS"
defaults delete dev.sierrda.asukey.captures 2>/dev/null || true

# Fenêtre de l'extension de remplissage : la vraie demande l'app signée, son contenu est dessiné ici.
cp -R Tests/Captures/. "$WORK/coffre-remplissage"
ASUKEY_CAPTURES="$OUT" ASUKEY_VAULT="$WORK/coffre-remplissage/asukey-demo.vault" ASUKEY_PASSWORD="Lavande-Phare-Mistral-2026" \
  "$(dirname "$BIN")/asukey-autofill" | tee "$WORK/remplissage.txt"
if grep -q raté "$WORK/remplissage.txt"; then exit 1; fi
ls "$OUT"
