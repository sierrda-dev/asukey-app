# Accessibilité — asukey 0.0.7

Objectif : conformité WCAG 2.2 niveau AA et compatibilité avec Narrateur, NVDA et JAWS.

## Ce qui est en place

- Contrôles WinUI 3 natifs (exposés à UI Automation) ; noms accessibles sur tous les boutons-icônes (`AutomationProperties.Name`) et infobulles.
- Navigation complète au clavier : Tab, flèches dans la liste ; **Ctrl+F** rechercher, **Ctrl+N** nouvel élément, **Ctrl+L** verrouiller, **Échap** fermer une boîte de dialogue, raccourci global configurable (Ctrl+Maj+Espace).
- Thèmes clair, sombre et contraste élevé de Windows ; tailles de texte de Windows respectées.
- Aucune information transmise uniquement par la couleur (badges chiffrés, textes d'état).
- Le code 2FA annonce le temps restant ; les annonces importantes passent par des barres d'information.
- Extension : boîtes de dialogue `role="dialog"`, focus sur le premier choix, Échap pour fermer, statut annoncé (`role="status"`).

## À vérifier avant publication

- Passage complet avec Accessibility Insights for Windows et Narrateur.
- Contraste des couleurs de coffre personnalisées.
- Déclaration d'accessibilité publique (obligatoire pour certains acheteurs publics).
