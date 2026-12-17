#!/usr/bin/env bash
# Captures d'écran de l'app Android sur un émulateur (CI, job « android-screens », ou en local avec adb).
# Usage : tools/android/captures.sh <apk Debug> <dossier de sortie>
# Le coffre d'exemple (Camille Martin, données fictives) est créé par CaptureActivity, présente seulement en Debug.
# Sortie : <dossier>/<appareil>-<thème>/<nn>-<écran>.png, téléphone puis pliable déplié, clair puis sombre.
set -euo pipefail
APK="$1"; OUT="$2"
PKG=dev.sierrda.asukey
mkdir -p "$OUT"
adb install -r -g "$APK" >/dev/null
# L'app en français (langue de l'app seulement, Android 13+), comme pour Eric.
adb shell cmd locale set-app-locales "$PKG" --locales fr-FR || true
adb logcat -c

SCREENS=(
  "setup"                       # crée le coffre d'exemple, puis la liste
  "list"
  "item:Nébula Mail"
  "item:Banque Horizon"
  "item:Carte Horizon Visa"
  "edit:Nébula Mail"
  "new"
  "new-sheet"
  "generator"
  "watchtower"
  "settings"
  "unlock"
)

top() { adb shell dumpsys activity activities | grep -m1 -o 'topResumedActivity=[^ ]* [^ ]* [^ ]*' || echo '?'; }

shot() { # $1 = dossier, $2 = nom
  # CaptureActivity (transparente) prépare le coffre puis passe la main : on attend qu'elle ait disparu (30 s max,
  # la création du coffre d'exemple dérive la clé, c'est lent sur émulateur), puis que l'écran se pose.
  for _ in $(seq 30); do top | grep -q CaptureActivity || break; sleep 1; done
  sleep 6
  adb shell am broadcast -a android.intent.action.CLOSE_SYSTEM_DIALOGS >/dev/null 2>&1 || true
  sleep 1
  # Journal : quel écran est au premier plan au moment de la capture.
  echo "$2 → $(top)"
  adb exec-out screencap -p > "$1/$2.png"
}

run() { # $1 = appareil, $2 = thème
  local dir="$OUT/$1-$2"; mkdir -p "$dir"
  adb shell cmd uimode night "$([ "$2" = sombre ] && echo yes || echo no)"
  local n=0
  for s in "${SCREENS[@]}"; do
    n=$((n + 1))
    # Nouvelle tâche à chaque fois (NEW_TASK | CLEAR_TASK) : sinon Android ramène la tâche existante sans relancer CaptureActivity.
    adb shell am start -W -f 0x10008000 -n "$PKG/$PKG.CaptureActivity" -e screen "'$s'" | grep -E 'Error|Warning|Status' || true
    local name; name=$(printf '%02d-%s' "$n" "$(echo "$s" | iconv -f utf-8 -t ascii//TRANSLIT | tr ' :' '--' | tr -cd 'A-Za-z0-9-')")
    shot "$dir" "$name"
  done
  adb shell am force-stop "$PKG"
}

adb shell settings put system screen_off_timeout 600000
# Le lanceur de l'émulateur se fige parfois (« Pixel Launcher isn't responding ») : pas de fenêtre d'erreur sur les captures.
adb shell settings put global hide_error_dialogs 1 || true
adb shell svc power stayon true

# Téléphone (taille de l'émulateur).
run telephone clair
run telephone sombre

# Pliable déplié : écran de Pixel Fold ouvert (2208 × 1840 px, 420 dpi ≈ 840 dp de large).
adb shell wm size 1840x2208
adb shell wm density 420
sleep 3
run pliable clair
run pliable sombre
adb shell wm size reset
adb shell wm density reset
# Journal de l'app (erreurs .NET et lancements d'écrans) pour comprendre une capture inattendue.
adb logcat -d -v time | grep -E "asukey|mono|DOTNET|AndroidRuntime|ActivityTaskManager: (START|Displayed)" > "$OUT/logcat.txt" || true
ls -R "$OUT" | head -80
