namespace Asukey.Core.Vault;

/// <summary>
/// Couleurs et icônes proposées pour les coffres (0.2.0). Huit teintes lisibles en thème clair comme en thème sombre
/// (texte blanc sur la tuile) ; les sept premières sont celles des versions précédentes, pour que les coffres existants
/// gardent une couleur de la palette. Les icônes sont des clés : l'application les traduit en glyphes.
/// </summary>
public static class VaultLook
{
    public static readonly string[] Colors = ["#1a6ef5", "#7c4dff", "#e5484d", "#f5a623", "#1fa463", "#00a3bf", "#d6409f", "#596273"];

    /// <summary>
    /// Icônes par thème (1.0.1), les mêmes que sur Mac et iPhone (VaultIcons.swift). Ne jamais changer une clé : elle est dans
    /// les coffres.
    /// </summary>
    public static readonly string[][] IconGroups =
    [
        ["lock", "key", "shield", "star", "heart", "flag", "bookmark", "tag", "bell", "bolt", "flame", "crown"], // Essentiels
        ["home", "person", "people", "group", "pet", "bed", "food", "cup", "leaf", "light", "tools", "gift"], // Maison et proches
        ["briefcase", "building", "card", "bank", "cash", "chart", "cart", "bag", "folder", "document", "mail", "phone"], // Travail et argent
        ["school", "book", "pencil", "globe", "code", "terminal", "computer", "laptop", "server", "cloud", "wifi", "chip"], // Études et informatique
        ["game", "music", "tv", "film", "camera", "paint", "ticket", "plane", "map", "car", "bike", "health"], // Loisirs, voyage et santé
    ];

    public static readonly string[] Icons = [.. IconGroups.SelectMany(g => g)];

    /// <summary>Pas d'icône choisie : la première lettre du nom (1.0.1).</summary>
    public const string Letter = "";

    public static bool IsIcon(string? key) => key != null && Array.IndexOf(Icons, key) >= 0;
}
