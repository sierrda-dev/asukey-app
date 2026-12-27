using System.Globalization;

namespace Asukey.Core.L10n;

/// <summary>
/// Traductions. Le français est la langue source : la clé est le texte français lui-même, ce qui rend le code
/// lisible et garantit qu'aucun texte n'est perdu. <see cref="En"/> donne la version anglaise ; un test vérifie
/// que chaque texte passé à T(...) dans l'application possède sa traduction.
/// </summary>
public static partial class Strings
{
    private static string _lang = Detect();
    public static string Language { get => _lang; set => _lang = value is "en" ? "en" : "fr"; }
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = [("fr", "Français"), ("en", "English")];
    public static CultureInfo Culture => _lang == "en" ? new CultureInfo("en-GB") : new CultureInfo("fr-FR");

    private static string Detect() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr" ? "fr" : "en";

    public static string T(string fr) => _lang == "en" && En.TryGetValue(fr, out var en) ? en : Unbreakable(fr);
    public static string T(string fr, params object[] args) => string.Format(Culture, T(fr), args);

    /// <summary>Singulier ou pluriel selon le nombre (« 0 élément » en français, « 0 items » en anglais). Sans argument, {0} est le nombre.</summary>
    public static string Plural(int count, string one, string many, params object[] args) =>
        T(count == 1 || (count == 0 && _lang == "fr") ? one : many, args.Length == 0 ? [count] : args);

    /// <summary>Espaces insécables du français : un guillemet, « ? » ou « : » ne passe jamais seul à la ligne.</summary>
    private static string Unbreakable(string fr)
    {
        if (!fr.Contains(' ', StringComparison.Ordinal)) return fr;
        var text = fr.Replace("« ", "«\u00A0", StringComparison.Ordinal);
        foreach (var mark in "»?!:;") text = text.Replace(" " + mark, "\u00A0" + mark, StringComparison.Ordinal);
        return text;
    }

    public static bool HasEnglish(string fr) => En.ContainsKey(fr);
}
