# Contribuer à asukey

Merci de ton intérêt ! asukey est un gestionnaire de mots de passe local, publié sous licence
[GPLv3](LICENSE).

## Avant de commencer

- **Faille de sécurité** : ne l'ouvre pas en issue, suis [SECURITY.md](SECURITY.md).
- **Bogue** : ouvre une issue avec la version, les étapes et ce que tu attendais.
- **Nouvelle fonction** : ouvre d'abord une issue pour en discuter. asukey reste volontairement simple et local
  (aucun serveur, aucun compte en ligne).

## Compiler et tester

Voir [docs/COMPILER.md](docs/COMPILER.md). En bref :

```powershell
dotnet run --project tests/Asukey.Tests          # tests du cœur (Windows, Linux ou macOS)
powershell -ExecutionPolicy Bypass -File tools\tests.ps1   # tout (Windows)
```

Une contribution doit garder **tous les tests au vert, sans avertissement** (`TreatWarningsAsErrors`).
Toute modification du chiffrement, du format du coffre ou du pont avec l'extension doit être accompagnée de tests.

## Règles du code

- Textes de l'interface en français dans `T("…")`, avec la traduction anglaise dans
  `src/Asukey.Core/L10n/Strings.Data.cs` (le texte français sert de clé). Tutoiement.
- Le cœur (`src/Asukey.Core`) n'a **aucune dépendance externe** : pas de paquet NuGet sans discussion préalable.
- Jamais d'identifiant, de clé ou de donnée réelle dans le code ou les tests : adresses en `@exemple.fr`,
  coffres de test seulement.

## Licence de ta contribution

En proposant une modification, tu acceptes qu'elle soit publiée sous la licence du projet (GPLv3, avec la
[permission pour les boutiques d'applications](LICENSE-STORES.md)) et tu certifies en avoir le droit, selon le [Developer Certificate of Origin](https://developercertificate.org/). Signe chaque
commit avec `git commit -s` (ligne `Signed-off-by:`).
