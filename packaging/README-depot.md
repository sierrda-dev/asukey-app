# asukey

Gestionnaire de mots de passe **local** pour Windows 11{{PLATFORMS}}. Tes mots de passe restent sur ton ordinateur, dans un fichier chiffré. Tu n’as pas de compte en ligne à créer.

**Dernière version : {{VERSION}}** ({{DATE}})

{{STORE}}
{{MAC}}
- **Télécharger l’installateur** : [{{SITE}}]({{SITE}}) — double-clic sur `asukey-{{VERSION}}-setup.exe`
- **Déjà installé** (version qui lit l’installateur) : asukey propose les mises à jour tout seul.
- **asukey 0.4.2 déjà installé hors du Microsoft Store** : cette copie ne pourra plus se mettre à jour toute seule. Télécharge l’installateur ci-dessous et double-clique dessus. Ton coffre est conservé.
- **Toutes les versions** : [Releases](https://github.com/{{REPO}}/releases) · [Journal des versions](CHANGELOG.md)

## Nouveautés de la {{VERSION}}

{{NOTES}}

{{MACNOTES}}

## Installer sous Windows avec l’installateur

1. Télécharge `asukey-{{VERSION}}-setup.exe` depuis la [page de téléchargement]({{SITE}}), ou depuis la [dernière version](https://github.com/{{REPO}}/releases/latest).
2. Double-clic sur ce fichier.
3. Windows demande d’approuver l’éditeur d’asukey. Réponds **Oui**. Tu ne le fais qu’une fois par ordinateur.
4. asukey s’ouvre. Crée ton coffre, puis imprime le kit d’urgence.

Si Windows affiche « Windows a protégé votre ordinateur » : **Informations complémentaires › Exécuter quand même**.

Si asukey **0.4.2** est déjà installé hors du Microsoft Store, cette copie ne sait lire que l’ancien fichier zip. Elle ne pourra plus se mettre à jour toute seule. Ton coffre n’est pas effacé. Télécharge `asukey-{{VERSION}}-setup.exe`, double-clique dessus, et réponds **Oui** si Windows le demande.

Le plus simple reste le Microsoft Store, quand le bouton est proposé plus haut : pas d’avertissement, mises à jour automatiques.

{{MACINSTALL}}

## Et sur iPhone ?

La version iPhone est en test et n’est pas encore publiée.

## Sécurité

Les paquets Windows sont signés par le certificat [asukey.cer]({{SITE}}/asukey.cer). Un **certificat** est une signature numérique : Windows s’en sert pour vérifier que la mise à jour vient bien du même éditeur. Windows refuse une mise à jour signée par un autre certificat.

{{MACSECURITY}}Le site ne reçoit rien de ton coffre. L’application y lit seulement [version.json]({{SITE}}/version.json), un petit fichier qui indique s’il existe une version plus récente.

Politique de confidentialité : [confidentialite.html](confidentialite.html) · Conditions : [CONDITIONS.md](CONDITIONS.md).

Cette branche (`site`) contient le site de téléchargement et des mises à jour. Le code est sur la branche `main`. Il est publié par `tools/release.ps1 -Publish`.

**Code source** (licence GPLv3) : [sierrda-dev/asukey](https://github.com/sierrda-dev/asukey). Signaler une faille : [politique de sécurité](https://github.com/sierrda-dev/asukey/security/policy).
