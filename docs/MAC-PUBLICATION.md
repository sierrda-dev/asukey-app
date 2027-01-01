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

Dans le dépôt `sierrda-dev/asukey` › Settings › Secrets and variables › Actions,
crée (noms exacts) :

| Secret | Contenu |
|---|---|
| `ASUKEY_MAC_DEVELOPER_ID` | Identité codesign, ex. `Developer ID Application: Nom (TEAMID)` |
| `ASUKEY_MAC_API_KEY_ID` | Key ID de la clé App Store Connect |
| `ASUKEY_MAC_API_ISSUER` | Issuer ID (UUID) |
| `ASUKEY_MAC_API_KEY_P8` | Contenu entier du fichier `AuthKey_….p8` (PEM) |
| `ASUKEY_MAC_CERT_P12` | Certificat Developer ID exporté en `.p12`, encodé en base64 |
| `ASUKEY_MAC_CERT_PASSWORD` | Mot de passe choisi à l’export du `.p12` |
| `ASUKEY_MAC_PROFILE_APP` | Profil Developer ID de `dev.sierrda.asukey`, en base64 ([MAC-AUTOFILL.md](MAC-AUTOFILL.md)) |
| `ASUKEY_MAC_PROFILE_AUTOFILL` | Profil Developer ID de `dev.sierrda.asukey.autofill`, en base64 |

Le workflow importe le certificat dans un trousseau temporaire, effacé à la fin. Par défaut, `mac-dmg.yml` construit un **dmg de publication** et échoue s’il manque un de ces huit secrets. Pour un **dmg d’essai** ad hoc, décoche `notarize` : il est rangé dans l’artefact `asukey-mac-dmg-essai` et ne peut pas être publié.

Équivalents Cursor / cloud (si un jour un runner Mac y a accès) : mêmes noms, jamais collés
dans le chat.

## 3. Construire et notariser (Mac local)

```bash
cd macos
# Aligner la version produit le jour J (voir §5)
scripts/sync-version.sh

DEVELOPER_ID="Developer ID Application: Ton Nom (TEAMID)" \
NOTARY_PROFILE=asukey \
PROFILE_APP=~/app.provisionprofile \
PROFILE_AUTOFILL=~/remplissage.provisionprofile \
scripts/build-app.sh --publication
```

Ou avec la clé API (même schéma que la CI) :

```bash
DEVELOPER_ID="Developer ID Application: Ton Nom (TEAMID)" \
APPLE_API_KEY_ID="…" \
APPLE_API_ISSUER="…" \
APPLE_API_KEY_PATH="$HOME/AuthKey_….p8" \
PROFILE_APP=~/app.provisionprofile \
PROFILE_AUTOFILL=~/remplissage.provisionprofile \
scripts/build-app.sh --publication
```

Résultat : `macos/dist/asukey-<version>-mac.dmg`, signé, notarié, **agrafé** (`stapler`).

Le mode `--publication` s’arrête s’il manque Developer ID, un des deux profils de remplissage, la notarisation, le binaire universel (Apple Silicon et Intel) ou si les versions des `Info.plist` diffèrent de `Directory.Build.props`. Il vérifie ensuite l’agrafe et l’accord de `spctl`. Tant que tout n’est pas validé, le fichier s’appelle `asukey-<version>-mac-attente.dmg`.

Sans `--publication`, le script produit `asukey-<version>-mac-essai.dmg`, qui ne peut pas être publié. Sans `DEVELOPER_ID`, cet essai est signé ad hoc (premier lancement → « Ouvrir quand même »).

## 4. Brancher le dmg dans la publication Windows

Sur le PC de publication, copie `asukey-<version>-mac.dmg` dans `macos\dist\`, ou donne son chemin avec `-MacDmg` :

```powershell
# Sortie avec le Mac (refuse sans dmg) :
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish -RequireMac
# Ou chemin explicite :
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish -RequireMac -MacDmg C:\chemin\asukey-1.0.1-mac.dmg
```

Le script contrôle le dmg avant de compiler. Il refuse :

- tout autre nom que `asukey-<version>-mac.dmg`, où `<version>` est celle de `Directory.Build.props` ;
- un dmg qui n’a pas été construit avec `--publication` pour cette version, ou qui n’est pas signé Developer ID et notarisé ;
- des `Info.plist` Mac dont la version diffère.

Il ne cherche plus dans Téléchargements. Les autres dmg de `macos\dist\` sont ignorés avec un avertissement.

Ensuite, le script :

- joint le dmg aux assets de la version GitHub ;
- ajoute `mac` + empreinte dans `version.json` (signé comme l’installateur Windows) ;
- ajoute `macNotes`, les nouveautés de `macos/NOTES-VERSION-MAC.md`, signées avec le reste ;
- vérifie que `version.json` contient ce que le site attend pour afficher le Mac : `mac` égal à `https://github.com/sierrda-dev/asukey/releases/download/v<version>/asukey-<version>-mac.dmg` et l’empreinte SHA-256 de ce fichier ;
- met à jour les éventuels liens `asukey-*-mac.dmg` écrits en dur dans les pages du site.

Le site est géré sur la branche `site` du dépôt `sierrda-dev/asukey` : `release.ps1 -Publish` garde ses pages. La page d’accueil lit `version.json` et affiche d’elle-même le bouton Mac, la plateforme, la feuille de route et la FAQ quand le dmg de la version est annoncé. Ces textes se modifient sur cette branche. Le bouton `{{MAC}}` de `packaging/index.html` ne sert que si cette branche n’a pas de page d’accueil. Si la page en ligne ne prévoit aucun lien Mac, le script l’indique par un avertissement.

Le client Mac (`UpdateInfo`) n’offre une mise à jour que si `mac` est présent et que le SHA
correspond. Il affiche `macNotes` quand ce champ existe, sinon les nouveautés communes.

### Windows est déjà en ligne : ajouter seulement le Mac

`release.ps1 -Publish` reconstruirait l’installateur Windows. Pour ajouter le Mac à une version déjà publiée, range le dmg notarisé dans `macos\dist`, puis :

```powershell
powershell -ExecutionPolicy Bypass -File tools\publier-mac.ps1            # contrôles, rien n’est envoyé
powershell -ExecutionPolicy Bypass -File tools\publier-mac.ps1 -Publish
```

Le script part du `version.json` en ligne, dont il vérifie la signature, garde tout ce qui concerne Windows, ajoute le Mac et signe avec la clé de ce PC.

## 5. Jour J : version + journal

Info.plist Mac et produit Windows sont en **1.0.1**. Les nouveautés Mac sont dans la section `## 1.0.1` de `macos/NOTES-VERSION-MAC.md`.

Checklist sortie :

1. `macos/scripts/sync-version.sh` → Info.plist = `Directory.Build.props`.
2. Écris la section `## <version>` de `macos/NOTES-VERSION-MAC.md` (12 points de premier niveau au plus).
3. Construis le dmg depuis le commit final : workflow « DMG macOS » sur `main`, ou `scripts/build-app.sh --publication`.
4. Vérifie que `index.html`, sur la branche `site`, prévoit le lien Mac (`data-mac-ready` et `data-mac-link`).
5. `tools\release.ps1 -Publish -RequireMac`.
6. `tools\verifier-publication.ps1`, qui contrôle aussi le nom du dmg annoncé.
7. Sur un Mac vierge : télécharge le dmg depuis le site, ouvre sans « Ouvrir quand même »,
   smoke mise à jour depuis une build Mac précédente si tu en as une.

## 6. CI

| Workflow | Rôle |
|---|---|
| `ci.yml` → job `mac-core` | `swift test` + `swift build -c release` + extension de remplissage (chaque PR) |
| `mac-dmg.yml` | Manuel, tests lancés par défaut : artefact `asukey-mac-dmg` pour la publication, `asukey-mac-dmg-essai` sans `notarize`. Si Apple met plus de 25 min à répondre : relancer sur la même version avec le numéro de la construction dans `reprendre`. Le dmg en attente est contrôlé puis agrafé sans être reconstruit |

La CI ne publie **pas** sur GitHub Releases : la signature de `version.json` reste sur le PC
éditeur (`tools/signing-key.ps1`), comme pour Windows.

Remplissage dans Safari et les apps (deux profils et deux secrets de plus) : **[MAC-AUTOFILL.md](MAC-AUTOFILL.md)**.

## 7. Hors scope de cette étape

- Bac à sable du Mac App Store.
- Extension de navigateur Mac.
