# asukey pour macOS

Application Mac native (SwiftUI, macOS 13 Ventura ou plus récent) qui ouvre **le même fichier `.vault`** qu'asukey
pour Windows : même format (v3), même chiffrement (Argon2id + AES-256-GCM, clé secrète facultative), même fusion
quand les deux appareils modifient le coffre.

```
macos/
  Package.swift
  Sources/CoffreKit/     cœur : Argon2id, Blake2b, format du coffre, fusion, TOTP, générateur, robustesse, Sentinelle
  Sources/CoffreMac/     application SwiftUI : verrouillage, liste, fiche, éditeur, Sentinelle, réglages, Touch ID
  Tests/CoffreKitTests/  tests, dont l'ouverture de coffres créés par la version Windows (Fixtures/)
  Resources/             Info.plist, icône, droits (Hardened Runtime)
  scripts/build-app.sh   asukey.app + asukey-<version>-mac.dmg
```

## 1. Préparer le Mac (une seule fois)

1. Installe **Xcode** depuis l'App Store (gratuit, aucun compte développeur nécessaire), ouvre-le une fois pour
   accepter la licence. Sans Xcode, `xcode-select --install` suffit pour compiler, mais seulement pour le
   processeur de ton Mac (pas de binaire universel).

## 2. Tester puis construire

Dans le Terminal, depuis le dossier `macos` :

```bash
swift test                 # doit afficher « Executed … tests, with 0 failures »
swift run asukey           # lance l'application directement, pour l'essayer
scripts/build-app.sh       # tests + asukey.app + dist/asukey-0.1.5-mac.dmg
```

Les tests vérifient notamment qu'asukey sur Mac ouvre les coffres créés par la version Windows (avec et sans clé
secrète), et qu'une modification faite des deux côtés est bien fusionnée.

## 3. Publier sur GitHub (avec la version Windows)

1. Sur le Mac : `scripts/build-app.sh` produit `dist/asukey-0.1.5-mac.dmg`.
2. Copie ce dmg dans le dossier **Téléchargements** de ton PC (AirDrop vers iPhone puis PC, OneDrive, clé USB…).
3. Sur le PC : `tools\release.ps1 -Publish`. Le script trouve le dmg, le joint à la version GitHub, inscrit son
   empreinte SHA-256 dans `version.json` et **signe** le tout avec la clé de signature des versions. Sans dmg, la
   version est publiée pour Windows seulement (le site n'affiche alors pas le bouton macOS).

asukey sur Mac vérifie la signature de `version.json`, télécharge le dmg puis vérifie son empreinte avant de l'ouvrir :
un fichier modifié est supprimé et rien n'est proposé.

## Sans compte Apple Developer (situation actuelle)

L'application est signée « ad hoc ». Elle fonctionne normalement, mais au **premier lancement** macOS affiche
« asukey ne peut pas être ouvert car Apple ne peut pas vérifier… » :

- clic droit (ou Ctrl+clic) sur asukey dans Applications › **Ouvrir** › **Ouvrir** ;
- ou, sur macOS 15 : Réglages Système › Confidentialité et sécurité › en bas, **Ouvrir quand même**.

Ensuite, plus aucun avertissement. Touch ID et le trousseau fonctionnent avec la signature ad hoc ; après chaque
mise à jour, macOS peut redemander une fois l'accès au trousseau (clique **Toujours autoriser**).

## Avec un compte Apple Developer (plus tard, 99 €/an)

Une fois le compte créé : certificat **Developer ID Application** dans Xcode › Réglages › Comptes, puis

```bash
xcrun notarytool store-credentials coffre --apple-id <ton-apple-id> --team-id <TEAMID>   # une fois
DEVELOPER_ID="Developer ID Application: Ton Nom (TEAMID)" NOTARY_PROFILE=coffre scripts/build-app.sh
```

Le dmg est alors signé, notarisé par Apple et « agrafé » : il s'ouvre sans aucun avertissement. Pour le **Mac App
Store**, il faudra en plus le bac à sable (App Sandbox) et un projet Xcode : c'est l'étape suivante, quand le compte
existera.

## Ce que fait cette première version

Ouvrir ou créer un coffre ; déverrouiller par mot de passe, clé secrète (mémorisée dans le trousseau) ou Touch ID ;
barre latérale (tous les éléments, favoris, Sentinelle, catégories, coffres, tags, corbeille) ; recherche ; fiche avec
copie au clic et code 2FA ; création et modification des éléments (champs de chaque catégorie, champs personnalisés,
notes, tags, générateur) ; corbeille ; Sentinelle ; verrouillage automatique et à la veille ; presse-papiers effacé
automatiquement ; synchronisation par fichier avec fusion ; mises à jour depuis le site.

**Sécurité (0.1.5)** : mises à jour signées, alerte si le fichier du coffre est remplacé par une ancienne copie,
Argon2id réglé selon la puissance du Mac (jusqu'à 256 Mio, coffres plus anciens ré-enveloppés au déverrouillage),
vérification facultative des fuites (Have I Been Pwned, k-anonymat) dans la Sentinelle.

**Pas encore** : extension de navigateur, passkeys, pièces jointes, coffres partagés, envois, import/export, Mode
voyage, profil. Ces données sont **conservées intactes** dans le fichier (le Mac ne retire jamais un champ qu'il ne
connaît pas) et restent utilisables depuis Windows.
