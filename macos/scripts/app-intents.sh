#!/bin/bash
# Décrit à macOS les actions d'asukey (Spotlight, Raccourcis, Siri) : produit Contents/Resources/Metadata.appintents.
#
#   scripts/app-intents.sh chemin/asukey.app     (avant la signature)
#
# Xcode le fait tout seul ; « swift build » non, et sans ce dossier aucune action n'apparaît. Les textes et les paramètres sont relus
# par le compilateur dans Sources/CoffreMac/Intents.swift, puis mis en forme par l'outil d'Apple livré avec Xcode.
set -euo pipefail
cd "$(dirname "$0")/.."
APP="$1"

if ! xcrun --find appintentsmetadataprocessor >/dev/null 2>&1; then
  echo "  (Xcode absent : asukey marchera, mais sans actions dans Spotlight, Raccourcis et Siri)" >&2
  exit 0
fi

echo "› Actions pour Spotlight, Raccourcis et Siri"
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
SDK=$(xcrun --sdk macosx --show-sdk-path)
MIN=$(/usr/libexec/PlistBuddy -c "Print :LSMinimumSystemVersion" "$APP/Contents/Info.plist")
ID=$(/usr/libexec/PlistBuddy -c "Print :CFBundleIdentifier" "$APP/Contents/Info.plist")
TARGET="arm64-apple-macosx$MIN"
XCODE=$(xcodebuild -version | awk '/Build version/ { print $3 }')
SWIFTC=$(xcrun --find swiftc)
TOOLCHAIN="${SWIFTC%/usr/bin/swiftc}"

# Types dont le compilateur note les valeurs (même liste que Xcode).
cat > "$WORK/protocols.json" <<'JSON'
["AnyResolverProviding","AppEntity","AppEnum","AppExtension","AppIntent","AppIntentsPackage","AppShortcutProviding","AppShortcutsProvider","DynamicOptionsProvider","EntityQuery","ExtensionPointDefining","IntentValueQuery","Resolver","TransientEntity","_AssistantIntentsProvider","_GenerativeFunctionExtractable","_IntentValueRepresentable"]
JSON

swift_() { xcrun swiftc -swift-version 6 -sdk "$SDK" -target "$TARGET" -parse-as-library -wmo "$@"; }
swift_ -module-name CoffreKit -emit-module -emit-module-path "$WORK/CoffreKit.swiftmodule" Sources/CoffreKit/*.swift
swift_ -module-name CoffreMac -I "$WORK" -Onone -c -o "$WORK/CoffreMac.o" \
  -emit-const-values-path "$WORK/CoffreMac.swiftconstvalues" \
  -Xfrontend -const-gather-protocols-file -Xfrontend "$WORK/protocols.json" Sources/CoffreMac/*.swift

find "$PWD/Sources/CoffreMac" -name '*.swift' > "$WORK/sources"
echo "$WORK/CoffreMac.swiftconstvalues" > "$WORK/values"
xcrun appintentsmetadataprocessor --force \
  --output "$APP/Contents/Resources" --module-name CoffreMac --bundle-identifier "$ID" \
  --toolchain-dir "$TOOLCHAIN" --sdk-root "$SDK" --xcode-version "$XCODE" \
  --platform-family macOS --deployment-target "$MIN" --target-triple "$TARGET" \
  --binary-file "$APP/Contents/MacOS/asukey" \
  --source-file-list "$WORK/sources" --swift-const-vals-list "$WORK/values"

# Une action oubliée ne se verrait pas à la compilation : on s'arrête ici.
DATA="$APP/Contents/Resources/Metadata.appintents/extract.actionsdata"
[ -s "$DATA" ] || { echo "Metadata.appintents absent : les actions n'apparaîtraient pas." >&2; exit 1; }
for action in $(sed -nE 's/^struct ([A-Za-z]+Intent): .*/\1/p' Sources/CoffreMac/Intents.swift); do
  grep -q "\"$action\"" "$DATA" || { echo "Action absente de Metadata.appintents : $action" >&2; exit 1; }
  echo "  $action"
done

# Phrases de Siri : en français, celles du code ; en anglais et en espagnol, celles de Resources/<langue>.lproj (copiées par
# build-app.sh). Chacune doit être traduite, puis toutes sont préparées pour être reconnues hors ligne.
RES="$APP/Contents/Resources"
mkdir -p "$RES/fr.lproj"
xcrun python3 -I - "$DATA" "$RES/en.lproj/AppShortcuts.strings" "$RES/es.lproj/AppShortcuts.strings" > "$RES/fr.lproj/AppShortcuts.strings" <<'PY'
import json, sys
known = [open(path, encoding="utf-8").read() for path in sys.argv[2:]]
for shortcut in json.load(open(sys.argv[1], encoding="utf-8"))["autoShortcuts"]:
    for phrase in shortcut["phraseTemplates"]:
        text = json.dumps(phrase["key"], ensure_ascii=False)
        for path, table in zip(sys.argv[2:], known):
            if text + " = " not in table: sys.exit(f"Phrase de Siri sans traduction dans {path} : {text}")
        sys.stdout.buffer.write(f"{text} = {text};\n".encode())
PY
for lang in fr en es; do
  plutil -lint -s "$RES/$lang.lproj/AppShortcuts.strings"
  xcrun appintentsnltrainingprocessor --infoplist-path "$APP/Contents/Info.plist" --bundle-id "$ID" --temp-dir-path "$WORK/ssu-$lang" \
    --product-path "$RES" --extracted-metadata-path "$RES/Metadata.appintents" \
    --source-file "$RES/$lang.lproj/AppShortcuts.strings" --archive-ssu-assets
done
