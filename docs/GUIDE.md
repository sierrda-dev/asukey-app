# Bienvenue dans asukey

asukey est un gestionnaire de mots de passe pour Windows 11. Tes mots de passe restent **sur ton ordinateur**, dans un fichier chiffré : aucun compte en ligne, aucun serveur.

## 1. Installer

Le plus simple : installe **asukey depuis le Microsoft Store** (0.1.7). Il se met ensuite à jour tout seul par le Store.

Avec le kit d'installation (version GitHub) :
1. Extrais le kit reçu (clic droit sur le zip › **Extraire tout**).
2. Double-clique **Installer asukey**.
3. Windows demande d'approuver l'éditeur d'asukey : réponds **Oui** (une seule fois par ordinateur).
4. asukey s'ouvre ; il est ensuite dans le menu Démarrer.

Si Windows affiche « Windows a protégé votre ordinateur » : **Informations complémentaires › Exécuter quand même**. asukey n'est pas encore signé par une autorité reconnue, c'est normal pour cette version de test.

Pour une **mise à jour**, refais la même chose avec le nouveau kit : ton coffre et tes réglages sont conservés.

## 2. Créer ton coffre

1. Choisis un **mot de passe maître** long et facile à retenir, par exemple quatre mots au hasard : `tortue-orage-cuillère-Lisbonne`. C'est le seul mot de passe à retenir.
2. Enregistre le **kit d'urgence** (PDF) et imprime-le. Il contient ta **clé de récupération** : sans elle, un mot de passe maître oublié ne peut pas être retrouvé, par personne.
3. Ton coffre est enregistré dans `Documents\asukey\asukey.vault` (ou `Documents\Coffre\Coffre.vault` s'il a été créé avant le renommage). Une sauvegarde chiffrée est faite automatiquement chaque jour.

> Personne ne peut récupérer ton mot de passe maître à ta place, ni l'auteur d'asukey : garde le kit d'urgence en lieu sûr.

## 3. Importer tes mots de passe

**Réglages › Importer et exporter › Importer depuis…** : Chrome, Edge, Firefox (CSV), 1Password (.1pux), Bitwarden (JSON) ou KeePass (.kdbx).

Dans Chrome ou Edge, l'export se trouve dans **Paramètres › Mots de passe › Exporter**. Supprime le fichier CSV après l'import : il contient tes mots de passe en clair.

## 4. Ajouter l'extension du navigateur

L'extension remplit les identifiants et utilise les passkeys dans Chrome, Edge, Brave et Firefox. Elle est livrée avec asukey (0.1.5.1) :

1. Dans asukey : menu **⋯** en haut de la barre latérale › **Installer l'extension de navigateur…** (ou Réglages › Navigateur › **Installer…**), puis choisis ton navigateur.
2. asukey copie l'extension dans le dossier `Extensions` à côté de ton coffre par défaut (`Documents\asukey`, ou `Documents\Coffre` pour une installation antérieure), copie le chemin et ouvre la page des extensions du navigateur.
3. Chrome, Edge, Brave : active le **Mode développeur**, clique **Charger l'extension non empaquetée**, colle le chemin (Ctrl+V) et **Sélectionner un dossier**. Firefox : **Charger un module complémentaire temporaire…** et colle le chemin de `manifest.json` (Firefox le retire à sa fermeture tant que l'extension n'est pas publiée par Mozilla).
4. Dans la même fenêtre d'asukey : **Générer le code d'association**, puis clique l'icône asukey dans le navigateur et saisis le code.

Après une mise à jour d'asukey, l'extension est actualisée toute seule (le navigateur la recharge à son prochain démarrage). Ne supprime pas ce dossier `Extensions`.

asukey doit être ouvert et déverrouillé pour que l'extension fonctionne.

### Passkeys sans l'extension (Windows 11, 0.1.8)

Avec Windows 11 à jour (mise à jour de sécurité de novembre 2025 ou plus récente), asukey peut devenir le gestionnaire de passkeys de Windows : les sites (dans tous les navigateurs) et les applications enregistrent et utilisent leurs passkeys dans asukey, avec Windows Hello.

1. **Réglages › Passkeys › Gestionnaire de passkeys de Windows** : active l'option.
2. Windows ouvre **Paramètres › Comptes › Passkeys › Options avancées** : active **asukey**.
3. Sur un site, choisis « Créer une passkey » : Windows propose asukey. Si le coffre est verrouillé, asukey s'ouvre et attend ton mot de passe ou Windows Hello.

Les passkeys enregistrées par l'extension et par Windows sont les mêmes : une passkey créée d'un côté fonctionne de l'autre.

## 5. Partager un coffre à plusieurs

Un coffre partagé est un fichier chiffré rangé dans un **dossier synchronisé** que tous les membres voient (OneDrive, Google Drive, Dropbox, iCloud, pCloud, ou un dossier réseau). Chaque membre l'ouvre avec sa propre clé ; le service de stockage ne peut rien lire. Tout se passe dans la page **Partage** de la barre latérale.

### La personne qui partage

1. Page **Partage** › **Nouveau coffre partagé** : choisis un modèle (Famille, Couple, Équipe…), un nom et l'endroit où le ranger (asukey propose les services installés).
2. **Qui invites-tu ?** : indique le prénom et ce que la personne pourra faire (**ajouter et modifier**, ou **voir et copier**).
3. asukey affiche un **code de six mots** et un message prêt à envoyer : **Copier le message**, puis colle-le dans un SMS, WhatsApp ou un e-mail.
4. Partage le dossier `asukey\Partagés` avec la personne dans OneDrive ou Google Drive (clic droit › Partager, avec l'autorisation de modifier) : le bouton **Ouvrir le dossier** y mène.

Dès que la personne a tapé le code, asukey l'ajoute au coffre à ta prochaine ouverture, et tu vois « Marie a rejoint « Famille » ».

Pour partager un coffre que tu as déjà : clic droit sur le coffre › **Partager ce coffre…**. Pour partager un seul élément : menu **⋯** de la fiche › **Partager avec…**.

### La personne invitée

1. Ajoute le dossier partagé à ton OneDrive (« Partagés avec moi » › **Ajouter à mon OneDrive**) ou à ton Google Drive.
2. Page **Partage** › **J'ai reçu une invitation** : asukey trouve l'invitation tout seul. Tape le code de six mots.
3. **Compare les six emojis d'identité** avec la personne qui t'invite (de vive voix ou au téléphone) : s'ils sont identiques, l'invitation vient bien d'elle.

Tu vois le coffre tout de suite, en lecture seule ; tu pourras le modifier (si ton rôle le permet) dès que le propriétaire aura ouvert asukey.

Les modifications de chacun se fusionnent automatiquement, même si deux personnes modifient le coffre en même temps, et la page Partage montre qui a changé quoi. Retirer un membre change la clé du coffre : il ne voit plus les nouveaux éléments. Une invitation non utilisée expire toute seule ; tu peux aussi l'annuler depuis la page Partage.

## 6. Plusieurs ordinateurs et accès d'urgence

- **Synchroniser** : **Réglages › Synchronisation › Déplacer le coffre…**, choisis un dossier OneDrive, Dropbox ou Google Drive. Sur ton autre ordinateur, écran de verrouillage › **⋮** › **Ouvrir un autre coffre…**, puis le même mot de passe maître (et la clé secrète, si tu en as une). Les modifications faites d'un côté apparaissent de l'autre en quelques secondes ; si les deux ont changé en même temps, asukey fusionne élément par élément.
- **Accès d'urgence** : un proche qui utilise asukey te donne son code de partage ; **Réglages › Accès d'urgence › Ajouter…** crée un fichier `.coffre-secours` que lui seul peut ouvrir. Remets-le comme une enveloppe scellée. Le jour venu, il choisit **Ouvrir un accès d'urgence reçu** dans ses réglages et obtient une copie de ton coffre (sans les pièces jointes), protégée par son propre mot de passe.

## 7. Bon à savoir

- **Mises à jour** : quand une nouvelle version sort, asukey te la propose avec ses nouveautés. « Mettre à jour maintenant » installe tout seul et rouvre asukey ; ton coffre et tes réglages sont conservés. Les installations faites avec un kit antérieur à la 0.1.2 doivent être mises à jour une dernière fois avec le kit.

- **Ctrl+Maj+Espace** ouvre l'accès rapide pour chercher un mot de passe depuis n'importe où. **Ctrl+Maj+Entrée** y tape l'identifiant et le mot de passe dans l'application que tu utilisais (logiciel, jeu, VPN…).
- **Clic droit** sur un élément de la liste : copier, ouvrir le site, **afficher en grand** (pour recopier un mot de passe sur une télé ou une console).
- **Windows Hello** (visage, empreinte, code PIN) : **Réglages › Sécurité**.
- La **Sentinelle** signale les mots de passe faibles, réutilisés ou apparus dans des fuites.
- asukey se verrouille tout seul après un temps d'inactivité, et quand tu verrouilles Windows.
- Pour désinstaller : **Paramètres Windows › Applications › asukey › Désinstaller**. Ton fichier de coffre dans Documents n'est pas supprimé.

## 8. Limites de cette version

asukey 0.1.7 prolonge la **première version d'utilisation** (0.1.0). Elle n'a pas encore fait l'objet d'un audit de sécurité indépendant. Garde une autre copie de tes mots de passe importants (export de ton ancien gestionnaire, kit d'urgence imprimé) le temps de t'assurer que tout fonctionne pour toi.

Sans serveur, deux choses restent impossibles : retirer à distance un accès d'urgence déjà remis, et imposer un délai d'attente avant son utilisation.
