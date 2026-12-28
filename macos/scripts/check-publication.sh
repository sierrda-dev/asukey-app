#!/bin/bash
# Contrôle qu'une construction Mac peut être publiée (1.0.1) : version alignée, binaire universel, extension de
# remplissage, signature Developer ID, puis notarisation agrafée et acceptée par Gatekeeper.
#
#   scripts/check-publication.sh app chemin/asukey.app <version>
#   scripts/check-publication.sh dmg chemin/fichier.dmg <version>     # monte le dmg et contrôle l'app qu'il contient
#   scripts/check-publication.sh notary chemin/fichier.dmg <version>  # agrafe et spctl
set -euo pipefail

fail() { echo "Publication Mac refusée : $1" >&2; exit 1; }
plist() { /usr/libexec/PlistBuddy -c "Print :$2" "$1" 2>/dev/null || true; }

check_bundle() {
  local bundle="$1" id="$2" version="$3" info="$1/Contents/Info.plist"
  [ -f "$info" ] || fail "$bundle est absent."
  [ "$(plist "$info" CFBundleIdentifier)" = "$id" ] || fail "$bundle n'a pas l'identifiant $id."
  for key in CFBundleShortVersionString CFBundleVersion; do
    [ "$(plist "$info" "$key")" = "$version" ] || fail "$key de $id vaut « $(plist "$info" "$key") », attendu $version."
  done
  [ -n "$(plist "$info" AsukeyAutoFillGroup)" ] || fail "$id n'a pas le groupe du remplissage."
  [ -s "$bundle/Contents/embedded.provisionprofile" ] || fail "$id n'a pas de profil."
  local exe archs
  exe="$bundle/Contents/MacOS/$(plist "$info" CFBundleExecutable)"
  archs=" $(lipo -archs "$exe" 2>/dev/null || true) "
  case "$archs" in *" arm64 "*) ;; *) fail "$id n'a pas de binaire Apple Silicon (arm64)." ;; esac
  case "$archs" in *" x86_64 "*) ;; *) fail "$id n'a pas de binaire Intel (x86_64)." ;; esac
}

check_app() {
  local app="$1" version="$2"
  check_bundle "$app" dev.sierrda.asukey "$version"
  check_bundle "$app/Contents/PlugIns/asukey-autofill.appex" dev.sierrda.asukey.autofill "$version"
  codesign --verify --deep --strict "$app" || fail "signature de l'app invalide."
  local details
  details=$(codesign -dvv "$app" 2>&1)
  case "$details" in *"Authority=Developer ID Application"*) ;; *) fail "l'app n'est pas signée Developer ID Application." ;; esac
}

mode="${1:-}"; target="${2:-}"; version="${3:-}"
[ -n "$target" ] && [ -n "$version" ] || fail "usage : check-publication.sh app|dmg|notary <chemin> <version>"

case "$mode" in
  app) check_app "$target" "$version" ;;
  dmg)
    codesign --verify --strict "$target" || fail "signature du dmg invalide."
    details=$(codesign -dvv "$target" 2>&1)
    case "$details" in *"Authority=Developer ID Application"*) ;; *) fail "le dmg n'est pas signé Developer ID Application." ;; esac
    case "$details" in *"Identifier=asukey-$version-mac-publication"$'\n'*) ;; *) fail "le dmg n'a pas été signé comme publication $version." ;; esac
    mount=$(mktemp -d)
    hdiutil attach -nobrowse -readonly -noautoopen -mountpoint "$mount" "$target" >/dev/null || { rmdir "$mount"; fail "dmg illisible."; }
    trap 'hdiutil detach "$mount" -force >/dev/null 2>&1 || true; rmdir "$mount" 2>/dev/null || true' EXIT
    check_app "$mount/asukey.app" "$version"
    ;;
  notary)
    xcrun stapler validate "$target" || fail "le dmg n'a pas d'agrafe de notarisation."
    verdict=$(spctl -a -t open --context context:primary-signature -vv "$target" 2>&1) || fail "Gatekeeper (spctl) refuse le dmg : $verdict"
    echo "$verdict"
    case "$verdict" in *"source=Notarized Developer ID"*) ;; *) fail "Gatekeeper ne reconnaît pas un dmg notarisé." ;; esac
    ;;
  *) fail "mode inconnu : $mode" ;;
esac
echo "✓ Contrôle de publication ($mode) : $version"
