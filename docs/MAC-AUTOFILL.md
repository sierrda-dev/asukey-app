# Remplissage système macOS (Credential Provider)

Le code de l’extension **Credential Provider** (Safari et apps) est dans
`macos/Sources/CoffreAutoFill/`. Il compile en bibliothèque dans la CI
(`swift build --product CoffreAutoFill`) **sans** produire d’appex signé.

Sans **compte Apple Developer payant**, tu ne peux pas :

- enregistrer l’App Group `group.dev.sierrda.asukey` ;
- signer l’appex avec l’entitlement
  `com.apple.developer.authentication-services.autofill-credential-provider` ;
- activer asukey dans Réglages Système › Mots de passe › Options de remplissage.

Le dmg ad hoc actuel **n’embarque donc pas** l’extension. Les mots de passe et
clés d’accès restent utilisables dans l’app ; l’assertion passkey (ES256) est
déjà implémentée dans `CoffreKit` (`PasskeyCrypto`) pour le jour où l’appex
sera signé.

## Une fois le compte Developer prêt

1. Crée un projet Xcode (ou un target App Extension) **Password AutoFill** /
   Credential Provider, bundle id `dev.sierrda.asukey.autofill`.
2. Lie le module `CoffreAutoFill` + `CoffreKit` ; classe principale
   `CredentialProviderViewController`.
3. Entitlements (app + extension) :
   - App Group `group.dev.sierrda.asukey`
   - `com.apple.developer.authentication-services.autofill-credential-provider`
     (extension)
4. Embarque l’appex dans `asukey.app` (même équipe que l’app
   `dev.sierrda.asukey`).
5. Sur le Mac : Réglages Système › Mots de passe › Options… › active **asukey**.
6. Ouvre une fois le coffre dans l’app (chemin partagé via App Group /
   `AutoFillVaultPath`).

Modèles d’entitlements : `macos/Resources/AutoFill.entitlements` et
`macos/Resources/asukey-autofill.entitlements`.

## Identité et carte par défaut

Réglages › Compte permet de choisir l’identité et la carte par défaut (mêmes
champs de profil que Windows : `defaultIdentity` / `defaultCard`). Sur Mac tu
peux les **copier** tout de suite. Le remplissage automatique des formulaires
d’adresse / paiement dans Safari via un tiers reste limité par les APIs Apple
(le Credential Provider couvre mots de passe et clés d’accès).

## CI

Le job `mac-core` exécute aussi :

```bash
swift build -c release --product CoffreAutoFill
```

Cela valide la compilation du provider sans secrets de signature.
