# Journal des versions Android

Ce journal décrit les changements de l’application Android présente dans le dépôt. Cette application n’est pas encore sur le Play Store. La version la plus récente est en haut.

## 0.4.16

- **Sentinelle, changer un mot de passe pas à pas** (comme Windows 0.4.4) : copier le nouveau, le changer sur le site,
  confirmer. La fiche garde l'ancien mot de passe jusqu'à la confirmation. Avant, « Enregistrer et suivant » le
  remplaçait sans savoir si le site avait été changé.
- **Reprendre plus tard** : le nouveau mot de passe est gardé dès qu'il est copié. Si l'app se verrouille pendant le
  passage sur le site, « Reprendre » l'attend dans la fiche et dans la Sentinelle, sur tous les appareils.
- **Depuis une fiche ou une alerte** : « Changer ce mot de passe pas à pas » remplace « Remplacer par un mot de passe
  robuste ». Le geste retour quitte le parcours sans rien perdre.

## 0.4.15

Deuxième vague d'idées tirées de Google Health (5.0 et 5.14) :

- **Sentinelle, score animé** : l'aiguille monte comme un ressort (léger dépassement puis retour), les graduations
  extérieures s'allument à son passage, le chiffre compte avec elle. À l'arrivée : une onde part du bout de l'arc,
  petite vibration, puis l'appréciation apparaît en fondu avec une pastille « +4 depuis hier ». Animations réduites :
  tout s'affiche d'emblée.
- **Sentinelle, courbe** : on la parcourt du doigt pour lire le score d'un jour et l'écart avec le point précédent
  (petit clic haptique à chaque point) ; période au choix 7, 30 ou 90 jours, gardée d'une fois sur l'autre.
- **Coffre, « En un coup d'œil »** : trois tuiles en tête de l'accueil du coffre (score et écart, éléments à réparer,
  synchro et son heure). Les deux premières ouvrent la Sentinelle, la troisième synchronise.
- **Recherche, raccourcis** : avant les éléments, la recherche propose les listes de la Sentinelle, les catégories et
  les réglages qui correspondent (« 2fa » → sites où activer la 2FA, catégorie, réglage du code).
- **Démarrage personnalisé** : après la synchro, « Qu'est-ce qui compte pour toi ? » (importer, remplissage auto,
  codes 2FA, clés d'accès, synchro). Les trois premiers choix forment la carte « Pour bien commencer » en tête du
  coffre ; chaque étape se coche toute seule une fois faite, la carte se masque.
- **Objectif de la semaine** (Sentinelle) : réparer 3 alertes d'ici dimanche, anneau de progression et prochain
  élément proposé avec « Réparer ». Compte aussi les réparations faites hors du parcours ; repart chaque lundi.
- **Hors de l'app** : raccourcis de l'appui long sur l'icône (Rechercher, Nouvel élément, Générer un mot de passe,
  Sentinelle), qui passent par le déverrouillage ; tuile des Réglages rapides « Générer » qui copie un mot de passe
  neuf comme secret (effacé après le délai réglé), sans ouvrir le coffre.

## 0.4.14

- **Sentinelle** : corrige le plantage à l'ouverture de l'onglet dès qu'au moins un mot de passe est analysé. La
  carte « Évolution sur 30 jours » créait son dégradé avec des couleurs `int`, que C# envoyait vers la surcharge
  `LinearGradient(..., long, long, ...)` (couleurs « longues » d'Android 10) : Android y lisait un espace
  colorimétrique inexistant et levait `IllegalArgumentException: Invalid ID` au premier dessin. Les couleurs
  passent maintenant en `Color`.

## 0.4.13

Retours UX appareil (Material 3 / gestionnaire de mots de passe moderne) :

- **Compte / profil** : plus de bouton « Ajouter une photo » à part — un petit glyphe appareil photo sur l'avatar
  vide (et sur la photo) ouvre le choix. Terminologie unifiée sur **Ton profil** (hub, page, dialogue) ; « Tes
  informations » retiré pour éviter le double libellé.
- **Recherche** : léger press sur la barre, cascade / fondu à l'ouverture du panneau ; ouvrir un résultat attend la
  fermeture de la SearchView puis glisse la fiche (plus de saut).
- **Navigation** : la barre du bas reste visible sur les sous-écrans du coffre — la fiche s'ouvre en overlay dans le
  shell (téléphone), comme le volet sur tablette, au lieu d'une activité plein écran.
- **Icônes** : Material Symbols plus nets (FitCenter, rendu logiciel, taille 24 dp cohérente sur boutons et pastilles).

## 0.4.12

- **Sentinelle** : corrige le plantage à l'ouverture de l'onglet (le FadeThrough d'onglet capturait le rebuild
  de la page et le Stagger mettait les vues à Alpha=0 pendant la transition). Le fondu ne cible plus que les
  coquilles d'onglet ; la cascade part après la frame en cours. Lectures `ValueAnimator` et historique de score
  renforcés.

## 0.4.11

Interface plus moderne, dans l'esprit des apps Google (Material 3 Expressive) :

- **Fiche** : barre d'outils flottante en bas (copier l'identifiant, le mot de passe ou le code 2FA, ouvrir le site) et
  bouton Modifier à côté ; elles se cachent quand on fait défiler.
- **Liste** : glisser une ligne vers la droite copie le mot de passe, vers la gauche l'identifiant (astuce montrée une
  fois) ; tirer la liste vers le bas synchronise ; les lignes s'animent quand la liste change et se tassent sous le doigt.
- **Mouvement** : transitions « axe partagé » vers la fiche et l'éditeur (sauf animations réduites), fondu enchaîné entre les onglets, logo animé
  au démarrage, indicateur de synchro en formes qui se transforment.
- **Détails Expressive** : anneau de la Sentinelle et barre de l'écran de démarrage ondulés, profil de l'écran de
  déverrouillage en forme de « cookie » qui tourne pendant le déchiffrement.
- **Base visuelle** : police Google Sans Flex (celle des apps Google, licence libre OFL) sur toute l'échelle
  typographique ; surfaces étagées comme les Réglages d'Android 16 (fond en retrait, cartes et groupes qui ressortent,
  barre de recherche comprise) ; « 1 élément » au singulier ; bandeau « Active le remplissage automatique » en
  conseil (bleu, boutons courts) au lieu d'une alerte rouge dont le second bouton était écrasé.
- **Liste du coffre** : catégories en grille de deux colonnes (moitié moins de hauteur) au lieu d'une longue liste,
  sans puces de catégorie en double au-dessus ; bouton « Nouvel élément » plus petit, qui se réduit en « + » au défilement.
- **Fiche** : catégorie, coffre et étiquettes en pastilles pleines (plus de contour, ce ne sont pas des boutons) ;
  titres de section alignés sur le texte des lignes. Mots de passe et codes 2FA en Google Sans Code (chasse fixe de la
  même famille) au lieu de la police machine à écrire d'Android ; les libellés des champs restent en police normale.
- **Éditeur** : titre « Nouvel élément » avec la catégorie en sous-titre (il était coupé) ; champs remplis de la couleur
  des cartes, qui ressortent sur le fond ; bouton « Ajouter un champ » à sa taille au lieu de toute la largeur.
- **Choix** : les listes de choix (rubrique, coffre, thème, langue, délai de verrouillage…) s'ouvrent en feuille du bas,
  choix en cours coché, au lieu d'une boîte de dialogue ; les confirmations restent des dialogues.
- **Déverrouillage et démarrage** : bouton principal de chaque écran plus grand (56 dp, texte 16 sp, taille « M »
  de Material 3 Expressive).
- **Réglages** : changer clair/sombre, les couleurs ou la langue garde la page ouverte (Apparence) et sa position,
  au lieu de revenir au menu des réglages.
- **Mouvement plus souple** : dans les réglages, la section s'ouvre et se referme d'un seul bloc en glissant et en
  fondu (axe partagé horizontal, comme les Réglages d'Android) au lieu d'être reconstruite ligne par ligne ; le hub
  retrouve sa position. Le geste de retour (Android 14+) fait rétrécir la section sous le doigt avant de revenir.
  Dans le coffre, changer de catégorie ou de rubrique fait un fondu enchaîné au lieu de lignes qui sautent.
- **Sentinelle** : cadran repris de Windows (arc de 270° gradué, dégradé bleu, repère triangulaire, score et
  appréciation au centre) dont l'aiguille monte de 0 au score comme un compteur de vitesse en arrivant sur l'onglet.
  Kit d'urgence rappelé par une simple ligne discrète au lieu d'une carte rouge avec un gros « 1 ». Dans « À regarder »,
  chaque alerte se déplie sur place ; un élément ouvre une feuille avec l'identifiant, le mot de passe (à afficher,
  copier), l'ouverture du site, le remplacement par un mot de passe robuste et « Ignorer cette alerte », sans quitter
  la Sentinelle.
- **Compte** : partie à part en tête des réglages (photo, nom, adresse). Sa page montre la photo en grand et permet de
  la choisir dans la galerie (sélecteur de photos d'Android, Google Photos compris), avec l'appareil photo ou depuis
  Google Drive et les fichiers, ou de la retirer ; recadrée en carré, 256 px, sans métadonnées, comme sur Windows, et
  synchronisée avec le profil du coffre. Nom, adresse, téléphone, « Verrouiller maintenant » et « Oublier ce coffre »
  y sont regroupés.
- **Synchronisation** : tant que l'app est ouverte, synchro toutes les 60 secondes comme sur Windows (en plus du
  retour au premier plan et de l'envoi 4 s après une modification) ; arrêtée en arrière-plan. L'APK de test de la CI
  propose OneDrive, Google Drive et Dropbox quand les identifiants sont dans les secrets du dépôt.

## 0.4.10

Correctifs après vérification : les 14 textes ajoutés de 0.4.6 à 0.4.9 (code 2FA par photo ou collage,
« Réparer », « Autres catégories », générateur) ont leur traduction anglaise. Pliable déplié ou replié :
l'écran passe tout de suite de la barre du bas à la liste + fiche (et inversement) en gardant l'onglet et
la fiche ouverts. ZXing.Net cité dans THIRD-PARTY-NOTICES.md ; la CI compile aussi le bundle Release (R8).

## 0.4.9

Tablette / pliable : liste + fiche Coffre en `SlidingPaneLayout` (≥ 600 dp) ; Sentinelle et Réglages
centrés (largeur max ~840 dp). Téléphone inchangé (fiche en activité plein écran). Capacités produit
inchangées.

## 0.4.8

Réglages en hub (mêmes familles, Remplissage / Sécurité en tête, Oublier isolé) avec sous-écrans ;
transitions FadeThrough entre onglets et SharedAxis à l'ouverture d'une section ; accessibilité
TalkBack (descriptions de lignes, score Sentinelle, cibles ≥ 48 dp). Capacités produit inchangées.

## 0.4.7

Recherche coffre : SearchBar + SearchView Material 3 (historique local, sync / avatar en
actions, collapse au retour). Overlay remplissage : poignée, coins Expressive, lignes pick
alignées avatar, RemoteViews plus aérées, états vides du picker avec CTA. Capacités inchangées.

## 0.4.6

Polish UX rapide Material 3 : états vides contextualisés (recherche, filtres, corbeille, Sentinelle),
rythme typographique des lignes Réglages, titres larges Sentinelle / Réglages, biométrie en CTA
primaire à l'unlock, thème en boutons segmentés avec aperçu, Sentinelle zéro élément / tout vert,
et insets bord à bord (barre d'état + zones de geste). Capacités produit inchangées.

## 0.4.5

Icônes : Material Symbols Rounded filled pour pastilles (Coffre, Sentinelle, Réglages) et navigation bas
outlined → filled à la sélection. Plus de glyphes texte / emoji dans les mockups de démo.

## 0.4.4

Polish UX Material 3 (recherche pilule, FAB étendu, pastilles colorées, cartes pastel, Sentinelle recentrée
sur le score réel asukey). Strictement les capacités locales déjà présentes — pas de surface cloud inventée.

## 0.4.3

Corrige le plantage immédiat au lancement d'un APK Debug installé hors IDE : les assemblies sont maintenant
toujours embarquées dans l'APK (`EmbedAssembliesIntoApk`), au lieu du mode Fast Deployment qui ne fonctionne
qu'avec un déploiement Visual Studio / `dotnet build -t:Run` ; les `.so` natives sont stockées non compressées.

## 0.4.2

Correctifs d'intégrité et de surface (synchro vs verrouillage, save autofill sans secret dans les Intent,
passkeys `clientDataHash`, match apps natives, Asset Links, oubli du coffre, `MainActivity` non exportée).
UX mobile : navigation Coffre · Sentinelle · Réglages (générateur en feuille), bandeau Remplissage,
parcours « Réparer » Sentinelle, NewItem hiérarchisé, QR 2FA via Photo Picker / collage.

## 0.4.1

Première version Android : coffre complet, synchronisation avec Windows et Mac, Sentinelle, générateur et alias
e-mail, import et export, remplissage automatique dans les apps et les navigateurs, clés d'accès avec le
gestionnaire d'identifiants d'Android 14+, design Material 3 Expressive et couleurs Material You.
