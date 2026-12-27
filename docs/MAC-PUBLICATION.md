# Publier asukey pour macOS

Ce dépôt construit déjà `asukey.app` et un `.dmg` (`macos/scripts/build-app.sh`). Pour une sortie
sans avertissement Gatekeeper, il faut un **compte Apple Developer** (payant), un certificat
**Developer ID Application**, la **notarisation** Apple, puis brancher le dmg dans
`tools/release.ps1` (champ `mac` + SHA-256 dans `version.json`).

Les cloud workers et la CI Linux **n’ont pas** ton certificat. Tout ce qui suit se fait sur
**ton Mac** (ou via Actions `macos-26-intel` une fois les secrets GitHub renseignés).

Ne colle jamais de clé, mot de passe Apple ID, ou contenu `.p8` dans le chat : utilise uniquement
les **secrets GitHub** (ou le trousseau local).

## 1. Une fois : compte et certificat

1. Compte [Apple Developer](https://developer.apple.com) (abonnement annuel).
2. Xcode › Réglages › Comptes › gère les certificats › **Developer ID Application**.
3. Note l’identité exacte (ex. `Developer ID Application: Ton Nom (TEAMID)`).
4. Crée une **clé API** App Store Connect (Accès › Clés) avec le rôle Developer ou Admin :
   télécharge le `.p8` **une seule fois**, note Key ID et Issuer ID.

### Profil keychain (pratique en local)

```bash
xcrun notarytool store-credentials asukey \
  --apple-id "TON_APPLE_ID" \
  --team-id "TEAMID" \
  --password "MOT_DE_PASSE_APP_SPECIFIQUE"
```

Utilise un [mot de passe d’application](https://appleid.apple.com) Apple ID, pas le mot de passe
du compte. Le profil `asukey` reste dans le trousseau du Mac.

## 2. Secrets GitHub (Actions « DMG macOS »)

La machine de GitHub n’a pas ton trousseau : il lui faut aussi le certificat **avec sa clé privée**.
Dans Trousseaux d’accès › session › Mes certificats, clic droit sur « Developer ID Application: … »
› Exporter, format **.p12**, avec un mot de passe long. Puis, dans le Terminal :

```bash
base64 -i asukey.p12 | pbcopy   # le contenu à coller dans ASUKEY_MAC_CERT_P12
```

Colle-le dans le secret, puis supprime le fichier `.p12`.

Dans le dépôt `sierrda-dev/asukey-app` › Settings › Secrets and variables › Actions,
crée (noms exacts) :

| Secret | Contenu |
|---|---|
| `ASUKEY_MAC_DEVELOPER_ID` | Identité codesign, ex. `Developer ID Application: Nom (TEAMID)` |
| `ASUKEY_MAC_API_KEY_ID` | Key ID de la clé App Store Connect |
| `ASUKEY_MAC_API_ISSUER` | Issuer ID (UUID) |
| `ASUKEY_MAC_API_KEY_P8` | Contenu entier du fichier `AuthKey_….p8` (PEM) |
| `ASUKEY_MAC_CERT_P12` | Certificat Developer ID exporté en `.p12`, encodé en base64 |
| `ASUKEY_MAC_CERT_PASSWORD` | Mot de passe choisi à l’export du `.p12` |

Le workflow importe le certificat dans un trousseau temporaire, effacé à la fin. Sans ces six secrets, le workflow `mac-dmg.yml` produit quand même un **dmg ad hoc**
(artefact Actions) : utile pour tester le packaging, pas pour une sortie publique.

Équivalents Cursor / cloud (si un jour un runner Mac y a accès) : mêmes noms, jamais collés
dans le chat.

## 3. Construire et notariser (Mac local)

```bash
cd macos
# Aligner la version produit le jour J (voir §5)
scripts/sync-version.sh

DEVELOPER_ID="Developer ID Application: Ton Nom (TEAMID)" \
NOTARY_PROFILE=asukey \
scripts/build-app.sh
```

Ou avec la clé API (même schéma que la CI) :

```bash
DEVELOPER_ID="Developer ID Application: Ton Nom (TEAMID)" \
APPLE_API_KEY_ID="…" \
APPLE_API_ISSUER="…" \
APPLE_API_KEY_PATH="$HOME/AuthKey_….p8" \
scripts/build-app.sh
```

Résultat : `macos/dist/asukey-<version>-mac.dmg`, signé, notarié, **agrafé** (`stapler`).
Vérifie : `spctl -a -t open --context context:primary-signature -v macos/dist/asukey-*-mac.dmg`.

Sans `DEVELOPER_ID` : signature ad hoc (premier lancement → « Ouvrir quand même »).

## 4. Brancher le dmg dans la publication Windows

Sur le PC de publication (après avoir copié le dmg dans `macos\dist\` ou Téléchargements) :

```powershell
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish
# Jour de sortie Mac (refuse sans dmg) :
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish -RequireMac
# Ou chemin explicite :
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish -MacDmg C:\chemin\asukey-0.4.2-mac.dmg
```

Le script :

- joint le dmg aux assets de la version GitHub ;
- ajoute `mac` + empreinte dans `version.json` (signé comme l’installateur Windows) ;
- affiche le bouton macOS sur le site (`packaging/index.html` → `{{MAC}}`).

Le client Mac (`UpdateInfo`) n’offre une mise à jour que si `mac` est présent et que le SHA
correspond.

## 5. Jour J : version + journal

État actuel (préparation) : Info.plist Mac et produit Windows en **1.0.1**.
Notes Mac en attente dans `macos/NOTES-VERSION-MAC.md` (retirées du journal public tant que
non publié).

Checklist sortie :

1. `macos/scripts/sync-version.sh` → Info.plist = `Directory.Build.props`.
2. Remets les notes Mac utiles dans `docs/CHANGELOG.md` (section de la version publiée).
3. `scripts/build-app.sh` avec Developer ID + notarisation.
4. `tools\release.ps1 -Publish -RequireMac`.
5. Sur un Mac vierge : télécharge le dmg depuis le site, ouvre sans « Ouvrir quand même »,
   smoke mise à jour depuis une build Mac précédente si tu en as une.

## 6. CI

| Workflow | Rôle |
|---|---|
| `ci.yml` → job `mac-core` | `swift test` + `swift build -c release` + `CoffreAutoFill` (chaque PR) |
| `mac-dmg.yml` | Manuel : artefact `asukey-mac-dmg` ; notarise si secrets présents. Si Apple met plus de 25 min à répondre : relancer avec le numéro de la construction dans `reprendre`, le dmg est agrafé sans être reconstruit |

La CI ne publie **pas** sur GitHub Releases : la signature de `version.json` reste sur le PC
éditeur (`tools/signing-key.ps1`), comme pour Windows.

Credential Provider (code + CI, sans appex signé) : **[MAC-AUTOFILL.md](MAC-AUTOFILL.md)**.

## 7. Hors scope de cette étape

- Appex Credential Provider **installable** (équipe payante + App Group), notarisation live,
  bac à sable Mac App Store.
- Extension de navigateur Mac.
