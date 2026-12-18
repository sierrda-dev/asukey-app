# Accessibilité — asukey 0.4.2

Objectif : conformité WCAG 2.2 niveau AA et compatibilité avec Narrateur, NVDA et JAWS.

## Ce qui est en place

- Contrôles WinUI 3 natifs (exposés à UI Automation) ; noms accessibles (`AutomationProperties.Name`) et infobulles sur les boutons-icônes, pastilles de coffre, suggestions, barre latérale et parcours « Réparer ma sécurité » (barre de progression nommée, aperçu du nouveau mot de passe).
- Navigation complète au clavier : Tab, flèches dans la liste ; **Ctrl+F** rechercher, **Ctrl+N** nouvel élément, **Ctrl+L** verrouiller, **Échap** fermer une boîte de dialogue ou revenir à la liste (fenêtre étroite), raccourci global configurable (Ctrl+Maj+Espace).
- Thèmes clair, sombre et contraste élevé de Windows ; tailles de texte de Windows respectées ; fond Mica / Fluent 2.
- Aucune information transmise uniquement par la couleur (badges chiffrés, textes d'état, pastilles de la Sentinelle avec libellé).
- Le code 2FA annonce le temps restant ; les annonces importantes passent par des InfoBar de Windows.
- Extension : boîtes de dialogue `role="dialog"`, focus sur le premier choix, Échap pour fermer, statut annoncé (`role="status"`).

## À vérifier avant publication / mise à jour Store

- Passage complet avec Accessibility Insights for Windows et Narrateur (écran de verrouillage, liste, fiche, Sentinelle › Réparer, réglages, éditeur).
- Contraste des couleurs de coffre personnalisées (en plus du contraste élevé système).
- Déclaration d'accessibilité publique (obligatoire pour certains acheteurs publics) — page encore à publier sur le site.

## Limites connues

- Les pastilles décoratives (logo, illustrations) sont marquées hors arbre d'accessibilité quand elles n'apportent pas d'information.
- Le parcours « Réparer ma sécurité » (0.4.2) n'a pas encore été validé bout en bout avec Narrateur sur tous les modèles de clavier.
