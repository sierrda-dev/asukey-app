# Politique de confidentialité — asukey

*Modèle à adapter et à faire relire par un juriste avant publication.* Dernière mise à jour : 26 décembre 2026.

**Responsable** : sierrda-dev (éditeur d’asukey). Contact : https://github.com/sierrda-dev/asukey/issues

## En bref

asukey fonctionne **sur ton ordinateur**. L’éditeur ne collecte, ne reçoit et ne stocke **aucune** donnée : ni mots de passe, ni profil, ni statistiques d’utilisation, ni rapports d’erreur.

Certaines fonctions peuvent se connecter à Internet. Elles sont listées plus bas. Tu peux les couper, sauf celles que tu déclenches toi-même (par exemple ouvrir la page d’un site).

## Données traitées

- Le coffre (mots de passe, profil, photo, journal d’activité) est un fichier chiffré. Tu choisis où l’enregistrer.
- Les réglages (non secrets) sont dans `%LOCALAPPDATA%\asukey`. C’est un dossier Windows réservé à l’application, quand elle est installée par paquet ou par le Microsoft Store. Si tu l’acceptes (activé par défaut, **Réglages › Sécurité**), ils contiennent aussi une copie de ta photo de profil pour l’écran de verrouillage. Ton nom n’y figure pas.
- Un journal technique local (`asukey.log`) ne contient jamais de secret.
- Gestionnaire de passkeys de Windows (désactivé par défaut) : une **passkey** est une clé d’accès qui remplace le mot de passe. Si tu actives ce mode, asukey donne à Windows la liste de tes passkeys **sans leur clé privée** (site, identifiant de la passkey, nom d’utilisateur), pour que Windows te les propose dans les navigateurs. Cette liste reste sur l’ordinateur. Windows l’efface quand tu désactives l’option. Les clés privées ne quittent jamais le coffre.

## Connexions réseau

| Fonction | Destination | Données envoyées | Activation |
|---|---|---|---|
| Vérification des fuites | api.pwnedpasswords.com | Seulement les 5 premiers caractères d’une empreinte du mot de passe. Une **empreinte** est un résumé calculé à partir du mot de passe. Le mot de passe lui-même ne quitte pas l’ordinateur. Cette méthode s’appelle le k-anonymat : beaucoup de mots de passe partagent le même début d’empreinte, donc le service ne peut pas savoir lequel tu as vérifié. | désactivée par défaut |
| Mises à jour (version GitHub) | lecture de https://sierrda-dev.github.io/asukey/version.json, puis de l’installateur si tu acceptes la mise à jour | aucune donnée personnelle (l’adresse IP est vue par GitHub, comme pour n’importe quelle page web) | une fois par jour, désactivable (**Réglages › À propos**). Aucune vérification dans la version du Microsoft Store : le Store s’en charge |
| Logos des sites | chaque site enregistré dans un identifiant (sa page d’accueil et son icône), directement | aucune donnée du coffre : seulement la demande de la page et de l’icône (l’adresse IP est vue par le site) | nouveau coffre : asukey te le demande au premier démarrage, et rien n’est téléchargé sans ton accord. Coffre déjà existant : activé par défaut. Modifiable à tout moment (**Réglages › Confidentialité**) ; jamais pour les adresses locales |
| Sites qui acceptent les clés d’accès | passkeys-api.2fa.directory (liste publique, licence CC BY 4.0) | rien de personnel : la liste entière, la même pour tout le monde, est téléchargée au plus une fois par semaine. La comparaison avec tes sites se fait sur l’ordinateur | activé par défaut, désactivable (**Réglages › Confidentialité**) |
| Alias e-mail | le service que tu choisis : SimpleLogin, addy.io, Fastmail, ou ton serveur auto-hébergé | le nom du site pour lequel tu crées l’alias, et ton jeton d’API (un code qui autorise asukey à créer l’alias). Rien d’autre du coffre. Le jeton reste sur l’ordinateur, protégé par Windows | seulement si tu choisis un service (**Réglages › Générateur**), et seulement quand tu demandes un alias |
| Changer sur le site | le site de l’identifiant | aucune donnée du coffre : seulement la demande de l’adresse de la page de changement, sans cookie ni identifiant | seulement quand tu cliques « Changer sur le site » |
| Extension du navigateur | 127.0.0.1 (ton ordinateur uniquement) | adresse du site visité, identifiants demandés | après association |
| Synchronisation directe | OneDrive, Google Drive, Dropbox, ou le serveur WebDAV que tu indiques | le fichier du coffre déjà chiffré, et ses pièces jointes chiffrées. Le service ne peut pas les lire. Les jetons de connexion et le mot de passe WebDAV restent sur l’ordinateur, protégés par Windows | seulement si tu connectes un compte (**Réglages › Synchronisation**). Tu peux te déconnecter à tout moment |

## Partage de coffres

Les fichiers partagés sont chiffrés pour chaque membre. L’hébergeur choisi (OneDrive, NAS…) ne peut pas les lire. Il voit leur taille et leur date de modification. Son propre traitement relève de sa politique de confidentialité.

## Tes droits

L’éditeur ne détient aucune donnée. Pour consulter, corriger, exporter ou supprimer tes informations, tu le fais directement dans l’application : modification, export, suppression du fichier du coffre.
