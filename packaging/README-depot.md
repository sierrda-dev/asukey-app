# asukey

Gestionnaire de mots de passe **local** pour Windows 11. Tes mots de passe restent sur ton ordinateur, dans un fichier chiffré. Tu n’as pas de compte en ligne à créer.

**Dernière version : {{VERSION}}** ({{DATE}})

{{STORE}}
{{MAC}}
- **Télécharger le kit** : [{{SITE}}]({{SITE}})
- **Déjà installé** (0.1.2 ou plus récent) : asukey propose les mises à jour tout seul.
- **Toutes les versions** : [Releases](https://github.com/{{REPO}}/releases) · [Journal des versions](CHANGELOG.md)

## Nouveautés de la {{VERSION}}

{{NOTES}}

## Installer avec le kit

1. Télécharge `asukey-{{VERSION}}-kit.zip` depuis la [dernière version](https://github.com/{{REPO}}/releases/latest), ou depuis la page de téléchargement.
2. Clic droit › **Extraire tout**.
3. Double-clic sur **Installer asukey**.
4. Windows demande d’approuver l’éditeur d’asukey. Réponds **Oui**. Tu ne le fais qu’une fois par ordinateur.
5. asukey s’ouvre. Crée ton coffre, puis imprime le kit d’urgence.

Si Windows affiche « Windows a protégé votre ordinateur » : **Informations complémentaires › Exécuter quand même**.

Le plus simple reste le Microsoft Store, quand le bouton est proposé plus haut : pas d’avertissement, mises à jour automatiques.

## Sécurité

Les paquets sont signés par le certificat [asukey.cer]({{SITE}}/asukey.cer). Un **certificat** est une signature numérique : Windows s’en sert pour vérifier que la mise à jour vient bien du même éditeur. Windows refuse une mise à jour signée par un autre certificat.

Le site ne reçoit rien de ton coffre. L’application y lit seulement [version.json]({{SITE}}/version.json), un petit fichier qui indique s’il existe une version plus récente.

Politique de confidentialité : [confidentialite.html](confidentialite.html) · Conditions : [CONDITIONS.md](CONDITIONS.md).

Ce dépôt contient le site de téléchargement et des mises à jour. Il est publié par `tools/release.ps1 -Publish`.

**Code source** (licence GPLv3) : [sierrda-dev/asukey-app](https://github.com/sierrda-dev/asukey-app). Signaler une faille : [politique de sécurité](https://github.com/sierrda-dev/asukey-app/security/policy).
