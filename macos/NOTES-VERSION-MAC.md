# Notes de version d’asukey pour Mac

`tools/release.ps1` lit la section de la version publiée et l’ajoute à `version.json` dans le champ `macNotes`, signé avec le reste. Les points de premier niveau (« - … », 12 au plus) s’affichent dans la fenêtre de mise à jour du Mac. La section entière rejoint les notes GitHub et le README du site.

Écris chaque nouvelle version en tête, sous un titre de la forme « ## x.y.z ». Sans section pour la version publiée, le Mac affiche les nouveautés de `docs/CHANGELOG.md`.

## 1.0.2

- **Deux modifications de la même fiche sont gardées** : si tu changes une fiche sur deux appareils avant qu’ils se synchronisent, asukey ne jette plus la plus ancienne. Il te le dit en tête de la fiche.
  - « Comparer » montre ce qui change, côte à côte. Garde la version actuelle, prends l’autre, ou garde les deux fiches.
  - La version que tu ne gardes pas reste dans l’historique des modifications.
- **Synchronisation directe, sans cloud** : tes appareils s’envoient le coffre chiffré par le réseau local. Désactivée par défaut, à activer dans Réglages › Appareils.
  - Les deux appareils doivent être sur le même réseau, avec asukey ouvert et déverrouillé.
  - **Ajouter un appareil** : le nouvel appareil reçoit ton coffre avec un code valable cinq minutes, une seule fois. Un Mac peut scanner le QR code avec sa caméra.
  - Ton mot de passe maître n’est jamais envoyé. Les fichiers des coffres partagés restent dans votre dossier commun.
- **En anglais et en espagnol** : asukey suit la langue du Mac, ou celle que tu choisis dans Réglages › Général. Le remplissage dans Safari, le kit d’urgence, la page d’envoi sécurisé, Siri et les Raccourcis suivent aussi.

## 1.0.1

- **asukey arrive sur Mac** : une application native pour macOS 13 ou plus récent, sur Apple Silicon et Intel. Elle ouvre le même fichier `.vault` que la version Windows, avec le même mot de passe maître.
  - Range le coffre dans iCloud Drive, OneDrive, Dropbox ou un autre dossier synchronisé : les modifications du PC et du Mac sont fusionnées.
  - Déverrouillage par mot de passe maître, clé secrète ou Touch ID. Verrouillage automatique et à la mise en veille.
- **Rien ne se perd en silence** : si le fichier du coffre ne peut pas être écrit, asukey te le dit, garde ta modification et réessaie tout seul. Il te prévient aussi avant de quitter.
  - Un mot de passe maître ou un kit d’urgence qui n’a pas pu être enregistré ne change rien au coffre.
  - Dans l’éditeur, une saisie qui n’a pas pu être enregistrée reste ouverte avec la raison.
  - Déplacer un élément d’un coffre à l’autre, ou arrêter un partage, ne le fait plus disparaître à la synchronisation suivante.
  - Une sélection déplacée, taguée ou archivée s’enregistre en une seule fois.
  - Un fichier devenu illisible ou remplacé par un autre coffre n’est pas écrasé : ta modification attend. S’il reste illisible, tu peux le mettre de côté et enregistrer.
  - Un kit d’urgence créé sur un autre appareil est repris au lieu d’être annulé.
  - Si le Mode voyage a été activé ou désactivé sur un autre appareil, asukey te demande quel état garder avant d’écrire.
- **Remplissage dans Safari et les apps** : tes mots de passe sont proposés au bon endroit, avec Touch ID ou le mot de passe maître à chaque fois. À activer dans Réglages › Navigateur.
  - Clés d’accès (macOS 14 et plus) : connexion et création. Une clé créée dans Safari rejoint le coffre au déverrouillage suivant d’asukey, et attend tant que le coffre n’est pas vraiment enregistré.
  - Codes 2FA (macOS 15 et plus).
  - Site trompeur : une alerte si l’adresse imite celle d’un site du coffre, et une confirmation avant de remplir.
- **Accueil** : asukey s’ouvre sur une page qui rassemble tes champs épinglés, tes favoris et ce que tu utilises le plus.
  - Épingle un mot de passe, un code 2FA ou un numéro de carte depuis la fiche. Range les champs et les favoris en les faisant glisser.
  - Chaque section se replie, se masque ou change de place. Pour ouvrir asukey ailleurs : Réglages › Général.
- **Recherche rapide** : appelle-la depuis toutes les apps avec ⌥Espace, ou d’un clic sur l’icône d’asukey dans la barre des menus.
  - « code nébula », « ajoute une carte », « un mot de passe solide » : elle propose, Entrée copie. ⌥↩ copie le nom d’utilisateur, ⌃↩ le code 2FA, ⌘↩ ouvre la fiche.
  - Changer un mot de passe : l’ancien et le nouveau restent au-dessus du site jusqu’à « C’est changé ».
  - Le raccourci se change ou se retire dans Réglages › Général. Fermer la fenêtre laisse asukey ouverte, ⌘Q la quitte.
- **Spotlight, Raccourcis et Siri** : ouvre une fiche, demande à asukey, génère un mot de passe ou verrouille asukey.
  - Réglages › Confidentialité › Mes fiches dans Spotlight et Siri (coupé au départ) : macOS garde alors leur titre et leur site, jamais un identifiant, un mot de passe ni une note.
- **Coffres et partage** : crée des coffres, partage-les avec tes proches et invite-les avec leur code de partage. Le Mac et Windows lisent et modifient les mêmes fichiers partagés.
  - Chaque coffre a une pilule de couleur avec sa première lettre, ou une icône à choisir parmi 60, les mêmes que sous Windows et sur iPhone. Clic droit sur le coffre › Icône….
  - Rôles Éditeur et Lecteur, empreinte de chaque membre à vérifier, arrêt du partage.
  - Un nouveau coffre partagé n’écrase pas un fichier existant, et arrêter un partage enregistre d’abord ton coffre.
  - Si un coffre partagé ne peut pas être écrit, asukey te le dit et annule la modification. Ses pièces jointes restent à côté du fichier partagé.
- **Fiches complètes** : identifiants, codes 2FA, clés d’accès, cartes, identités, notes et pièces jointes. Un clic sur une valeur la copie.
  - Un problème sur un compte s’affiche en tête de sa fiche, avec ce qu’il faut faire.
  - Après une copie, un anneau se vide jusqu’à l’effacement du presse-papiers.
  - 2FA : asukey lit le QR code affiché à l’écran (macOS 14 et plus) ou dans une image copiée.
  - Dupliquer, archiver, mettre à la corbeille avec « Annuler », et retrouver une version précédente dans l’historique.
  - La copie temporaire d’une pièce jointe ouverte est effacée au verrouillage et quand tu quittes asukey.
  - Plusieurs éléments à la fois : déplacer, taguer, mettre en favoris, archiver ou mettre à la corbeille.
  - Liste triée par titre, date de création, dernière modification ou usage, et filtrée par clé d’accès, 2FA ou mot de passe à changer.
  - Recherche sans accents ni majuscules, avec les filtres `tag:`, `cat:` et `coffre:`.
- **Sentinelle** : tes comptes en ordre, ce qu’il faut changer d’abord, et une vérification facultative des fuites de mots de passe.
  - Changer un mot de passe en trois étapes. Le nouveau est enregistré dans le coffre avant d’être copié, la fiche garde l’ancien jusqu’à ta confirmation, et « Reprendre » retrouve un changement commencé.
- **Tes données** : import depuis un navigateur ou un autre gestionnaire, export, sauvegardes automatiques, Mode voyage, kit d’urgence et envoi sécurisé.
  - « Mot de passe oublié ? » rouvre le coffre avec la clé de récupération du kit d’urgence.
  - Touch ID ou ton mot de passe maître est demandé avant un export en clair, le Mode voyage ou un nouveau kit d’urgence.
  - Chaque restauration garde une copie du coffre d’avant, sans écraser la précédente.
  - Les sauvegardes et les archives du Mode voyage sont compatibles avec la version Windows.
- **Interface** : menus en liste sous leur bouton, Réglages en couleur, thème clair ou sombre, densité Compact, et une seule colonne dans une fenêtre étroite.
  - Les logos des sites se coupent dans Réglages › Confidentialité.
  - Réglages › À propos : politique de confidentialité et licence de la liste des pages de changement de mot de passe.
