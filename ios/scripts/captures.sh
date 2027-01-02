#!/bin/bash
# Captures des écrans de l'app iPhone (simulateur), en clair et en sombre, avec le coffre d'exemple (données inventées).
#
#   scripts/captures.sh [dossier] [modèle] [postures]     (par défaut : captures, « iPhone 17 »)
#
# Avec des postures, moins d'écrans mais chacun dans chaque posture, en clair : « portrait » pour un iPad,
# « paysage » aussi, mais seul : le simulateur refuse de tourner, l'app est alors compilée pour cette orientation ;
# « ferme,demi,ouvert » pour iPhone Duo (Xcode 27.1), que duo-hinge plie en cours de route.
#
# L'app est compilée avec -DCAPTURES : ce mode, qui ouvre le coffre d'exemple sans rien demander, n'existe pas dans l'app
# distribuée. L'app demande une image en posant « nom.want » dans un dossier temporaire neuf ; ce script la prend, puis
# renomme la demande en « nom.done ».
set -euo pipefail
cd "$(dirname "$0")/.."

OUT="${1:-captures}"
MODEL="${2:-iPhone 17}"
POSES="${3:-}"
# ASUKEY_LANG=en ou es : une autre langue que le français.
APPLANG="${ASUKEY_LANG:-fr}"
case "$APPLANG" in en) REGION=en_GB ;; es) REGION=es_ES ;; *) REGION=fr_FR ;; esac
mkdir -p "$OUT"
OUT=$(cd "$OUT" && pwd)
WORK=$(mktemp -d)
mkdir "$WORK/demandes"

TURNED=()
if [ "$POSES" = paysage ]; then TURNED=(INFOPLIST_KEY_UISupportedInterfaceOrientations_iPad=UIInterfaceOrientationLandscapeRight INFOPLIST_KEY_UIRequiresFullScreen=YES); fi
xcodebuild -project asukey.xcodeproj -scheme asukey -configuration Release -destination 'generic/platform=iOS Simulator' \
  -derivedDataPath "$WORK/build" CODE_SIGNING_ALLOWED=NO ONLY_ACTIVE_ARCH=NO ARCHS="$(uname -m)" \
  'SWIFT_ACTIVE_COMPILATION_CONDITIONS=$(inherited) CAPTURES' ${TURNED[@]+"${TURNED[@]}"} -quiet build
APP=$(find "$WORK/build/Build/Products" -maxdepth 2 -name asukey.app | head -1)

ID=$(xcrun simctl list devices available -j | python3 -I -c '
import json, sys
found = [d["udid"] for r, ds in sorted(json.load(sys.stdin)["devices"].items()) if "iOS" in r for d in ds if d["name"] == sys.argv[1] or sys.argv[1] == "iPad" and d["name"].startswith("iPad Air 11")]
sys.exit("Simulateur absent : " + sys.argv[1]) if not found else print(found[-1])' "$MODEL")
xcrun simctl boot "$ID" 2>/dev/null || true
xcrun simctl bootstatus "$ID" -b > /dev/null
trap 'xcrun simctl shutdown "$ID" || true' EXIT
xcrun simctl status_bar "$ID" override --time 9:41 --batteryState charged --batteryLevel 100 --cellularBars 4 --wifiBars 3
xcrun simctl install "$ID" "$APP"

mkdir -p "$WORK/coffre"
cp -R ../macos/Tests/Captures/. "$WORK/coffre"
if [[ "$POSES" == *ferme* ]]; then clang -fobjc-arc -framework Foundation -o "$WORK/duo-hinge" scripts/duo-hinge/duo-hinge.m; fi
if [ -n "$POSES" ]; then export SIMCTL_CHILD_ASUKEY_POSES="$POSES"; fi
# Demande « pli-<posture> » : plie iPhone Duo, sans image.
fold() {
  local angle
  case "$1" in *-ferme) angle=closed ;; *-demi) angle=half ;; *) angle=flat ;; esac
  "$WORK/duo-hinge" -d "$ID" $angle >> "$OUT/pliure.txt" 2>&1 || echo "Pliure ratée : $1" >&2
  sleep 2
}
# L'app s'est arrêtée toute seule : le rapport de plantage de macOS, sinon ce que le simulateur en dit.
explain() {
  sleep 8
  local found=""
  for report in "$HOME"/Library/Logs/DiagnosticReports/asukey*.ips; do
    [ -e "$report" ] || continue
    found=1
    cp "$report" "$OUT/"
    python3 -I - "$report" <<'FIN'
import json, sys
body = json.loads(open(sys.argv[1]).read().split("\n", 1)[1])
print(json.dumps({k: body[k] for k in ("exception", "termination", "asi", "lastExceptionBacktrace") if k in body}, ensure_ascii=False)[:3000])
images = body.get("usedImages", [])
for thread in body.get("threads", []):
    if thread.get("triggered"):
        for f in thread["frames"][:45]:
            print(images[f["imageIndex"]].get("name", "?"), f.get("symbol", hex(f["imageOffset"])), f.get("sourceFile", ""), f.get("sourceLine", ""))
FIN
  done
  [ -n "$found" ] || xcrun simctl spawn "$ID" log show --last 3m --style compact --predicate 'eventMessage CONTAINS "dev.sierrda.asukey"' | tail -60 || true
}
# Écran allumé dans cette posture : l'extérieur, ou l'intérieur.
display() { case "$1" in *-ferme) echo --display=1 ;; *-demi|*-ouvert) echo --display=3 ;; esac; }

SIMCTL_CHILD_ASUKEY_CAPTURES="$WORK/demandes" SIMCTL_CHILD_ASUKEY_VAULT="$WORK/coffre/asukey-demo.vault" \
  SIMCTL_CHILD_ASUKEY_PASSWORD="Lavande-Phare-Mistral-2026" \
  xcrun simctl launch --console-pty "$ID" dev.sierrda.asukey -AppleLanguages "($APPLANG)" -AppleLocale "$REGION" > "$OUT/journal.txt" 2>&1 &
LAUNCH=$!

END=$((SECONDS + 1500))
while [ ! -f "$WORK/demandes/fini" ]; do
  for want in "$WORK/demandes"/*.want; do
    [ -e "$want" ] || continue
    name=$(basename "$want" .want)
    case "$name" in
      pli-*) fold "$name" ;;
      *) xcrun simctl io "$ID" screenshot --type=png $(display "$name") "$OUT/$name.png" > /dev/null 2>&1 || echo "Image ratée : $name" ;;
    esac
    mv "$want" "$WORK/demandes/$name.done"
  done
  if ! kill -0 $LAUNCH 2>/dev/null; then echo "L'app s'est arrêtée"; tail -40 "$OUT/journal.txt"; explain; exit 1; fi
  if [ $SECONDS -gt $END ]; then echo "Trop long"; tail -40 "$OUT/journal.txt"; exit 1; fi
  sleep 0.05
done
cat "$OUT/journal.txt"
ls "$OUT"
