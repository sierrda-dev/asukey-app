using System.Globalization;

namespace Asukey.Core.Bridge;

/// <summary>
/// Liste officielle des suffixes publics (publicsuffix.org, MPL 2.0), intégrée à l'application (0.1.6.1).
/// Elle dit où s'arrête la partie « publique » d'une adresse : « co.uk », « github.io », « myshopify.com »…
/// Deux boutiques <c>a.myshopify.com</c> et <c>b.myshopify.com</c> sont donc deux sites différents, et un identifiant
/// de l'une n'est jamais proposé sur l'autre. Mise à jour : <c>tools/psl/update.py</c>.
/// </summary>
public static class PublicSuffixList
{
    internal sealed record Rules(HashSet<string> Exact, HashSet<string> Wildcard, HashSet<string> Exception, int Count);

    private static readonly Lazy<Rules> Data = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly IdnMapping Idn = new() { AllowUnassigned = true };

    /// <summary>Nombre de règles chargées (contrôle).</summary>
    public static int RuleCount => Data.Value.Count;

    private static Rules Load()
    {
        using var stream = typeof(PublicSuffixList).Assembly.GetManifestResourceStream("Asukey.Core.Bridge.public_suffix_list.dat")
            ?? throw new InvalidOperationException("Liste des suffixes publics absente de l'application.");
        using var reader = new StreamReader(stream);
        return Parse(reader);
    }

    internal static Rules Parse(TextReader reader)
    {
        HashSet<string> exact = new(StringComparer.Ordinal), wildcard = new(StringComparer.Ordinal), exception = new(StringComparer.Ordinal);
        var count = 0;
        while (reader.ReadLine() is { } raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            var space = line.IndexOfAny([' ', '\t']);
            if (space > 0) line = line[..space];
            var target = exact;
            if (line.StartsWith("!", StringComparison.Ordinal)) { target = exception; line = line[1..]; }
            else if (line.StartsWith("*.", StringComparison.Ordinal)) { target = wildcard; line = line[2..]; }
            var ascii = ToAscii(line);
            if (ascii is null) continue;
            target.Add(ascii);
            count++;
        }
        return new Rules(exact, wildcard, exception, count);
    }

    private static string? ToAscii(string host)
    {
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (h.Length == 0) return null;
        if (h.All(c => c < 128)) return h;
        try { return Idn.GetAscii(h).ToLowerInvariant(); } catch (ArgumentException) { return null; }
    }

    /// <summary>
    /// Nombre d'étiquettes du suffixe public de <paramref name="asciiLabels"/> (algorithme de publicsuffix.org :
    /// la règle la plus longue l'emporte, une exception l'emporte sur tout, et « * » par défaut).
    /// </summary>
    private static int SuffixLength(string[] labels, Rules rules)
    {
        var best = 1; // règle implicite « * » : le dernier niveau est public
        for (var n = 1; n <= labels.Length; n++)
        {
            var candidate = string.Join('.', labels[^n..]);
            if (rules.Exception.Contains(candidate)) return n - 1;
            if (rules.Exact.Contains(candidate)) best = Math.Max(best, n);
            if (n < labels.Length && rules.Wildcard.Contains(candidate)) best = Math.Max(best, n + 1);
        }
        return best;
    }

    /// <summary>L'hôte est-il lui-même un suffixe public (« co.uk », « github.io ») ?</summary>
    public static bool IsPublicSuffix(string host)
    {
        var ascii = ToAscii(host);
        if (ascii is null) return false;
        var labels = ascii.Split('.');
        return SuffixLength(labels, Data.Value) >= labels.Length;
    }

    /// <summary>
    /// Domaine enregistrable (suffixe public + un niveau) : « login.exemple.co.uk » → « exemple.co.uk »,
    /// « boutique.myshopify.com » → « boutique.myshopify.com ». Rend <c>null</c> pour un suffixe public seul,
    /// une adresse IP ou un nom sans point. Le résultat garde l'écriture de l'hôte donné (accents compris).
    /// </summary>
    public static string? RegistrableDomain(string host)
    {
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (h.Length == 0 || !h.Contains('.', StringComparison.Ordinal) || System.Net.IPAddress.TryParse(h, out _)) return null;
        var ascii = ToAscii(h);
        if (ascii is null) return null;
        var asciiLabels = ascii.Split('.');
        var labels = h.Split('.');
        if (labels.Length != asciiLabels.Length || asciiLabels.Any(l => l.Length == 0)) return null;
        var suffix = SuffixLength(asciiLabels, Data.Value);
        if (suffix >= labels.Length) return null;
        return string.Join('.', labels[^(suffix + 1)..]);
    }
}
