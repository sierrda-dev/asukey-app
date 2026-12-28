# Remplissage dans Safari et les apps (Mac)

L'app Mac contient une petite extension, `asukey-autofill.appex`, que macOS appelle quand Safari ou une app demande
un mot de passe. Elle propose les **mots de passe**, les **clés d'accès** (macOS 14 et plus, création comprise) et les
**codes 2FA** (macOS 15 et plus). Touch ID ou le mot de passe maître est demandé à chaque fois.

macOS n'accepte cette extension que dans une app signée avec l'accord d'Apple. Une app compilée à la main ou un dmg
« ad hoc » ne l'embarque donc pas, et Réglages › Navigateur le dit.

## Activer le remplissage

1. Installe l'app signée dans Applications, ouvre-la et déverrouille ton coffre une fois.
2. Réglages d'asukey › Navigateur › **Activer…**, puis accepte dans la fenêtre de macOS.
   À la main : Réglages Système › Général › Remplissage automatique et mots de passe › **asukey**.

## Ce qui est partagé avec l'extension

L'extension est dans un bac à sable, sans accès au réseau ni au fichier du coffre. L'app lui laisse, dans un dossier commun :

| Quoi | Où | Protection |
|---|---|---|
| Copie du coffre réduite au remplissage (ni notes, ni cartes, ni historique) | `remplissage.vault` | Même chiffrement et mêmes clés que le coffre |
| Clés d'accès créées sur un site, en attente | `cles-a-ranger/` | Chiffrées avec la clé du coffre |
| Clé des données, si Touch ID est activé dans asukey | Trousseau partagé | Touch ID exigé par macOS ; un doigt ajouté l'invalide |

macOS reçoit aussi la liste des sites et des noms d'utilisateur, pour proposer les suggestions. Jamais un mot de passe.

Une clé d'accès créée dans Safari sert tout de suite sur ce Mac. Elle rejoint le coffre, donc les autres appareils, dès
qu'asukey est déverrouillé : dans l'identifiant du même site et du même compte, sinon dans un nouveau.

## Préparer la signature (une fois)

Avec le compte Apple Developer et le certificat de [MAC-PUBLICATION.md](MAC-PUBLICATION.md) :

1. [Identifiers](https://developer.apple.com/account/resources/identifiers/list) : deux App IDs explicites,
   `dev.sierrda.asukey` et `dev.sierrda.asukey.autofill`, avec **AutoFill Credential Provider** coché.
2. [Profiles](https://developer.apple.com/account/resources/profiles/list) : un profil **Developer ID** pour chacun, avec
   le certificat Developer ID Application.
3. Secrets GitHub, chaque fichier encodé avec `base64 -i NOM.provisionprofile | pbcopy` :

| Secret | Contenu |
|---|---|
| `ASUKEY_MAC_PROFILE_APP` | Profil de `dev.sierrda.asukey` |
| `ASUKEY_MAC_PROFILE_AUTOFILL` | Profil de `dev.sierrda.asukey.autofill` |

Aucun « App Group » à créer : le groupe commence par l'identifiant d'équipe (`<équipe>.dev.sierrda.asukey.partage`), et
macOS l'accepte sans déclaration. Recocher un droit ou renouveler le certificat invalide les profils : il faut les recréer.

Le workflow « DMG macOS » exige ces deux secrets pour un dmg de publication. En local :

```bash
DEVELOPER_ID="Developer ID Application: Nom (TEAMID)" NOTARY_PROFILE=asukey \
PROFILE_APP=~/app.provisionprofile PROFILE_AUTOFILL=~/remplissage.provisionprofile \
scripts/build-app.sh --publication
```

`build-app.sh` vérifie chaque profil avant de signer : avec un mauvais profil, macOS refuserait de lancer l'app.

## Le code

- `Sources/CoffreKit/AutoFillStore.swift`, `AutoFillKeychain.swift` : dossier et trousseau partagés.
- `Sources/CoffreMac/AutoFill.swift` : côté app (copie, suggestions, clés d'accès à ranger, réglage).
- `Sources/CoffreAutoFill/` : l'extension. `Sources/AutoFillHost/` : son programme.
- La CI compile l'extension et lance ses tests ; « Captures Mac » dessine sa fenêtre et rejoue un remplissage, la
  création d'une clé d'accès et une connexion avec elle, sans Safari.

Si l'extension n'apparaît pas : `pluginkit -mAvvv -p com.apple.authentication-services-credential-provider-ui` doit
la lister, et `codesign -d --entitlements - /Applications/asukey.app` montrer le droit de remplissage.

## Identité et carte par défaut

Réglages › Compte permet de choisir l'identité et la carte par défaut. Sur Mac, elles se copient : Apple ne laisse pas une
app tierce remplir les adresses et les cartes dans Safari.
