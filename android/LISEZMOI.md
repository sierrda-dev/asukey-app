# asukey pour Android 0.4.13

asukey pour Android ouvre **le même coffre** que la version Windows. Un coffre est un fichier chiffré : un fichier brouillé que seul ton mot de passe maître peut lire.

**Cette application n’est pas encore sur le Play Store.** Cette page décrit le code présent dans le dépôt, et comment le compiler. Ce n’est pas une invitation à installer une version d’essai sur ton téléphone du quotidien.

L’interface suit **Material 3**, le langage visuel actuel d’Android (cartes, couleurs, navigation). Elle peut reprendre les couleurs de ton fond d’écran.

## Ce que tu pourras faire, une fois l’application installée

1. Créer un coffre, ou ouvrir celui de ton PC (fichier `.vault` ou coffre déjà synchronisé).
2. Choisir un mot de passe maître, puis enregistrer le kit d’urgence (PDF). Sans ce mot de passe ni ce kit, personne ne peut rouvrir le coffre.
3. Déverrouiller ensuite avec l’empreinte ou le visage, si tu l’actives.
4. Chercher un identifiant, copier un mot de passe, lire un code 2FA (un nombre qui change toutes les 30 secondes).
5. Laisser asukey proposer le remplissage dans les apps et les navigateurs, après l’avoir activé dans les réglages Android.
6. Synchroniser par Google Drive, OneDrive, Dropbox ou un serveur WebDAV. Le fichier part déjà chiffré.

La Sentinelle signale les mots de passe faibles, réutilisés ou déjà vus dans une fuite. La vérification des fuites est facultative.

## Pas encore dans cette version

Coffres partagés en modification (lecture seule seulement), envoi sécurisé, mode voyage, accès d’urgence, déverrouillage par clé de sécurité USB, agent SSH, widgets. Pour un code 2FA, tu peux choisir une photo du QR code, ou coller le lien `otpauth://`. Le scan caméra en direct n’est pas encore là.

## Pour compiler (développeurs)

L’app est écrite en C# avec .NET pour Android et réutilise le cœur commun (`src/Asukey.Core` : chiffrement, coffre, synchronisation, Sentinelle, imports, clés d’accès, alias). Interface native Material 3 Expressive (Material Components 1.14), sans XAML ni MAUI. Pastilles et navigation : **Material Symbols Rounded**.

- Solution à part : `android/asukey-android.sln` (projet Android + cœur). `asukey.sln` reste la solution Windows.
- Visual Studio 2026 avec la charge « Développement .NET Multi-platform App UI ». En ligne de commande : `dotnet workload install android`, puis `dotnet build android/Asukey.Android -c Debug` (APK d’essai) ou `-c Release` (bundle `.aab` prévu pour le Play Store, le jour de la publication).
- Sur GitHub Actions, chaque push `main` / PR publie l’artefact `android-debug-apk` (APK Debug). Ce n’est pas une version Play Store.
- Cible : `net10.0-android` (API 36), Android 11 minimum (API 30).
- Identifiant de l’app : `dev.sierrda.asukey`. Pour le Play Store, le jour venu : signer avec une clé d’upload (jamais commitée).
- Le fichier `CloudApps.Local.cs` (clés Google Drive / OneDrive / Dropbox) est le même que sous Windows.

## Contenu technique de l’app

- **Démarrage** : bienvenue, 4 étapes (profil, mot de passe maître avec jauge, kit d’urgence PDF, synchronisation), puis biométrie et remplissage automatique. « J’ai déjà un coffre » et coffre d’exemple.
- **Déverrouillage** : mot de passe maître, clé secrète, empreinte ou visage (clé dans la puce de sécurité, effacée si la biométrie change), code de récupération, verrouillage automatique réglable.
- **Coffre** : recherche sans accents, filtres, fiche, éditeur, champs personnalisés, déplacement entre coffres.
- **Générateur** : mot de passe, phrase de passe, règles des sites, nom d’utilisateur, alias e-mail.
- **Synchronisation** au déverrouillage, après chaque modification et au retour dans l’app.
- **Import / export** : mêmes formats que Windows (navigateurs, fichiers d’autres gestionnaires, format d’échange CXF ; export asukey chiffré, fichier `.kdbx`, CXF, CSV).
- **Remplissage automatique** (Réglages › Remplissage), alerte de site trompeur, proposition d’enregistrer après une connexion.
- **Clés d’accès** (Android 14+) via le gestionnaire d’identifiants. Une clé créée sur le téléphone sert sur le PC, et inversement.
- **Navigation** : Coffre · Sentinelle · Réglages.
- **Sécurité** : captures d’écran bloquées par défaut, presse-papiers marqué sensible, aucune sauvegarde Android du coffre.

## État des vérifications

- Compilé sans erreur ni avertissement (Debug et Release), SDK .NET 10 et charge Android 36.1.2.
- Tests du cœur : 153/153 passés.
- **0.4.3** : plantage au lancement d’un APK Debug corrigé ; vérifié sur émulateur API 34.
- **0.4.4** : polish UX Material 3. Compile à valider via l’artefact CI `android-debug-apk`.
