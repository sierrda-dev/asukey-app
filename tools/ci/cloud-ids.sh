#!/usr/bin/env bash
# CI seulement : écrit les identifiants des applications cloud (OneDrive, Google Drive, Dropbox) depuis les secrets
# GitHub du dépôt, dans les fichiers locaux ignorés par Git (src/Asukey.Core/Sync/CloudApps*.Local.cs).
# Ces fichiers n'existent que le temps de la compilation : ils ne sont jamais ajoutés au dépôt ni aux artefacts.
# Secret absent (fork, dépôt sans secrets) : rien n'est écrit, seul WebDAV est proposé, comme avant.
set -euo pipefail
dir="$(dirname "$0")/../../src/Asukey.Core/Sync"

check() { # refuse tout caractère qui pourrait sortir de la chaîne C#
  [[ -z "$2" || "$2" =~ ^[A-Za-z0-9._-]+$ ]] || { echo "::error::Le secret $1 contient des caractères inattendus."; exit 1; }
}
check ASUKEY_ONEDRIVE_CLIENT_ID "${ONEDRIVE:-}"
check ASUKEY_GOOGLE_CLIENT_ID "${GOOGLE_ID:-}"
check ASUKEY_GOOGLE_CLIENT_SECRET "${GOOGLE_SECRET:-}"
check ASUKEY_DROPBOX_APP_KEY "${DROPBOX:-}"

if [[ -n "${ONEDRIVE:-}${GOOGLE_ID:-}" ]]; then
  {
    echo "// Généré par tools/ci/cloud-ids.sh pendant la CI. Ne pas ajouter au dépôt."
    echo "namespace Asukey.Core.Sync;"
    echo "public static partial class CloudApps"
    echo "{"
    echo "    static partial void Local(ref string oneDrive, ref string googleId, ref string googleSecret)"
    echo "    {"
    [[ -n "${ONEDRIVE:-}" ]] && echo "        oneDrive = \"$ONEDRIVE\";"
    [[ -n "${GOOGLE_ID:-}" ]] && echo "        googleId = \"$GOOGLE_ID\";"
    [[ -n "${GOOGLE_SECRET:-}" ]] && echo "        googleSecret = \"$GOOGLE_SECRET\";"
    echo "    }"
    echo "}"
  } > "$dir/CloudApps.Local.cs"
  echo "OneDrive / Google Drive : identifiants ajoutés."
else
  echo "OneDrive / Google Drive : pas de secret, ignorés."
fi

if [[ -n "${DROPBOX:-}" ]]; then
  {
    echo "// Généré par tools/ci/cloud-ids.sh pendant la CI. Ne pas ajouter au dépôt."
    echo "namespace Asukey.Core.Sync;"
    echo "public static partial class CloudApps"
    echo "{"
    echo "    static partial void LocalDropbox(ref string dropbox) => dropbox = \"$DROPBOX\";"
    echo "}"
  } > "$dir/CloudApps.Dropbox.Local.cs"
  echo "Dropbox : identifiant ajouté."
else
  echo "Dropbox : pas de secret, ignoré."
fi
