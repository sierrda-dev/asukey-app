# asukey pour Android 0.4.7

Version Android d'asukey, alignée sur le cœur 0.4.2 (UX Material 0.4.7). L'app est écrite en C# avec .NET pour Android
et réutilise tel quel le cœur commun (`src/Asukey.Core` : chiffrement, coffre, synchronisation, Sentinelle, imports,
clés d'accès, alias). L'interface est 100 % native Android : Material 3 Expressive (Material Components 1.14), sans
XAML ni MAUI. Les pastilles et la navigation utilisent **Material Symbols Rounded** (filled / outlined).

## Ouvrir et compiler

- Solution à part : `android/asukey-android.sln` (projet Android + cœur). `asukey.sln` reste la solution Windows et
  ne contient pas le projet Android, pour ne pas mélanger.
- Visual Studio 2026 avec la charge de travail « Développement .NET Multi-platform App UI » (elle installe le SDK
  Android et la charge `android`). En ligne de commande : `dotnet workload install android`, puis
  `dotnet build android/Asukey.Android -c Debug` (APK sideloadable, assemblies embarquées) ou `-c Release`
  (bundle `.aab` pour le Play Store).
  Sur GitHub Actions, chaque push `main` / PR publie l'artefact `android-debug-apk` (APK Debug sideloadable).
- Cible : `net10.0-android` (API 36), Android 11 minimum (API 30). Pour passer à .NET 11 et Android 17, remplacer
  `net10.0-android` par `net11.0-android` dans `Asukey.Android.csproj` : rien d'autre à changer.
- Identifiant de l'app : `dev.sierrda.asukey`. Pour le Play Store, signer avec une clé d'upload (Visual Studio ›
  Archive, ou `AndroidSigningKeyStore`/`AndroidSigningKeyAlias` dans un `Directory.Build.props` local, jamais commité).
- Le fichier `CloudApps.Local.cs` (clés Google Drive / OneDrive / Dropbox) est le même que sous Windows ; l'app
  Android l'utilise sans copie.

## Ce que contient l'app

- **Démarrage** : bienvenue, 4 étapes (profil, mot de passe maître avec jauge, kit d'urgence PDF, synchronisation),
  puis biométrie et remplissage automatique. « J'ai déjà un coffre » (cloud ou fichier `.vault`) et coffre d'exemple.
- **Déverrouillage** : mot de passe maître, clé secrète, empreinte ou visage (clé dans la puce de sécurité, effacée
  si la biométrie change), code de récupération du kit d'urgence, verrouillage automatique réglable.
- **Coffre** : liste avec recherche sans accents, filtres (catégories, coffres, étiquettes, favoris, archive,
  corbeille, clés d'accès, alertes), fiche complète (sécurité de connexion en « Parcours » coloré, codes 2FA animés,
  pièces jointes, historique, versions, changer le mot de passe sur le site), éditeur de toutes les catégories,
  champs personnalisés, déplacement entre coffres, confirmation avant d'abandonner une saisie.
- **Générateur** : mot de passe, phrase de passe, règles des sites, nom d'utilisateur, alias e-mail (SimpleLogin,
  addy.io, Fastmail, adresse « +site »).
- **Sentinelle** : score, fuites (Have I Been Pwned, k-anonymat), faibles, réutilisés, 2FA et clés d'accès
  possibles, http, anciens, échéances (avec notification), doublons, alertes ignorées.
- **Synchronisation** : Google Drive, OneDrive, Dropbox (connexion dans le navigateur), WebDAV/Nextcloud ;
  synchronisation au déverrouillage, après chaque modification et au retour dans l'app.
- **Import / export** : mêmes formats que Windows (1Password, Bitwarden, KeePass, Proton Pass, navigateurs, CXF… ;
  export asukey chiffré, KeePass, CXF, CSV).
- **Remplissage automatique** (Réglages › Remplissage) : identifiants proposés sous le champ et au-dessus du clavier,
  dans les apps et les navigateurs ; « Déverrouiller asukey » si le coffre est fermé ; « Rechercher dans asukey »
  (l'app est ensuite associée au site choisi) ; alerte de site trompeur ; proposition d'enregistrer ou de mettre à
  jour après une connexion, avec « Jamais pour ce site ».
- **Clés d'accès et mots de passe via le gestionnaire d'identifiants** (Android 14+) : connexion avec une clé
  d'accès du coffre, création de nouvelles clés dans le coffre, mots de passe pour les apps. Format identique à
  Windows : une clé créée sur le téléphone sert sur le PC et inversement. Vérifications : navigateurs reconnus par
  la liste officielle de Google (livrée dans l'app, rafraîchie chaque semaine) ; apps autorisées par le fichier
  `/.well-known/assetlinks.json` du site.
- **Navigation** : Coffre · Sentinelle · Réglages (générateur en feuille Material, pas en onglet) ; rail ≥ 600 dp.
- **Apparence** : couleurs d'asukey (bleu #0570EB) ou du fond d'écran (Material You), clair/sombre/système, icône
  thématique, geste « retour » prédictif, tablettes et pliables (liste et fiche côte à côte au-delà de 840 dp). Barre d'outils flottante dans la fiche, glisser pour copier, tirer pour synchroniser,
  transitions et indicateurs Material 3 Expressive.
- **Sécurité** : captures d'écran bloquées par défaut, presse-papiers marqué sensible et vidé après le délai des
  réglages, aucune sauvegarde Android du coffre.

## Pas encore dans cette version

Gestion des coffres partagés (lecture seule sur Android), Envoi sécurisé, mode voyage, accès d'urgence,
déverrouillage par clé FIDO2, agent SSH, widgets. Le scan 2FA se fait via Photo Picker / collage otpauth://
(scan caméra live Google Code Scanner prévu ensuite).

## État des vérifications

- Compilé sans erreur ni avertissement (Debug et Release, analyseurs actifs, `TreatWarningsAsErrors`), avec le
  SDK .NET 10 et la charge Android 36.1.2. L'APK et le `.aab` sont produits.
- Tests du cœur : 153/153 passés (dont les tests clés d'accès Android).
- **0.4.3** : plantage au lancement d'un APK Debug sideloadé corrigé (`EmbedAssembliesIntoApk`) ; vérifié sur
  émulateur API 34 (démarrage jusqu'à l'onboarding). À poursuivre : biométrie, remplissage, clés d'accès,
  synchro avec le coffre Windows.
- **0.4.4** : polish UX Material 3 (pastilles colorées, bandeau pastel Remplissage, hub Catégories, FAB
  « Nouvel élément », Sentinelle score + robustesse + cartes d'alerte, menu profil Verrouiller / Réglages).
  Compile à valider via artefact CI `android-debug-apk`.
