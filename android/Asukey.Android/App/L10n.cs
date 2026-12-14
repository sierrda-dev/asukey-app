using System.Globalization;
using Asukey.Core.L10n;

namespace Asukey.Droid;

/// <summary>
/// Textes de l'interface : la même table que Windows (Asukey.Core › Strings, clé = texte français tel qu'écrit dans
/// le code), complétée par les quelques textes propres à Android (<see cref="AndroidEn"/>). Un texte sans
/// traduction reste en français, comme sur Windows.
/// </summary>
static partial class L10n
{
    public static string T(string fr)
    {
        if (Strings.Language != "en") return fr;
        if (Strings.HasEnglish(fr)) return Strings.T(fr);
        return AndroidEn.TryGetValue(fr, out var en) ? en : fr;
    }

    public static string T(string fr, params object[] args) => string.Format(Strings.Culture, T(fr), args);

    public static CultureInfo Culture => Strings.Culture;

    /// <summary>Langue de l'app : celle choisie dans Réglages, sinon celle du téléphone (français ou anglais).</summary>
    public static void Apply(string? setting)
    {
        var lang = string.IsNullOrEmpty(setting) ? Java.Util.Locale.Default.Language : setting;
        Strings.Language = lang == "fr" ? "fr" : "en";
    }

    public static string Date(long unixMs) => unixMs <= 0 ? "—" :
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString(Strings.Language == "en" ? "d MMM yyyy, HH:mm" : "d MMM yyyy, HH:mm", Culture);

    public static string Ago(DateTime? utc)
    {
        if (utc is not { } d) return T("jamais");
        var s = DateTime.UtcNow - d;
        if (s.TotalMinutes < 1) return T("à l'instant");
        if (s.TotalHours < 1) return T("il y a {0} min", (int)s.TotalMinutes);
        if (s.TotalDays < 1) return T("il y a {0} h", (int)s.TotalHours);
        return T("il y a {0} j", (int)s.TotalDays);
    }
}
