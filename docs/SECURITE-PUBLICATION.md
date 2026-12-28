# Sécuriser la publication d'asukey

asukey n'a ni serveur ni comptes clients : les coffres restent sur les PC des utilisateurs et dans leur propre cloud.
Ce qu'un pirate pourrait viser, ce sont **les comptes de l'éditeur** qui distribuent asukey. Cette page liste ces
comptes, ce qu'un pirate pourrait y faire, et comment les protéger (0.2.0, après l'incident 1Password de novembre 2026).

## Ce qui protège déjà les utilisateurs

- **Mises à jour signées** : asukey n'installe une mise à jour que si `version.json` est signé par la clé privée de
  l'éditeur (`%APPDATA%\Coffre-publication`, jamais en ligne) et si l'empreinte de l'installateur correspond.
- **Clé publique verrouillée** : `release.ps1` refuse de publier si `ReleaseKey.cs` ne correspond pas à la clé du PC.
- **Aucun secret en ligne** : les identifiants cloud sont dans `CloudApps.Local.cs` (local, `.gitignore`), la CI
  n'utilise ni certificat ni secret, le certificat de signature des paquets reste sur le PC.
- **Microsoft Store** : paquets signés par Microsoft ; c'est l'installation conseillée.
- **Contrôle après publication** : `tools\verifier-publication.ps1` vérifie que le site et la version GitHub sont
  exactement ce qui a été signé. À lancer 5 minutes après chaque publication, puis de temps en temps.

## Comptes à protéger

Pour chacun : **passkey ou clé de sécurité** (pas de SMS), codes de récupération imprimés et rangés hors ligne,
e-mail de récupération lui-même protégé par passkey.

| Compte | Risque s'il est pris | Réglage en plus |
|---|---|---|
| **GitHub** (sierrda-dev) | Faux site, faux installateur (refusé par la mise à jour, mais pas par une installation à la main) | Settings › Password and authentication : passkey ; Settings › Sessions : vérifier ; aucun jeton d'accès personnel inutile |
| **Partner Center** (Microsoft Store) | Fausse version sur le Store, installée automatiquement | Comptes et rôles : toi seul en administrateur |
| **Chrome Web Store** (compte Google) | **Le plus grave** : extension piégée mise à jour automatiquement chez tous | Google : passkey + « Protection avancée » |
| **Edge Add-ons** (compte Microsoft) | Idem pour Edge | Compte Microsoft : passkey, sans mot de passe |
| **Firefox Add-ons** (compte Mozilla) | Idem pour Firefox | Mozilla : double authentification |
| **Google Cloud** (application Google Drive) | Modifier l'écran de consentement ou l'application OAuth | Même compte Google que ci-dessus |
| **Microsoft Entra** (application OneDrive) | Modifier l'application OAuth | Même compte Microsoft que ci-dessus |
| **o2switch**, registraire de domaine | Détourner le site ou les e-mails | Double authentification ; verrou de transfert du domaine |

## Copies de secours (hors ligne, clé USB rangée à part)

- Clé de signature des versions : `tools\signing-key.ps1 -Export`.
- `src\Asukey.Core\Sync\CloudApps.Local.cs` (identifiants cloud).
- `%APPDATA%\Coffre-publication\store-identite.json` et le certificat de signature des paquets (`.pfx`).

## En cas de doute

1. Ne publie rien. Lance `tools\verifier-publication.ps1`.
2. Change le mot de passe et révoque les sessions du compte concerné, puis vérifie ses applications autorisées.
3. Si un faux fichier a été publié : supprime la version GitHub, republie avec `release.ps1 -Publish` et préviens les
   utilisateurs (page du site, notes de version).
