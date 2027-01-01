# Synchronisation directe (1.0.2)

Deux appareils qui ont le même coffre ouvert se l'échangent sur le réseau local, sans cloud ni serveur. Désactivée par défaut.
Le code : `src/Asukey.Core/Sync/` (Windows) et `macos/Sources/CoffreKit/Direct*.swift` (Mac). Les deux doivent rester
identiques octet pour octet : `tests/Asukey.Tests/Vectors/direct.txt` est vérifié des deux côtés.

## Ce qui est protégé

- Ce qui circule est le fichier du coffre, **déjà chiffré** par la clé du coffre, dans une liaison elle-même chiffrée.
- Le mot de passe maître et la clé secrète ne sont **jamais** envoyés.
- Un appareil ne répond qu'à ceux qui prouvent connaître la clé du coffre, ou le code affiché pour un nouvel appareil.
- Seules les adresses d'un réseau privé sont acceptées.
- Sur le réseau, on peut voir qu'un appareil utilise asukey (annonce Bonjour) et la taille des échanges. Le nom annoncé est tiré
  au hasard à chaque ouverture ; le vrai nom de l'appareil ne circule que dans la liaison chiffrée.

Celui qui lit le code pendant ses cinq minutes peut recevoir le coffre chiffré à la place du nouvel appareil. Il lui faudrait
encore le mot de passe maître. Le code ne sert qu'une fois.

## Trouver l'autre appareil

Service Bonjour `_asukey._tcp`, port TCP 47923 de préférence, IPv4. Windows pose sa question depuis un port ordinaire : la
réponse passe le pare-feu. Un seul des deux sens a besoin de marcher.

## Code d'association

16 caractères parmi `ABCDEFGHJKLMNPQRSTUVWXYZ23456789` (80 bits), valables cinq minutes et une seule fois. Le QR code contient
`asukey://pair?c=CODE&p=PORT&a=ADRESSE,ADRESSE`.

## Liaison « asukey-direct-1 »

Clé commune `K` = HKDF-SHA256, 32 octets, sans sel :

| Usage | Secret | Info |
|---|---|---|
| Synchroniser | clé du coffre | `asukey-direct-1 sync` |
| Donner le coffre | code, en ASCII | `asukey-direct-1 pair` |

1. Client, 82 octets : version `1`, mode (`1` synchroniser, `2` donner), clé publique X25519 (32), aléa (16),
   HMAC-SHA256(`K`, `"C"` + les 50 octets précédents).
2. Serveur, 80 octets : clé publique X25519 (32), aléa (16), HMAC-SHA256(`K`, `"S"` + les 48 octets précédents + message du client).
3. Clés de session = HKDF-SHA256(secret X25519, sel `K`, info `asukey-direct-1 keys` + SHA-256(message du client + message du
   serveur)), 64 octets : 32 pour client vers serveur, puis 32 pour serveur vers client.

Les clés X25519 ne servent qu'une fois. Ensuite, des blocs : longueur sur 4 octets (gros-boutiste, étiquette comprise), puis
AES-256-GCM, avec pour nonce 4 octets nuls et un compteur de 8 octets. Un bloc retiré, rejoué ou déplacé est refusé.

## Échange

Messages JSON (4 Mio au plus) et contenus par blocs d'1 Mio. Le client parle toujours le premier.

- **Synchroniser** : `state` (nom, empreinte, taille), le coffre si les empreintes diffèrent, `want` (pièces jointes manquantes),
  `file` + contenu pour chacune, `end`. Chacun fusionne ce qu'il reçoit ; deux modifications de la même fiche sont gardées.
- **Donner le coffre** : `join`, `vault` + contenu, `file` + contenu, `end`, `done`.

L'empreinte est le SHA-256 des lignes triées (ordre des octets, séparées par un saut de ligne) : `u|date`,
`i|id|date|dates des conflits`, `t|id|date` et `v|id`.

## Limites

- Les deux appareils doivent être sur le même réseau, asukey ouvert et déverrouillé.
- Les fichiers des coffres partagés ne passent pas par là : ils restent dans le dossier commun de leurs membres.
- Mode voyage activé d'un seul côté : rien n'est échangé.
- Un Wi-Fi public ou d'entreprise peut isoler les appareils entre eux.
