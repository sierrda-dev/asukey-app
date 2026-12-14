using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Asukey.Core.Bridge;

namespace Asukey.Core.Security;

/// <summary>Exigences d'un site pour ses mots de passe (0.4.0).</summary>
/// <param name="Required">Chaque entrée : au moins un caractère de cet ensemble.</param>
/// <param name="Allowed">Caractères permis en plus des ensembles obligatoires.</param>
/// <param name="FromSite">Règles connues du site (liste intégrée), et non lues dans le champ de la page.</param>
public sealed record SiteRules(IReadOnlyList<string> Required, string Allowed, int? MinLength, int? MaxLength, int? MaxConsecutive, bool FromSite = false);

/// <summary>
/// Règles de mot de passe des sites (0.4.0), au format « passwordrules » proposé par Apple et accepté par Safari :
/// « minlength: 8; maxlength: 16; required: lower; required: upper; required: digit; allowed: [-_.]; max-consecutive: 2 ».
/// Elles viennent soit de l'attribut passwordrules du champ, soit de la liste publique des exigences de plus de
/// 400 sites (apple/password-manager-resources, licence MIT), intégrée à asukey : rien n'est demandé sur Internet.
/// </summary>
public static class PasswordRules
{
    public const string Lower = "abcdefghijklmnopqrstuvwxyz", Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ", Digit = "0123456789";
    /// <summary>Caractères spéciaux acceptés presque partout (pas d'espace, de guillemets ni de barre oblique inverse).</summary>
    public const string Special = "!#$%&()*+,-./:;<=>?@[]^_{|}~";
    public const string Attribution = "apple/password-manager-resources, MIT";
    public const string SourceUrl = "https://github.com/apple/password-manager-resources";

    private static readonly Lazy<Dictionary<string, string>> Known = new(() => LoadResource("Asukey.Core.Security.password-rules.json"));

    /// <summary>Nombre de sites dont les règles sont connues.</summary>
    public static int KnownCount => Known.Value.Count;

    private static Dictionary<string, string> LoadResource(string name)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (s == null) return map;
        using var doc = JsonDocument.Parse(s);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("password-rules", out var r) && r.ValueKind == JsonValueKind.String)
                map[p.Name.Trim().ToLowerInvariant()] = r.GetString() ?? "";
        return map;
    }

    /// <summary>Règles connues pour cet hôte, ou pour l'un de ses domaines parents (jusqu'au domaine enregistrable).</summary>
    public static string? KnownFor(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        var h = AutofillRules.Normalize(host);
        var site = AutofillRules.SiteOf(h);
        while (true)
        {
            if (Known.Value.TryGetValue(h, out var r)) return r;
            if (h == site) return null;
            var dot = h.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0) return null;
            h = h[(dot + 1)..];
        }
    }

    /// <summary>
    /// Règles à appliquer : celles connues du site d'abord, sinon l'attribut du champ ; les longueurs du champ
    /// (minlength, maxlength) s'y ajoutent. Rien à respecter : null.
    /// </summary>
    public static SiteRules? For(string? host, string? attribute, int? minLength = null, int? maxLength = null)
    {
        SiteRules? r = null;
        if (KnownFor(host) is { Length: > 0 } known) r = Parse(known) is { } k ? k with { FromSite = true } : null;
        if (r == null && !string.IsNullOrWhiteSpace(attribute)) r = Parse(attribute);
        if (minLength is null && maxLength is null) return r;
        r ??= new SiteRules([], "", null, null, null);
        var min = minLength is { } a && (r.MinLength is not { } b || a > b) ? a : r.MinLength;
        var max = maxLength is { } c && (r.MaxLength is not { } d || c < d) ? c : r.MaxLength;
        return r with { MinLength = min, MaxLength = max };
    }

    /// <summary>Lit une règle « passwordrules ». Illisible ou vide : null.</summary>
    public static SiteRules? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) return null;
        var required = new List<string>(); var allowed = new StringBuilder();
        int? min = null, max = null, consecutive = null;
        var any = false;
        foreach (var part in SplitRules(text))
        {
            var colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) continue;
            var name = part[..colon].Trim().ToLowerInvariant();
            var value = part[(colon + 1)..].Trim();
            switch (name)
            {
                case "required":
                    if (Classes(value) is { Length: > 0 } req) { required.Add(req); any = true; }
                    break;
                case "allowed":
                    if (Classes(value) is { Length: > 0 } al) { allowed.Append(al); any = true; }
                    break;
                case "minlength" when int.TryParse(value, out var n) && n is > 0 and <= 4096: min = n; any = true; break;
                case "maxlength" when int.TryParse(value, out var n) && n is > 0 and <= 4096: max = n; any = true; break;
                case "max-consecutive" when int.TryParse(value, out var n) && n is > 0 and <= 100: consecutive = n; any = true; break;
            }
        }
        return any ? new SiteRules(required, Distinct(allowed.ToString()), min, max, consecutive) : null;
    }

    /// <summary>Découpe aux points-virgules, sauf à l'intérieur d'un ensemble entre crochets.</summary>
    private static IEnumerable<string> SplitRules(string text)
    {
        var sb = new StringBuilder(); var inSet = false;
        foreach (var ch in text)
        {
            if (ch == '[' && !inSet) inSet = true;
            else if (ch == ']' && inSet) inSet = false;
            if (ch == ';' && !inSet) { yield return sb.ToString(); sb.Clear(); }
            else sb.Append(ch);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    /// <summary>« lower, upper, [-_.] » → les caractères correspondants.</summary>
    private static string Classes(string value)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < value.Length)
        {
            var ch = value[i];
            if (ch == '[')
            {
                var end = value.IndexOf(']', i + 2 <= value.Length ? i + 2 : i + 1); // « []] » : le premier « ] » fait partie de l'ensemble
                if (end < 0) end = value.Length;
                foreach (var c in value[(i + 1)..end]) if (c is > ' ' and < (char)127) sb.Append(c);
                i = end + 1;
                continue;
            }
            if (char.IsLetter(ch))
            {
                var start = i;
                while (i < value.Length && (char.IsLetter(value[i]) || value[i] == '-')) i++;
                sb.Append(value[start..i].ToLowerInvariant() switch
                {
                    "lower" => Lower, "upper" => Upper, "digit" => Digit, "special" => Special,
                    "ascii-printable" or "unicode" => Lower + Upper + Digit + Special,
                    _ => "",
                });
                continue;
            }
            i++;
        }
        return Distinct(sb.ToString());
    }

    private static string Distinct(string s) => new string([.. s.Distinct()]);

    /// <summary>
    /// Mot de passe aléatoire qui respecte <paramref name="rules"/> : un caractère de chaque ensemble obligatoire, longueur
    /// des réglages bornée par celle du site, pas plus de N caractères identiques à la suite. Sans ensemble précisé,
    /// les caractères choisis dans les réglages du générateur.
    /// </summary>
    public static string Generate(SiteRules rules, GeneratorOptions o)
    {
        var required = rules.Required.Where(r => r.Length > 0).ToList();
        string pool;
        if (required.Count == 0 && rules.Allowed.Length == 0)
        {
            var sets = new List<string> { Lower };
            if (o.Upper) sets.Add(Upper);
            if (o.Digits) sets.Add(Digit);
            if (o.Symbols) sets.Add(Special);
            required = sets;
            pool = string.Concat(sets);
        }
        else pool = Distinct(string.Concat(required) + rules.Allowed);

        var preferred = o.Mode == "random" ? o.Length : 20;
        var min = Math.Max(rules.MinLength ?? 1, Math.Max(4, required.Count));
        var max = Math.Clamp(rules.MaxLength ?? 128, 4, 128);
        var length = Math.Clamp(preferred, Math.Min(min, max), max);
        var mandatory = required.Take(length).ToList();

        for (var attempt = 0; ; attempt++)
        {
            var chars = mandatory.Select(s => s[RandomNumberGenerator.GetInt32(s.Length)]).ToList();
            while (chars.Count < length) chars.Add(pool[RandomNumberGenerator.GetInt32(pool.Length)]);
            for (var i = chars.Count - 1; i > 0; i--) { var j = RandomNumberGenerator.GetInt32(i + 1); (chars[i], chars[j]) = (chars[j], chars[i]); }
            var pw = new string([.. chars]);
            if (rules.MaxConsecutive is not { } n || MaxRun(pw) <= n || attempt >= 200) return pw;
        }
    }

    private static int MaxRun(string s)
    {
        int best = 0, run = 0;
        for (var i = 0; i < s.Length; i++) { run = i > 0 && s[i] == s[i - 1] ? run + 1 : 1; best = Math.Max(best, run); }
        return best;
    }
}
