# Notes de la future version macOS (non publiées)

Retirées du journal public le 18 novembre 2026 : la version Mac n'est pas encore disponible.
À remettre dans docs/CHANGELOG.md le jour de sa sortie.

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
- Import depuis un fichier CSV (Chrome, Safari, Firefox, Edge, LastPass, Dashlane, NordPass, 1Password, Bitwarden…), Bitwarden (JSON) et 1Password (.1pux) ; export CSV.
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

