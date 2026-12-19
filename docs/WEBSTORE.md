# Publier l'extension asukey (Chrome, Edge, Firefox)

**Tu cherches seulement à installer l’extension ?** Dans asukey : menu **⋯** › **Installer l’extension de navigateur…**, puis suis les étapes du [guide](GUIDE.md). Cette page sert à publier l’extension dans les boutiques.

Depuis 0.1.8, l'extension se publie dans les trois boutiques. Une fois publiée, « Installer l'extension » dans asukey ouvre la boutique au lieu du mode développeur du navigateur (plus d'avertissement, mises à jour automatiques), ce que demande aussi la certification du Microsoft Store.

## 1. Fabriquer les paquets

```powershell
powershell -ExecutionPolicy Bypass -File tools\webstore.ps1
```

Le script vérifie l'extension (versions, traductions, aucun code chargé depuis Internet, autorisations) puis crée dans `release\boutiques\` :

| Fichier | Boutique |
|---|---|
| `asukey-extension-<version>-chrome.zip` | Chrome Web Store **et** Microsoft Edge Add-ons |
| `asukey-extension-<version>-firefox.zip` | Firefox (addons.mozilla.org) |

Pour chaque nouvelle version d'asukey qui modifie l'extension : relance le script et envoie les nouveaux paquets (même fiche, « Importer un nouveau paquet »).

## 2. Comptes

| Boutique | Adresse | Coût |
|---|---|---|
| Chrome Web Store | https://chrome.google.com/webstore/devconsole | 5 $ une fois |
| Edge Add-ons | https://partner.microsoft.com/dashboard/microsoftedge (ton compte Partner Center) | gratuit |
| Firefox | https://addons.mozilla.org/developers/ | gratuit |

Nom de l'éditeur partout : **sierrda-dev**. Adresse de contact : celle du compte développeur.

## 3. Fiche (à copier)

**Nom** : asukey — gestionnaire de mots de passe · *asukey — password manager*
**Catégorie** : Productivité (Chrome : « Outils » ; Firefox : « Confidentialité et sécurité »)
**Langues** : français (par défaut), anglais
**Site** : https://sierrda-dev.github.io/asukey
**Confidentialité** : https://sierrda-dev.github.io/asukey/confidentialite.html
**Assistance** : https://github.com/sierrda-dev/asukey/issues

### Résumé (132 caractères max)

FR : Remplit tes identifiants, enregistre tes nouveaux comptes et gère tes passkeys depuis l'application asukey de ton PC.
EN : Fills your logins, saves new accounts and manages your passkeys from the asukey app installed on your PC.

### Description — français

asukey est un gestionnaire de mots de passe pour Windows 11. Tes mots de passe restent sur ton PC, dans un fichier chiffré. Cette extension relie asukey à ton navigateur.

1. Installe l’application asukey (Microsoft Store, ou installateur de la page de téléchargement).
2. Installe cette extension, puis clique **Connecter à asukey** et autorise dans l’application.
3. Sur une page de connexion, clique dans le champ : asukey propose tes identifiants. Rien n’est rempli sans ton clic.

L’extension peut aussi :
• remplir un code 2FA (un nombre qui change toutes les 30 secondes), même s’il est découpé en plusieurs cases ;
• proposer d’enregistrer un nouveau compte, ou de mettre à jour un mot de passe modifié ;
• remplir une carte ou une adresse, seulement si tu le demandes ;
• générer un mot de passe ou un nom d’utilisateur ;
• créer et utiliser une passkey (clé d’accès, pour se connecter sans taper de mot de passe).

Aucun serveur, aucun compte. L’extension parle seulement à l’application asukey installée sur le même ordinateur, après que tu l’as reliée. Le coffre reste chiffré sur ton PC.

L’application asukey (gratuite) est nécessaire.

### Description — English

asukey is a local password manager for Windows 11. This extension connects it to your browser.

• One-click sign-in, including embedded forms (iframes) and multi-step logins
• Two-factor codes filled automatically, even when split across several boxes
• Offers to save new accounts and update changed passwords
• Payment cards and addresses filled on request
• Password and username generator
• Create and use passkeys

No server, no account: the extension only talks to the asukey app installed on your computer (127.0.0.1), after pairing with a one-time code. Nothing is filled without your click. Your vault stays encrypted on your PC.

Requires the asukey app (free, Microsoft Store).

### Captures (1280×800, 3 à 5)

1. Menu « Remplir avec asukey » sur une page de connexion.
2. Bulle « Enregistrer dans asukey ? » après une connexion.
3. Fenêtre de l'extension (liste des identifiants du site).
4. Création d'une passkey.
5. Code 2FA rempli dans six cases.

Pour des captures sans données personnelles : `dotnet run --project tests\Asukey.TestHost -- demo` (coffre de démonstration, mot de passe `demo-asukey-captures`).
Icône de la fiche : `extension/icon128.png`. Petite vignette Chrome (440×280) : logo asukey sur fond bleu.

## 4. Autorisations — justifications (Chrome et Edge)

**Objectif unique** : relier le navigateur à l'application asukey installée sur l'ordinateur pour remplir et enregistrer identifiants, codes 2FA et passkeys.

| Autorisation | Justification |
|---|---|
| `storage` | Conserver le jeton d'association avec l'application (local) et, en mémoire de session seulement (3 minutes au plus), l'identifiant que tu viens de soumettre, en attendant ta confirmation. |
| `activeTab` | Afficher dans la fenêtre de l'extension les identifiants du site ouvert et le remplir, à ta demande. |
| `contextMenus` (0.2.1) | Ajouter « Remplir avec asukey », « Générer un mot de passe » et « Générer un nom d'utilisateur » au clic droit dans un champ de saisie. |
| `privacy` (facultative, 0.1.9) | Demandée seulement si tu cliques « Utiliser asukey seul » dans la fenêtre de l'extension : coupe l'enregistrement des mots de passe du navigateur (et, dans Chrome et Edge, le remplissage des cartes et des adresses) pour éviter deux propositions à chaque connexion. Aucun autre réglage de confidentialité n'est lu ni modifié. |
| Accès à `http://127.0.0.1:47920/*` | Communiquer avec l'application asukey sur l'ordinateur. Aucun autre serveur n'est contacté. |
| Scripts sur les sites (`https://*/*`, cadres compris) | Détecter les champs de connexion, de code 2FA et de paiement, y compris dans les formulaires intégrés, et les demandes de passkeys. Rien n'est lu ou envoyé sans action de ta part ; un formulaire intégré ne reçoit que les identifiants de son propre site. |
| Code distant | Aucun : tout le code est dans le paquet. |

**Pratiques de confidentialité (Chrome)** — cocher :
- Informations d'authentification ; Informations financières et de paiement (cartes) ; Informations permettant d'identifier personnellement (adresses, e-mail) ; Historique Web (adresse du site où tu demandes un remplissage). Données traitées **sur l'ordinateur** et transmises seulement à l'application asukey locale.
- Les trois certifications : pas de vente, pas d'usage sans rapport avec l'objectif unique, pas d'usage pour le crédit.

## 5. Firefox

- Identifiant de l'extension : `asukey@sierrda-dev` (définitif après la première publication : ne plus le changer).
- Données déclarées dans le manifeste (`data_collection_permissions`, obligatoire pour les nouvelles extensions) : `authenticationInfo` et `browsingActivity`, car les identifiants et l'adresse du site sont transmis à l'application asukey, hors de l'extension (mais jamais hors de l'ordinateur). Firefox l'affiche à l'installation.
- Code source : non demandé (aucun fichier minifié ni généré par un outil, sauf `psl.js`, produit par `tools/psl/update.py` à partir de la liste publique des suffixes : à indiquer dans les notes).
- **Notes pour les vérificateurs** (à coller) :
  > The extension only talks to the asukey desktop app on 127.0.0.1:47920 after the user pairs it with a one-time code shown in the app. To test: install asukey from the Microsoft Store (Windows 11), open Settings › Browser › Pair a browser, then click the toolbar icon and type the code. psl.js is generated from the Public Suffix List by tools/psl/update.py in the public repository https://github.com/sierrda-dev/asukey. The extension does not use innerHTML: constant markup (styles and icons) is parsed with DOMParser, and all text is set with textContent.

## 6. Après publication

Colle l'adresse de chaque page dans `src/Asukey.Core/Tools/ExtensionStores.cs` (`ChromeWebStore`, `EdgeAddons`, `FirefoxAddons`), puis publie une version d'asukey : « Installer l'extension » ouvrira la boutique.

Attention : l'extension publiée a un identifiant différent de celle installée en mode développeur. Après installation depuis la boutique, supprime l'ancienne et associe de nouveau le navigateur (Réglages › Navigateur › Associer un navigateur).
