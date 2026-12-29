# asukey pour iPhone, iPad et iPhone Duo — 1.0.1

Le même coffre que sur le PC, ouvert depuis pCloud, OneDrive, Dropbox ou iCloud Drive, avec Face ID et le style de Windows et Mac 1.0.0. L'app tourne sur iPhone, iPad et iPhone Duo, en portrait et en paysage, et se redimensionne quand la fenêtre change ou quand iPhone Duo se plie. Première version utilisable au quotidien : consultation, création, modification, synchronisation avec le PC et accès hors ligne.
Le cœur (chiffrement, format du coffre, synchronisation) est le module CoffreKit de `../macos`, compatible octet pour octet avec la version Windows.

## Interface

Le même style que Windows et Mac 1.0.0. Les formes sont des pilules ; sur iPhone et iPad, les pages sont gris clair (presque noires en sombre) et le contenu est dans des cartes blanches. Chaque couleur a un seul rôle :

- **Noir en clair, blanc en sombre** : Suki et les pilules d'actions.
- **Violet du logo** (#6A45F5) : le compte, les libellés des champs et la sécurité de connexion (mot de passe, 2FA, clé d'accès).
- **Bleu d'asukey** (#0570EB) : « Nouvel élément », la réponse conseillée et les liens.
- **Rouge et orange** : seulement ce qui demande d'agir.

Le verre d'iOS 26 reste à la navigation : barre d'onglets et barres du haut.

**Suki** a un nouveau visage : deux gros yeux ronds qui dépassent du bord de sa pilule, et une dent. Au premier lancement, elle est là en entier et pose les questions une à une : prénom et photo, mot de passe maître, kit d'urgence, Face ID, import, logos des sites. À la fin, elle se pose dans la pilule de l'accueil, d'où elle surveille : seuls ses yeux bougent. Un toucher ouvre cette pilule. Sur une fiche, elle est en bas à droite et donne un conseil si tu la touches ; si quelque chose ne va pas, elle passe dans un bloc noir qui dit quoi, avec « Changer » et « Ignorer ». **Elle n'est pas sur l'écran verrouillé** : iOS anime déjà Face ID juste au-dessus. Le mot de passe et le bouton n'y apparaissent que si Face ID échoue. Réglages › Apparence › Suki la cache partout. Elle disparaît pendant que les Réglages sont ouverts, et revient quand tu les refermes. Quand iOS réduit les animations, elle ne bouge plus.

- **Accueil** : la pilule de Suki, les champs épinglés à copier, puis une carte par rubrique (favoris, récents, souvent utilisés, coffres), à replier d'un toucher. Tant que le remplissage n'est pas activé dans iOS, une carte propose de le faire. Sur iPad, il prend toute la largeur à côté de la barre latérale, où sont déjà les coffres.
- **Compte** (en haut à gauche) : une pilule avec le compte, le générateur, les réglages et le verrouillage. Un verrouillage à la main ne relance pas Face ID tout seul.
- **Nouvel élément** (en haut à droite) : une pilule avec les catégories.
- Sur l'accueil, ces deux boutons ouvrent la pilule de Suki elle-même, avec leurs actions : jamais deux pilules noires l'une sur l'autre. Ailleurs, leur pilule se pose sous la barre, le reste de l'écran s'efface, et le bloc de Suki en tête de la Sentinelle lui laisse la place.
- **Filtrer** et **options** d'une fiche : des pilules aussi. En sélection multiple, les actions sont dans une pilule en bas.
- **Pilule de Suki**, sur l'accueil : le conseil du moment, les actions de base (ajouter, générateur, synchroniser, compte, réglages, verrouiller) et deux choses en plus. **Demande à Suki** : « code Netflix », « ajoute une carte », « qu'est-ce qui expire bientôt ? » ; elle comprend des mots-clés, sur l'iPhone (`SukiAsk.swift`), et rien ne se copie ni ne s'ouvre sans un bouton. **Réparer** : un mot de passe à changer à la fois, en trois étapes, avec la même logique que le changement pas à pas (`PasswordChangeFlow`).
- **Sentinelle** : Suki dit combien de comptes sont en ordre, avec un bloc par compte, puis viennent les mots de passe à changer avec la raison de chacun. Le reste attend dans « Quand tu auras le temps ». Il n'y a plus de score sur 100.
- **Changer un mot de passe** : une étape à la fois. L'ancien reste dans la fiche jusqu'à la confirmation.
- Pendant un enregistrement ou un partage d'écran, asukey masque tous les secrets. Il n'y a plus de mode présentation à activer.
- Sur iPhone et sur l'écran extérieur d'iPhone Duo, un écran à la fois. Sur l'écran intérieur d'iPhone Duo, la liste reste à gauche et la fiche s'ouvre à droite. Sur iPad, trois colonnes comme sur le Mac : une barre latérale avec les rubriques, les coffres dans leur couleur, les tags, les archives, la corbeille et le compte, puis la liste, puis la fiche (`SideMain.swift`) ; en portrait, la barre latérale s'ouvre d'un bouton. Une fenêtre étroite reprend les onglets de l'iPhone. Plier, déplier ou redimensionner la fenêtre garde la rubrique et la fiche ouvertes (`Columns.swift`).
- iPhone Duo à demi plié : l'écran verrouillé et l'accueil tiennent d'un seul côté de la pliure.
- Les couleurs ont une variante sombre. Les icônes ont un libellé pour VoiceOver.

Voir tous les écrans sans appareil : `scripts/captures.sh` (Mac avec Xcode), ou les artefacts « captures-iphone » et « captures-ipad » du workflow « Captures iPhone » (« captures-iphone-duo » quand on le lance à la main). Le coffre photographié est inventé.

Cette version n'est pas publiée : elle s'installe sans Mac avec TestFlight ([marche à suivre](../docs/IOS-TESTFLIGHT.md)), ou depuis Xcode sur ton iPhone, ton iPad ou ton iPhone Duo. Pour que l'app occupe tout l'écran d'iPhone Duo, compile-la avec Xcode 27.1 ou plus récent.

## Nouveautés de 1.0.1

- **iPad et iPhone Duo** : la liste et la fiche côte à côte, barres verticales d'iPhone Duo, Touch ID.
- **Spotlight, Raccourcis et Siri** : ouvrir une fiche, demander à Suki, générer un mot de passe, verrouiller. « Mes fiches dans Spotlight et Siri » (Réglages › Confidentialité) est coupé au départ, car le nom et le site des fiches sortent alors du coffre chiffré. Aucune action ne renvoie un secret.
- **Mot de passe oublié ?** sur l'écran verrouillé et pendant l'accueil : la clé du kit d'urgence rouvre le coffre et pose un nouveau mot de passe maître. Réglages › Sécurité permet aussi de le changer.
- **Remplissage** : clés d'accès, création comprise, et codes 2FA, en plus des mots de passe. Une clé créée dans Safari est déposée chiffrée, puis rangée dans le coffre à la prochaine ouverture d'asukey.
- **60 icônes** de coffre par thème, **code 2FA en direct** sous la clé pendant la saisie, clé d'accès proposée quand le site l'accepte.
- L'éditeur reste ouvert, avec la raison, quand un enregistrement échoue.

## Ce qu'il faut

- Un Mac avec **Xcode 26** (ou plus récent).
- Un iPhone, un iPad ou un iPhone Duo sous **iOS 26** ou plus récent, et son câble. iPhone Duo demande iOS 27.
- Ton identifiant Apple (compte gratuit) : il suffit pour la version **asukey**.
- La version **asukey + remplissage** demande un compte **Apple Developer payant** (99 $ par an) : Apple réserve le remplissage automatique des mots de passe aux comptes payants.

## Installer sur ton iPhone, iPad ou iPhone Duo (compte gratuit)

1. Garde la structure du dossier : `ios` et `macos` côte à côte (le projet utilise `../macos`).
2. Ouvre `ios/asukey.xcodeproj` dans Xcode. Au premier lancement, Xcode résout le module CoffreKit (quelques secondes).
3. **Xcode › Réglages › Comptes** : ajoute ton identifiant Apple s'il n'y est pas.
4. Dans le navigateur de gauche, clique sur le projet **asukey**, puis sur la cible **asukey-iOS** › onglet **Signing & Capabilities** :
   - **Team** : choisis ton nom (Personal Team).
   - Si Xcode signale que l'identifiant `dev.sierrda.asukey` est déjà pris, remplace-le par exemple par `dev.sierrda.asukey.erc`.
5. Branche l'appareil, déverrouille-le et touche « Se fier à cet ordinateur ».
6. Sur l'appareil : **Réglages › Confidentialité et sécurité › Mode développeur** › active-le (l'appareil redémarre).
7. En haut de Xcode, choisis le schéma **asukey** et ton appareil, puis **▶︎ (Cmd+R)**.
8. Première ouverture : l'appareil refuse une app d'un « développeur non approuvé ». Va dans **Réglages › Général › VPN et gestion de l'appareil**, touche ton identifiant Apple, puis **Faire confiance**.

Avec un compte gratuit, l'app cesse de s'ouvrir au bout de **7 jours** : rebranche l'appareil et relance ▶︎ depuis Xcode (le coffre et les réglages sont conservés).

Le schéma lance l'app en configuration **Release** : sans optimisation, la dérivation Argon2id du mot de passe maître prendrait plusieurs secondes.

## Ouvrir ton coffre du PC

1. Sur le PC, ton fichier `.vault` doit être dans un dossier synchronisé (pCloud Drive, `OneDrive\Documents\asukey`…).
2. Sur l'appareil, installe l'app **pCloud** (ou OneDrive, Dropbox) et connecte-toi. Dans l'app **Fichiers**, pCloud doit apparaître dans « Emplacements » (sinon : Fichiers › ⋯ › Modifier › active pCloud).
3. Dans asukey : **Ouvrir mon coffre** › choisis le fichier `.vault` › mot de passe maître (et clé secrète la première fois si ton coffre en a une).
4. asukey propose ensuite Face ID.

Les modifications faites sur l'appareil sont écrites dans le même fichier : pCloud ou OneDrive les envoie au PC, et inversement (fusion élément par élément, comme entre deux PC). asukey demande la dernière version du fichier au retour dans l'app et quand tu tires la liste vers le bas.

**Hors ligne** : asukey garde sur l'appareil une copie du coffre, chiffrée exactement comme le fichier (illisible sans ton mot de passe maître ou Face ID, exclue des sauvegardes). Si le fichier est injoignable (avion, métro, fichier pas encore téléchargé par pCloud), le coffre s'ouvre depuis cette copie, **en lecture seule**, avec un bandeau en haut de l'accueil ; asukey se reconnecte tout seul au fichier dès qu'il redevient lisible.

## Version « asukey + remplissage » (compte Apple Developer payant)

1. Cibles **asukey-iOS-remplissage** et **AutoFill** › **Signing & Capabilities** : choisis l'équipe payante.
2. Si Xcode signale que le groupe d'apps `group.dev.sierrda.asukey` est pris, change-le dans `Config/asukeyAutoFill.entitlements`, `Config/AutoFill.entitlements` et `Shared/Platform.swift` (`AppGroup.id`).
3. Choisis le schéma **asukey + remplissage** et lance ▶︎. Elle remplace la version gratuite (même identifiant d'app) ; ouvre ton coffre une fois.
4. Sur l'appareil : **Réglages › Général › Remplissage automatique et mots de passe** › active **asukey**.
5. Dans Safari ou une app, touche un champ de connexion : asukey propose les identifiants du site au-dessus du clavier, ou touche l'icône de clé › asukey.

Le remplissage automatique lit le coffre en lecture seule, après Face ID. Il ne connaît que la liste des sites et des noms d'utilisateur fournie à iOS ; les mots de passe et les clés d'accès restent dans le coffre chiffré.

## Nouveautés de 0.4.1 (au niveau de Windows 0.4.1)

**Interface plus nette**
- **Nouveau logo** (la serrure) sur l'écran de verrouillage, l'accueil et le remplissage ; icône de l'app mise à jour.
- **Bleu d'asukey #0570EB** partout (boutons, liens, sélection), comme sous Windows et sur Mac.
- **Robustesse** en pastille teintée avec une jauge de 4 traits, libellés des champs dans le violet de Windows, en clair et en sombre.
- **Recherche sans accents** : « eleve » trouve « Élève », dans les éléments, catégories, coffres, tags et dans le remplissage.
- **Confirmation avant d'abandonner** une saisie en cours (« Abandonner tes modifications ? »).

**Sécurité de connexion en « Parcours »** en haut de la fiche d'un identifiant : mot de passe, 2FA, clé d'accès, trois étapes reliées qui prennent leur couleur une fois configurées (orange, jaune, vert). Quand le site propose la 2FA, l'étape est un « + » bleu : un toucher ouvre l'éditeur, un appui long propose « Ne plus proposer ». La 2FA et les clés d'accès disponibles ne s'affichent plus en alerte dans la fiche.

**Changer le mot de passe sur le site** (menu ⋯ d'un identifiant, alertes de la Sentinelle) : la page exacte du site d'après la liste publique d'Apple, sinon l'adresse standard si le site la gère vraiment, à défaut sa page d'accueil.

**Alias e-mail** (Réglages › Générateur) : SimpleLogin, addy.io ou Fastmail. Un bouton à côté de l'adresse e-mail dans l'éditeur crée une adresse pour ce site chez le service ; le jeton d'API reste dans le trousseau de l'iPhone.

**Alerte de site trompeur** dans le remplissage automatique : quand la page imite un site du coffre (lettres d'un autre alphabet, une lettre de différence, nom glissé dans une autre adresse), asukey l'affiche en rouge et demande confirmation avant de remplir. Tout se calcule sur l'iPhone.

**CXF** (Réglages › Données) : export au format d'échange des gestionnaires (identifiants, clés d'accès, codes 2FA, cartes, Wi-Fi, notes) et import, reconnu tout seul dans un fichier .json.

**Cœur partagé (dossier macos)** : `Lookalike.swift`, `EmailAliases.swift`, `Cxf.swift` (le Mac peut aussi importer un CXF), tests `IPhone041Tests.swift`.

Pas encore sur iPhone : déverrouillage par clé de sécurité FIDO2 (Face ID reste le déverrouillage rapide), export KeePass (KDBX), échange direct avec l'app Mots de passe d'iOS 26.

## Nouveautés de 0.3.0 (équité avec Windows 0.3.0)

La version iPhone passe directement à 0.3.0 pour suivre la numérotation de Windows. Dans Xcode, cible **asukey-iOS** › General › **Version** : 0.3.0 (le fichier du projet n'est pas livré, pour ne pas écraser tes réglages).

**Coffres et partage** (Réglages › Coffres et partage, ou Éléments › Coffres)
- Créer un coffre, changer son nom, sa couleur et son icône (9 couleurs, les mêmes que sur Mac, et une icône ou la première lettre du nom ; un nouveau coffre prend une couleur encore libre), le supprimer, le marquer « sûr pour le voyage ».
- Coffres partagés : rejoindre un fichier .coffre-partage (avec vérification de l'empreinte du propriétaire), partager un coffre dans un dossier synchronisé, inviter avec un code de partage, changer le rôle ou retirer un membre, quitter ou arrêter le partage. Mon code de partage et mon empreinte sont affichés pour les envoyer.
- **Dossier du coffre** (Réglages › Synchronisation) : sur iPhone, l'accès au fichier du coffre ne donne pas accès à ses voisins. Choisis une fois le dossier qui le contient (par exemple pCloud › asukey) pour les pièces jointes et les coffres partagés.

**Liste et fiche**
- **Sélection multiple** (« Sélectionner » en haut d'une liste) : favoris, tag, déplacement, archives, corbeille ; dans la corbeille, restaurer ou supprimer définitivement. La barre d'onglets laisse la place aux actions, comme dans Fichiers.
- **Pièces jointes chiffrées** (50 Mo) : ouvrir dans l'aperçu d'iOS, ajouter depuis Fichiers ou Photos, supprimer. Même format que Windows (fichiers « .vault.pj »).
- **Anciens mots de passe** : les 20 derniers, à copier ou afficher.
- **« Se connecte avec »** (Google, Apple, Microsoft…) pour les identifiants, affiché dans la liste quand il n'y a pas de nom d'utilisateur.
- **Wi-Fi** : code QR à montrer pour partager le réseau.
- **Copié sur place** : le libellé devient « ✓ Copié » en vert pendant 1,5 s.
- Alertes de la Sentinelle en haut de la fiche, avec **Changer le mot de passe** (page standard du site) et **Ignorer**.

**Création assistée** (comme Windows 0.1.9) : en tapant le titre d'un identifiant, asukey propose les services connus (plus de 190, sans accents ni espaces : « credit agri ») ou l'adresse tapée (« exemple.fr ») ; le titre se remplit d'après l'adresse ; un identifiant oublié est signalé à l'enregistrement. Les dates d'expiration se choisissent dans le calendrier.

**Sentinelle complète** : mêmes alertes et même score que Windows : compromis, faibles, réutilisés, **2FA disponible**, **sites non sécurisés (http)**, **échéances** (cartes, pièces d'identité, documents, clés), **anciens** (plus d'un an), **passkeys disponibles**, doublons ; pastille de gravité (Urgent, À faire, Conseil, Rangement) ; balayer un élément pour **ignorer** l'alerte ou ouvrir la page de changement de mot de passe ; liste des alertes ignorées. **Rappels d'échéance** en option (Réglages › Confidentialité), sans nom d'élément sur l'écran verrouillé.

**Données** (Réglages › Données)
- **Importer** : 1Password (.1pux), Bitwarden (JSON), CSV (Mots de passe d'Apple, Chrome, Firefox, LastPass, Dashlane…).
- **Exporter en CSV** (feuille de partage, fichier effacé ensuite) et **journal d'activité** (recherche, export CSV).
- **Sauvegardes** quotidiennes sur l'iPhone (Fichiers › Sur mon iPhone › asukey › Sauvegardes, 30 gardées), sauvegarde immédiate, partage, restauration.
- **Mode voyage** : archive chiffrée rangée dans le dossier de ton choix, puis réintégrée au retour.
- **Kit d'urgence** : PDF à imprimer avec la clé de récupération.

**Mode présentation** (menu du compte ou Réglages › Sécurité) : aucun secret ne peut s'afficher, copier fonctionne toujours ; contour ambré. Il s'active **tout seul** pendant un enregistrement de l'écran, une recopie AirPlay ou un partage d'écran.

**Profil** : prénom, nom et photo (menu du compte › Profil, ou en haut des Réglages), synchronisés avec les autres appareils.

**Actions rapides** de l'icône (maintenir le doigt sur asukey) : Rechercher, Générer un mot de passe, Nouvel identifiant. Elles attendent le déverrouillage.

**Cœur partagé (dossier macos)**
- Archives zip sans l'outil « ditto » sur iPhone (`ZipLite.swift`) : sauvegardes, Mode voyage et import .1pux fonctionnent enfin sur iPhone.
- `Vault+Mobile.swift` : icône des coffres, profil, alertes ignorées, pièces jointes, catalogue des services, échéances.
- Sentinelle : nouvelles alertes et score de Windows (aussi sur Mac).
- Champ « se connecte avec » ajouté aux identifiants (aussi sur Mac).
- Nouveaux tests : `Tests/CoffreKitTests/MobileTests.swift` (`swift test` dans le dossier macos).

## 0.1.0

**Design revu d'après 1Password et la version Windows**
- **Logos des sites**, comme sous Windows : téléchargés directement depuis chaque site (jamais par un service tiers), gardés sur l'iPhone ; à défaut, deux lettres sur fond pastel (« Je » pour Jellyfin). Réglages › Apparence.
- **Accueil** : carte Profil, puis cartes repliables (chevron bleu) : alertes, champs épinglés, favoris, **Récemment créé**, **Fréquemment utilisé**, consultés récemment. Bouton de personnalisation en haut à droite, à côté de « + ».
- **Éléments** : Tous les éléments, cartes repliables Coffres, Catégories, Tags, puis Favoris, Archives, Supprimés récemment.
- **Fiche** : profil et coffre en haut (le coffre se change d'un toucher), grand logo, libellés violets, ⋯ rond à côté de chaque champ, robustesse « Fantastique ○ » à côté du mot de passe, passkeys, sites web hors de la carte (nom du site en bleu), « Dernière modification » dépliable.
- **Sentinelle** : cadran du score à graduations, « Partager mon score », barre de robustesse globale (Fantastique … Très faible, mêmes paliers que Windows), une carte par alerte.
- **Recherche** : écran d'accueil épuré, résultats par coffres, catégories, tags et éléments.
- **Réglages** en pages (Général, Apparence, Sécurité, Confidentialité, Remplissage automatique, Synchronisation, À propos), avec icônes pastel.
- Liquid Glass : barres et boutons ronds en verre, photo du profil sans verre, menus et feuilles natifs d'iOS 26 ; le contenu reste sur les fonds du système.

**Interface organisée comme 1Password pour iPhone**
- Barre d'onglets en verre : **Accueil**, **Éléments**, **Sentinelle** (pastille du nombre de mots de passe à revoir) et **Recherche** à part, comme les apps d'iOS 26.
- **Accueil personnalisable** (Réglages › Apparence) : champs épinglés, favoris, récents, souvent utilisés, coffres, créés récemment ; afficher, masquer, réordonner, replier.
- **Champs épinglés** : maintiens le doigt sur un champ d'une fiche › « Épingler à l'accueil » ; un toucher sur l'accueil le copie (code 2FA toujours à jour).
- **Compte en haut à gauche** (ta photo) : réglages, générateur, synchronisation, verrouillage ; **« + »** en haut à droite ouvre le choix de la catégorie.
- **Fiche** en liste groupée : un toucher copie un champ ; maintenir le doigt : Copier, Afficher, **Afficher en grand** (caractères numérotés), Épingler à l'accueil, Ouvrir le site. « Modifier » en haut à droite ; menu ⋯ : favoris, **Dupliquer**, **Déplacer…**, historique, archiver, supprimer.
- Contenu sur les fonds du système ; le verre (Liquid Glass) est réservé aux barres, boutons et commandes, comme le recommande Apple.

- **Hors ligne** : copie chiffrée du coffre sur l'iPhone, ouverture en lecture seule quand le fichier est injoignable, reconnexion automatique.
- **Synchronisation plus fiable** : asukey demande la dernière version à pCloud ou OneDrive au retour dans l'app et en tirant la liste, sans bloquer l'écran ; état « Synchronisé il y a… » sous le nom du coffre.
- **Enregistrement sûr** : si le fichier ne peut pas être écrit, la modification est gardée et réécrite automatiquement (toutes les 5 secondes, et au verrouillage).
- **Sentinelle** : score de sécurité, mots de passe faibles, réutilisés, comptes en double, et vérification facultative des fuites (Have I Been Pwned, k-anonymat).
- **Historique des versions** de chaque élément (menu ⋯ › Historique des versions…) : remettre une version précédente.
- **Icônes et couleurs des coffres** choisies sous Windows ou Mac. Deux coffres de la même couleur sont séparés une fois, puis ton choix est gardé.
- Balayer un élément vers la droite copie son mot de passe.
- Ouverture du coffre par Face ID hors du fil principal : plus de gel pendant que pCloud télécharge le fichier.

## Contenu

- Écran d'accueil, écran de verrouillage (photo du profil ou logo, Face ID, mot de passe maître, clé secrète).
- Onglets en verre : Accueil, Éléments (mêmes rubriques que la barre latérale Windows : tous les éléments, favoris, catégories, coffres, tags, archives, supprimés récemment), Sentinelle, Recherche.
- Fiche d'un élément : champs avec copie d'un toucher, mots de passe masqués, robustesse, codes 2FA, notes, tags, historique des versions.
- Création et modification de tous les types d'éléments, champs personnalisés, générateur de mots de passe (aléatoire, mémorisable, code PIN).
- Favoris, archives, corbeille (restaurer, supprimer définitivement).
- Presse-papiers : les secrets copiés s'effacent après le délai choisi et ne passent pas sur les autres appareils Apple.
- Verrouillage automatique en arrière-plan, contenu masqué dans le sélecteur d'apps.

Pas encore sur iPhone : coffres partagés (leurs éléments n'apparaissent pas encore), passkeys, pièces jointes, sauvegardes, Mode voyage, réglages du profil. Ces données sont conservées intactes dans le fichier et restent utilisables depuis Windows.
