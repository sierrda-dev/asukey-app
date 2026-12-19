# Feuille de route

Cette page dit où en est asukey, puis rappelle les versions déjà livrées. asukey reste local : pas de serveur asukey, pas de compte à créer.

Le détail de chaque version publiée est dans le [journal des versions](CHANGELOG.md).

## Aujourd’hui

- **Windows 11** : version publiée **0.4.2**. Installation par le Microsoft Store, ou par l’ancien fichier zip encore proposé sur [la page de téléchargement](https://sierrda-dev.github.io/asukey) jusqu’à la prochaine publication. Ensuite, le seul fichier Windows hors Store sera l’installateur EXE.
- **Extension Chrome, Edge, Firefox** : publiée dans les boutiques des navigateurs. Elle se relie à asukey installé sur le même PC.
- **Android** : le code est dans ce dépôt (interface Material 3). L’application n’est **pas** encore sur le Play Store. Voir [android/LISEZMOI.md](../android/LISEZMOI.md).
- **Mac** : en préparation, **non publiée**. Sans compte développeur Apple payant, pas de notarisation ni d’extension de remplissage installable. Voir [macos/README.md](../macos/README.md).
- **iPhone** : version de test dans le dépôt, **non publiée**. Voir [ios/LISEZMOI.md](../ios/LISEZMOI.md).

## Encore à faire, sans serveur

- Valider le déverrouillage par clé de sécurité sur plusieurs modèles de clés physiques. La fonction existe déjà dans asukey pour Windows.
- Publier Android pour le grand public (Play Store), après les essais.
- Publier Mac et iPhone. Sur Mac, la notarisation et l’extension de remplissage système demandent un compte développeur Apple payant, qui n’est pas en place pour une sortie publique aujourd’hui.
- Remplissage automatique dans les applications Windows, au-delà de la saisie **Ctrl+Maj+Entrée**.

## Versions déjà livrées

Les titres ci-dessous sont l’historique. « Livrée » veut dire : cette étape a été publiée.

## 0.0.6 — Remplir plus vite (livrée)

- Accès rapide : petite fenêtre ouverte par Ctrl+Maj+Espace depuis n'importe quelle application ; Entrée copie le mot de passe, Maj+Entrée l'identifiant, Ctrl+Entrée le code 2FA, Alt+Entrée ouvre le site.
- Remplissage des cartes bancaires et des identités (nom, e-mail, téléphone, adresse, code postal, ville) dans Chrome et Edge.
- Identifiant sur deux pages : l'élément choisi sur la page du nom d'utilisateur est proposé sur celle du mot de passe.
- Générateur de noms d'utilisateur : deux mots et un nombre, caractères aléatoires, ou alias « prenom+site@domaine ».
- Questions de sécurité : champ dédié avec réponse aléatoire générée.
- Catalogue de 90 services : en tapant « netf », asukey propose Netflix et remplit l'adresse.
- Brouillons : une saisie interrompue par le verrouillage est conservée (chiffrée) et peut être reprise.
- Sentinelle : nouvelle rubrique « Passkeys disponibles » ; bandeau dans la fiche des sites concernés.

## 0.0.7 — Partager et protéger (livrée)

- Mode voyage : coffres « sûrs pour le voyage » ; les autres partent dans une archive chiffrée vérifiée, réintégrée au retour ; sauvegardes suspendues.
- Envoi sécurisé nominatif : un code par destinataire, expiration de 1 h à 30 jours, historique des envois. Révocation impossible sans serveur (expiration vérifiée par la page).
- Qui a accès (membres et rôles, envois) et historique des modifications avec restauration.
- Clé secrète combinée au mot de passe maître, mémorisée par DPAPI, imprimée dans le kit d'urgence.
- Échéances : rubrique « Expire bientôt », Sentinelle, notifications Windows au déverrouillage.
- Annuler un déplacement ou une mise à la corbeille ; aperçu des images et fichiers texte joints.

## 0.0.8 — Diffuser et utiliser à plusieurs (livrée)

- Installateur à distribuer : MSIX signé (certificat de l'éditeur approuvé en un clic), mise à jour par le même installateur, version portable de secours, extension et notice.
- Script `tools/release.ps1` qui fabrique l’installateur sur le PC de l'éditeur ; certificat créé une fois et réutilisé.
- Guide de démarrage intégré (bouton « Aide ») : installation, import, extension, partage d'un coffre à plusieurs.
- « Copier mon code de partage » dans le menu ⋮ ; « Rechercher une mise à jour » adaptée aux installations hors Store et portables.

## 0.0.9 — Développeurs et confort (livrée)

- Références `asukey://`, `asukey read / run / inject`, autorisation depuis l'application ouverte.
- Plugins de commandes (gh, aws, npm, openai…), signature des commits Git avec les clés SSH du coffre.
- Sentinelle développeur (clés SSH non protégées, secrets en clair dans un dossier de code).
- Extension Firefox, fenêtre « Afficher en grand » épinglable, clic droit dans la liste, saisie automatique dans les applications de bureau.

## 0.1.0 — Première version d'utilisation (livrée)

- Sentinelle redessinée (cadran, robustesse globale, tuiles, doublons, alertes ignorées).
- Corrections issues des essais de la 0.0.9 (invitations, page Profil, ligne de commande).
- Installateur : `tools/release.ps1` ; publication sur le Microsoft Store à étudier.

## 0.1.1 — Plusieurs ordinateurs, accès d'urgence et développeurs (livrée)

- Synchronisation du coffre personnel par dossier synchronisé (fusion, suppressions, copies en conflit).
- Accès d'urgence par un contact de confiance (fichier `.coffre-secours`).
- Environnements, `asukey run --environment`, `asukey env`.
- Serveur MCP `asukey mcp` et extension VS Code.

## 0.1.2 — Mises à jour automatiques (livrée)

- Fenêtre de mise à jour dans asukey, installation par Windows (.appinstaller), site sur GitHub Pages, publication en une commande.

## 0.1.3 — Nouveautés visibles (livrée)

- Fenêtre « asukey a été mis à jour », notes de version complètes sur GitHub, README et journal publiés, version unique.

## 0.1.4 — Plus rapide (livrée)

- Liste virtualisée, recherche différée et indexée, Sentinelle en arrière-plan, mesures locales, test de performance.
- Nouvel écran de verrouillage épuré avec la photo du profil ; Watchtower renommée Sentinelle.

## 0.1.5 — Optimisation et Microsoft Store (livrée)

- Sentinelle mémorisée, liste et réglages sans reconstruction inutile, ReadyToRun, sérialisation générée, icônes à toutes les tailles, paquet du Store.

## 0.1.6 — Nouveau look Windows 11 (livrée)

- Transparence Acrylique ou Mica, barre latérale de Windows 11, logos des sites, menu du compte, écran « À propos ».

## 0.1.6.1 — Fiabilité et Microsoft Store (livrée)

- Éditeur sierrda-dev (reprise automatique des réglages de l'ancienne installation), liste officielle des suffixes publics pour le remplissage, logos jamais pris sur le réseau local, pont de l'extension plafonné.
- Vérification des primitives cryptographiques par Project Wycheproof et par tests différentiels ; revue de conformité au Store.
- Étape suivante : la 0.1.7 pour le Microsoft Store.

## 0.1.7 — Microsoft Store (livrée)

- Première soumission au Microsoft Store : paquet `tools\store.ps1`, fiches français et anglais, coffre de démonstration pour les captures, passage de l’installateur GitHub au Store sans perte de réglages.

## 0.1.8 — Passkeys de Windows et extension (livrée)

- asukey gestionnaire de passkeys de Windows 11, extension dans les cadres intégrés et les connexions en plusieurs étapes, codes 2FA en cases, paquets des boutiques de navigateurs, étape « Bien démarrer », liste des suffixes publics mise à jour à chaque version.

## Après la 0.1.8

Les versions 0.2 à 0.4.2 sont décrites dans le [journal](CHANGELOG.md). L’état actuel est en tête de cette page.

Hors périmètre (cela demanderait un serveur ou des fonctions d’entreprise) : comptes et facturation, administration d’équipe, rôles fins et groupes, connexion unique d’entreprise, annuaires d’entreprise, journaux d’audit centralisés, comptes de service, alias d’e-mail hébergés par asukey, synchronisation en temps réel par un serveur asukey, délai et révocation d’un accès d’urgence.
