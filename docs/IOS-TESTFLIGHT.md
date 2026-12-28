# Installer asukey sur iPhone et iPad sans Mac

GitHub compile l'app et l'envoie à Apple ; l'app **TestFlight** l'installe sur l'appareil. Tout se fait depuis un navigateur.
Les testeurs internes (jusqu'à 100, dont le titulaire du compte) n'attendent pas de validation. Chaque version dure 90 jours.

## Une seule fois

1. **Groupe d'apps**, sur [developer.apple.com › Identifiers](https://developer.apple.com/account/resources/identifiers/list) :
   - menu **App Groups** › **+** : identifiant `group.dev.sierrda.asukey` ;
   - puis ouvre les App IDs `dev.sierrda.asukey` et `dev.sierrda.asukey.autofill` : coche **App Groups**, clique sur
     **Configure** et choisis ce groupe. **AutoFill Credential Provider** doit rester coché.

   Apple marque alors les deux profils du Mac comme invalides : régénère-les et remplace `ASUKEY_MAC_PROFILE_APP` et
   `ASUKEY_MAC_PROFILE_AUTOFILL` avant le prochain dmg (voir [MAC-AUTOFILL.md](MAC-AUTOFILL.md)).
2. **Fiche de l'app**, sur [App Store Connect](https://appstoreconnect.apple.com/apps) : **+** › **Nouvelle app**, plateforme
   iOS, identifiant de lot `dev.sierrda.asukey`, SKU `asukey`. Rien n'est publié.
3. **Clé API avec le rôle Admin** : [Utilisateurs et accès › Intégrations](https://appstoreconnect.apple.com/access/integrations/api).
   Si la clé du Mac est déjà Admin, il n'y a rien à faire. Sinon, crée une clé Admin et ajoute deux
   [secrets GitHub](https://github.com/sierrda-dev/asukey-app/settings/secrets/actions) : `ASUKEY_IOS_API_KEY_ID` (son
   identifiant) et `ASUKEY_IOS_API_KEY_P8` (le contenu du fichier `.p8`). Ne les colle jamais ailleurs.

## À chaque version

1. [Actions › TestFlight](https://github.com/sierrda-dev/asukey-app/actions/workflows/testflight.yml) › **Run workflow**.
2. Dans App Store Connect › asukey › **TestFlight**, attends la fin du traitement, puis réponds à la question sur le chiffrement :
   asukey utilise des algorithmes standard, dont un (Argon2id) qui n'est pas fourni par iOS.
3. La première fois, crée un groupe de **tests internes** et ajoute-toi.
4. Sur l'iPhone, installe **TestFlight** depuis l'App Store, connecte-toi avec le même compte Apple, puis installe asukey.

Pour une sortie sur l'App Store en France, Apple demandera en plus la déclaration française de chiffrement.

La machine compile avec Xcode 26 : pour qu'asukey occupe tout l'écran d'iPhone Duo, il faudra passer à Xcode 27.1.
