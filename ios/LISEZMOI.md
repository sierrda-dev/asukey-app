# asukey pour iPhone — 0.0.1 (version de test)

Le même coffre que sur le PC, ouvert depuis OneDrive, Dropbox ou iCloud Drive, avec Face ID et le design Liquid Glass d'iOS 26.
Le cœur (chiffrement, format du coffre, synchronisation) est le module CoffreKit de `../macos`, compatible octet pour octet avec la version Windows.

Cette version n'est pas publiée : elle s'installe depuis Xcode sur ton iPhone.

## Ce qu'il faut

- Un Mac avec **Xcode 26** (ou plus récent).
- Un iPhone sous **iOS 26**, et son câble.
- Ton identifiant Apple (compte gratuit) : il suffit pour la version **asukey**.
- La version **asukey + remplissage** demande un compte **Apple Developer payant** (99 $ par an) : Apple réserve le remplissage automatique des mots de passe aux comptes payants.

## Installer sur ton iPhone (compte gratuit)

1. Garde la structure du dossier : `ios` et `macos` côte à côte (le projet utilise `../macos`).
2. Ouvre `ios/asukey.xcodeproj` dans Xcode. Au premier lancement, Xcode résout le module CoffreKit (quelques secondes).
3. **Xcode › Réglages › Comptes** : ajoute ton identifiant Apple s'il n'y est pas.
4. Dans le navigateur de gauche, clique sur le projet **asukey**, puis sur la cible **asukey-iOS** › onglet **Signing & Capabilities** :
   - **Team** : choisis ton nom (Personal Team).
   - Si Xcode signale que l'identifiant `dev.sierrda.asukey` est déjà pris, remplace-le par exemple par `dev.sierrda.asukey.erc`.
5. Branche l'iPhone, déverrouille-le et touche « Se fier à cet ordinateur ».
6. Sur l'iPhone : **Réglages › Confidentialité et sécurité › Mode développeur** › active-le (l'iPhone redémarre).
7. En haut de Xcode, choisis le schéma **asukey** et ton iPhone, puis **▶︎ (Cmd+R)**.
8. Première ouverture : l'iPhone refuse une app d'un « développeur non approuvé ». Va dans **Réglages › Général › VPN et gestion de l'appareil**, touche ton identifiant Apple, puis **Faire confiance**.

Avec un compte gratuit, l'app cesse de s'ouvrir au bout de **7 jours** : rebranche l'iPhone et relance ▶︎ depuis Xcode (le coffre et les réglages sont conservés).

Le schéma lance l'app en configuration **Release** : sans optimisation, la dérivation Argon2id du mot de passe maître prendrait plusieurs secondes.

## Ouvrir ton coffre du PC

1. Sur le PC, ton fichier `.vault` doit être dans un dossier synchronisé (par exemple `OneDrive\Documents\Coffre`).
2. Sur l'iPhone, installe l'app **OneDrive** (ou Dropbox) et connecte-toi. Dans l'app **Fichiers**, OneDrive doit apparaître dans « Emplacements » (sinon : Fichiers › ⋯ › Modifier › active OneDrive).
3. Dans asukey : **Ouvrir mon coffre** › choisis le fichier `.vault` › mot de passe maître (et clé secrète la première fois si ton coffre en a une).
4. asukey propose ensuite Face ID.

Les modifications faites sur l'iPhone sont écrites dans le même fichier : OneDrive les envoie au PC, et inversement (fusion élément par élément, comme entre deux PC).

## Version « asukey + remplissage » (compte Apple Developer payant)

1. Cibles **asukey-iOS-remplissage** et **AutoFill** › **Signing & Capabilities** : choisis l'équipe payante.
2. Si Xcode signale que le groupe d'apps `group.dev.sierrda.asukey` est pris, change-le dans `Config/asukeyAutoFill.entitlements`, `Config/AutoFill.entitlements` et `Shared/Platform.swift` (`AppGroup.id`).
3. Choisis le schéma **asukey + remplissage** et lance ▶︎. Elle remplace la version gratuite (même identifiant d'app) ; ouvre ton coffre une fois.
4. Sur l'iPhone : **Réglages › Général › Remplissage automatique et mots de passe** › active **asukey**.
5. Dans Safari ou une app, touche un champ de connexion : asukey propose les identifiants du site au-dessus du clavier, ou touche l'icône de clé › asukey.

Le remplissage automatique lit le coffre en lecture seule, après Face ID. Il ne connaît que la liste des sites et des noms d'utilisateur fournie à iOS ; les mots de passe restent dans le coffre chiffré.

## Contenu de 0.0.1

- Écran d'accueil, écran de verrouillage (photo du profil ou logo, Face ID, mot de passe maître, clé secrète).
- Onglets en verre : Coffre (même rubriques que la barre latérale Windows : tous les éléments, favoris, catégories, coffres, tags, archives, supprimés récemment), Favoris, Générateur, Réglages, Recherche.
- Fiche d'un élément : champs avec copie d'un toucher, mots de passe masqués, robustesse, codes 2FA, notes, tags.
- Création et modification de tous les types d'éléments, champs personnalisés, générateur de mots de passe (aléatoire, mémorisable, code PIN).
- Favoris, archives, corbeille (restaurer, supprimer définitivement).
- Presse-papiers : les secrets copiés s'effacent après le délai choisi et ne passent pas sur les autres appareils Apple.
- Verrouillage automatique en arrière-plan, contenu masqué dans le sélecteur d'apps.
- Synchronisation toutes les 5 secondes et en tirant la liste vers le bas.

Pas encore sur iPhone : coffres partagés (leurs éléments n'apparaissent pas encore), passkeys, pièces jointes, Sentinelle, sauvegardes, Mode voyage, réglages du profil.
