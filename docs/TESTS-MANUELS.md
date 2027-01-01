# Tests manuels avant publication

À passer sur le paquet installé (installateur EXE ou Store), pas seulement dans Visual Studio. Les tests automatiques couvrent le cœur
(chiffrement, coffre, synchro, pont de l'extension) et l'extension dans Chrome ; l'interface WinUI ne se teste qu'ici.
Cocher chaque ligne ; noter la version et la date en bas.

## 1. Première installation (profil Windows sans asukey)
- [ ] Accueil : panneau animé, « Créer mon coffre », étapes Profil → Mot de passe → Kit d'urgence → Bien démarrer.
- [ ] Kit d'urgence enregistré en PDF, lisible.
- [ ] Windows Hello activé depuis l'accueil.
- [ ] Fenêtre étroite : le panneau de gauche se replie, rien n'est coupé.

## 2. Verrouillage
- [ ] Déverrouillage par mot de passe ; mauvais mot de passe refusé.
- [ ] Windows Hello : le champ reste sombre, l'interface répond pendant la vérification, annulation possible.
- [ ] Verrouillage auto (inactivité, veille de Windows).

## 3. Éléments
- [ ] Créer un identifiant (avec et sans nom d'utilisateur, avec « Se connecte avec »).
- [ ] Modifier, archiver, supprimer, restaurer depuis Supprimés récemment.
- [ ] Fiche : survol (Copier, flèche, menu), clic sur la ligne copie, la flèche ne copie pas.
- [ ] Clavier : Tab arrive sur chaque champ, Entrée copie, notification « … copié ».
- [ ] Code 2FA : copie, compte à rebours ; passkey : suppression par le menu.
- [ ] Recherche (Ctrl+F, Ctrl+K) et suggestions.
- [ ] Accueil (1.0.1) : épingler un mot de passe et un code 2FA depuis une fiche, les copier d'un clic, les retirer au clic droit ; replier une carte, fermer et rouvrir asukey : tout est gardé.
- [ ] Accueil (1.0.1) : au déverrouillage, les champs épinglés se posent un à un, une seule fois ; le trait jaune d’un code 2FA se vide en 30 s.
- [ ] Accueil (1.0.1) : en plein écran, barre latérale affichée puis masquée, et en petite fenêtre : la page reste centrée, rien n’est coupé à droite.
- [ ] Fiche avec un problème : « Le changer », « Ignorer » puis « Annuler ».
- [ ] « Nouvel élément », « Filtrer » et « Options » ouverts sur l'accueil, la Sentinelle et une fiche à problème : la liste s’ouvre juste sous le bouton ; la page ne bouge pas. Chaque action du menu répond au clic, même au-dessus de la barre de titre.
- [ ] Verrouillage avec Windows Hello actif (1.0.1) : Ctrl+L puis taper aussitôt son mot de passe : il s’écrit dans le champ. Refaire avec Entrée, champ vide : Windows Hello se lance.
- [ ] Éditeur en fenêtre basse (1.0.1) : une identité et une note de 40 lignes à 600 px de haut : les champs restent visibles et défilent jusqu’en bas ; écrire une longue note ne réduit pas la zone.
- [ ] Texte de plusieurs lignes (1.0.1) : une note, une adresse et une clé SSH de plusieurs lignes ; Modifier, changer seulement le titre, Enregistrer : toutes les lignes sont encore là.
- [ ] Recherche sans résultat puis corrigée (1.0.1) : le panneau de droite ne garde pas « Aucun résultat ».
- [ ] Conseil du navigateur (1.0.1) : un clic sur ✕ le ferme ; il revient une fois au démarrage suivant, puis plus jamais.
- [ ] Aucun visage de Suki (1.0.1) : premier démarrage, accueil, fiche à problème, Sentinelle, recherche rapide, icône près de l’heure, Réglages et extension. Refaire avec les réglages d’une 1.0.0 où elle était affichée.
- [ ] Réglages (1.0.1) : passer d’une rubrique à l’autre à la souris et au clavier ; la capsule glisse, la page repart du haut, le focus reste sur la rubrique.
- [ ] Tri et filtres (1.0.1) : les cinq critères dans les deux sens, à la souris et aux flèches (le menu reste ouvert) ; l’ordre choisi revient après un redémarrage ; « Seulement » se combine à une catégorie et se retire d’un second clic.
- [ ] Recherche (1.0.1) : contour bleu dès qu’on clique dedans, intérieur inchangé, et contour gris en cliquant ailleurs, avec Échap et après avoir ouvert un résultat.
- [ ] Confort (1.0.1) : ranger les champs épinglés et les favoris à la souris puis avec Ctrl+Maj+flèches (l’ordre reste après un redémarrage, un simple clic copie ou ouvre toujours) ; trier, filtrer et supprimer dans la liste ; copier et suivre l’anneau jusqu’à l’effacement ; attendre un nouveau code 2FA. Refaire avec les animations de Windows coupées.
- [ ] QR code 2FA (1.0.1) : afficher le QR code d’un site, Modifier › Code 2FA › icône du QR code : le compte lu s’affiche sous le champ et le code est accepté par le site. Refaire avec asukey posée sur le QR code, sur un deuxième écran, avec une image copiée (Win+Maj+S) : elle est annoncée et ne remplit le champ qu’après « Utiliser ce QR code ». Refaire sans QR code.
- [ ] Clavier (1.0.1) : chercher un nom puis Entrée ouvre la fiche ; Ctrl+C, Ctrl+Maj+C, Ctrl+Alt+C copient identifiant, mot de passe et code ; Ctrl+E modifie ; du texte sélectionné et un champ de saisie gardent leur Ctrl+C ; Maj+F1 liste les raccourcis.
- [ ] Recherche rapide (1.0.1) : Ctrl+Maj+Espace depuis un navigateur, une application en plein écran et un deuxième écran ; « code … » puis Entrée copie, la pilule s'en va et le clavier revient à l'application d'avant.
- [ ] Icône près de l'heure : clic (pilule), clic droit (ouvrir, réglages, verrouiller, quitter) ; fermer la fenêtre garde asukey ouverte, le verrouillage automatique continue ; Quitter ferme vraiment.
- [ ] Coffre verrouillé : dans la recherche rapide, Windows Hello ouvre le coffre ; sans Hello, elle ouvre la fenêtre d'asukey.
- [ ] Changer un mot de passe depuis la pilule : la page s'ouvre, l'ancien et le nouveau restent au-dessus, « C'est changé » met la fiche à jour, « Plus tard » garde le changement à finir.
- [ ] Clic droit sur asukey dans la barre des tâches : recherche rapide, générer un mot de passe, verrouiller.
- [ ] Recherche du haut : copier l'identifiant et le mot de passe depuis un résultat, à la souris et au clavier.

## 4. Extension
- [ ] Écrans de la 1.0.1 : fenêtre, liste sous un champ et message d’enregistrement, en clair et en sombre, dans Chrome, Edge et Firefox. Un mot de passe trouvé dans une fuite est signalé dans la liste et en tête de la fiche ; « Le changer » ouvre asukey.
- [ ] Réglages › Navigateur › Générer un code : pastille, copie, expiration.
- [ ] Association depuis Chrome, Edge et Firefox (versions des boutiques).
- [ ] Remplissage, enregistrement d'un nouvel identifiant, mise à jour d'un mot de passe.
- [ ] Ctrl+Maj+L et clic droit (Remplir, Générer).
- [ ] « Continuer avec Google » : proposition au retour sur le site.

## 5. Synchronisation et sauvegardes
- [ ] OneDrive et Google Drive : connexion, synchronisation, déconnexion ; l'adresse e-mail n'apparaît nulle part.
- [ ] Google Drive (1.0.1) : détecté en mode « diffuser » (lecteur G:) et en mode « dupliquer » (dossier du PC) ; installé mais déconnecté → « Ouvrir Google Drive », puis la ligne change toute seule après la connexion.
- [ ] Synchro directe (1.0.2), un PC et un Mac sur le même Wi-Fi, dans les deux sens : Ajouter un appareil, code recopié puis QR code scanné par le Mac ; le coffre s'ouvre avec le mot de passe habituel, pièces jointes comprises.
- [ ] Synchro directe (1.0.2) : une modification arrive sur l'autre en moins de 5 secondes ; accepter puis refuser la question du pare-feu de Windows ; refuser le réseau local sur Mac ; code expiré ; un appareil verrouillé.
- [ ] Fiche modifiée sur deux appareils sans réseau, puis synchronisée (1.0.2) : les deux versions sont proposées, et chacun des trois choix se retrouve sur l'autre appareil.
- [ ] Deux appareils : modification sur l'un, visible sur l'autre ; modification simultanée fusionnée.
- [ ] Sauvegarde puis restauration.
- [ ] Export chiffré, puis import dans un autre coffre ; import CSV (navigateur).

## 6. Partage et sécurité
- [ ] Coffre partagé : invitation par code de six mots, confirmation, retrait d'un membre.
- [ ] Accès d'urgence : création du fichier, ouverture par un autre compte.
- [ ] Mode voyage : retrait puis réintégration.
- [ ] Sentinelle : alertes cohérentes, vérification des fuites (si activée).
- [ ] Sentinelle — Réparer (0.4.2) : avec des mots de passe faibles / réutilisés, « Réparer N alerte(s) » ouvre le parcours « Réparer ma sécurité » ; générer, enregistrer et suivant met à jour l'élément et avance ; Passer / Ignorer / Arrêter se comportent comme attendu ; la file respecte l'ordre compromis → réutilisés → faibles.
- [ ] Clé de sécurité (0.4.1) : Réglages › Sécurité › Ajouter une clé (YubiKey avec code PIN) ; verrouiller ; « Déverrouiller avec une clé de sécurité » ouvre le coffre ; une autre clé non enregistrée est refusée ; « Retirer » fait disparaître le bouton ; une clé sans code PIN demande d'en créer un.
- [ ] Alias e-mail (0.4.1) : Réglages › Générateur › SimpleLogin (ou addy.io, Fastmail) + jeton ; « Créer un alias d'essai » ; dans l'éditeur, « Nouvel alias » remplit le nom d'utilisateur ; dans le navigateur, « Créer un alias e-mail » sur un formulaire d'inscription ; jeton faux → message clair.
- [ ] Abandon de saisie (0.4.1) : modifier un élément puis ✕ ou Échap → « Abandonner tes modifications ? » ; Continuer la saisie garde tout ; sans modification, la fenêtre se ferme directement.
- [ ] Fenêtre étroite (0.4.1) : réduire la fenêtre à 520 px : barre latérale masquée, liste seule, clic → fiche avec « ← Liste », Échap revient ; Réglages lisibles ; élargir → tout revient.

## 7. Mise à jour
- [ ] Mise à jour depuis la version précédente (installateur) : coffre, réglages et Windows Hello conservés.
- [ ] Données dans `%LOCALAPPDATA%\asukey` ; l'ancien `%LOCALAPPDATA%\Coffre` est resté intact.
- [ ] Journal `%LOCALAPPDATA%\asukey\asukey.log` sans erreur inattendue.

---
Version testée : ________ · Date : ________ · Windows : ________
