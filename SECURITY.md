# Signaler une faille de sécurité

asukey garde des mots de passe. Une faille compte plus que tout autre bogue. Merci de nous aider à la corriger avant qu’elle soit utilisée contre quelqu’un.

## Comment signaler

**Ne publie pas la faille dans une issue publique.** Utilise le signalement privé de GitHub :
onglet **Security** du dépôt › **Report a vulnerability**. Seul l’éditeur voit ton message.

Indique si possible :

- la version d’asukey (**Réglages › À propos**) et de Windows, ou le navigateur pour l’extension ;
- ce qu’une personne malveillante peut obtenir, et dans quelles conditions (fichier du coffre volé, page web piégée, autre compte Windows, accès réseau…) ;
- les étapes pour reproduire, idéalement avec un coffre de test. N’utilise jamais ton vrai coffre ni tes vrais mots de passe.

## Ce qui se passe ensuite

| Délai | Étape |
|---|---|
| 3 jours ouvrés | accusé de réception |
| 14 jours | première analyse et gravité retenue |
| 90 jours au plus | correctif publié, puis avis de sécurité public (GitHub Security Advisory) |

Tu es crédité dans l’avis si tu le souhaites. asukey est un projet indépendant, sans programme de prime.

## Périmètre

Compris : l’application Windows, le cœur (`src/Asukey.Core`), l’extension navigateur, le format du coffre, le lien local entre l’extension et l’application, la vérification des mises à jour (`version.json` signé), et le code Android, Mac et iPhone présent dans le dépôt (ces versions ne sont pas encore publiées pour le grand public).

Hors périmètre : un ordinateur déjà compromis pendant que le coffre est ouvert, un mot de passe maître faible, les failles des services tiers (OneDrive, Google Drive, Dropbox…). Le modèle de menace complet est dans [docs/SECURITY.md](docs/SECURITY.md).

## Versions suivies

Seule la dernière version publiée reçoit des correctifs de sécurité. asukey propose la mise à jour tout seul.
