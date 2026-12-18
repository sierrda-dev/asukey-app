# Politique de confidentialité — asukey

*Modèle à adapter et à faire relire par un juriste avant publication.* Dernière mise à jour : 18 décembre 2026.

**Responsable** : sierrda-dev (éditeur d'asukey). Contact : https://github.com/sierrda-dev/asukey/issues

## Données traitées

asukey fonctionne **entièrement sur ton ordinateur**. L'éditeur ne collecte, ne reçoit et ne stocke **aucune** donnée : ni mots de passe, ni profil, ni statistiques d'utilisation, ni rapports d'erreur.

- Le coffre (mots de passe, profil, photo, journal d'activité) est un fichier chiffré que tu choisis d'enregistrer où tu veux.
- Les réglages (non secrets) sont dans `%LOCALAPPDATA%\asukey` (dossier propre à l'application quand elle est installée par paquet ou par le Microsoft Store). Si tu l'acceptes (activé par défaut, Réglages › Sécurité), ils contiennent aussi une copie de ta photo de profil pour l'afficher sur l'écran de verrouillage ; ton nom n'y figure pas.
- Un journal technique local (`asukey.log`) ne contient jamais de secret.
- Gestionnaire de passkeys de Windows (0.1.8, désactivé par défaut) : si tu l'actives, asukey donne à Windows la liste de tes passkeys **sans leur clé privée** (site, identifiant de la passkey, nom d'utilisateur) pour qu'il te les propose dans les navigateurs. Cette liste reste sur l'ordinateur et Windows l'efface quand tu désactives l'option. Les clés privées ne quittent jamais le coffre.

## Connexions réseau

| Fonction | Destination | Données envoyées | Activation |
|---|---|---|---|
| Vérification des fuites | api.pwnedpasswords.com | 5 premiers caractères de l'empreinte SHA-1 de chaque mot de passe (k-anonymat) | désactivée par défaut |
| Mises à jour (version GitHub) | lecture de https://sierrda-dev.github.io/asukey/version.json, puis du kit d'installation (version GitHub) si tu acceptes la mise à jour | aucune donnée personnelle (adresse IP vue par GitHub) | une fois par jour, désactivable (Réglages › À propos) ; aucune vérification dans la version du Microsoft Store, mise à jour par le Store |
| Logos des sites (0.1.6) | chaque site enregistré dans un identifiant (sa page d'accueil et son icône), directement | aucune donnée du coffre : seulement la demande de la page d'accueil et de l'icône (adresse IP vue par le site) | activé par défaut, désactivable (Réglages › Confidentialité) ; jamais pour les adresses locales |
| Sites qui acceptent les clés d'accès (0.3.1) | passkeys-api.2fa.directory (liste publique de 2factorauth, CC BY 4.0) | rien : la liste entière, la même pour tout le monde, est téléchargée au plus une fois par semaine ; la comparaison avec tes sites se fait sur l'ordinateur | activé par défaut, désactivable (Réglages › Confidentialité) |
| Alias e-mail (0.4.1) | le service que tu choisis : SimpleLogin (app.simplelogin.io), addy.io (app.addy.io), Fastmail (api.fastmail.com), ou ton serveur auto-hébergé | le nom du site pour lequel tu crées l'alias (dans la note de l'alias) et ton jeton d'API ; rien d'autre du coffre. Le jeton reste sur l'ordinateur, protégé par Windows (DPAPI) | seulement si tu choisis un service (Réglages › Générateur), et seulement quand tu demandes un alias |
| Changer sur le site (0.4.0) | le site de l'identifiant (page d'accueil ou `/.well-known/change-password`) | aucune donnée du coffre : seulement la demande de l'adresse de la page de changement, sans cookie ni identifiant | seulement quand tu cliques « Changer sur le site » |
| Extension du navigateur | 127.0.0.1 (ton ordinateur) | adresse du site visité, identifiants demandés | après association |
| Synchronisation directe (0.1.5.1) | OneDrive (Microsoft), Google Drive (Google), Dropbox (0.3.1) ou le serveur WebDAV que tu indiques (0.3.1), selon ton choix | le fichier du coffre déjà chiffré et ses pièces jointes chiffrées : le service ne peut pas les lire ; les jetons de connexion et le mot de passe WebDAV restent sur l'ordinateur, protégés par Windows (DPAPI) | seulement si tu connectes un compte (Réglages › Synchronisation) ; déconnexion à tout moment |

## Partage de coffres

Les fichiers partagés sont chiffrés pour chaque membre ; l'hébergeur choisi (OneDrive, NAS…) ne peut pas les lire. Il voit leur taille et leur date de modification. Son propre traitement relève de sa politique de confidentialité.

## Tes droits

Comme aucune donnée n'est détenue par l'éditeur, l'exercice des droits RGPD (accès, rectification, effacement, portabilité) se fait directement dans l'application : modification, export CSV, suppression du fichier.
