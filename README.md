# asukey 0.4.2

asukey est un **gestionnaire de mots de passe** pour Windows 11. Un gestionnaire de mots de passe range tes identifiants, tes cartes et tes notes secrètes dans un **coffre** : un fichier chiffré, c’est-à-dire brouillé de façon que seul ton mot de passe puisse le lire.

Tes données restent **sur ton ordinateur**. Tu n’as pas de compte en ligne à créer. Il n’y a pas de serveur asukey qui garde tes mots de passe.

## Télécharger et installer

Deux endroits, deux rôles :

- **La page publique** [https://sierrda-dev.github.io/asukey](https://sierrda-dev.github.io/asukey) reste le lieu d’installation Windows, et la source du fichier `version.json`. `version.json` est la petite fiche que asukey déjà installé lit pour savoir s’il existe une mise à jour.
- **Ce dépôt** ([sierrda-dev/asukey-app](https://github.com/sierrda-dev/asukey-app)) contient le code. Il n’y a **pas encore** de page « Releases » avec des installateurs à télécharger d’un clic. Les fichiers fabriqués par la CI (la compilation automatique de GitHub) sont des fichiers d’essai. Ils demandent un compte GitHub, et ils expirent.

Aucun installateur (`.exe`, `.msix`, `.apk`, `.dmg`) n’est rangé dans l’historique de ce dépôt.

### Windows 11

Choisis **une** des deux façons ci-dessous. Dans les deux cas, ton coffre reste un fichier sur ton PC.

#### 1. Microsoft Store (le plus simple)

1. Ouvre la page asukey sur le [Microsoft Store](https://apps.microsoft.com/detail/9PNJ014KZP63).
2. Clique sur **Obtenir** (ou **Installer**).
3. Quand l’installation est terminée, ouvre asukey depuis le menu Démarrer.

Ensuite, le Store met asukey à jour tout seul. Windows n’affiche pas d’avertissement d’éditeur.

#### 2. Installateur (téléchargement depuis le site)

Utilise cette voie si tu ne passes pas par le Store.

**Aujourd’hui, la page publique propose encore le fichier zip de la version 0.4.2.** L’installateur `.exe` sera le seul fichier Windows hors Store à la prochaine publication, faite sur le PC de l’éditeur. Ce dépôt ne publie pas cette version tout seul. Le zip ne sera plus proposé au téléchargement.

Quand l’installateur est en ligne :

1. Va sur la page de téléchargement : [https://sierrda-dev.github.io/asukey](https://sierrda-dev.github.io/asukey).
2. Télécharge le fichier `asukey-…-setup.exe`. Un `.exe` d’installation est un seul fichier à double-cliquer.
3. Double-clique sur ce fichier.
4. Windows demande d’approuver l’éditeur d’asukey. Réponds **Oui**. Tu ne le fais qu’une fois par ordinateur.
5. asukey s’ouvre. Tu le retrouves ensuite dans le menu Démarrer.

Si Windows affiche « Windows a protégé votre ordinateur » : clique **Informations complémentaires**, puis **Exécuter quand même**. Cette version n’est pas encore signée par une autorité reconnue par Windows.

Pour une **mise à jour** à la main, double-clique sur le nouvel installateur. Ton coffre et tes réglages sont conservés. Si asukey est déjà installé et sait lire l’installateur, il te propose en général la mise à jour tout seul.

**Si asukey 0.4.2 est déjà installé hors du Microsoft Store :** cette copie ne sait lire que l’ancien fichier zip. Dès que la prochaine version sera en ligne, elle ne pourra plus se mettre à jour toute seule. Ton coffre n’est pas effacé. Va sur la page de téléchargement, télécharge `asukey-…-setup.exe`, double-clique dessus, et réponds **Oui** si Windows le demande.

#### Fichier `.exe` : lequel télécharger

- **`asukey.exe`** est le programme lui-même, une fois asukey installé. Ce n’est pas un installateur.
- **`asukey-…-setup.exe`** est l’installateur. Il prépare les fichiers d’installation, puis lance la même installation : certificat, puis paquet MSIX signé. Un MSIX est le format d’installation Windows d’asukey.
- Les paquets MSIX de la CI sont **non signés**. Windows refuse de les installer comme l’installateur public. Ce ne sont pas des fichiers pour ton PC du quotidien.
- Le Microsoft Store reste à part : il signe son propre paquet et fait ses propres mises à jour.

Le guide pas à pas (créer le coffre, importer, navigateur, partage) est dans [docs/GUIDE.md](docs/GUIDE.md). Dans asukey, le bouton **Aide** ouvre le même guide.

### Android, Mac, extension

- **Extension Chrome, Edge, Firefox** : installe-la depuis la boutique de ton navigateur (liens plus bas, section « Pour compiler »). Les zips de la CI servent aux essais, pas à remplacer la boutique.
- **Android** : l’application n’est **pas** sur le Play Store. La CI produit un APK d’essai (`android-debug-apk`). Un APK est le fichier d’installation Android. Ce n’est pas une version Play Store. Notice : [android/LISEZMOI.md](android/LISEZMOI.md).
- **Mac** : **non publié**. Il n’y a pas de DMG public à télécharger, ni sur le site, ni dans une Release. Un DMG est le fichier d’installation Mac. Sans compte développeur Apple payant, la notarisation est bloquée : la notarisation est le contrôle d’Apple qui évite l’avertissement au premier lancement. Un fichier d’essai peut exister dans Actions (workflow manuel « DMG macOS ») : ce n’est pas une version Mac publiée. Notice : [macos/README.md](macos/README.md).

## Premiers pas, dans l’ordre

1. **Crée ton coffre.** Choisis un **mot de passe maître** : le seul mot de passe que tu dois retenir. Un exemple de forme : quatre mots au hasard, comme `tortue-orage-cuillère-Lisbonne`.
2. **Enregistre le kit d’urgence** (un PDF) et imprime-le. Il contient ta **clé de récupération**. Sans mot de passe maître ni kit d’urgence, personne ne peut rouvrir le coffre, pas même l’éditeur d’asukey.
3. **Importe tes mots de passe** si tu en as déjà ailleurs : **Réglages › Importer et exporter › Importer depuis…**. Tu peux partir de Chrome, Edge ou Firefox, ou d’un fichier exporté depuis un autre gestionnaire. Après l’import, supprime le fichier exporté : il contient souvent tes mots de passe en clair.
4. **Ajoute l’extension du navigateur** si tu veux qu’asukey remplisse les pages web. Dans asukey : menu **⋯** › **Installer l’extension de navigateur…**, choisis ton navigateur, installe l’extension depuis sa boutique, puis clique **Connecter à asukey** dans l’extension et autorise dans asukey.

L’extension fonctionne seulement si asukey est ouvert.

## Ce que tu peux faire ensuite

- **Ranger** identifiants, cartes, identités, Wi-Fi, comptes bancaires, clés d’accès à un service, documents et notes. Tu peux ajouter des champs à toi, des étiquettes, des favoris, une archive et une corbeille.
- **Remplir** une page dans Chrome, Edge, Brave ou Firefox : l’icône asukey apparaît dans le champ, tu cliques, tes identifiants s’insèrent. Rien n’est rempli sans ton clic.
- **Utiliser une passkey** : une passkey (aussi appelée clé d’accès) permet de se connecter sans taper de mot de passe. Le site garde un cadenas ; asukey garde la clé qui va avec. Sur Windows 11 à jour, tu peux aussi faire d’asukey le gestionnaire de passkeys de Windows (**Réglages › Passkeys**).
- **Lire un code 2FA** : un code 2FA est un nombre à 6 chiffres (parfois 10) qui change toutes les 30 secondes. Il s’ajoute au mot de passe pour prouver que c’est bien toi.
- **Chercher sans ouvrir la grande fenêtre** : **Ctrl+Maj+Espace** ouvre une petite recherche. **Ctrl+Maj+Entrée** tape l’identifiant et le mot de passe dans l’application où tu étais.
- **Déverrouiller plus vite** avec Windows Hello (visage, empreinte ou code PIN), ou avec une clé de sécurité USB. Le mot de passe maître reste demandé de temps en temps.
- **Vérifier ta sécurité** avec la **Sentinelle** : elle signale les mots de passe faibles, réutilisés, anciens, ou déjà vus dans une fuite publique. La vérification des fuites est facultative et désactivée au départ.
- **Synchroniser** le même coffre entre tes ordinateurs, par OneDrive, Google Drive, Dropbox, un dossier WebDAV ou un dossier déjà synchronisé. Le fichier part déjà chiffré : le service de stockage ne peut pas le lire.
- **Partager un coffre** avec ta famille ou ton équipe, via un dossier synchronisé. Chaque personne ouvre le fichier avec sa propre clé.
- **Préparer un accès d’urgence** : un proche qui utilise asukey peut, le moment venu, ouvrir une copie de ton coffre grâce à un fichier de secours que tu lui as remis.

D’autres fonctions existent (pièces jointes chiffrées, sauvegardes automatiques, mode voyage, envoi sécurisé, clés SSH). Le détail est dans le guide et dans la liste des documents plus bas.

## Où en sont les autres appareils

| Appareil | État aujourd’hui |
|---|---|
| Windows 11 | Publié. Microsoft Store, ou fichier zip 0.4.2 sur la page de téléchargement. L’installateur EXE est le seul fichier Windows prévu à la prochaine publication. |
| Extension Chrome, Edge, Firefox | Publiée dans les boutiques des navigateurs. Elle parle seulement à asukey installé sur le même PC. |
| Android | Le code est dans ce dépôt. L’application n’est **pas** encore sur le Play Store. Notice : [android/LISEZMOI.md](android/LISEZMOI.md). |
| Mac | En préparation, **non publiée**. Pas de DMG public. Notarisation bloquée sans compte Apple payant. Notice : [macos/README.md](macos/README.md). |
| iPhone | Version de test dans le dépôt, **non publiée**. Notice : [ios/LISEZMOI.md](ios/LISEZMOI.md). |

Sur Mac, sans compte développeur Apple payant, il n’y a aujourd’hui ni notarisation ni extension de remplissage installable dans le système.

## Comment le coffre est protégé (en une minute)

- Le fichier est chiffré avec **AES-256-GCM** : une méthode standard qui brouille le contenu et détecte s’il a été modifié.
- Ton mot de passe maître est transformé avec **Argon2id** : un calcul volontairement lent, pour qu’il soit très coûteux d’essayer des millions de mots de passe.
- Une **clé secrète** facultative s’ajoute au mot de passe maître. Si quelqu’un vole seulement le fichier, il lui manque encore cette clé.
- Le presse-papiers peut être effacé tout seul. La fenêtre peut être masquée dans les captures d’écran. asukey se verrouille après un temps d’inactivité, et quand tu verrouilles Windows.

Le détail technique est dans [docs/SECURITY.md](docs/SECURITY.md). asukey n’a pas encore fait l’objet d’un audit de sécurité indépendant. Garde une autre copie de tes mots de passe importants le temps de vérifier que tout fonctionne pour toi.

## Licence

asukey est un logiciel libre sous licence **GNU GPL version 3** ([LICENSE](LICENSE)). Tu peux l’utiliser, l’étudier, le modifier et le redistribuer, à condition que les versions redistribuées restent sous la même licence avec leur code source. Composants tiers : [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Le nom et le logo « asukey » ne sont pas couverts : une version modifiée doit porter un autre nom.

## Contribuer, ou signaler une faille

- Contributions : [CONTRIBUTING.md](CONTRIBUTING.md)
- **Faille de sécurité** : signalement privé, voir [SECURITY.md](SECURITY.md). N’ouvre pas d’issue publique pour une faille.

## Pour compiler (développeurs)

Prérequis : Windows 11, Visual Studio 2022 17.14+ (ou 2026) avec la charge « Développement d’applications WinUI », SDK .NET 10.

```powershell
git clone https://github.com/sierrda-dev/asukey-app.git ; cd asukey-app
dotnet run --project tests/Asukey.Tests          # tests du cœur
# Application : ouvrir asukey.sln, projet de démarrage Asukey.App, plateforme x64, F5
dotnet publish src/Asukey.App -c Release -r win-x64 -p:Platform=x64 -p:GenerateAppxPackageOnBuild=true   # paquet MSIX
```

| Composant | Dossier | Technologie |
|---|---|---|
| Application Windows 11 | `src/Asukey.App` | WinUI 3 (Windows App SDK 1.8), .NET 10 LTS, MSIX, Mica |
| Cœur (chiffrement, coffre, partage, imports…) | `src/Asukey.Core` | .NET 10, **aucune dépendance externe** |
| Application macOS (en préparation, non publiée) | `macos` | SwiftUI, macOS 13+, même format de coffre |
| Application Android (code présent, pas encore sur le Play Store) | `android` | .NET pour Android, interface Material 3 |
| Application iPhone (version de test, non publiée) | `ios` | SwiftUI |
| Extension Chrome / Edge / Firefox | `extension` | Manifest V3 |
| Tests | `tests`, `macos/Tests` | tests du cœur, tests JavaScript, `swift test` pour le Mac — tout lancer : `tools\tests.ps1` |

Distribuer une version : `powershell -ExecutionPolicy Bypass -File tools\release.ps1` (installateur EXE seulement) ou avec `-Publish` (version GitHub du **site** `sierrda-dev/asukey` et `version.json`). `-Publish` joint l’EXE. Le zip n’est plus un fichier public. Détails : [docs/DISTRIBUTION.md](docs/DISTRIBUTION.md).

La CI GitHub Actions (`.github/workflows/ci.yml`) compile, teste, et publie des fichiers d’essai à chaque envoi sur `main` et à chaque pull request : APK Android Debug, paquets Windows non signés, paquets d’extension. Elle vérifie aussi que l’enveloppe EXE se fabrique, sans publier d’installateur. Le DMG Mac n’est **pas** produit par cette CI : le workflow « DMG macOS » se lance à la main, et une sortie publique attend la notarisation. Détails : [docs/COMPILER.md](docs/COMPILER.md).

Pour développer l’extension : `chrome://extensions` → Mode développeur → « Charger l’extension non empaquetée » → dossier `extension`.

## Compatibilité

asukey 0.0.7 ouvre les coffres de la version Electron 2.x (formats 1 et 2) et les convertit au format 3. Les coffres partagés et l’extension utilisent le même protocole.

## Documents

[Guide de démarrage](docs/GUIDE.md) · [Sécurité, en langage simple puis technique](docs/SECURITY.md) · [Confidentialité](docs/PRIVACY.md) · [Conditions](docs/TERMS.md) · [Accessibilité](docs/ACCESSIBILITY.md) · [Journal des versions](docs/CHANGELOG.md) · [Feuille de route](docs/ROADMAP.md) · [Compiler et vérifier](docs/COMPILER.md) · [Distribution et signature](docs/DISTRIBUTION.md) · [Fiche Chrome Web Store](docs/WEBSTORE.md)
