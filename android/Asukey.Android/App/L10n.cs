using System.Globalization;
using Asukey.Core.L10n;

namespace Asukey.Droid;

/// <summary>
/// Textes de l'interface : la même table que Windows (Asukey.Core › Strings, clé = texte français tel qu'écrit dans
/// le code), complétée par les quelques textes propres à Android (<see cref="AndroidEn"/>, <see cref="AndroidEs"/>). Un texte sans
/// traduction reste en français, comme sur Windows.
/// </summary>
static partial class L10n
{
    public static string T(string fr)
    {
        if (Strings.Language == "fr") return fr;
        var spanish = Strings.Language == "es";
        // Le texte propre à Android d'abord : la table commune peut porter la même clé avec un autre sens.
        if ((spanish ? AndroidEs : AndroidEn).TryGetValue(fr, out var own)) return own;
        return (spanish ? Strings.HasSpanish(fr) : Strings.HasEnglish(fr)) ? Strings.T(fr) : fr;
    }

    public static string T(string fr, params object[] args) => string.Format(Strings.Culture, T(fr), args);

    public static CultureInfo Culture => Strings.Culture;

    /// <summary>Langue de l'app : celle choisie dans Réglages, sinon celle du téléphone (français, espagnol, sinon anglais).</summary>
    public static void Apply(string? setting)
    {
        Strings.Language = Strings.For(string.IsNullOrEmpty(setting) ? Java.Util.Locale.Default.Language : setting);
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
