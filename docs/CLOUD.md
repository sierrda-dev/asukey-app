# Connexion directe à OneDrive, Google Drive, Dropbox et WebDAV (0.1.5.1, 0.3.1)

asukey peut envoyer lui-même ton coffre chiffré dans un dossier de ton compte OneDrive ou Google Drive, sans
application de synchronisation à installer. Pour cela, chaque éditeur exige qu'asukey soit **enregistré une fois** chez
lui. C'est gratuit, et tu ne le fais qu'une seule fois pour toutes les versions d'asukey.

Les identifiants obtenus se copient dans **`src/Asukey.Core/Sync/CloudApps.Local.cs`**, puis on recompile. Ce fichier est à
toi (0.2.0) : il n'est ni sur GitHub (`.gitignore`) ni dans les archives d'asukey, qui ne l'écrasent donc pas. Garde-en une copie de secours hors ligne. Tant qu'un service n'y est pas
renseigné, Réglages › Synchronisation l'indique « pas encore activé » ; le mode « via l'application du service »
reste disponible.

**APK de test de la CI (Android)** : la CI ne voit pas ton fichier local. Pour que l'APK propose aussi OneDrive,
Google Drive et Dropbox, mets les mêmes valeurs dans les secrets du dépôt (GitHub › Settings › Secrets and variables ›
Actions) : `ASUKEY_ONEDRIVE_CLIENT_ID`, `ASUKEY_GOOGLE_CLIENT_ID`, `ASUKEY_GOOGLE_CLIENT_SECRET`, `ASUKEY_DROPBOX_APP_KEY`.
`tools/ci/cloud-ids.sh` les écrit dans les fichiers `*.Local.cs` le temps de la compilation, sans jamais les ajouter
au dépôt. Un secret absent laisse simplement le service « pas encore activé ».

Adresse de retour à déclarer partout : **`http://localhost:47921/`** (Google : `http://127.0.0.1:47921/`).

## OneDrive (Microsoft)

0. **Compte Microsoft personnel (outlook.com, hotmail.com, live.com, gmail…)** : il n'a pas d'annuaire à lui, et
   entra.microsoft.com répond « Le compte d'utilisateur sélectionné n'existe pas dans le client Microsoft Services ».
   Crée d'abord un compte Azure gratuit avec ce même compte sur https://azure.microsoft.com/free (une carte bancaire
   est demandée pour vérifier ton identité ; l'inscription d'une application ne coûte rien). Cela crée ton annuaire
   « Répertoire par défaut ». Si tu as déjà un compte professionnel ou scolaire Microsoft 365, utilise-le à la place.
1. Va sur https://portal.azure.com (pas entra.microsoft.com), connecte-toi, vérifie en haut à droite que l'annuaire
   affiché est **Répertoire par défaut** (et non « Microsoft Services »), puis cherche **Inscriptions d'applications**
   › **Nouvelle inscription**.
2. Nom : `asukey`. Types de comptes : **comptes dans un annuaire organisationnel et comptes Microsoft personnels**.
3. URI de redirection : plateforme **Client public/natif (mobile et bureau)**, adresse `http://localhost:47921/`.
4. Dans **Autorisations d'API**, ajoute Microsoft Graph › autorisations déléguées › `Files.ReadWrite` et
   `offline_access`.
5. Copie l'**ID d'application (client)** : il est sur la page **Vue d'ensemble** de l'application (menu de gauche),
   en haut, sous « Bases ». C'est une suite comme `1a2b3c4d-…`, à ne pas confondre avec l'« ID d'annuaire (locataire) »
   juste en dessous. Colle-le entre les guillemets de la ligne `oneDrive` de
   `src\Asukey.Core\Sync\CloudApps.Local.cs` : `oneDrive = "1a2b3c4d-…";`. Pas de secret à
   créer : asukey utilise PKCE.

## Google Drive

1. Va sur https://console.cloud.google.com › crée un projet `asukey`.
2. **API et services › Bibliothèque** › active **Google Drive API**.
3. **Écran de consentement OAuth** : type **Externe**, nom `asukey`, ton e-mail ; champ d'application
   `.../auth/drive.file` (asukey ne voit que les fichiers et dossiers qu'il a créés). Puis **Publier l'application**
   (en mode « Test », Google déconnecte asukey tous les 7 jours).
4. **Identifiants › Créer des identifiants › ID client OAuth** › type **Application de bureau**.
5. Copie l'ID client dans `googleId` et le code secret dans `googleSecret`. Pour une application de bureau,
   Google indique que ce « secret » n'est pas confidentiel.

Avec `drive.file`, l'explorateur de dossiers d'asukey ne montre que les dossiers créés par asukey : crée ton dossier
(par exemple `asukey`) depuis asukey. Sur tes autres appareils, asukey le retrouve.

## Dropbox (0.3.1)

1. Va sur https://www.dropbox.com/developers/apps › **Create app**.
2. **Scoped access**, puis **App folder** (asukey ne voit que son dossier `Applications/asukey`, jamais le reste du
   Dropbox). Nom : `asukey` (si le nom est pris, `asukey-sync` ou autre : c'est le nom du dossier créé chez l'utilisateur).
3. Onglet **Permissions** : coche `account_info.read`, `files.metadata.read`, `files.metadata.write`,
   `files.content.read` et `files.content.write`, puis **Submit**.
4. Onglet **Settings** › **OAuth 2** : dans **Redirect URIs**, ajoute `http://localhost:47921/` ; **Allow public clients
   (Implicit Grant & PKCE)** sur **Allow**.
5. Copie l'**App key** (pas l'App secret, inutile avec PKCE) dans un fichier à part, sans toucher à
   `CloudApps.Local.cs` : copie `src\Asukey.Core\Sync\CloudApps.Dropbox.Local.cs.example` sous le nom
   `CloudApps.Dropbox.Local.cs` (même dossier) et remplace `COLLE-TON-APP-KEY-ICI` par l'App key. Ce fichier est
   ignoré par Git ; sans lui, tout compile et Dropbox reste « pas encore activé ».
6. Tant que l'application est en mode **Development**, seuls les 500 premiers comptes peuvent s'y connecter ; demande
   la **Production** (bouton « Apply for production ») avant de la proposer au public.

## WebDAV (0.3.1)

Rien à inscrire : l'utilisateur donne l'adresse WebDAV de son service, son identifiant et un mot de passe
d'application. Exemples : Nextcloud ou ownCloud `https://serveur/remote.php/dav/files/identifiant/`, Koofr
`https://app.koofr.net/dav/Koofr`, pCloud `https://ewebdav.pcloud.com` (Europe) ou `https://webdav.pcloud.com`,
kDrive, NAS Synology (WebDAV Server) ou QNAP. Le mot de passe est chiffré par Windows (DPAPI) comme les jetons.
`https://` est exigé, sauf vers le réseau local (NAS en `http://192.168.…`). Les écritures sont conditionnelles
(If-Match sur l'ETag) : deux appareils qui écrivent en même temps sont fusionnés comme avec les autres services.

## iCloud

Apple ne permet pas aux applications Windows de se connecter directement à iCloud Drive. Installe **iCloud pour
Windows** : asukey détecte son dossier et propose « Synchroniser avec iCloud Drive » (mode « via l'application »).

## Comment ça marche

- Le coffre reste un fichier sur l'appareil ; asukey en envoie la version chiffrée dans le dossier choisi, à
  l'ouverture, toutes les minutes, quelques secondes après chaque modification et au verrouillage.
- Avant le déverrouillage, asukey récupère la version la plus récente du cloud.
- Si deux appareils ont écrit en même temps, asukey fusionne élément par élément (la modification la plus récente
  gagne) puis renvoie : rien n'est perdu.
- Les pièces jointes (chiffrées) sont copiées dans le sous-dossier `asukey.vault.pj`.
- Les jetons de connexion sont chiffrés par Windows pour ton compte sur cet appareil. **Déconnecter** les oublie.
- Le service ne reçoit jamais ton mot de passe maître ni le contenu en clair.

pCloud a refusé l'accès à son API (novembre 2026) : pas de connexion directe. pCloud reste utilisable par son
application pCloud Drive (Réglages › Synchronisation › Via l'application du service).
