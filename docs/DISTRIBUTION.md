# Distribuer asukey

**Tu cherches seulement à installer asukey pour toi ?** Cette page s’adresse à la personne qui fabrique et envoie les versions. Pour installer : [guide de démarrage](GUIDE.md), ou le [Microsoft Store](https://apps.microsoft.com/detail/9PNJ014KZP63), ou la [page de téléchargement](https://sierrda-dev.github.io/asukey).

## 0. Tout de suite : l’installateur Windows (0.0.8)

Sur ton PC, dans le dossier du projet (terminal de Visual Studio : Affichage › Terminal) :

```powershell
powershell -ExecutionPolicy Bypass -File tools\release.ps1          # ajoute -Arm64 pour les PC ARM
```

Le script compile le paquet MSIX en Release, le signe, et fabrique `release\asukey-<version>-setup.exe`. L’EXE est un seul fichier à double-cliquer : il prépare les fichiers d’installation, puis lance « Installer asukey ». L’archive interne n’est plus un fichier à envoyer : elle reste seulement à l’intérieur de l’EXE. Chez la personne : double-clic sur l’EXE.

- **Certificat** : au premier lancement, le script crée un certificat auto-signé au nom de l'éditeur, `CN=sierrda-dev` (5 ans) dans *Certificats - Utilisateur actuel › Personnel*. Il le réutilise ensuite pour que chaque nouvelle version s'installe par-dessus l'ancienne. Seule la partie publique (`Coffre.cer`) part dans l’installateur.
- **Changement d'éditeur (0.1.6.1)** : jusqu'à la 0.1.6, le paquet s'appelait `Erc.Coffre` et était signé par `CN=Erc`. Pour Windows, la 0.1.6.1 (`sierrda-dev.asukey`, `CN=sierrda-dev`) est une autre application : la mise à jour automatique depuis la 0.1.6 échoue, et asukey propose alors de télécharger l’installateur. « Installer asukey » installe la nouvelle version, qui reprend au premier lancement les réglages de l'ancienne (comptes, navigateurs associés, clé secrète mémorisée, sauvegardes), puis retire l'ancienne. Seul Windows Hello est à réactiver. L'ancien certificat `CN=Erc` peut ensuite être supprimé de `certmgr.msc` (Personnel).
- **Sauvegarde de la clé** : exporte une copie de la clé avec mot de passe, avec `certmgr.msc` › Personnel › « asukey - signature des paquets » › Toutes les tâches › Exporter, en incluant la clé privée. Si tu la perds, un nouveau certificat fonctionne aussi : l’installateur l’approuve automatiquement, mais chaque personne devra répondre « Oui » une fois de plus.
- **Chez les destinataires** : Windows demande une autorisation d'administrateur pour approuver l'éditeur (une fois par ordinateur). Sur un PC sans droits d'administrateur, l'installation par l’EXE n'est pas possible (le Microsoft Store le permettra).
- **Limites** : certains antivirus et SmartScreen se méfient des fichiers non signés par une autorité reconnue (« Windows a protégé votre ordinateur › Informations complémentaires › Exécuter quand même »).
- **Copies 0.4.2 déjà installées hors Store** : elles ne savent lire que l’ancien fichier zip. Dès la prochaine publication, elles ne pourront plus se mettre à jour toutes seules. Il faudra réinstaller l’EXE à la main. Le coffre n’est pas effacé.

Ce qui suit permet d'aller plus loin (comptes et certificats ne peuvent pas être créés à ta place).

## Recommandé ensuite : Microsoft Store, gratuit

L'inscription d'un développeur individuel est **gratuite** depuis septembre 2025 (pièce d'identité et selfie). Le Store **signe le paquet**, l'héberge et fournit les **mises à jour automatiques** : plus de certificat à approuver ni d'avertissement SmartScreen. Une application peut être publiée en **visibilité restreinte** (accessible seulement par lien direct) pour un petit groupe. Compter quelques jours pour la certification.

1. Crée le compte sur storedeveloper.microsoft.com et réserve le nom « asukey » (ou un autre s'il est pris).
2. Remplace `Identity Name` et `Publisher` de `Package.appxmanifest` par les valeurs données par Partner Center (Produit › Identité du produit).
3. Construis le MSIX sans signature (`tools\release.ps1` produit aussi le paquet dans `release\asukey-<version>\fichiers`) et téléverse-le.
4. Publie `docs/PRIVACY.md` en ligne (GitHub Pages, ton site) : le Store demande une URL de confidentialité.

## Certificat reconnu (sans le Store)

*Azure Artifact Signing* (ex-Trusted Signing) n'est ouvert aux **particuliers** qu'aux États-Unis et au Canada. En France, il faut passer par une entreprise (EU) ou par un certificat OV/EV d'une autorité (Certum, Sectigo, DigiCert…), qui coûte plusieurs dizaines d'euros par an.

## 1. Certificat de signature de code (CI GitHub)

Sans signature, Windows SmartScreen bloque l'installation et les mises à jour automatiques sont impossibles.

- **Recommandé** : *Azure Trusted Signing* (≈ 10 $/mois, validation d'identité), ou certificat OV/EV d'une autorité (Certum, Sectigo, DigiCert…).
- Le champ `Publisher` de `src/Asukey.App/Package.appxmanifest` doit être **exactement** le sujet du certificat (ex. `CN=sierrda-dev, O=sierrda-dev, C=FR`).
- La signature se fait uniquement sur le PC de l'éditeur (`tools/release.ps1`, `tools/store.ps1`) : aucun certificat ni secret dans la CI ni dans le dépôt public.

## 2. Mises à jour automatiques (0.1.2)

Le site des mises à jour est **https://sierrda-dev.github.io/asukey** (GitHub Pages du dépôt public `sierrda-dev/asukey`, branche `site`, dossier racine). La branche `main` contient le code.

**Une seule fois avant la 0.1.5 : la clé de signature des versions.**
```
powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -New      # crée la clé, écrit sa partie publique dans le code
powershell -ExecutionPolicy Bypass -File tools\signing-key.ps1 -Export   # copie de secours sur le Bureau
```
Range la copie de secours dans asukey (pièce jointe d'une note sécurisée) puis supprime-la du Bureau. Elle signe
`version.json` à chaque publication ; asukey 0.1.5 et suivants refusent toute annonce de version mal signée. Si elle est
perdue, les versions installées ne pourront plus se mettre à jour toutes seules. Sur un nouveau PC :
`tools\signing-key.ps1 -Import <copie de secours>`.

Publier une version :
1. Change la version dans `Directory.Build.props` (seul endroit), puis écris sa section `## x.y.z — date` en tête de `CHANGELOG.md`. Les points de premier niveau (« - … », 12 au plus) deviennent les nouveautés affichées dans asukey ; la section entière, sous-points compris, devient les notes de la version GitHub et le haut du README du dépôt. Le script refuse de publier sans cette section.
2. Sur ton PC : `powershell -ExecutionPolicy Bypass -File tools\release.ps1 -Publish` (GitHub CLI connecté : `winget install GitHub.cli`, puis `gh auth login`).
   - Le script crée la version GitHub `v<version>` sur `sierrda-dev/asukey` avec **l’installateur** `asukey-<version>-setup.exe`, et le dmg Mac s’il est fourni. Le zip n’est plus joint. Les fichiers internes de l’EXE restent « Installer asukey », LISEZ-MOI et le dossier `fichiers` (paquet signé, certificat, script d'installation) : pas de version portable, pas d'extensions à part (l'extension de navigateur est livrée dans l'application).
   - puis il envoie sur la branche `site` le site : `version.json` (adresse de l’EXE, empreintes SHA-256), sa signature `version.sig`, `Coffre.cer`, le journal et le README. Les autres fichiers de cette branche (refonte du site) sont gardés ; dans `index.html`, seuls les liens de l’installateur et les liens Mac écrits en dur passent à la nouvelle version (le site lit le lien Mac dans `version.json`), et `confidentialite.html` se modifie sur la branche `site`. `version.json` n’annonce plus l’ancien fichier zip ;
   - avant tout, la version compilée est lancée cinq fois avec des réglages différents (dont les tiens) : si elle ne démarre pas, rien n'est publié (`-NoSmokeTest` pour sauter ce contrôle).
3. Sans `-Publish` : crée la version GitHub à la main avec les fichiers de `release\github-release`, et dépose le contenu de `release\site` à la racine de la branche `site` (Add file › Upload files).

Dans asukey, au déverrouillage puis toutes les 24 heures, `version.json` est lu ; si la version est plus récente, une fenêtre propose « Mettre à jour maintenant » (asukey télécharge l’EXE, vérifie son empreinte signée, en lit les fichiers sans lancer l’installateur, en extrait le paquet et le confie à Windows) ou « Plus tard » (3 jours). Une copie 0.4.2 qui ne savait lire que le zip ne pourra plus faire cette mise à jour toute seule : il faudra réinstaller l’EXE à la main. Le Microsoft Store met à jour sa propre copie, à part. Il n'y a plus de mise à jour en arrière-plan par Windows (fichier `.appinstaller`, abandonné en 0.1.6.1 pour n'avoir qu'un fichier sur GitHub). Windows n'accepte qu'un paquet signé par **le même certificat** : garde la clé privée de `CN=sierrda-dev` (magasin Certificats › Personnel), exporte-la en .pfx protégé et mets-la en lieu sûr.

Champ facultatif `minimum` de `version.json` : une version en dessous est signalée comme « mise à jour de sécurité ».

## 4. Extension

- **Chrome Web Store** : compte développeur (5 $ une fois), téléverser `asukey-extension-0.0.7.zip`, fiche dans `docs/WEBSTORE.md`, justification des autorisations, URL de confidentialité.
- **Edge Add-ons** : compte Partner Center gratuit, même zip.
- Après publication, l'identifiant d'extension est fixe ; aucun changement nécessaire dans l'application (le pont accepte toute extension associée par code).

## 5. Avant une diffusion large

- Audit de sécurité externe (cryptographie, pont, extension).
- Tests sur Windows 11 23H2/24H2/25H2, x64 et ARM64, avec et sans Windows Hello.
- Relecture juridique de PRIVACY.md et CONDITIONS.md ; choix de licence.

## 6. macOS (dmg + notarisation)

Voir **[docs/MAC-PUBLICATION.md](MAC-PUBLICATION.md)** : Developer ID, notarisation, secrets GitHub
(`ASUKEY_MAC_*`), `macos/scripts/build-app.sh`, branchement du dmg dans `tools/release.ps1`
(`mac` + SHA-256 dans `version.json`), alignement de version le jour J (`sync-version.sh`).

Sans dmg, `-Publish` reste Windows-only. Sortie Mac : `-RequireMac`, avec un dmg construit par `build-app.sh --publication`.

## Microsoft Store (0.1.5)

Voir docs/STORE.md : `tools\store.ps1` produit le paquet du Store, à côté de la version GitHub.
