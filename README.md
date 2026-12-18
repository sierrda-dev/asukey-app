# asukey 0.4.2

Gestionnaire de mots de passe **local** pour Windows 11, chiffré de bout en bout, sans compte en ligne.

| Composant | Dossier | Technologie |
|---|---|---|
| Application Windows 11 | `src/Asukey.App` | WinUI 3 (Windows App SDK 1.8), .NET 10 LTS, MSIX, Mica |
| Cœur (chiffrement, coffre, partage, imports…) | `src/Asukey.Core` | .NET 10, **aucune dépendance externe** |
| Application macOS (en préparation, non publiée) | `macos` | SwiftUI, macOS 13+, même format de coffre — macos/README.md · publication : docs/MAC-PUBLICATION.md |
| Extension Chrome / Edge / Firefox | `extension` | Manifest V3 |
| Tests | `tests`, `macos/Tests` | 153 tests du cœur (dont vecteurs Wycheproof et différentiels), tests JavaScript, `swift test` pour le Mac, 2 tests de bout en bout dans Chrome — tout lancer : `tools\tests.ps1` |

## Distribuer asukey à d'autres personnes

```powershell
powershell -ExecutionPolicy Bypass -File tools\release.ps1            # kit seul
powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish   # + version GitHub et site des mises à jour
```

Site des mises à jour : https://sierrda-dev.github.io/asukey (voir `docs/DISTRIBUTION.md`).

Le script produit `release\asukey-<version>-kit.zip` : MSIX signé avec « Installer asukey », extension et notice. Les détails (certificat, Microsoft Store) sont dans `docs/DISTRIBUTION.md`, et le guide pour les utilisateurs dans `docs/GUIDE.md`.

## Fonctionnalités

- **asukey** : identifiants, cartes, identités, Wi-Fi, comptes bancaires, clés d'API, clés SSH, documents, notes ; champs personnalisés, tags, favoris, archives, corbeille.
- **Sécurité** : AES-256-GCM, Argon2id (64 Mo, 3 passes), clé des données distincte du mot de passe (changement de mot de passe instantané), presse-papiers exclu de l'historique Windows et effacé automatiquement, fenêtre masquée des captures d'écran, verrouillage automatique (inactivité, Win+L, réduction).
- **Clé secrète** facultative combinée au mot de passe maître : le fichier volé seul est inattaquable.
- **Windows Hello** (visage, empreinte, PIN) via une clé TPM ; mot de passe redemandé régulièrement.
- **Mode voyage** : les coffres non sûrs quittent l'ordinateur (archive chiffrée) le temps d'un voyage.
- **Kit d'urgence** PDF avec clé de récupération.
- **Recherche rapide** : Ctrl+Maj+Espace depuis n'importe quelle application, sans ouvrir asukey.
- **Couleur et icône par coffre**, **mode présentation** (secrets masqués pendant un partage d'écran).
- **Remplissage automatique** dans Chrome, Edge et Firefox : icône dans les champs, liste sous le champ, déverrouillage par Windows Hello depuis la page (identifiants, cartes, identités, adresses, connexion sur deux pages), proposition d'enregistrement et de mise à jour, générateur qui suit les règles des sites, codes 2FA, **passkeys**, alerte de site trompeur.
- **Sentinelle** : mots de passe faibles, réutilisés, anciens, fuités (Have I Been Pwned, k-anonymat, facultatif), 2FA disponible, expirations (cartes, pièces d'identité, documents) avec notifications Windows.
- **Historique** : anciens mots de passe et 20 versions précédentes de chaque élément.
- **Pièces jointes chiffrées** (50 Mo max).
- **Imports** : 1Password (.1pux), Bitwarden (JSON), KeePass (KDBX 4), Proton Pass, format d'échange CXF, CSV (Chrome, Edge, Firefox, LastPass, Dashlane…). **Exports** : KeePass (KDBX 4 chiffré, passkeys comprises), CXF et CSV (ces deux derniers désactivables).
- **Sauvegardes automatiques** chiffrées, vérifiées, avec rotation et restauration.
- **Clés SSH + agent SSH** (remplace l'agent OpenSSH de Windows, approbation à chaque usage).
- **Envoi sécurisé** : page HTML chiffrée autonome, un code par destinataire transmis séparément, historique « Qui a accès ».
- **Synchronisation entre ordinateurs** par un dossier OneDrive, Dropbox ou NAS : fusion élément par élément, suppressions et copies en conflit gérées.
- **Accès d'urgence** : fichier `.coffre-secours` chiffré pour un contact de confiance.
- **Partage de coffres** : fichier chiffré par membre (X25519/Ed25519) dans un dossier OneDrive/SharePoint/NAS, rôles, rotation de clé au retrait.
- **Équipe et conformité** : stratégie d'organisation (`%ProgramData%\asukey\policy.json`), journal d'activité exportable, accessibilité (lecteur d'écran, clavier), français et anglais.

## Compiler

Prérequis : Windows 11, Visual Studio 2022 17.14+ (ou 2026) avec la charge « Développement d'applications WinUI », SDK .NET 10.

```powershell
git clone https://github.com/sierrda-dev/asukey-app.git ; cd asukey-app
dotnet run --project tests/Asukey.Tests          # tests du cœur
# Application : ouvrir asukey.sln, projet de démarrage Asukey.App, plateforme x64, F5
dotnet publish src/Asukey.App -c Release -r win-x64 -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true   # paquet MSIX
```

La CI GitHub Actions (`.github/workflows/ci.yml`) compile, teste, et publie en artefacts (chaque push `main` et chaque PR) : APK Android Debug, MSIX Windows x64/ARM64 non signés, paquets d'extension — sans aucun secret. Détails : [docs/COMPILER.md](docs/COMPILER.md).

Extension : [Chrome Web Store](https://chromewebstore.google.com/detail/enifbmdemcmalcmdpbhpjjenhoaepmhc) (Chrome, Brave) · [Edge Add-ons](https://microsoftedge.microsoft.com/addons/detail/logfbppofeiooccdndjnipidfghlnnbp) · [Firefox Add-ons](https://addons.mozilla.org/firefox/addon/asukey-mots-de-passe/), puis Réglages › Navigateur › Générer un code dans asukey. Pour développer : `chrome://extensions` → Mode développeur → « Charger l'extension non empaquetée » → dossier `extension`.

## Compatibilité

asukey 0.0.7 ouvre les coffres de la version Electron 2.x (formats 1 et 2) et les convertit au format 3. Les coffres partagés et l'extension utilisent le même protocole.

## Licence

asukey est un logiciel libre sous licence **GNU GPL version 3** ([LICENSE](LICENSE)) : tu peux l'utiliser, l'étudier, le modifier et le redistribuer, à condition que les versions redistribuées restent sous la même licence avec leur code source. Composants tiers : [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Le nom et le logo « asukey » ne sont pas couverts : une version modifiée doit porter un autre nom.

## Contribuer, signaler une faille

- Contributions : [CONTRIBUTING.md](CONTRIBUTING.md)
- **Faille de sécurité** : signalement privé, voir [SECURITY.md](SECURITY.md) (pas d'issue publique).

## Documents

[Sécurité et modèle de menace](docs/SECURITY.md) · [Compiler et vérifier](docs/COMPILER.md) · [Confidentialité](docs/PRIVACY.md) · [Conditions](docs/TERMS.md) · [Accessibilité](docs/ACCESSIBILITY.md) · [Distribution et signature](docs/DISTRIBUTION.md) · [Fiche Chrome Web Store](docs/WEBSTORE.md) · [Journal des versions](docs/CHANGELOG.md) · [Feuille de route](docs/ROADMAP.md)
