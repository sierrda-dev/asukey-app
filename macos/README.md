# asukey pour macOS

asukey pour Mac ouvre **le même fichier `.vault`** que la version Windows. Un fichier `.vault` est le coffre : tes mots de passe y sont chiffrés, c’est-à-dire brouillés, et seul ton mot de passe maître peut les lire.

**La version Mac n’est pas encore publiée.** Il n’y a pas de DMG public à télécharger. Un fichier d’essai fabriqué à la main dans GitHub Actions n’est pas une sortie Mac. Sans compte développeur Apple payant, la notarisation reste bloquée. Cette page sert à comprendre l’état actuel et, pour les développeurs, à compiler.

Application native (SwiftUI), macOS 13 Ventura ou plus récent. Même format de coffre, même chiffrement, même fusion quand le PC et le Mac modifient le coffre.

## Ce qui est vrai aujourd’hui

- Tu peux compiler et essayer l’application sur ton Mac (voir plus bas).
- **Sans compte développeur Apple payant**, situation actuelle pour une sortie publique :
  - pas de **notarisation** : la notarisation est le contrôle d’Apple qui évite l’avertissement au premier lancement ;
  - pas d’**extension de remplissage installable** dans Réglages Système › Mots de passe. Le code de cette extension est dans le dépôt et compile, mais il n’est pas dans le fichier d’installation d’essai.
- Touch ID et le trousseau peuvent fonctionner avec une signature d’essai. Après une mise à jour, macOS peut redemander une fois l’accès au trousseau.
- L’extension de navigateur pour Mac n’existe pas encore.

Détail du remplissage système : [docs/MAC-AUTOFILL.md](../docs/MAC-AUTOFILL.md). Publication, le jour où un compte Apple sera en place : [docs/MAC-PUBLICATION.md](../docs/MAC-PUBLICATION.md).

## Si tu ouvres une version d’essai non notariée

macOS peut afficher « asukey ne peut pas être ouvert car Apple ne peut pas vérifier… » :

1. Clic droit (ou Ctrl+clic) sur asukey dans Applications › **Ouvrir** › **Ouvrir**.
2. Ou, sur macOS 15 : Réglages Système › Confidentialité et sécurité › en bas, **Ouvrir quand même**.

Ensuite, l’avertissement ne revient en principe plus.

## Ce que fait cette version dans le code

Ouvrir ou créer un coffre ; déverrouiller par mot de passe, clé secrète ou Touch ID ; liste, recherche, fiche, éditeur ; Sentinelle ; partage de coffres ; import / export ; mode voyage ; kit d’urgence ; sauvegardes ; pièces jointes (ouvrir, enregistrer, ajouter, retirer).

**Pas encore, pour une installation publique sans compte Apple :** extension de remplissage installable, notarisation, extension de navigateur Mac.

## Pour compiler (développeurs)

```
macos/
  Package.swift
    Sources/CoffreKit/     cœur : format du coffre, fusion, 2FA, générateur, Sentinelle
    Sources/CoffreMac/     application SwiftUI
    Sources/CoffreAutoFill/ code du remplissage système (compile, sans extension signée dans le dmg d’essai)
    Tests/CoffreKitTests/  tests, dont l’ouverture de coffres créés par Windows
    scripts/build-app.sh   asukey.app + asukey-<version>-mac.dmg
```

### 1. Préparer le Mac (une seule fois)

1. Installe **Xcode** depuis l’App Store (gratuit pour compiler en local), ouvre-le une fois pour accepter la licence. Sans Xcode, `xcode-select --install` suffit pour compiler, mais seulement pour le processeur de ton Mac.

### 2. Tester puis construire

Dans le Terminal, depuis le dossier `macos` :

```bash
swift test                 # doit afficher « Executed … tests, with 0 failures »
swift run asukey           # lance l’application directement, pour l’essayer
scripts/build-app.sh       # tests + asukey.app + dist/asukey-<version>-mac.dmg
```

### 3. Joindre un dmg à une publication Windows

Tant qu’aucun dmg n’est fourni, la publication reste Windows seulement (pas de bouton macOS sur le site). Le jour d’une sortie Mac : [docs/MAC-PUBLICATION.md](../docs/MAC-PUBLICATION.md).

Une signature Developer ID et une notarisation demandent un **compte Apple Developer payant**. Ce compte n’est pas requis pour compiler et essayer en local. Il n’est pas en place aujourd’hui pour une sortie publique sans avertissement.
