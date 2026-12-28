# Compiler asukey et vérifier une version publiée

## Prérequis

| Partie | Système | Outils |
|---|---|---|
| Cœur et tests (`src/Asukey.Core`, `tests/Asukey.Tests`) | Windows, Linux ou macOS | SDK .NET 10 (la CI utilise `10.0.x`) |
| Application Windows (`src/Asukey.App`) | Windows 11 | Visual Studio 2022 17.14+ ou 2026, charge « Développement d'applications WinUI » |
| Extension (`extension`) | tous | Node 22 pour les tests ; Chrome pour les tests de bout en bout |
| Android (`android`) | Windows, Linux ou macOS | SDK .NET 10 + charge `android` |
| Mac et iPhone (`macos`, `ios`) | macOS | Xcode, `swift test` |

## Compiler

```powershell
git clone https://github.com/sierrda-dev/asukey-app.git ; cd asukey-app
dotnet run --project tests/Asukey.Tests -c Release          # 150 tests du cœur
powershell -ExecutionPolicy Bypass -File tools\tests.ps1    # tout (Windows)
# Application : ouvrir asukey.sln, projet de démarrage Asukey.App, plateforme x64, F5
dotnet publish src/Asukey.App -c Release -r win-x64 -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false
```

### Synchronisation cloud (facultatif)

OneDrive, Google Drive et Dropbox demandent des identifiants d'application inscrits par l'éditeur. Ils ne sont
**pas** dans le dépôt. Sans eux, tout compile et ces services restent « pas encore activés » (WebDAV fonctionne).
Pour les activer dans ta propre compilation, inscris tes applications (docs/CLOUD.md), puis :

- copie `src/Asukey.Core/Sync/CloudApps.Local.cs.example` en `CloudApps.Local.cs` et complète-le ;
- copie `src/Asukey.Core/Sync/CloudApps.Dropbox.Local.cs.example` en `CloudApps.Dropbox.Local.cs` et complète-le.

Ces deux fichiers sont ignorés par Git.

## Ce qui n'est pas dans le dépôt, volontairement

| Élément | Où il reste | Pourquoi |
|---|---|---|
| Clé privée de signature des mises à jour (ECDSA P-256) | PC de l'éditeur, chiffrée par Windows (DPAPI) | seule la clé publique est dans le code (`ReleaseKey.cs`) : un compte GitHub piraté ne suffit pas pour diffuser un faux asukey |
| Certificat de signature des paquets MSIX | magasin de certificats Windows de l'éditeur | idem |
| Identifiants OAuth OneDrive, Google, Dropbox | `CloudApps.Local.cs`, `CloudApps.Dropbox.Local.cs` | propres à l'éditeur |
| Clé de signature Android, équipe Apple | `Directory.Build.local.props`, Xcode | propres à l'éditeur |

Une version compilée par quelqu'un d'autre n'est donc ni signée par l'éditeur ni acceptée comme mise à jour
par un asukey officiel. C'est voulu.

## Compilation reproductible

- `Deterministic` est actif partout : deux compilations du même commit, avec le même SDK, donnent des
  assemblages .NET identiques. Sur GitHub Actions, `ContinuousIntegrationBuild` et `PathMap` retirent en plus
  les chemins locaux.
- Le cœur n'a aucune dépendance externe ; l'application dépend seulement du Windows App SDK, à version fixée
  dans `src/Asukey.App/Asukey.App.csproj`.
- La CI (`.github/workflows/ci.yml`) compile et teste chaque commit sur `main` et les PR, sans aucun secret.
  Artefacts téléchargeables sur chaque run Actions (pas des Releases GitHub) :
  - `android-debug-apk` — APK Debug signé debug, installable (`adb install`) ;
  - `windows-msix-x64` / `windows-msix-ARM64` — MSIX Release non signés (essai local ; installateur officiel via
    `tools/release.ps1`) ;
  - `extension` — zips des boutiques (Chrome, Edge, Firefox).
- Job CI `windows-setup-exe` : vérifie que `tools/setup/Make-SetupExe.ps1` enveloppe un dossier d’installation factice en `.exe`.
  L’archive reste à l’intérieur de l’EXE. Aucun installateur n’est publié. L’EXE officiel se fabrique sur le PC de l’éditeur avec `tools/release.ps1`.
- Workflow manuel `.github/workflows/mac-dmg.yml` : artefact `asukey-mac-dmg` (notarié avec les secrets
  `ASUKEY_MAC_*`), ou `asukey-mac-dmg-essai` en décochant `notarize` (`docs/MAC-PUBLICATION.md`). Ce workflow n’est pas lancé
  à chaque push : le DMG n’est donc pas un artefact automatique comme le MSIX ou l’APK.

### Vérifier une version publiée

1. Télécharge l’installateur depuis les Releases, et `version.json` + `version.sig` depuis le site des mises à jour. `version.json` doit annoncer `setup` (l’EXE) et ne plus annoncer de zip.
2. `version.sig` est la signature ECDSA de `version.json` par la clé de l'éditeur (clé publique dans
   `src/Asukey.Core/Tools/ReleaseKey.cs`). `version.json` contient l'empreinte SHA-256 de chaque fichier publié :
   `Get-FileHash <fichier> -Algorithm SHA256` doit donner la même valeur.
3. Pour comparer le code : extrais le MSIX (c'est un zip), compile le commit de l'étiquette `v<version>` avec le
   même SDK, et compare les DLL `Asukey.Core.dll` et `Asukey.App.dll`. Le paquet MSIX lui-même diffère toujours
   d'un octet à l'autre, car il porte la signature et l'horodatage de l'éditeur.
