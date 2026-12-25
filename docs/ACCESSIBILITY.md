# Accessibilité — asukey 1.0.0

Cette page dit ce qu’asukey permet déjà aux personnes qui utilisent le clavier, un lecteur d’écran ou un contraste élevé, et ce qui reste à vérifier.

Objectif visé : conformité WCAG 2.2 niveau AA (règles internationales d’accessibilité du web et des interfaces) et compatibilité avec Narrateur, NVDA et JAWS, trois lecteurs d’écran sous Windows.

## Ce que tu peux faire

- Parcourir asukey au clavier : Tab, flèches dans la liste. **Ctrl+F** recherche, **Ctrl+N** crée un élément, **Ctrl+L** verrouille, **Échap** ferme une boîte de dialogue ou revient à la liste. Le raccourci global (Ctrl+Maj+Espace par défaut) se règle.
- Utiliser un lecteur d’écran : les boutons-icônes, pastilles de coffre, suggestions et barre latérale ont un nom lu à voix haute. Les infobulles aident aussi à la souris.
- Choisir le thème clair, sombre ou le contraste élevé de Windows. Les tailles de texte de Windows sont respectées.
- Lire un état sans dépendre seulement de la couleur : les badges, textes d’état et pastilles de la Sentinelle ont un libellé.
- Demander un conseil à Suki au clavier : elle est le dernier arrêt de Tab. Son message est lu sans prendre le focus, et Échap la replie. Son visage n’apporte aucune information de plus que son texte.
- Entendre le temps restant d’un code 2FA. Les messages importants passent par les bandeaux de Windows.

Dans l’extension du navigateur : les fenêtres se ferment avec Échap, le focus arrive sur le premier choix, et le statut est annoncé.

## Ce qui est en place (détail)

- Contrôles WinUI 3 natifs (exposés à UI Automation) ; noms accessibles (`AutomationProperties.Name`) et infobulles sur les boutons-icônes, pastilles de coffre, suggestions, barre latérale et parcours « Réparer ma sécurité » (barre de progression nommée, aperçu du nouveau mot de passe).
- Navigation complète au clavier, thèmes Windows, fond Mica / Fluent 2.
- Aucune information transmise uniquement par la couleur.
- Extension : boîtes de dialogue `role="dialog"`, focus sur le premier choix, Échap pour fermer, statut annoncé (`role="status"`).

## À vérifier avant publication / mise à jour Store

- Passage complet avec Accessibility Insights for Windows et Narrateur (écran de verrouillage, liste, fiche, Sentinelle › Réparer, réglages, éditeur).
- Contraste des couleurs de coffre personnalisées (en plus du contraste élevé système).
- Déclaration d’accessibilité publique (obligatoire pour certains acheteurs publics) — page encore à publier sur le site.

## Limites connues

- Les pastilles décoratives (logo, illustrations) sont hors du parcours du lecteur d’écran quand elles n’apportent pas d’information.
- Le parcours « Réparer ma sécurité » (0.4.2) n’a pas encore été validé bout en bout avec Narrateur sur tous les modèles de clavier.
