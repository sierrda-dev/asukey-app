# asukey pour macOS

Application Mac native (SwiftUI, macOS 13 Ventura ou plus récent) qui ouvre **le même fichier `.vault`** qu’asukey
pour Windows : même format (v3), même chiffrement (Argon2id + AES-256-GCM, clé secrète facultative), même fusion
quand les deux appareils modifient le coffre.

```
macos/
  Package.swift
    Sources/CoffreKit/     cœur : Argon2id, Blake2b, format du coffre, fusion, TOTP, générateur, robustesse, Sentinelle
    Sources/CoffreMac/     application SwiftUI : verrouillage, liste, fiche, éditeur, Sentinelle, réglages, Touch ID
    Tests/CoffreKitTests/  tests, dont l’ouverture de coffres créés par la version Windows (Fixtures/)
    Resources/             Info.plist, icône, droits (Hardened Runtime)
    scripts/build-app.sh   asukey.app + asukey-<version>-mac.dmg
    scripts/sync-version.sh aligne Info.plist sur Directory.Build.props (jour de sortie)
```

Publication notariée, secrets Apple et branchement `version.json` : **[docs/MAC-PUBLICATION.md](../docs/MAC-PUBLICATION.md)**.

## 1. Préparer le Mac (une seule fois)

1. Installe **Xcode** depuis l’App Store (gratuit, aucun compte développeur nécessaire), ouvre-le une fois pour
   accepter la licence. Sans Xcode, `xcode-select --install` suffit pour compiler, mais seulement pour le
   processeur de ton Mac (pas de binaire universel).

## 2. Tester puis construire

Dans le Terminal, depuis le dossier `macos` :

```bash
swift test                 # doit afficher « Executed … tests, with 0 failures »
swift run asukey           # lance l’application directement, pour l’essayer
scripts/build-app.sh       # tests + asukey.app + dist/asukey-<version>-mac.dmg
```

Les tests vérifient notamment qu’asukey sur Mac ouvre les coffres créés par la version Windows (avec et sans clé
secrète), et qu’une modification faite des deux côtés est bien fusionnée.

## 3. Publier sur GitHub (avec la version Windows)

1. Sur le Mac : `scripts/build-app.sh` (idéalement avec Developer ID + notarisation, voir
   [docs/MAC-PUBLICATION.md](../docs/MAC-PUBLICATION.md)) produit `dist/asukey-<version>-mac.dmg`.
2. Copie ce dmg dans `macos/dist` du dépôt sur le PC de publication (AirDrop, OneDrive, clé USB…), ou passe
   `-MacDmg` à `release.ps1`.
3. Sur le PC : `tools\release.ps1 -Publish` (ajoute `-RequireMac` le jour de sortie Mac). Le script joint le dmg
   à la version GitHub, inscrit `mac` + SHA-256 dans `version.json` et **signe** le tout. Sans dmg, la version
   reste Windows seulement (pas de bouton macOS sur le site).

asukey sur Mac vérifie la signature de `version.json`, télécharge le dmg puis vérifie son empreinte avant de l’ouvrir :
un fichier modifié est supprimé et rien n’est proposé.

## Sans compte Apple Developer (situation actuelle hors CI secrète)

L’application est signée « ad hoc ». Elle fonctionne normalement, mais au **premier lancement** macOS affiche
« asukey ne peut pas être ouvert car Apple ne peut pas vérifier… » :

- clic droit (ou Ctrl+clic) sur asukey dans Applications › **Ouvrir** › **Ouvrir** ;
- ou, sur macOS 15 : Réglages Système › Confidentialité et sécurité › en bas, **Ouvrir quand même**.

Ensuite, plus aucun avertissement. Touch ID et le trousseau fonctionnent avec la signature ad hoc ; après chaque
mise à jour, macOS peut redemander une fois l’accès au trousseau (clique **Toujours autoriser**).

## Avec un compte Apple Developer (99 €/an)

Une fois le compte créé : certificat **Developer ID Application** dans Xcode › Réglages › Comptes, puis

```bash
xcrun notarytool store-credentials asukey --apple-id <ton-apple-id> --team-id <TEAMID>
DEVELOPER_ID="Developer ID Application: Ton Nom (TEAMID)" NOTARY_PROFILE=asukey scripts/build-app.sh
```

Le dmg est alors signé, notarié par Apple et « agrafé » : il s’ouvre sans aucun avertissement. Détail des secrets
CI et du jour de sortie : [docs/MAC-PUBLICATION.md](../docs/MAC-PUBLICATION.md). Pour le **Mac App Store**,
il faudra en plus le bac à sable (App Sandbox) et un projet Xcode.

## Ce que fait cette version

Ouvrir ou créer un coffre ; déverrouiller par mot de passe, clé secrète (trousseau) ou Touch ID ; barre latérale
(tous, favoris, Sentinelle, catégories, coffres, tags, archives, corbeille) ; recherche ; fiche avec copie et 2FA ;
éditeur ; partage de coffres ; import / export ; Mode voyage ; kit d’urgence ; sauvegardes ; journal ; mises à jour
signées via `version.json`.

**Pièces jointes** : ouvrir, enregistrer, ajouter, retirer depuis la fiche (même chiffrement que Windows).

**Remplissage système** : le code du Credential Provider (mots de passe + assertions passkey) est dans
`Sources/CoffreAutoFill/` et compile en CI. L’appex **n’est pas** dans le dmg ad hoc : il faut un compte
Apple Developer payant pour l’embarquer — voir [docs/MAC-AUTOFILL.md](../docs/MAC-AUTOFILL.md).

**Identifiant de bundle** : `dev.sierrda.asukey` (aligné sur iOS). Les entrées trousseau de l’ancien
`com.sierrda.coffre` sont migrées automatiquement.

**Pas encore sur Mac sans compte Apple** : appex Credential Provider installable, notarisation / Developer ID.
L’extension de navigateur Mac n’existe pas encore.
