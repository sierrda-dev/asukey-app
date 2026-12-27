namespace Asukey.Core.Vault;

/// <summary>
/// Couleurs et icônes proposées pour les coffres (0.2.0). Huit teintes lisibles en thème clair comme en thème sombre
/// (texte blanc sur la tuile) ; les sept premières sont celles des versions précédentes, pour que les coffres existants
/// gardent une couleur de la palette. Les icônes sont des clés : l'application les traduit en glyphes.
/// </summary>
public static class VaultLook
{
    public static readonly string[] Colors = ["#1a6ef5", "#7c4dff", "#e5484d", "#f5a623", "#1fa463", "#00a3bf", "#d6409f", "#596273"];

    public static readonly string[] Icons = ["lock", "briefcase", "home", "people", "heart", "card", "code", "game", "plane", "school", "star", "shield"];

    /// <summary>Pas d'icône choisie : la première lettre du nom (1.0.1).</summary>
    public const string Letter = "";

    public static bool IsIcon(string? key) => key != null && Array.IndexOf(Icons, key) >= 0;
}
