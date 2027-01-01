# Politique de confidentialité — asukey

*Modèle à adapter et à faire relire par un juriste avant publication.* Dernière mise à jour : 1er janvier 2027.

**Responsable** : sierrda-dev (éditeur d’asukey). Contact : hello@asukey.com ou https://github.com/sierrda-dev/asukey/issues

## En bref

asukey fonctionne **entièrement sur tes appareils**. L’éditeur ne collecte, ne reçoit et ne stocke **aucune** donnée : ni mots de passe, ni profil, ni statistiques d’utilisation, ni rapports d’erreur.

Certaines fonctions peuvent se connecter à Internet. Elles sont listées plus bas, avec la façon de les activer ou de les couper.

## Windows : données sur ton ordinateur

- Le coffre (mots de passe, profil, photo, journal d’activité) est un fichier chiffré. Tu choisis où l’enregistrer.
- Les réglages (non secrets) sont dans `%LOCALAPPDATA%\asukey`. C’est un dossier Windows réservé à l’application, quand elle est installée par paquet ou par le Microsoft Store. Si tu l’acceptes (activé par défaut, **Réglages › Sécurité**), ils contiennent aussi une copie de ta photo de profil pour l’écran de verrouillage. Ton nom n’y figure pas.
- Un journal technique local (`asukey.log`) ne contient jamais de secret.
- **QR code d’une double authentification** : quand tu cliques sur « Lire le QR code affiché à l’écran », et seulement là, asukey regarde une fois tes écrans, puis l’image du presse-papiers si besoin. L’image est lue sur ton ordinateur, n’est ni enregistrée ni envoyée, et est effacée de la mémoire aussitôt après.
- Gestionnaire de passkeys de Windows (désactivé par défaut) : une **passkey** est une clé d’accès qui remplace le mot de passe. Si tu actives ce mode, asukey donne à Windows la liste de tes passkeys **sans leur clé privée** (site, identifiant de la passkey, nom d’utilisateur), pour que Windows te les propose dans les navigateurs. Cette liste reste sur l’ordinateur. Windows l’efface quand tu désactives l’option. Les clés privées ne quittent jamais le coffre.

## Windows : connexions réseau

| Fonction | Destination | Données envoyées | Activation |
|---|---|---|---|
| Vérification des fuites | api.pwnedpasswords.com | Seulement les 5 premiers caractères d’une empreinte du mot de passe. Une **empreinte** est un résumé calculé à partir du mot de passe. Le mot de passe lui-même ne quitte pas l’ordinateur. Cette méthode s’appelle le k-anonymat : beaucoup de mots de passe partagent le même début d’empreinte, donc le service ne peut pas savoir lequel tu as vérifié. | désactivée par défaut |
| Mises à jour | sierrda-dev.github.io pour la version téléchargée sur GitHub : lecture de https://sierrda-dev.github.io/asukey/version.json, puis de l’installateur si tu acceptes la mise à jour. Microsoft Store pour la version du Store | aucune donnée personnelle (l’adresse IP est vue par GitHub ou par Microsoft, comme pour n’importe quelle page web) | une fois par jour, désactivable (**Réglages › À propos**), pour la version téléchargée sur GitHub. Aucune vérification dans la version du Microsoft Store : le Store s’en charge |
| Logos des sites | chaque site enregistré dans un identifiant (sa page d’accueil et son icône), directement, sans service tiers | aucune donnée du coffre : seulement la demande de la page et de l’icône (l’adresse IP est vue par le site) | nouveau coffre : asukey te le demande au premier démarrage, et rien n’est téléchargé sans ton accord. Coffre déjà existant : activé par défaut. Modifiable à tout moment (**Réglages › Confidentialité**) ; jamais pour les adresses locales |
| Sites qui acceptent les clés d’accès | passkeys-api.2fa.directory (liste publique de 2factorauth, licence CC BY 4.0) | rien de ton coffre : la liste entière, la même pour tout le monde, est téléchargée au plus une fois par semaine. La comparaison avec tes sites se fait sur l’ordinateur | activé par défaut, désactivable (**Réglages › Confidentialité**) |
| Alias e-mail | le service que tu choisis : SimpleLogin, addy.io, Fastmail, ou ton serveur auto-hébergé | le nom du site pour lequel tu crées l’alias (dans la note de l’alias), et ton jeton d’API (un code qui autorise asukey à créer l’alias). Rien d’autre du coffre. Le jeton reste sur l’ordinateur, protégé par Windows (DPAPI) | seulement si tu choisis un service (**Réglages › Générateur**), et seulement quand tu demandes un alias |
| Changer le mot de passe sur le site | le site de l’identifiant (page d’accueil ou `/.well-known/change-password`) | aucune donnée du coffre : seulement la demande de l’adresse de la page de changement, sans cookie ni identifiant | seulement quand tu cliques « Changer sur le site » |
| Extension du navigateur | 127.0.0.1 (ton ordinateur uniquement) | adresse du site visité, identifiants demandés | après association |
| Synchronisation | OneDrive, Google Drive, Dropbox, le serveur WebDAV que tu indiques, ou tout dossier déjà synchronisé | le fichier du coffre déjà chiffré, et ses pièces jointes chiffrées. Le service ne peut pas les lire. Les jetons de connexion et le mot de passe WebDAV restent sur l’ordinateur, protégés par Windows (DPAPI) | seulement si tu connectes un compte ou un dossier (**Réglages › Synchronisation**). Tu peux te déconnecter à tout moment |
| Synchronisation directe | tes autres appareils, sur le réseau local uniquement, sans passer par Internet ni par un serveur | le fichier du coffre déjà chiffré, ses pièces jointes chiffrées et le nom de l’appareil, dans une liaison elle-même chiffrée. Le mot de passe maître n’est jamais envoyé. Les autres appareils du réseau peuvent voir qu’asukey est utilisé, sous un nom tiré au hasard | désactivée par défaut (**Réglages › Synchronisation**). Elle s’active aussi sur un nouvel appareil quand tu y reçois ton coffre avec un code |

## Mac et iPhone : données sur ton appareil

Ce qui est propre aux applications Mac et iPhone. L’éditeur ne reçoit aucune de ces données.

- **Le coffre** : Le même fichier chiffré que sur Windows. Sur Mac, tu choisis où l’enregistrer. Sur iPhone, un nouveau coffre est rangé dans Sur mon iPhone › asukey, et un coffre existant s’ouvre depuis l’app Fichiers.
- **Copie locale de l’iPhone** : asukey garde sur l’iPhone une copie du fichier du coffre, chiffrée comme l’original, pour l’ouvrir en lecture seule quand le fichier n’est pas joignable. Cette copie ne contient pas les pièces jointes. Elle est protégée par le chiffrement de l’iPhone et exclue des sauvegardes de l’appareil. L’extension de remplissage automatique peut la lire. Elle est effacée quand tu choisis « Ouvrir un autre coffre ».
- **Les réglages** : Ils sont gardés sur l’appareil, hors du coffre. Sur Mac, ils contiennent l’emplacement du coffre et, si l’option est activée (Réglages › Sécurité, activée par défaut), une copie de ta photo de profil pour l’écran de verrouillage. Sur iPhone, ils contiennent un lien vers le fichier du coffre, une copie de ta photo de profil, tes dernières recherches (effaçables depuis la recherche), ainsi que les références des éléments ouverts récemment, des champs épinglés et du nombre d’ouvertures de chaque élément, sans leur contenu.
- **Trousseau** : Si tu actives Touch ID ou Face ID, une clé qui ouvre le coffre est rangée dans le trousseau de l’appareil. Le mot de passe maître n’y est pas enregistré. Sur iPhone, cette clé est réservée à cet appareil et protégée par la biométrie. La clé secrète du coffre, si tu en utilises une, est aussi gardée dans le trousseau.
- **Sauvegardes** : Une sauvegarde chiffrée est créée au plus une fois par jour au déverrouillage. Sur Mac, elle va par défaut dans un dossier `Sauvegardes` à côté du coffre (Réglages › Sauvegardes). Sur iPhone, elle va dans Sur mon iPhone › asukey › Sauvegardes (Réglages › Données). Désactivable sur les deux.
- **Remplissage automatique** : Une fois asukey activé comme fournisseur de remplissage dans les réglages du système, asukey confie à macOS ou à iOS la liste des sites et des noms d’utilisateur à proposer, ainsi que les identifiants de tes clés d’accès, **sans mot de passe, sans code 2FA et sans clé privée**. Si un nom d’utilisateur manque, le titre de la fiche peut le remplacer. Sur Mac, l’app laisse aussi à son extension de remplissage une copie chiffrée réduite aux identifiants, dans un dossier partagé entre les deux. Les clés d’accès créées depuis le remplissage attendent, chiffrées, d’être rangées dans le coffre. « Ouvrir un autre coffre » demande au système d’effacer la liste.
- **Spotlight, Raccourcis et Siri** : Désactivé par défaut. Si tu actives « Mes fiches dans Spotlight et Siri » (Réglages › Confidentialité), asukey confie au système le titre, le site et la catégorie de tes fiches actives, et en garde une liste hors du coffre sur l’appareil. Cette liste reste disponible quand le coffre est verrouillé. Désactiver le réglage l’efface. Même quand ce réglage est coupé, une recherche de fiche dans Raccourcis peut renvoyer le titre et le site des fiches tant que le coffre est ouvert. Les actions de Raccourcis et de Siri ne renvoient aucun mot de passe ni code du coffre. Sur Mac, « Générer un mot de passe » copie un mot de passe neuf dans le presse-papiers.
- **Caméra (Mac)** : Utilisée seulement quand tu cliques sur « Scanner le QR code », pour lire le code affiché par ton autre appareil. L’image n’est ni enregistrée ni envoyée.
- **Presse-papiers** : Un secret copié est effacé du presse-papiers après le délai choisi dans Réglages › Sécurité, sauf si tu as choisi « Jamais ». Sur iPhone, il reste sur cet appareil. Sur Mac, il est marqué confidentiel pour les gestionnaires de presse-papiers qui respectent cette convention, et l’effacement n’a lieu que si asukey est encore ouvert à la fin du délai.
- **Rappels d’échéance (iPhone)** : Désactivés par défaut (Réglages › Confidentialité). Ce sont des notifications locales qui indiquent seulement la catégorie de l’élément concerné.

## Mac et iPhone : connexions réseau

Les connexions de ces applications, et ce qu’elles envoient. Quand tu ouvres un site depuis asukey, son adresse est transmise à ton navigateur.

| Fonction | Destination | Données envoyées | Activation |
|---|---|---|---|
| Vérification des fuites | api.pwnedpasswords.com | Seulement les 5 premiers caractères d’une empreinte du mot de passe. Le mot de passe ne quitte jamais l’appareil. | Désactivée par défaut (Réglages › Confidentialité). |
| Mises à jour (Mac) | sierrda-dev.github.io : lecture de `version.json` et de sa signature, puis téléchargement du fichier Mac sur GitHub si tu acceptes la mise à jour. | Aucune donnée du coffre. La demande indique la version d’asukey installée, et GitHub voit l’adresse IP. | Au plus une fois par jour au lancement, désactivable (Réglages › Confidentialité), ou quand tu lances la recherche toi-même. |
| Logos des sites | Chaque site enregistré dans une fiche : sa page d’accueil, puis l’icône qu’il annonce. | Aucune donnée du coffre : seulement la demande de la page d’accueil et de l’icône, sans cookie (l’adresse IP est vue par le serveur contacté). Les logos sont gardés sur l’appareil. | Activé par défaut. À la création d’un coffre, asukey te le demande ; si tu passes la question, les logos restent activés. Modifiable dans Réglages › Confidentialité sur Mac et Réglages › Apparence sur iPhone. Sur iPhone, l’extension de remplissage automatique affiche aussi les logos et ne suit pas ce réglage. |
| Alias e-mail | SimpleLogin, addy.io, Fastmail, ou ton serveur auto-hébergé. | Le nom du site et ton jeton d’API ; rien d’autre du coffre. Sur iPhone, le jeton est gardé dans le trousseau. Sur Mac, il est gardé dans les réglages de l’application. | Seulement si tu choisis un service (Réglages › Générateur et alias sur Mac, Réglages › Alias e-mail sur iPhone), et seulement quand tu demandes un alias. |
| Changer le mot de passe sur le site | Le site de l’identifiant. | Aucune donnée du coffre. Pour les sites connus d’une liste intégrée à l’application, la page s’ouvre directement. Sinon, asukey demande au site, sans cookie, l’adresse `/.well-known/change-password` et une adresse de contrôle. | Seulement quand tu demandes à changer le mot de passe sur le site. |
| Synchronisation | Le service de synchronisation que tu utilises déjà : un dossier synchronisé sur Mac, ou l’emplacement choisi dans l’app Fichiers sur iPhone. | Le fichier du coffre, déjà chiffré. C’est ce service qui le transmet ; asukey ne s’y connecte pas lui-même. | Seulement si tu places le coffre dans un emplacement synchronisé. |
| Synchronisation directe (Mac) | Tes autres appareils, sur le réseau local uniquement, sans passer par Internet ni par un serveur. | Le fichier du coffre déjà chiffré, ses pièces jointes chiffrées et le nom du Mac, dans une liaison elle-même chiffrée. Le mot de passe maître n’est jamais envoyé. Les autres appareils du réseau peuvent voir qu’asukey est utilisé, sous un nom tiré au hasard. | Désactivée par défaut (Réglages › Appareils). Elle s’active aussi sur un nouveau Mac quand tu y reçois ton coffre avec un code. |

## Partage et urgence

Les fichiers partagés et les accès d’urgence sont chiffrés pour chaque destinataire. L’hébergeur choisi (OneDrive, NAS…) ne peut pas les lire. Il voit leur taille et leur date de modification. Son propre traitement relève de sa politique de confidentialité.

## Tes droits

L’éditeur ne détient aucune donnée. Pour consulter, corriger, exporter ou supprimer tes informations, tu le fais directement dans l’application : modification, export, suppression du fichier du coffre.
