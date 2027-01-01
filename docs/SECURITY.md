# Sécurité d'asukey

Cette page a deux lectures. D’abord, ce que tu peux retenir sans jargon. Ensuite, le détail technique pour qui veut vérifier.

## En clair

Ton coffre est un fichier chiffré. **Chiffré** veut dire brouillé : sans ton mot de passe maître, le fichier ne révèle pas tes mots de passe.

Le **mot de passe maître** est le seul mot de passe que tu retiens. asukey le transforme en clé, avec un calcul volontairement lent (Argon2id), pour qu’il soit très coûteux d’essayer des millions de possibilités.

Le contenu lui-même est protégé par AES-256-GCM, une méthode standard qui brouille les données et détecte si le fichier a été modifié.

Tu peux ajouter une **clé secrète** : une deuxième clé, rangée sur tes appareils. Si quelqu’un vole seulement le fichier du coffre, il lui manque encore cette clé.

Le **kit d’urgence** est un PDF à imprimer. Il contient une clé de récupération. Garde-le hors de l’ordinateur. Une personne qui a le fichier **et** le kit peut ouvrir le coffre.

Windows Hello (visage, empreinte, PIN) ou une clé de sécurité USB peuvent déverrouiller asukey au quotidien. Le mot de passe maître reste demandé de temps en temps.

Si tu synchronises ou partages, le fichier part **déjà chiffré**. OneDrive, Google Drive, Dropbox ou un NAS voient un fichier illisible, sa taille et sa date. Ils ne voient pas tes mots de passe.

asukey n’a pas encore fait l’objet d’un audit de sécurité indépendant : une relecture du code par des spécialistes extérieurs.

## Ce qu'asukey protège

Le contenu du coffre (éléments, pièces jointes, profil, journal) contre : le vol du fichier ou de l'ordinateur éteint, les copies de sauvegarde, les hébergeurs de fichiers partagés (OneDrive, NAS…), les pages web malveillantes, les autres utilisateurs Windows du même PC.

## Ce qu'asukey ne peut pas protéger

- Un ordinateur déjà compromis pendant que le coffre est ouvert (logiciel espion, enregistreur de frappe, administrateur malveillant).
- Un mot de passe maître faible ou réutilisé.
- Une personne qui possède à la fois le fichier du coffre et la clé de récupération du kit d'urgence.
- Les informations déjà vues par un membre retiré d'un coffre partagé (il faut changer ces mots de passe).

## Conception

| Élément | Choix |
|---|---|
| Dérivation du mot de passe | Argon2id, 3 passes, 4 voies, sel de 16 octets (normalisation NFKC). Mémoire réglée selon l'appareil (0.1.5) : 256, 192, 128 ou 64 Mio, le plus coûteux calculé en ≈ 1,2 s ; un coffre protégé plus faiblement est ré-enveloppé au déverrouillage (même clé des données) |
| Chiffrement | AES-256-GCM, nonce aléatoire de 96 bits à chaque écriture, en-tête authentifié (AAD) |
| Hiérarchie de clés | clé des données (DEK) aléatoire, enveloppée par la clé du mot de passe, par la clé de récupération (HKDF) et, sur l'appareil, par Windows Hello |
| Clé secrète (0.0.7, facultative) | 26 symboles aléatoires (≈ 128 bits) ; clé du mot de passe = HKDF-SHA256(Argon2id(mot de passe), sel = clé secrète, info « coffre-secret-key-v1 ») ; seul un identifiant (SHA-256 tronqué) figure dans le fichier ; copie locale protégée par DPAPI (`%LOCALAPPDATA%\asukey\secret-keys.dat`, ancien dossier `Coffre` encore reconnu) |
| Mode voyage (0.0.7) | archive `.coffre-voyage` : contenu AES-256-GCM avec une clé aléatoire, elle-même enveloppée par la clé des données (données associées liées à l'identifiant de l'archive) ; archive relue et vérifiée avant le retrait des coffres |
| Envoi sécurisé v2 (0.0.7) | contenu AES-256-GCM avec une clé aléatoire, enveloppée pour chaque destinataire par PBKDF2-SHA256 (600 000 itérations) de son code (≈ 99 bits) |
| Windows Hello | signature TPM (KeyCredentialManager) d'un défi → SHA-256 → AES-GCM, le tout protégé par DPAPI de l'utilisateur ; mot de passe redemandé tous les 14 jours (configurable) |
| Clé de sécurité FIDO2 (0.4.1) | identifiant WebAuthn non découvrable créé sur la clé (rpId « asukey.com », vérification de l'utilisateur exigée : code PIN de la clé) ; à chaque déverrouillage, extension PRF / hmac-secret sur un sel aléatoire de 32 octets propre à la clé → HKDF-SHA256 (info « asukey-fido2-v1 ») → AES-256-GCM de la clé des données, identifiant de la clé lié en données associées ; enveloppe gardée dans les réglages de l'appareil ; mot de passe redemandé tous les 14 jours (configurable), comme Windows Hello. Seules les clés externes sont proposées (USB, NFC, Bluetooth) |
| Partage | identités X25519 (chiffrement) + Ed25519 (signature), clé de coffre enveloppée par membre (HKDF), liste des membres signée par le propriétaire, numéro de révision contre les restaurations malveillantes, rotation de la clé au retrait d'un membre |
| Pièces jointes | fichiers séparés, clé propre à chaque pièce, chiffrée dans le coffre |
| Passkeys | ECDSA P-256 (ES256), clé privée stockée dans le coffre, rpId vérifié contre l'origine fournie par le navigateur |
| Synchronisation directe (1.0.2) | preuve de la clé du coffre ou du code d'association (HMAC-SHA256), clés X25519 jetables, HKDF-SHA256, blocs AES-256-GCM numérotés ; réseau privé seulement ; détail dans `SYNCHRO-DIRECTE.md` |
| Envoi sécurisé | PBKDF2-SHA256 (600 000 itérations) + AES-256-GCM, code de ~99 bits transmis à part |
| Écriture | fichier temporaire + remplacement atomique + copie .bak |
| Retour en arrière (0.1.5) | chaque appareil retient la date `updated` (chiffrée) de la version la plus récente vue de chaque coffre ; un fichier plus ancien n'est ouvert qu'après confirmation, et une ancienne enveloppe (ancien mot de passe) n'est jamais adoptée à la synchronisation |
| Mises à jour (0.1.5) | `version.json` signé (ECDSA P-256 / SHA-256, `version.sig`) par une clé gardée sur le PC de publication ; empreinte SHA-256 de chaque fichier publié dans `version.json` ; signature et empreinte vérifiées avant de proposer ou d'ouvrir une mise à jour (Windows : en plus de la signature MSIX) |
| Fichiers corrompus ou piégés (0.1.5) | en-tête, contenu déchiffré, imports et annonces de version testés avec des milliers de fichiers modifiés au hasard : toujours une erreur propre, jamais un plantage ; réglages de dérivation bornés (1 Gio au plus) contre le déni de service |

Toutes les primitives sont implémentées ou appelées dans `src/Asukey.Core` et vérifiées par des vecteurs de test (RFC 9106, RFC 7748, RFC 8032, OpenSSL, hash-wasm, ssh-keygen, pykeepass).

## Pont navigateur

- Écoute uniquement sur `127.0.0.1:47920`, vérification de l'en-tête Host (anti DNS-rebinding), refus de toute requête dont l'Origin n'est pas une extension.
- Appairage par code à usage unique (5 min, 5 essais), puis jeton aléatoire de 256 bits stocké haché (SHA-256).
- L'origine transmise à asukey vient du navigateur (`sender.origin`), jamais de la page ; cadre principal uniquement.
- Un mot de passe n'est remis que si l'origine correspond à l'adresse enregistrée (même hôte ou sous-domaine, https obligatoire).
- « Même site » = même domaine enregistrable selon la **liste officielle des suffixes publics** (0.1.6.1, publicsuffix.org, intégrée à l'application et à l'extension) : `a.myshopify.com` et `b.myshopify.com`, `moi.github.io` et `autre.github.io`, `exemple.co.uk` et `autre.co.uk` sont des sites différents. Mise à jour : `tools/psl/update.py`.
- Connexions simultanées plafonnées (32) et requête à recevoir en 10 secondes (0.1.6.1) : un programme local ne peut pas épuiser le pont.
- Rien n'est rempli sans clic de l'utilisateur ; les clics simulés par la page sont ignorés (`isTrusted`), interface dans un Shadow DOM fermé.

## Agent SSH

Canal nommé `\\.\pipe\openssh-ssh-agent` réservé à l'utilisateur courant ; seules les opérations « lister » et « signer » sont acceptées ; approbation à chaque usage par défaut ; RSA-SHA1 refusé.

## Logos des sites

Téléchargés directement depuis chaque site (https uniquement), sans cookie ni identifiant, 512 Kio au plus, formats d'image vérifiés. Depuis la 0.1.6.1, l'adresse IP réellement contactée est contrôlée à chaque connexion, redirections comprises : jamais de boucle locale, de réseau privé (box, NAS, imprimante), d'adresse de lien local ou réservée, même si un nom public y mène. Sur Mac, le nom est résolu et contrôlé avant chaque demande et chaque redirection (le système ouvre ensuite lui-même la connexion).

## Vérification des primitives cryptographiques

BLAKE2b, Argon2, X25519 et Ed25519 sont écrits dans asukey (aucune dépendance externe). Ils sont vérifiés à chaque compilation par :
- les **vecteurs de Project Wycheproof** (518 cas X25519, 210 cas Ed25519 : points de petit ordre, clés et signatures non canoniques, malléabilité) ;
- des **tests différentiels** : 300 BLAKE2b, 60 Argon2 (d, i, id), 120 Ed25519 et 120 X25519 sur des entrées aléatoires, comparés à OpenSSL et hash-wasm (`tools/vectors/gen-differential.js`), sous Windows comme sur Mac (`swift test`) ;
- les vecteurs fixes de `tools/vectors` (dont Argon2id à 64 Mio et le format KeePass).
AES-256-GCM, HKDF, PBKDF2, SHA-2, ECDSA P-256 et le générateur aléatoire sont ceux de .NET (Windows CNG).

## Signaler une vulnérabilité

N’ouvre pas d’issue publique. Utilise le signalement privé décrit dans [SECURITY.md](../SECURITY.md) : onglet **Security** du dépôt › **Report a vulnerability**. Indique la version, les étapes pour reproduire, et ce qu’une personne malveillante pourrait obtenir.

## Limites connues (revue 0.4.2)

- Pas d'audit de sécurité externe à ce jour (recommandé avant tout déploiement en entreprise).
- Gestionnaire de passkeys de Windows 11 (0.1.8) : désactivé par défaut ; hors de ce mode, les passkeys passent par l'extension.
- Le remplissage automatique dans les applications Win32/UWP hors navigateur se limite à la saisie Ctrl+Maj+Entrée depuis la recherche rapide (pas encore de fournisseur d'identifiants Windows).
- Déverrouillage FIDO2 (0.4.1) : à valider sur plusieurs modèles de clés physiques (hmac-secret requis).
