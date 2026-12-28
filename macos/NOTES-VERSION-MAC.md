# Notes de la future version macOS (non publiées)

Retirées du journal public le 18 novembre 2026 : la version Mac n'est pas encore disponible.
À remettre dans docs/CHANGELOG.md le jour de sa sortie.
Première version publique : **1.0.1**, comme Windows. Toutes les rubriques ci-dessous en font partie.

**Jour J (P0)** — voir aussi `docs/MAC-PUBLICATION.md` :

1. `macos/scripts/sync-version.sh` (Info.plist = version produit dans `Directory.Build.props`).
2. Coller ici les rubriques utiles sous la section `## <version>` du changelog public.
3. Construire le dmg notarié, puis `tools\release.ps1 -Publish -RequireMac`.

## Prévu (27 décembre 2026) : premiers retours d'essai

- **Barre latérale** : elle se range et revient d'un seul mouvement, plus lent et plus doux. La recherche glisse avec elle.
- **Copier** : un clic sur la valeur elle-même (e-mail, identifiant, mot de passe) copie, comme sur le reste de la ligne.
- **Icône d'un coffre** : 60 icônes dessinées dans une grille, par thème. Clic droit sur le coffre › Icône…, ou Gérer le coffre. Windows et Android montrent la première lettre du nom pour celles qu'ils n'ont pas encore.

## Prévu (27 décembre 2026) : remplissage dans Safari et les apps

- **Mots de passe** proposés par Safari et les autres apps, avec Touch ID ou le mot de passe maître à chaque fois. À activer dans Réglages › Navigateur.
- **Clés d'accès** (macOS 14 et plus) : connexion et création. Une clé créée dans Safari rejoint le coffre au déverrouillage suivant d'asukey.
- **Codes 2FA** (macOS 15 et plus).
- **Site trompeur** : une alerte si l'adresse imite celle d'un site du coffre, et une confirmation avant de remplir.

## Prévu (travail du 27 décembre 2026) : Suki partout sur le Mac

- **Dans la barre des menus** : le visage de Suki remplace le cadenas. Sa pilule s'ouvre sous l'icône, au-dessus des autres apps, et rend le clavier en se refermant. Clic droit : ouvrir asukey, Réglages, verrouiller, quitter.
- **⌥Espace** l'appelle depuis toutes les apps. Le raccourci se change ou se retire dans Réglages › Général. Aucune autorisation demandée.
- **Demande à Suki** : « code nébula », « horizon », « ajoute une carte », « un mot de passe solide ». Elle propose, Entrée copie. ⌥↩ nom d'utilisateur, ⌃↩ code 2FA, ⌘↩ fiche, ⌘O site.
- **Changer un mot de passe** : l'ancien et le nouveau restent au-dessus du site jusqu'à « C'est changé ».
- **Coffre verrouillé** : elle dort, Touch ID la réveille.
- **Fermer la fenêtre** ne quitte plus asukey. Le verrouillage automatique continue, ⌘Q quitte.

## Prévu (travail du 27 décembre 2026) : Spotlight, Raccourcis et Siri

- **Quatre actions** : ouvrir une fiche, demander à Suki, générer un mot de passe, verrouiller. Le mot de passe neuf est copié, jamais affiché.
- **Coffre verrouillé** : la fiche demandée s'ouvre après le déverrouillage.
- **Mes fiches dans Spotlight et Siri** (Réglages › Confidentialité, coupé au départ) : macOS garde alors leur titre et leur site, jamais un identifiant, un mot de passe ni une note. Couper le réglage les efface.

## Prévu (travail du 27 décembre 2026) : interface plus cohérente

- **Suki et les Réglages** : elle s'en va quand la fenêtre des Réglages s'ouvre, et remonte avec un sourire dès que tu reviens au coffre.
- **Suki** : ses conseils suivent l'écran affiché, proposent une action et donnent la date d'expiration. Le clavier entre dans sa bulle et Échap la replie.
- **Mot de passe oublié ?** : sur l'écran verrouillé et à l'accueil, la clé de récupération du kit d'urgence rouvre le coffre et pose un nouveau mot de passe maître.
- **Changer le mot de passe maître** demande l'actuel, puis le nouveau deux fois.
- **Envoi sécurisé** : choisis les champs envoyés. Les secrets 2FA ne partent pas, les notes sont décochées, et enregistrer la page garde les codes affichés.
- **Fenêtre étroite** : une seule colonne, la liste ou la fiche.
- **Réglages** : messages, erreurs, mise à jour et éditeur s'ouvrent sur la fenêtre des Réglages.
- **Fiche** : « Dupliquer », suppression d'une clé d'accès, clé d'accès proposée avant la 2FA.
- **Densité Compact** : deux lignes dans la liste, barre latérale et Réglages resserrés.
- **Couleurs des coffres** : la même palette que sous Windows, sur Mac et sur iPhone.
- **Fenêtre** : les trois boutons restent à la même place entre l'écran verrouillé, l'accueil et le coffre.
- **Écran verrouillé** : l'erreur et « Verr. Maj est activée » s'affichent juste sous le champ.
- **Barre des menus** : un seul menu « asukey ». « Compte… » et « Verrouiller » sont sous « Réglages… », « Ouvrir un autre coffre… » dans « Fichier ».
- **Boutons désactivés** lisibles, interrupteurs du générateur alignés à droite, plus de carré blanc dans l'historique ni dans les notes, Mode voyage plus clair.

## Prévu (travail du 26 décembre 2026, 1.0.1) : mêmes corrections que Windows 1.0.1 et l'iPhone

- **Rien ne se perd en silence** : si le fichier du coffre ne peut pas être écrit (disque plein, dossier absent, accès refusé), asukey le dit, garde la modification et réessaie toutes les 5 secondes. Il prévient aussi avant de quitter. Un mot de passe maître ou un kit d'urgence qui n'a pas pu être enregistré ne change rien au coffre.
- **Éditeur** : si l'enregistrement échoue, la saisie reste ouverte avec la raison.
- **Verrouiller reste verrouillé** : Touch ID ne se relance plus aussitôt après. Entrée le lance, ou un retour dans asukey.
- **Suki plus petite** au lancement et sur l'écran verrouillé, comme sous Windows. Pendant Touch ID, elle ouvre les yeux et le reste de l'écran s'efface.
- **Liste** : après une mise à la corbeille ou aux archives, l'élément voisin s'ouvre. Suppr met à la corbeille, avec « Annuler ».
- **Liste sans trait** : les mois défilent avec leurs éléments, qui s'effacent en fondu sous l'en-tête.
- **« Nouvel élément »** est aligné à droite sur Suki, et la recherche à gauche sur le contenu de la liste.
- **Coffres** : une petite pilule de leur couleur, avec une icône ou la première lettre du nom. Clic droit sur un coffre : couleur et icône. Chaque coffre a par défaut une couleur bien différente ; deux coffres de la même couleur sont séparés une fois, puis ton choix est gardé.
- **Messages** : ils restent le temps de les lire. « Annuler » reste 10 secondes et revient si un autre message passe devant.
- **Plusieurs éléments** : une sélection déplacée, taguée ou archivée s'enregistre en une seule fois.
- **Restaurer une sauvegarde** : plus d'alerte « ancienne version » au déverrouillage qui suit. Touch ID reste activé si le fichier est seulement absent un moment.

## Prévu (travail du 25 décembre 2026, 1.0.0) : style pilule et Suki, comme Windows 1.0

- **Style pilule** : boutons, champs et rubriques sont des capsules, les menus deviennent des pilules, noires en clair et blanches en sombre. Le bleu est réservé à « Nouvel élément », à l'élément ouvert et aux liens.
- **Compte** : une pilule pleine en bas de la barre latérale (photo, nom, dossier du coffre). Un clic ouvre compte, partage, autre coffre, réglages, aide et verrouillage.
- **Barre latérale** : les tags y sont de nouveau, Archives et Corbeille aussi, juste au-dessus du compte.
- **« Filtrer », « Nouvel élément » et « Options »** ouvrent une pilule. Celle des options sort sous la barre de la fiche ; un deuxième clic la referme.
- **Plusieurs éléments** : clique sur l'icône d'un élément pour le cocher. Une pilule en bas propose de déplacer, ajouter un tag, mettre en favoris, archiver ou mettre à la corbeille. La fiche ouverte reste affichée.
- **Suki** : en bas à droite, elle donne le conseil du moment quand tu cliques. Elle ne parle d'elle-même que pour un mot de passe trouvé dans une fuite, porte les messages courts, et regarde ailleurs quand tu copies ou tapes un mot de passe. Réglages › Apparence › Suki : toujours, au clic, ou jamais.
- **Sentinelle** : « comptes en ordre » avec un bloc par compte, ce qu'il faut changer d'abord, puis « Quand tu auras le temps ».
- **Changer un mot de passe** : dans la fenêtre, une étape à la fois, portée par Suki.
- Archiver et mettre à la corbeille s'annulent depuis le message.
- **Compte et sécurité de connexion** : dans une pilule au violet du logo. Le noir et le blanc restent à Suki et aux menus.
- **Écran verrouillé** : Suki dort derrière ta photo (ou le logo). Une vague entoure la photo pendant la saisie. À l'ouverture, Suki se réveille et glisse à sa place.
- **Premier démarrage** : Suki pose les questions une à une (prénom, mot de passe maître, kit d'urgence, Touch ID, import, logos), ou retrouve le coffre d'un autre appareil.

## Prévu (travail du 25 décembre 2026) : changer un mot de passe pas à pas

- Sentinelle et fiche : « Changer » ouvre trois étapes (copier, changer sur le site, confirmer). La fiche garde l'ancien mot de passe jusqu'à la confirmation, et « Reprendre » retrouve un changement commencé, même sur un autre appareil. Même parcours sur l'iPhone.

## Prévu (travail du 22 décembre 2026) : interface refaite

- Interface refaite d'après la version Windows, avec les barres, menus et réglages habituels de macOS 26 et 27 (macOS 13 reste pris en charge).
- Style épuré : la couleur est réservée aux coffres, aux logos des sites et aux actions ; tuiles, icônes et fonds sont neutres.
- Barre latérale : tous les éléments, favoris, Sentinelle, puis les coffres (partagés compris) ; profil en bas, avec les archives et la corbeille dans son menu. Les tags sont dans le filtre de la liste (et dans la barre si on le demande dans Réglages › Apparence).
- Fenêtre d'un seul tenant : la barre latérale et la barre du haut partagent le même fond, la liste et la fiche sont dans un panneau arrondi.
- Barre du haut : grande recherche et bouton « Nouvel élément » ; page précédente et suivante au clavier (⌘[ et ⌘]) et dans le menu. Les actions de l'élément sont en haut de sa fiche.
- Logos des sites dans la liste, la fiche, la Sentinelle et l'accès rapide : téléchargés directement depuis chaque site, gardés sur le Mac, désactivables dans Réglages › Confidentialité. Jamais pour les adresses locales.
- Fiche sans encadré : un clic sur une ligne la copie, la robustesse ne paraît que si le mot de passe est à changer, parcours de sécurité de connexion, « Qui a accès » pour les coffres partagés. Pièces jointes et envoi sécurisé dans le menu « ⋯ ».
- Sentinelle : les mots de passe à changer, avec la raison de chacun, puis les autres points en simples lignes.
- Réglages rangés comme ceux du Mac : Protection, Données, Application, Avancé.
- Pour les développeurs : le workflow « Captures Mac » photographie chaque écran, en clair et en sombre, avec le coffre d'exemple.

## Prévu (travail du 19 décembre 2026) : interface et fonctions de la version Windows

- Barre latérale : profil en haut, Développeur, Archives et Corbeille en bas. Recherche « Rechercher dans … », bouton bleu Nouvel élément.
- Fiche : champs en cartes séparées, robustesse à droite du mot de passe, clé d'accès, envoi sécurisé.
- Réglages à tuiles colorées, avec les rubriques de la version Windows (confidentialité, accès d'urgence, générateur, alias, etc.).
- Sentinelle : parcours « Réparer les alertes ». Accès d'urgence et envoi sécurisé au même format que Windows. Import Proton Pass.

## Prévu (travail du 18 décembre 2026) : sans compte Apple (P3 readiness)

- **Pièces jointes** utilisables sur Mac (ouvrir, enregistrer, ajouter, retirer ; même AES-GCM que Windows).
- **Credential Provider** : sources + compilation CI (`CoffreAutoFill`) ; appex installable seulement avec compte Developer (docs/MAC-AUTOFILL.md).
- **Passkeys** : assertion ES256 dans CoffreKit (`PasskeyCrypto`) pour le provider (macOS 14+ une fois l'appex signé).
- **Bundle id** `dev.sierrda.asukey` + migration trousseau depuis `com.sierrda.coffre` (sans secrets Apple).
- **Compte** : identité et carte par défaut (sync profil Windows) + copie rapide.

## Prévu (travail du 18 décembre 2026) : polish UX wave 3 (P2)

- Toast et fiche vide : animations discrètes (ressort amorti, fondu / léger décalage).
- Menu asukey › Compte… avec raccourci **⇧⌘,** (Réglages › Compte).
- Réglages › Apparence : aperçu live (mini-liste) des pastilles accent / barre latérale / densité / thème.

## Prévu (travail du 18 décembre 2026) : polish UX wave 2 (P1)

- **Accès rapide** dans la barre de menus (MenuBarExtra) : chercher un élément et copier le mot de passe sans ouvrir la fenêtre principale.
- **Sélection multiple** (⌘-clic / ⇧-clic) et actions groupées : favoris, tag, archives, corbeille / restauration.
- **Filtres de recherche** dans le champ : `tag:…`, `cat:` / `catégorie:…`, `coffre:…` avec puces retirables.
- **Éditeur** : densité Sequoia (Apparence), aperçu Parcours + code 2FA pendant la saisie.
- **Accessibilité** VoiceOver renforcée sur Parcours, FieldRow et TotpRow.
- Menu asukey › Compte… ; ⌘A / ⇧⌘A tout sélectionner / désélectionner.

## Prévu (travail du 18 décembre 2026) : premier polish UX Sequoia

- Onglet **Compte** dans Réglages : prénom, nom, photo, emplacement du fichier .vault ; pied de barre latérale et bouton barre d'outils y mènent.
- Recherche dans la barre d'outils (⌘F), sous-titre « N résultats », états vides avec tuile bleue asukey et actions utiles.
- Fiche vide et anneau de verrouillage aux couleurs de la marque (logo + bleu #0570EB) ; fenêtre par défaut 1120×720.
- Sentinelle : message « Tout est en ordre » quand il n'y a rien à corriger ; texte clair si le coffre n'a pas encore de mots de passe.
- Export CSV : libellé neutre (sans citer d'autres produits).

## Prévu (travail du 15 décembre 2026) : l'interface Mac rattrape la 0.4.1 Windows

- **Sécurité de connexion** en « Parcours » sur chaque identifiant : mot de passe, 2FA, clé d'accès, trois étapes reliées qui prennent leur couleur une fois configurées ; une seule suggestion, la 2FA des sites qui la proposent (clic droit › Ne plus proposer).
- **Changer le mot de passe sur le site** (menu ⋯ de la fiche, menu Élément, Sentinelle) : la bonne page parmi plus de 900 sites connus, sinon l'adresse standard du site.
- Sentinelle : bouton « Changer » à côté de chaque mot de passe faible, réutilisé ou compromis, et nouvelle rubrique « 2FA à activer ».
- Fiche plus nette : titre en gras, site et coffre sous le titre, champs qui se teintent au survol avec « Copier » devenant « Copié » sur place, robustesse en pastille avec jauge, clés d'accès enregistrées listées.
- Confirmation avant d'abandonner une saisie dans l'éditeur (Annuler ou Échap).
- Fenêtre étroite : sous 1000 points, la barre latérale se range d'elle-même ; la fenêtre descend à 640 points de large.
- Menu **Élément** avec raccourcis : ⌥⌘C nom d'utilisateur, ⇧⌘C mot de passe, ⌃⌘C code 2FA, ⇧⌘O ouvrir le site, ⌘E modifier, ⌘D favori.
- Recherche sans accents ni majuscules, mot par mot (« eleve banque » trouve « Élève · Banque »).
- Liste vide qui dit pourquoi et propose l'action utile ; titres de la liste en gras.
- Nouveau logo (serrure) à l'ouverture, bleu d'asukey #0570EB par défaut, profil en bas de la barre latérale.

## Prévu (travail du 17 novembre 2026)

**Amélioration macOS** : l'application Mac rattrape une grande partie de la version Windows.

**Partage**
- Les coffres partagés s'ouvrent sur Mac : leurs éléments apparaissent avec les autres, modifiables si tu en es propriétaire ou éditeur. asukey retrouve le fichier .coffre-partage tout seul (dossier du coffre, iCloud Drive, OneDrive, Dropbox, Google Drive, pCloud) ; sinon clic droit sur le coffre › « Choisir le fichier partagé… ».
- Partager un coffre depuis le Mac (Réglages › Coffres › Gérer… › « Partager ce coffre… ») : le fichier partagé est enregistré dans le dossier synchronisé de ton choix.
- Inviter avec le code de partage (rôle Éditeur ou Lecteur), changer un rôle, retirer un membre (la clé du coffre change), arrêter le partage ou quitter un coffre ; empreinte de chaque membre à vérifier de vive voix.
- « Mon code de partage » à copier, et « Rejoindre un coffre partagé » avec vérification de l'empreinte du propriétaire.
- Les fichiers partagés écrits par le Mac et par Windows sont les mêmes : chacun lit et modifie ceux de l'autre.

**Réglages**
- Nouvelle rubrique Apparence : thème (comme macOS, clair, sombre), densité Confortable ou Compact, catégories, tags et nombres d'éléments dans la barre latérale, couleur de la barre latérale (mêmes teintes que sous Windows) et couleur d'accent, ou couleurs personnalisées.
- Nouvelle rubrique Coffres : créer, renommer, changer la couleur, supprimer un coffre (ses éléments vont dans la corbeille d'un autre coffre), marquer un coffre « sûr pour le voyage ».
- Historique des versions de chaque élément (menu ⋯ de la fiche › « Historique des versions… ») : remettre une version précédente.
- Archives : archiver un élément le retire des listes sans le supprimer ; rubrique Archives dans la barre latérale.
- Mode voyage sur Mac : archive chiffrée des coffres non sûrs, retirés du Mac, puis réintégrés au retour (archive compatible avec la version Windows).

**Outils** (Réglages › Outils)
- Import depuis un fichier CSV (Chrome, Safari, Firefox, Edge, LastPass, Dashlane, NordPass, Bitwarden…), Bitwarden (JSON), archive .1pux et Proton Pass ; export CSV.
- Kit d'urgence (Réglages › Sécurité) : PDF à imprimer avec une nouvelle clé de récupération et, si ton coffre en utilise une, la clé secrète.
- Sauvegardes : automatiques chaque jour au déverrouillage, ou à la demande, dans le dossier de ton choix ; liste des sauvegardes et restauration (archives compatibles avec la version Windows).
- Journal d'activité : derniers événements et export CSV complet.


## Première version (prévue en 0.1.5)

**Coffre pour macOS (première version)**
- Application Mac native (SwiftUI, macOS 13 ou plus récent, Apple Silicon et Intel), à télécharger en **Coffre-0.1.5-mac.dmg**.
- Ouvre le même fichier `.vault` que la version Windows, avec le même mot de passe maître (et la même clé secrète si tu en as une) : place-le dans iCloud Drive, OneDrive ou Dropbox. Les modifications faites sur le PC et sur le Mac sont fusionnées automatiquement, avec les mêmes règles que sur Windows.
- Écran de verrouillage identique dans l'esprit : ta photo de profil en carré arrondi, anneau animé pendant la vérification, Touch ID en bouton principal, jamais ton nom.
- Barre latérale (tous les éléments, favoris, catégories, coffres, tags, Sentinelle, corbeille), recherche, fiche avec copie au clic, code 2FA qui défile, création et modification des éléments avec le même générateur de mots de passe.
- Sentinelle : mots de passe faibles, réutilisés, comptes en double, score ; vérification facultative des mots de passe compromis (Have I Been Pwned, k-anonymat), comme sur Windows.
- Presse-papiers effacé automatiquement, secrets marqués confidentiels ; verrouillage automatique et à la mise en veille.
- Coffre sur Mac vérifie lui aussi les mises à jour sur le site.
- Pas encore sur Mac : remplissage dans le navigateur, passkeys, pièces jointes, coffres partagés, envois, Mode voyage, import et export. Ces données sont conservées intactes et restent utilisables depuis Windows.

