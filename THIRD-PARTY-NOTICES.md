# Composants tiers

asukey est publié sous licence GPLv3 ([LICENSE](LICENSE)). Il inclut ou utilise les composants suivants, sous
leurs propres licences, toutes compatibles avec la GPLv3.

| Composant | Où | Licence |
|---|---|---|
| Windows App SDK (WinUI 3) | `src/Asukey.App` (paquet NuGet) | MIT |
| Icônes Lucide (police `asukey-icons.ttf`) | `src/Asukey.App/Assets/Fonts` | ISC ([LICENSE-lucide.txt](src/Asukey.App/Assets/Fonts/LICENSE-lucide.txt)) |
| Police Unbounded (titres, `asukey-titres.ttf`) | `src/Asukey.App/Assets/Fonts` | SIL OFL 1.1 ([licence](src/Asukey.App/Assets/Fonts/LICENSE-unbounded.txt)) |
| Apple Password Manager Resources (règles des mots de passe, adresses de changement) | `src/Asukey.Core/Security/password-rules.json`, `src/Asukey.Core/Tools/change-password-urls.json`, `macos/Sources/CoffreKit/ChangePasswordURLs.swift` | MIT ([licence](tools/apple/LICENSE-apple-password-manager-resources.md)) |
| Public Suffix List | `src/Asukey.Core/Bridge/public_suffix_list.dat`, `extension/psl.js` | MPL 2.0 |
| Vecteurs Wycheproof (tests seulement) | `tests/Asukey.Tests/Vectors/wycheproof_*.json` | Apache 2.0 |
| AndroidX, Material Components (Android) | `android/` (paquets NuGet) | Apache 2.0 |
| ZXing.Net (lecture des QR codes 2FA, Windows et Android) | `src/Asukey.Core`, `android/` (paquet NuGet) | Apache 2.0 |
| Police Google Sans Flex (Android) | `android/Asukey.Android/Resources/font` | SIL OFL 1.1 ([licence](tools/android/OFL-google-sans-flex.txt)) |
| Police Google Sans Code (Android) | `android/Asukey.Android/Resources/font` | SIL OFL 1.1 ([licence](tools/android/OFL-google-sans-code.txt)) |
| duo-hinge (plie le simulateur iPhone Duo pour les captures, non livré) | `ios/scripts/duo-hinge` | MIT ([licence](ios/scripts/duo-hinge/LICENSE)) |
| hash-wasm (génération des vecteurs de test, non livré) | `tools/vectors` | MIT |

Les noms et logos de services tiers (OneDrive, Google Drive, Dropbox, 1Password, Bitwarden…) appartiennent à leurs
propriétaires ; ils ne servent qu'à désigner ces services. Les logos de Google Drive et de Dropbox
(`src/Asukey.App/Assets/Services`) ne sont pas sous GPLv3 : voir les règles de chaque marque dans
[LISEZMOI.txt](src/Asukey.App/Assets/Services/LISEZMOI.txt).

Le nom « asukey » et son logo ne sont pas couverts par la GPLv3 : une version modifiée distribuée par quelqu'un
d'autre doit porter un autre nom et un autre logo, pour que personne ne la confonde avec l'asukey officiel.
