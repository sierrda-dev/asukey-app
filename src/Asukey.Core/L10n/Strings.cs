using System.Globalization;

namespace Asukey.Core.L10n;

/// <summary>
/// Traductions. Le français est la langue source : la clé est le texte français lui-même, ce qui rend le code
/// lisible et garantit qu'aucun texte n'est perdu. <see cref="En"/> et <see cref="Es"/> donnent les versions anglaise
/// et espagnole ; un test vérifie que chaque texte passé à T(...) dans l'application possède ses traductions.
/// </summary>
public static partial class Strings
{
    private static string _lang = Detect();
    public static string Language { get => _lang; set => _lang = value is "en" or "es" ? value : "fr"; }
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = [("fr", "Français"), ("en", "English"), ("es", "Español")];
    public static CultureInfo Culture => new(_lang switch { "en" => "en-GB", "es" => "es-ES", _ => "fr-FR" });

    /// <summary>Langue d'asukey pour une langue du système (« fr », « es »…) : l'anglais quand elle n'est pas traduite.</summary>
    public static string For(string system) => system is "fr" or "es" ? system : "en";

    private static string Detect() => For(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    /// <summary>Revenir sur ce qui vient d'être fait : « Annuler » en français, comme pour fermer une fenêtre, mais un autre mot ailleurs.</summary>
    public static string Undo => _lang switch { "en" => "Undo", "es" => "Deshacer", _ => "Annuler" };

    private static Dictionary<string, string>? Table => _lang switch { "en" => En, "es" => Es, _ => null };

    public static string T(string fr) => Table is { } table && table.TryGetValue(fr, out var text) ? text : Unbreakable(fr);
    public static string T(string fr, params object[] args) => string.Format(Culture, T(fr), args);

    /// <summary>Singulier ou pluriel selon le nombre (« 0 élément » en français, « 0 items » en anglais, « 0 elementos » en espagnol). Sans argument, {0} est le nombre.</summary>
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
    public static bool HasSpanish(string fr) => Es.ContainsKey(fr);
}
