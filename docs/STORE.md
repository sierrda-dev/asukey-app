# Publier asukey sur le Microsoft Store

**Tu cherches seulement à installer asukey ?** Ouvre le [Microsoft Store](https://apps.microsoft.com/detail/9PNJ014KZP63), ou lis le [guide de démarrage](GUIDE.md). Cette page sert à publier l’application.

Guide de la première publication (0.1.7), puis des suivantes. La version téléchargée hors Store (installateur EXE) continue d'exister à côté :
mêmes fonctions, signée avec ton certificat et mise à jour par le site. La version du Store est signée et mise à jour
par Microsoft.

## 1. Une seule fois : réserver le nom et noter l'identité

1. Espace partenaires (https://partner.microsoft.com/dashboard) › **Applications et jeux** › **Nouveau produit** › **Application MSIX ou PWA**.
2. Réserve le nom **asukey**. S'il est pris : « asukey – Mots de passe ».
3. Ton application › **Gestion des produits** › **Identité du produit** : copie les trois valeurs
   `Package/Identity/Name`, `Package/Identity/Publisher` (commence par `CN=`) et `Package/Properties/PublisherDisplayName`.

## 2. Le paquet

Remets `CloudApps.Local.cs` dans `src\Asukey.Core\Sync\`, puis, la première fois :

```powershell
powershell -ExecutionPolicy Bypass -File tools\store.ps1 `
    -IdentityName "<Package/Identity/Name>" -Publisher "<Package/Identity/Publisher>" -PublisherDisplayName "<PublisherDisplayName>"
```

Les fois suivantes, `tools\store.ps1` suffit : l'identité est retenue dans `%APPDATA%\Coffre-publication\store-identite.json` (non envoyé sur GitHub). Un ancien `release\store-identite.json` y est repris tout seul, et `release.ps1` ne l'efface plus.
Le script produit `release\store\asukey_<version>_x64.msixupload` et `asukey_<version>_arm64.msixupload` (un paquet par processeur, à déposer ensemble). Le Store exige un numéro à trois chiffres
(0.1.7) : un correctif 0.1.7.1 se publie seulement sur GitHub.

**Avant de déposer le paquet**, lance le **Kit de certification des applications Windows** (installé avec le SDK Windows,
menu Démarrer › « Windows App Cert Kit ») : *Valider l'application du Store* › choisis le `.msixbundle` du dossier
`release\_store_build` (relance `store.ps1 -KeepBuild` pour le conserver). Tous les tests doivent être « RÉUSSITE » ; les avertissements de performance sont tolérés.

## 3. Les captures d'écran (sans tes vraies données)

Un coffre de démonstration entièrement inventé (services en `.example`, personnes et numéros fictifs, quelques alertes
pour la Sentinelle) :

```powershell
dotnet run --project tests\Asukey.TestHost -- demo
```

Il crée `asukey-demo.vault` sur le Bureau ; mot de passe maître : `demo-asukey-captures`. Dans asukey : écran de
verrouillage › menu › **Ouvrir un autre coffre…**. Ensuite, reviens à ton coffre de la même façon et supprime le fichier
de démonstration.

**Important** : asukey se masque des captures d'écran par défaut (la fenêtre y apparaît noire). Pour les captures,
désactive **Réglages › Sécurité › Masquer asukey des captures d'écran**, puis réactive-le à la fin.

Captures conseillées (1920×1080, fenêtre agrandie, thème clair puis sombre, au moins 4) :
1. la liste « Tous les éléments » avec la fiche « Nébula Mail » ouverte (code 2FA visible) ;
2. l'éditeur d'un identifiant avec le générateur de mots de passe ouvert ;
3. la Sentinelle (mots de passe réutilisés, faibles, site non sécurisé) ;
4. l'écran de verrouillage avec Windows Hello ;
5. la page Partage du coffre « Famille ».

Logo du Store : `src\Asukey.App\Assets\StoreLogo.png` et les tuiles du paquet sont reprises automatiquement ; l'Espace
partenaires demande en plus une image carrée 300×300 (exporte l'icône d'asukey).

## 4. La soumission

| Rubrique | À remplir |
|---|---|
| **Tarification et disponibilité** | Gratuit · tous les marchés · visibilité publique · date : dès la certification |
| **Propriétés** | Catégorie **Sécurité** (sous-catégorie Mots de passe si proposée) · « Ce produit accède à des informations personnelles, les collecte ou les transmet » : **oui** (asukey conserve des données personnelles, chiffrées, sur l'ordinateur ; c'est ce qui rend la politique de confidentialité obligatoire) · politique de confidentialité : `https://sierrda-dev.github.io/asukey/confidentialite.html` · site web : `https://sierrda-dev.github.io/asukey` · contact : ton adresse de support |
| **Configuration requise** | Windows 11 (build 22000 ou plus) · clavier et souris · Windows Hello facultatif |
| **Classification par âge** | questionnaire IARC : catégorie « Utilitaire / productivité », aucune violence, aucun contenu sexuel, pas d'achats, **pas d'échange entre utilisateurs** dans l'application (le partage chiffré de coffres passe par un fichier), pas de partage de localisation |
| **Paquets** | les deux fichiers `release\store\asukey_<version>_*.msixupload`, déposés ensemble |
| **Fonctions restreintes** | « runFullTrust » : justification ci-dessous |
| **Fiches du Store** | Français (France) et English (United States) : textes ci-dessous |
| **Remarques pour la certification** | texte ci-dessous |

### Justification de « runFullTrust »

> asukey is a WinUI 3 desktop application (Windows App SDK). Full trust is required for: a loopback-only listener on 127.0.0.1 used by the browser extension the user pairs with a one-time code; the optional global shortcut for quick access; typing a credential into the foreground app when the user explicitly asks for it; DPAPI and Windows Hello protection of the local vault key; and, when the user turns it on, the Windows 11 passkey plugin authenticator (out-of-process COM server declared in the manifest, registered with WebAuthNPluginAddAuthenticator). None of these features changes system settings, needs administrator rights or starts without a user action.

### Remarques pour la certification

> No account or sign-in is needed. On first launch, click "No, I'm just starting", enter a first name, choose a master password (10 characters minimum) and type it a second time. Then click "Skip the rest" (or answer "Later" to each question) and "Open asukey". Use "New item" to add a login. Everything is stored locally and encrypted. Network use is limited and described in the privacy policy: site logos are fetched directly from the saved websites only if the user says yes during setup (can be changed in Settings › Privacy); the breach check, email-alias services, and sync with OneDrive / Google Drive / Dropbox / WebDAV are off until the user enables them. By default the window is excluded from screen capture (security feature); it can be turned off in Settings › Security › "Hide asukey from screenshots". The browser extension is optional and installed from the browser stores via the app menu. Since 0.1.8, asukey can act as a Windows 11 passkey manager (Settings › Passkeys, off by default, requires the November 2025 security update or later); it is then chosen by the user in Windows Settings › Accounts › Passkeys › Advanced options. Unlock also supports Windows Hello and, since 0.4.1, FIDO2 security keys (hmac-secret).

### Fiche en français

**Nom** : asukey

**Description courte**
Mots de passe, clés d’accès et codes 2FA rangés sur ton ordinateur, sans compte en ligne ni abonnement.

**Description**
**asukey — tes mots de passe restent chez toi.**

asukey est un gestionnaire de mots de passe pour Windows 11. Il garde tout sur ton ordinateur, dans un fichier chiffré : un fichier brouillé que seul ton mot de passe peut lire. Pas de compte à créer, pas de serveur, pas d’abonnement.

**Tout ton coffre, au même endroit**
• Identifiants, cartes bancaires, identités, Wi-Fi, comptes bancaires, notes, clés d’API et clés SSH
• Générateur de mots de passe, de phrases de passe et de noms d’utilisateur
• Codes 2FA : un nombre qui change toutes les 30 secondes, rangé à côté de l’identifiant
• Export chiffré d’un coffre, pour le ranger où tu veux

**Connexion plus simple**
• Clés d’accès (passkeys) : se connecter sans taper de mot de passe. Sur Windows 11 à jour, asukey peut devenir le gestionnaire de clés d’accès de Windows, avec Windows Hello
• Remplissage dans Chrome, Edge, Brave et Firefox, y compris les connexions en plusieurs étapes et les codes 2FA
• Suki partout (Ctrl+Maj+Espace) : demande un identifiant, un code ou un mot de passe neuf depuis n’importe quelle application

**Protection au quotidien**
• Déverrouillage par Windows Hello (visage, empreinte ou code PIN)
• Clé secrète facultative, et kit d’urgence à imprimer
• Fichier chiffré ; fenêtre masquée dans les captures d’écran
• Aucune donnée personnelle collectée par l’éditeur

**La Sentinelle veille**
• Mots de passe faibles, réutilisés ou apparus dans des fuites de données
• Sites qui acceptent un code 2FA ou une clé d’accès

**Partage et synchronisation**
• Coffres partagés chiffrés pour ta famille ou ton équipe
• Accès d’urgence pour tes proches
• Synchronisation entre tes PC par OneDrive, Dropbox, Google Drive ou WebDAV : le service ne peut pas lire ton coffre. pCloud reste possible via son application de dossier.

**Importer tes mots de passe**
Tu peux importer un export de Chrome, Edge, Firefox ou Safari, ou un fichier exporté depuis un autre gestionnaire.

**Fonctionnalités** (une par ligne, 20 au plus)
Coffre local chiffré, sans compte ni abonnement
Gestionnaire de passkeys de Windows 11
Déverrouillage par Windows Hello
Remplissage dans Chrome, Edge, Brave et Firefox
Codes 2FA intégrés
Sentinelle : mots de passe faibles et fuites
Coffres partagés et accès d'urgence
Synchronisation chiffrée entre tes PC

**Mots-clés** : gestionnaire de mots de passe, mots de passe, passkeys, 2FA, coffre-fort, sécurité, Windows Hello

**Nouveautés de cette version** : le texte court de « Nouveautés à soumettre » ci-dessous.

### Listing in English

**Name**: asukey

**Short description**
Passwords, passkeys and 2FA codes encrypted on your PC — no online account, no subscription.

**Description**
**asukey — your passwords stay with you.**

asukey is a password manager for Windows 11 that keeps everything on your computer, end-to-end encrypted. No account to create, no server, no subscription: your vault is a file you own.

**Your whole vault in one place**
• Logins, payment cards, identities, Wi-Fi, bank accounts, notes, API keys and SSH keys
• Password, passphrase and username generator
• Built-in two-factor (2FA) codes
• Encrypted vault export, to keep wherever you want

**Effortless sign-in**
• asukey becomes your Windows 11 passkey manager: your passkeys work in every browser and app, with Windows Hello
• Autofill in Chrome, Edge, Brave and Firefox, including multi-step sign-ins and 2FA codes
• Suki anywhere (Ctrl+Shift+Space): ask for a login, a code or a new password from any app

**Security without compromise**
• Unlock with Windows Hello (face, fingerprint or PIN)
• Secret key and printable emergency kit
• AES-256 and Argon2id encryption; window hidden from screen captures
• No personal data collected

**Sentinel keeps watch**
• Weak, reused and breached passwords
• Sites that support 2FA or passkeys

**Sharing and sync**
• Encrypted shared vaults for your family or team
• Emergency access for loved ones
• Encrypted sync between your PCs through OneDrive, Dropbox, Google Drive or WebDAV (Nextcloud, NAS…): the service can't read your vault. pCloud remains available via its folder app.

**Switch in minutes**
Import from Chrome, Edge, Firefox, Safari, or a file exported from another password manager.

**Product features**
Local encrypted vault, no account or subscription
Windows 11 passkey manager
Windows Hello unlock
Autofill in Chrome, Edge, Brave and Firefox
Built-in 2FA codes
Sentinel: weak and breached passwords
Shared vaults and emergency access
Encrypted sync between your PCs

**Keywords**: password manager, passwords, passkeys, 2FA, vault, security, Windows Hello

### Nouveautés à soumettre (chaque mise à jour Store)

Un texte court tiré de `docs/CHANGELOG.md`, 1 500 caractères au plus par langue. Pour la **1.0.1** :

FR :
• Un accueil : tes favoris, tes éléments récents et les champs que tu épingles, à copier d'un clic et à ranger en les glissant.
• Plus fluide : les lignes glissent à leur place, et un anneau montre quand le presse-papiers sera effacé.
• Plus de couleur et de caractère : un bleu franc, des icônes colorées, une police propre aux titres.
• Double authentification : asukey lit le QR code du site à l'écran.
• Au clavier : Ctrl+C copie l'identifiant, Ctrl+Maj+C le mot de passe, Ctrl+Alt+C le code 2FA.
• Suki devient la serrure d'asukey, en noir et blanc. Un clic la replie. En tête d'une fiche, elle liste ce qui ne va pas.
• Suki partout : Ctrl+Maj+Espace ou l'icône près de l'heure l'appelle au-dessus de tes applications. Demande un code, un mot de passe neuf ou une fiche.
• Changer un mot de passe : l'ancien et le nouveau restent à côté du site, prêts à copier.
• Fermer la fenêtre laisse asukey près de l'heure (Réglages › Apparence pour le changer).
• Coffres : une couleur bien différente et une première lettre pour chacun, ou une icône à choisir parmi 60.
• Enregistrement plus fiable : si le fichier du coffre ne peut pas être écrit, asukey te le dit, garde ta modification et réessaie tout seul.
• Verrouillage plus sûr, et Windows Hello ne se relance plus juste après : appuie sur Entrée quand tu veux rouvrir.
• Liste : après une suppression, l'élément voisin s'ouvre. La touche Suppr met à la corbeille, avec « Annuler ».
• Les messages restent le temps de les lire, et « Annuler » dure 10 secondes.

EN :
• A Home page: your favorites, recent items and the fields you pin: copy them in one click, drag to reorder.
• Smoother: rows glide into place, and a ring shows when the clipboard will be cleared.
• More color and character: a bold blue, colored icons and a typeface of its own for headings.
• Two-factor codes: asukey reads the website's QR code on your screen.
• Keyboard: Ctrl+C copies the username, Ctrl+Shift+C the password, Ctrl+Alt+C the 2FA code.
• Suki is now the asukey keyhole, in black and white. Click her to fold her away. At the top of an item, she lists what is wrong.
• Suki everywhere: Ctrl+Shift+Space or the icon near the clock calls her on top of your apps. Ask for a code, a new password or an item.
• Changing a password: the old and new ones stay next to the site, ready to copy.
• Closing the window keeps asukey near the clock (change it in Settings › Appearance).
• Vaults: a clearly different color and a first letter for each one, or an icon to pick from 60.
• More reliable saving: if the vault file can't be written, asukey tells you, keeps your change and retries on its own.
• Safer locking, and Windows Hello no longer starts again right after: press Enter when you want to reopen.
• Restoring a backup or moving the vault is safer.
• List: after deleting an item, the next one opens. The Delete key moves an item to the trash, with "Undo".
• Messages stay long enough to read, and "Undo" lasts 10 seconds.

## 5. Après la certification

- Page du Store : https://apps.microsoft.com/detail/9PNJ014KZP63 (ID Store `9PNJ014KZP63`, dans `packaging/microsoft-store.txt` : bouton en tête du site, du README du dépôt et des notes de version).
- Les personnes qui passent de l’installateur au Store retrouvent leurs réglages au premier lancement ; asukey leur propose ensuite d'ouvrir la page de l'ancienne version dans les Paramètres pour la désinstaller.
- À chaque nouvelle version : `tools\release.ps1 -Publish` (GitHub) puis `tools\store.ps1` et une nouvelle soumission (« Mettre à jour » dans l'Espace partenaires, seul le paquet et les nouveautés changent).

## Conformité aux règles du Store (revue 0.1.6.1, revue 0.1.7, revue 0.1.8)

| Fonction | Règle du Store | État |
|---|---|---|
| Mises à jour par le site GitHub (`packageManagement`) | une application du Store se met à jour uniquement par le Store | retirées du paquet Store par `tools/store.ps1` ; asukey détecte la signature du Store et ne vérifie plus son site ; les nouveautés affichées après une mise à jour viennent du journal livré avec l'application |
| Liaison locale 127.0.0.1:47920 avec l'extension | autorisé (application de bureau) | n'écoute que la boucle locale, origine et Host vérifiés, association par code ; désactivable |
| Extension de navigateur en mode développeur | toléré, mais à éviter | dès que l'extension est publiée, renseigner `src/Asukey.Core/Tools/ExtensionStores.cs` : « Installer l'extension » ouvre alors la boutique du navigateur |
| Agent SSH (canal `openssh-ssh-agent`) | ne pas modifier le système | ne touche pas au service OpenSSH de Windows, désactivé par défaut |
| Lancement au démarrage (`windows.startupTask`) | consentement de l'utilisateur | déclaré désactivé (`Enabled="false"`) |
| Saisie automatique (SendInput) et raccourci global | fonction annoncée, déclenchée par l'utilisateur | uniquement sur action (Ctrl+Maj+Entrée dans la pilule de Suki) |
| Données personnelles | politique de confidentialité exacte et accessible | `docs/PRIVACY.md` et `packaging/confidentialite.html` à jour (synchronisation directe, dossier des réglages, Mac et iPhone) ; la page en ligne se modifie dans le dépôt du site |
| Gestionnaire de passkeys de Windows (0.1.8) | API publique de Windows (webauthn.dll) | désactivé par défaut ; serveur COM déclaré dans le manifeste (`com:ExeServer`, argument `-PluginActivated`), aucune modification du registre par asukey ; retiré de Windows quand l'option est désactivée |
| Numéro de version | le Store exige un 4ᵉ chiffre à 0 | 0.1.8, trois chiffres ; les correctifs à quatre chiffres restent sur GitHub |
| Identité du paquet | fournie par l'Espace partenaires | au premier lancement de la version du Store, les réglages de la version hors Store (`sierrda-dev.asukey`) sont repris (`PackageMigration`) ; Windows Hello est à réactiver |

## 4. Ce que le Store change dans asukey

- Mises à jour par le Store : asukey ne vérifie plus son site et « Rechercher une mise à jour » ouvre la page de mises à jour du Store.
- Pas de certificat à installer, pas d'avertissement de Windows à l'installation.
- Les extensions de navigateur se publient séparément (Chrome Web Store, Microsoft Edge Add-ons, addons.mozilla.org, Visual Studio Marketplace).
