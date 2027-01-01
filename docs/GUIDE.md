# Bienvenue dans asukey

asukey est un gestionnaire de mots de passe pour Windows 11. Tes mots de passe restent **sur ton ordinateur**, dans un fichier chiffré : un fichier brouillé que seul ton mot de passe peut lire. Tu n’as pas de compte en ligne. Il n’y a pas de serveur asukey.

Ce guide suit l’ordre utile : installer, créer le coffre, importer, relier le navigateur, puis partager ou synchroniser.

## 1. Installer

Tu as deux façons d’installer asukey : le Microsoft Store ou GitHub.

### Le plus simple : Microsoft Store

1. Ouvre asukey sur le Microsoft Store : https://apps.microsoft.com/detail/9PNJ014KZP63
2. Clique sur **Obtenir**.
3. Quand c’est fini, ouvre asukey depuis le menu Démarrer.

Le Store met ensuite asukey à jour tout seul.

### Autre voie : GitHub

1. Ouvre la page des versions d’asukey sur GitHub : https://github.com/sierrda-dev/asukey/releases/latest
2. Dans **Assets**, télécharge le fichier `asukey-…-setup.exe`. C’est l’installateur : un seul fichier à double-cliquer.
3. Double-clique sur ce fichier.
4. Windows demande d’approuver l’éditeur d’asukey. Réponds **Oui**. Tu ne le fais qu’une fois par ordinateur.
5. asukey s’ouvre. Tu le retrouves ensuite dans le menu Démarrer.

Si Windows affiche « Windows a protégé votre ordinateur » : **Informations complémentaires › Exécuter quand même**. L’installateur n’est pas encore signé par une autorité reconnue par Windows.

Ensuite, asukey te propose lui-même les nouvelles versions. Tu peux aussi le mettre à jour à la main : télécharge le nouvel installateur sur la même page GitHub et double-clique dessus. Ton coffre et tes réglages sont conservés.

## 2. Créer ton coffre

1. Choisis un **mot de passe maître** long et facile à retenir. C’est le seul mot de passe à retenir. Exemple de forme : quatre mots au hasard, `tortue-orage-cuillère-Lisbonne`.
2. Enregistre le **kit d’urgence** (PDF) et imprime-le. Il contient ta **clé de récupération**. Cette clé sert si tu oublies le mot de passe maître. Sans mot de passe maître ni kit d’urgence, personne ne peut rouvrir le coffre. L’écran « Protège ton accès » permet de continuer sans enregistrer le PDF. La Sentinelle signale alors la clé de récupération manquante. Fais-le dès que tu peux : **Réglages › Sécurité**.
3. Ton coffre est enregistré dans `Documents\asukey\asukey.vault` (ou `Documents\Coffre\Coffre.vault` s’il a été créé avant le changement de nom). Une sauvegarde chiffrée est faite automatiquement chaque jour.

> Personne ne peut récupérer ton mot de passe maître à ta place, ni l’auteur d’asukey. Garde le kit d’urgence en lieu sûr, hors de l’ordinateur si tu peux.

## 3. Importer tes mots de passe

1. Dans ton navigateur ou ton ancien gestionnaire, exporte tes mots de passe vers un fichier.
2. Dans asukey : **Réglages › Importer et exporter › Importer depuis…**.
3. Choisis la ligne qui correspond au fichier que tu as obtenu (export de Chrome, Edge ou Firefox, ou fichier d’un autre gestionnaire).
4. asukey ajoute les éléments dans ton coffre.
5. Supprime ensuite le fichier exporté. Il contient souvent tes mots de passe en clair, c’est-à-dire lisibles sans mot de passe.

Dans Chrome ou Edge, l’export se trouve dans **Paramètres › Mots de passe › Exporter**.

## 4. Ajouter l’extension du navigateur

L’extension remplit tes identifiants dans Chrome, Edge, Brave et Firefox. Elle peut aussi utiliser les passkeys. Une **passkey** (clé d’accès) sert à se connecter sans taper de mot de passe.

1. Dans asukey : **Réglages › Navigateur › Installer…**.
2. Choisis ton navigateur, puis **Ouvrir la boutique**.
3. Installe l’extension depuis la boutique du navigateur.
4. Dans l’extension, clique **Connecter à asukey**. asukey passe devant et demande **Autoriser ce navigateur ?**. Accepte.
5. Si la connexion en un clic n’est pas possible : dans asukey, **Réglages › Navigateur**, copie le code, puis saisis-le dans l’extension. Le code est valable 5 minutes.

asukey doit être ouvert pour que l’extension fonctionne. Si le coffre est verrouillé, l’extension propose de le déverrouiller.

Opera, Vivaldi et les autres navigateurs basés sur Chrome utilisent l’extension Chrome.

### Clés d’accès sans l’extension (Windows 11)

Avec Windows 11 à jour (mise à jour de sécurité de novembre 2025 ou plus récente), asukey peut devenir le gestionnaire de passkeys de Windows. Les sites, dans tous les navigateurs, et les applications peuvent alors enregistrer et utiliser leurs passkeys dans asukey, avec Windows Hello.

1. **Réglages › Clés d’accès › Gestionnaire de clés d’accès de Windows** : active l’option.
2. Windows ouvre **Paramètres › Comptes › Passkeys › Options avancées** : active **asukey**.
3. Sur un site, choisis « Créer une passkey ». Windows propose asukey. Si le coffre est verrouillé, asukey s’ouvre et attend ton mot de passe ou Windows Hello.

Les passkeys enregistrées par l’extension et par Windows sont les mêmes : une passkey créée d’un côté fonctionne de l’autre.

## 5. Partager un coffre à plusieurs

Un coffre partagé est un fichier chiffré rangé dans un **dossier synchronisé** que tous les membres voient (OneDrive, Google Drive, Dropbox, iCloud, pCloud, ou un dossier réseau). Chaque membre l’ouvre avec sa propre clé. Le service de stockage ne peut rien lire. Tout se passe dans la page **Partage** de la barre latérale.

### La personne qui partage

1. Page **Partage** › **Nouveau coffre partagé** : choisis un modèle (Famille, Couple, Équipe…), un nom et l’endroit où le ranger.
2. **Qui invites-tu ?** : indique le prénom et ce que la personne pourra faire (**ajouter et modifier**, ou **voir et copier seulement**).
3. asukey affiche un **code de six mots** et un message prêt à envoyer. Clique **Copier le message**, puis colle-le dans un SMS, une messagerie ou un e-mail.
4. Partage le dossier `asukey\Partagés` avec la personne dans OneDrive ou Google Drive (clic droit › Partager, avec l’autorisation de modifier). Le bouton **Ouvrir le dossier** y mène.

Dès que la personne a tapé le code, asukey l’ajoute au coffre à ta prochaine ouverture. Tu vois alors un message du type « Marie a rejoint « Famille » ».

Pour partager un coffre que tu as déjà : clic droit sur le coffre › **Partager ce coffre…**. Pour partager un seul élément : bouton **Options** de la fiche › **Envoi sécurisé…**. Il crée une page chiffrée pour une personne, avec un code à transmettre à part.

### La personne invitée

1. Ajoute le dossier partagé à ton OneDrive (« Partagés avec moi » › **Ajouter à mon OneDrive**) ou à ton Google Drive.
2. Page **Partage** › **J’ai reçu une invitation**. asukey trouve l’invitation tout seul. Tape le code de six mots.
3. **Compare les six emojis d’identité** avec la personne qui t’invite, de vive voix ou au téléphone. S’ils sont identiques, l’invitation vient bien d’elle.

Tu vois le coffre tout de suite, en lecture seule. Tu pourras le modifier, si ton rôle le permet, dès que le propriétaire aura ouvert asukey.

Les modifications de chacun se fusionnent automatiquement, même si deux personnes modifient le coffre en même temps. La page Partage montre qui a changé quoi. Retirer un membre change la clé du coffre : cette personne ne voit plus les nouveaux éléments. Une invitation non utilisée expire toute seule. Tu peux aussi l’annuler depuis la page Partage.

## 6. Plusieurs ordinateurs et accès d’urgence

- **Synchroniser par un service** : **Réglages › Synchronisation**. Tu peux connecter OneDrive, Google Drive ou Dropbox, indiquer un serveur WebDAV, ou déplacer le coffre dans un dossier déjà synchronisé. Sur l’autre ordinateur, au premier lancement : **Oui, sur un autre appareil**, puis le même service et le même mot de passe maître (et la clé secrète, si tu en as une). Les modifications faites d’un côté apparaissent de l’autre.
- **Synchroniser sans cloud** : **Réglages › Synchronisation › Directement entre tes appareils**. Tes appareils s’envoient le coffre chiffré par le réseau local, sans cloud ni serveur. Active **Synchroniser par le réseau local**, puis **Ajouter un appareil…** affiche un code. Sur le nouvel appareil : **Oui, sur un autre appareil › En Wi-Fi, avec un code**. Les deux doivent être sur le même réseau, avec asukey ouvert et déverrouillé.
- **Si la même fiche est modifiée sur deux appareils** avant leur synchronisation, asukey garde les deux versions et te laisse choisir.
- **Accès d’urgence** : un proche qui utilise asukey te donne son code de partage. **Réglages › Accès d’urgence › Ajouter…** crée un fichier `.coffre-secours` que lui seul peut ouvrir. Remets-le comme une enveloppe scellée. Le jour venu, il choisit **Réglages › Accès d’urgence › Ouvrir un accès d’urgence reçu** et obtient une copie de ton coffre (sans les pièces jointes), protégée par son propre mot de passe.

## 7. Bon à savoir

- **Mises à jour** : quand une nouvelle version sort, asukey te la propose avec ses nouveautés. « Mettre à jour maintenant » installe et rouvre asukey. Ton coffre et tes réglages sont conservés. La version du Microsoft Store se met à jour par le Store, la version installée depuis GitHub par asukey lui-même.
- **L’accueil** rassemble tes favoris, les éléments récents et ceux que tu ouvres souvent. Pour y copier un champ d’un clic, ouvre une fiche, passe la souris sur le champ et clique sur l’épingle. **Personnaliser l’accueil**, en bas de la page, choisit les rubriques et leur ordre.
- **Ctrl+Maj+Espace** ouvre la recherche rapide depuis n’importe quelle application. Demande un mot de passe, un code 2FA, un mot de passe neuf ou une fiche à ajouter : Entrée copie, et elle se referme. **Ctrl+Maj+Entrée** tape l’identifiant et le mot de passe dans l’application que tu utilisais. Le raccourci se règle dans **Réglages › Apparence › Raccourci de la recherche rapide**.
- **L’icône près de l’heure** (parfois derrière la flèche) : un clic ouvre la recherche rapide, un clic droit permet d’ouvrir, de verrouiller ou de quitter asukey. Tant qu’elle est affichée, fermer la fenêtre laisse asukey ouverte. **Réglages › Apparence › Icône près de l’heure** la retire.
- **Clic droit** sur un élément de la liste : copier, ouvrir le site, **afficher en grand** (pour recopier un mot de passe sur une télé ou une console).
- **Windows Hello** (visage, empreinte, code PIN) : **Réglages › Sécurité**. Une clé de sécurité USB peut aussi déverrouiller asukey, si tu en ajoutes une.
- La **Sentinelle** signale les mots de passe faibles, réutilisés ou apparus dans des fuites. Elle te guide ensuite pour les changer, un par un.
- Un **code 2FA** est un nombre qui change toutes les 30 secondes. asukey peut le ranger à côté de l’identifiant et le remplir dans le navigateur. Pour l’ajouter : affiche le QR code du site, clique sur **Modifier**, ajoute le champ **Code 2FA** s’il n’y est pas, puis clique sur son icône de QR code. asukey le lit à l’écran.
- **Au clavier**, dans une fiche ouverte : **Ctrl+C** copie l’identifiant, **Ctrl+Maj+C** le mot de passe, **Ctrl+Alt+C** le code 2FA, **Ctrl+E** modifie. **Maj+F1** montre tous les raccourcis.
- asukey se verrouille tout seul après un temps d’inactivité, et quand tu verrouilles Windows.
- Pour désinstaller : **Paramètres Windows › Applications › asukey › Désinstaller**. Ton fichier de coffre dans Documents n’est pas supprimé.

## 8. Limites de cette version

asukey n’a pas encore fait l’objet d’un audit de sécurité indépendant. Un audit est une relecture du code par des spécialistes extérieurs. Garde une autre copie de tes mots de passe importants (export de ton ancien gestionnaire, kit d’urgence imprimé) le temps de t’assurer que tout fonctionne pour toi.

Sans serveur, deux choses restent impossibles : retirer à distance un accès d’urgence déjà remis, et imposer un délai d’attente avant son utilisation.
