# asukey 1.0.1

asukey est un **gestionnaire de mots de passe** pour Windows 11. Un gestionnaire de mots de passe range tes identifiants, tes cartes et tes notes secrètes dans un **coffre** : un fichier chiffré, c’est-à-dire brouillé de façon que seul ton mot de passe puisse le lire.

Tes données restent **sur ton ordinateur**. Tu n’as pas de compte en ligne à créer. Il n’y a pas de serveur asukey qui garde tes mots de passe.

**[Installer depuis le Microsoft Store](https://apps.microsoft.com/detail/9PNJ014KZP63)** · [Installateur sur GitHub](https://github.com/sierrda-dev/asukey/releases/latest) · [asukey.com](https://asukey.com) · [Guide de démarrage](docs/GUIDE.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/captures/fiche-sombre.png">
  <img src="docs/captures/fiche-clair.png" width="100%" alt="asukey pour Windows : la liste des éléments, une fiche ouverte, et Suki qui prévient que ce mot de passe a fuité">
</picture>

## Nouveautés de la 1.0

- **Suki, la mascotte.** La serrure d’asukey avec deux petits yeux, dans une pilule sur l’accueil et en tête d’une fiche qui a un problème. Ailleurs, elle est en bas à droite : clique sur elle et elle te donne le conseil du moment. Tout est calculé sur ton ordinateur, et tu peux la masquer dans **Réglages › Apparence**.
- **Un nouveau style partout.** Boutons, menus et champs deviennent des capsules, avec moins de cadres. L’app existe en clair et en sombre.
- **Un premier démarrage guidé.** Suki pose une question par écran, du mot de passe maître à l’import, puis montre ce qui est prêt.
- **Changer un mot de passe pas à pas.** Copie le nouveau, change-le sur le site, puis confirme. asukey garde l’ancien jusque-là, et tu peux reprendre plus tard.
- **Une Sentinelle plus claire.** Tu vois combien de comptes sont en ordre, et lequel changer d’abord.
- **Une recherche plus rapide.** Copie l’identifiant ou le mot de passe directement depuis les résultats.
- **Plusieurs éléments à la fois.** Clique sur leur icône pour les cocher, puis déplace-les, étiquette-les ou archive-les ensemble.
- **L’extension du navigateur au même style**, avec les conseils de Suki.

Le détail de chaque version est dans le [journal des versions](docs/CHANGELOG.md).

## asukey en images

<table>
<tr>
<td width="50%" valign="top">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/captures/demarrage-sombre.png">
  <img src="docs/captures/demarrage-clair.png" width="100%" alt="Fin du premier démarrage : Suki annonce que tout est prêt, avec la liste de ce qui est activé">
</picture>
<br><b>Premier démarrage</b> : Suki te guide, puis fait le bilan.
</td>
<td width="50%" valign="top">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/captures/verrouillage-sombre.png">
  <img src="docs/captures/verrouillage-clair.png" width="100%" alt="Écran verrouillé : la photo de profil, au-dessus du champ du mot de passe maître">
</picture>
<br><b>Écran verrouillé</b> : mot de passe maître ou Windows Hello.
</td>
</tr>
<tr>
<td width="50%" valign="top">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/captures/sentinelle-sombre.png">
  <img src="docs/captures/sentinelle-clair.png" width="100%" alt="La Sentinelle : 6 comptes sur 11 en ordre, et la liste des mots de passe à changer">
</picture>
<br><b>Sentinelle</b> : ce qui est en ordre, et quoi changer d’abord.
</td>
<td width="50%" valign="top">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/captures/changer-sombre.png">
  <img src="docs/captures/changer-clair.png" width="100%" alt="Changer un mot de passe, première étape : copier le nouveau mot de passe">
</picture>
<br><b>Changer un mot de passe</b> : une étape à la fois.
</td>
</tr>
</table>

L’extension, dans Chrome, Edge, Brave et Firefox :

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/captures/extension-sombre.png">
  <img src="docs/captures/extension-clair.png" width="480" alt="La fenêtre de l’extension : une fiche, et Suki qui signale un mot de passe utilisé sur deux sites">
</picture>

Les captures montrent un coffre d’exemple : les noms, les adresses et les mots de passe sont inventés.

## Télécharger et installer

Sur Windows 11, tu installes asukey de deux façons : par le **Microsoft Store** ou par **GitHub**.

Ce dépôt ([sierrda-dev/asukey-app](https://github.com/sierrda-dev/asukey-app)) contient le code. Les fichiers fabriqués par la CI (la compilation automatique de GitHub) sont des fichiers d’essai : ils demandent un compte GitHub, et ils expirent. Aucun installateur (`.exe`, `.msix`, `.apk`, `.dmg`) n’est rangé dans l’historique de ce dépôt.

### Windows 11

Choisis **une** des deux façons ci-dessous. Dans les deux cas, ton coffre reste un fichier sur ton PC.

#### 1. Microsoft Store (le plus simple)

1. Ouvre la page asukey sur le [Microsoft Store](https://apps.microsoft.com/detail/9PNJ014KZP63).
2. Clique sur **Obtenir** (ou **Installer**).
3. Quand l’installation est terminée, ouvre asukey depuis le menu Démarrer.

Ensuite, le Store met asukey à jour tout seul. Windows n’affiche pas d’avertissement d’éditeur.

#### 2. GitHub

Utilise cette voie si tu ne passes pas par le Store.

1. Ouvre la page des versions d’asukey sur GitHub : [github.com/sierrda-dev/asukey/releases/latest](https://github.com/sierrda-dev/asukey/releases/latest).
2. Dans **Assets**, télécharge le fichier `asukey-…-setup.exe`. C’est l’installateur : un seul fichier à double-cliquer.
3. Double-clique sur ce fichier.
4. Windows demande d’approuver l’éditeur d’asukey. Réponds **Oui**. Tu ne le fais qu’une fois par ordinateur.
5. asukey s’ouvre. Tu le retrouves ensuite dans le menu Démarrer.

Si Windows affiche « Windows a protégé votre ordinateur » : clique **Informations complémentaires**, puis **Exécuter quand même**. Cette version n’est pas encore signée par une autorité reconnue par Windows.

Ensuite, asukey te propose lui-même les nouvelles versions. Tu peux aussi le mettre à jour à la main : télécharge le nouvel installateur sur la même page GitHub et double-clique dessus. Ton coffre et tes réglages sont conservés.

#### Fichier `.exe` : lequel télécharger

- **`asukey.exe`** est le programme lui-même, une fois asukey installé. Ce n’est pas un installateur.
- **`asukey-…-setup.exe`** est l’installateur. Il prépare les fichiers d’installation, puis lance la même installation : certificat, puis paquet MSIX signé. Un MSIX est le format d’installation Windows d’asukey.
- Les paquets MSIX de la CI sont **non signés**. Windows refuse de les installer comme l’installateur public. Ce ne sont pas des fichiers pour ton PC du quotidien.
- Le Microsoft Store reste à part : il signe son propre paquet et fait ses propres mises à jour.

Le guide pas à pas (créer le coffre, importer, navigateur, partage) est dans [docs/GUIDE.md](docs/GUIDE.md). Dans asukey, le bouton **Aide** ouvre le même guide.

### Android, Mac, extension

- **Extension Chrome, Edge, Firefox** : installe-la depuis la boutique de ton navigateur : [Chrome Web Store](https://chromewebstore.google.com/detail/enifbmdemcmalcmdpbhpjjenhoaepmhc) (aussi pour Brave), [Edge Add-ons](https://microsoftedge.microsoft.com/addons/detail/logfbppofeiooccdndjnipidfghlnnbp) ou [Firefox Add-ons](https://addons.mozilla.org/firefox/addon/asukey-mots-de-passe/). Les zips de la CI servent aux essais, pas à remplacer la boutique.
- **Android** : l’application n’est **pas** sur le Play Store. La CI produit un APK d’essai (`android-debug-apk`). Un APK est le fichier d’installation Android. Ce n’est pas une version Play Store. Notice : [android/LISEZMOI.md](android/LISEZMOI.md).
- **Mac** : **non publié**. Il n’y a pas de DMG public à télécharger, ni sur le site, ni dans une Release. Un DMG est le fichier d’installation Mac. Sans compte développeur Apple payant, la notarisation est bloquée : la notarisation est le contrôle d’Apple qui évite l’avertissement au premier lancement. Un fichier d’essai peut exister dans Actions (workflow manuel « DMG macOS ») : ce n’est pas une version Mac publiée. Notice : [macos/README.md](macos/README.md).

## Premiers pas, dans l’ordre

Au premier lancement, Suki te pose ces questions une par une. Tu peux passer les questions facultatives : tu les retrouveras dans les Réglages.

1. **Crée ton coffre.** Choisis un **mot de passe maître** : le seul mot de passe que tu dois retenir. Un exemple de forme : quatre mots au hasard, comme `tortue-orage-cuillère-Lisbonne`.
2. **Enregistre le kit d’urgence** (un PDF) et imprime-le. Il contient ta **clé de récupération**. Sans mot de passe maître ni kit d’urgence, personne ne peut rouvrir le coffre, pas même l’éditeur d’asukey. L’écran de création permet de continuer sans enregistrer le PDF. La Sentinelle signale alors la clé manquante. Tu peux le créer plus tard dans **Réglages › Sécurité**.
3. **Importe tes mots de passe** si tu en as déjà ailleurs : **Réglages › Importer et exporter › Importer depuis…**. Tu peux partir de Chrome, Edge ou Firefox, ou d’un fichier exporté depuis un autre gestionnaire. Après l’import, supprime le fichier exporté : il contient souvent tes mots de passe en clair.
4. **Ajoute l’extension du navigateur** si tu veux qu’asukey remplisse les pages web. Dans asukey : **Réglages › Navigateur › Installer…**, choisis ton navigateur, installe l’extension depuis sa boutique, puis clique **Connecter à asukey** dans l’extension et autorise dans asukey.

L’extension fonctionne seulement si asukey est ouvert.

## Ce que tu peux faire ensuite

- **Ranger** identifiants, cartes, identités, Wi-Fi, comptes bancaires, clés d’accès à un service, documents et notes. Tu peux ajouter des champs à toi, des étiquettes, des favoris, une archive et une corbeille.
- **Remplir** une page dans Chrome, Edge, Brave ou Firefox : l’icône asukey apparaît dans le champ, tu cliques, tes identifiants s’insèrent. Rien n’est rempli sans ton clic.
- **Utiliser une passkey** : une passkey (aussi appelée clé d’accès) permet de se connecter sans taper de mot de passe. Le site garde un cadenas ; asukey garde la clé qui va avec. Sur Windows 11 à jour, tu peux aussi faire d’asukey le gestionnaire de passkeys de Windows (**Réglages › Clés d’accès**).
- **Lire un code 2FA** : un code 2FA est un nombre à 6 chiffres (parfois 10) qui change toutes les 30 secondes. Il s’ajoute au mot de passe pour prouver que c’est bien toi. Pour l’ajouter, asukey lit le QR code du site à l’écran.
- **Retrouver l’essentiel sur l’accueil** : tes favoris, ce que tu as ouvert récemment, et les champs que tu épingles, à copier d’un clic. **Personnaliser l’accueil** choisit ce qui s’affiche.
- **Appeler Suki depuis n’importe quelle application** : **Ctrl+Maj+Espace**, ou un clic sur l’icône d’asukey près de l’heure. Écris « code » et le nom d’un site, « un mot de passe solide » ou « ajoute une carte » : Entrée copie ou ouvre. **Ctrl+Maj+Entrée** tape l’identifiant et le mot de passe dans l’application où tu étais.
- **Déverrouiller plus vite** avec Windows Hello (visage, empreinte ou code PIN), ou avec une clé de sécurité USB. Le mot de passe maître reste demandé de temps en temps.
- **Vérifier ta sécurité** avec la **Sentinelle** : elle montre combien de comptes sont en ordre, et signale les mots de passe faibles, réutilisés, anciens, ou déjà vus dans une fuite publique. Elle t’accompagne ensuite pour les changer, une étape à la fois. La vérification des fuites est facultative et désactivée au départ.
- **Synchroniser** le même coffre entre tes ordinateurs, par OneDrive, Google Drive, Dropbox, un dossier WebDAV ou un dossier déjà synchronisé. Le fichier part déjà chiffré : le service de stockage ne peut pas le lire.
- **Partager un coffre** avec ta famille ou ton équipe, via un dossier synchronisé. Chaque personne ouvre le fichier avec sa propre clé.
- **Préparer un accès d’urgence** : un proche qui utilise asukey peut, le moment venu, ouvrir une copie de ton coffre grâce à un fichier de secours que tu lui as remis.

D’autres fonctions existent (pièces jointes chiffrées, sauvegardes automatiques, mode voyage, envoi sécurisé, clés SSH). Le détail est dans le guide et dans la liste des documents plus bas.

## Où en sont les autres appareils

| Appareil | État aujourd’hui |
|---|---|
| Windows 11 | Publié. Microsoft Store, ou installateur `asukey-…-setup.exe` sur [GitHub](https://github.com/sierrda-dev/asukey/releases/latest). |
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
