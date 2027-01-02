using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Asukey.Core.L10n;
using Asukey.Core.Model;
using Asukey.Core.Vault;

namespace Asukey.Core.Security;

/// <summary>
/// Politique de l'organisation, déployable par le service informatique (GPO, Intune) dans
/// %ProgramData%\Coffre\policy.json. Le fichier n'est modifiable que par un administrateur.
/// </summary>
public sealed class Policy
{
    public int MinMasterPasswordLength { get; init; } = 10;
    public int MinMasterPasswordScore { get; init; } = 2;
    public bool RequireWindowsHello { get; init; }
    public bool AllowPlainExport { get; init; } = true;
    public bool AllowSecureSend { get; init; } = true;
    public bool AllowSharing { get; init; } = true;
    public int? MaxAutoLockMinutes { get; init; }
    public int? MaxClipboardSeconds { get; init; }
    public int? HelloPasswordMaxAgeDays { get; init; } = 14;
    public string? Organization { get; init; }
    public string? Source { get; init; }

    public static readonly Policy Default = new();

    public static Policy Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return Default;
            var p = JsonSerializer.Deserialize<Policy>(File.ReadAllText(path), Json.Canon.Options) ?? Default;
            return new Policy
            {
                MinMasterPasswordLength = Math.Clamp(p.MinMasterPasswordLength, 8, 128), MinMasterPasswordScore = Math.Clamp(p.MinMasterPasswordScore, 0, 4),
                RequireWindowsHello = p.RequireWindowsHello, AllowPlainExport = p.AllowPlainExport, AllowSecureSend = p.AllowSecureSend, AllowSharing = p.AllowSharing,
                MaxAutoLockMinutes = p.MaxAutoLockMinutes is { } m ? Math.Clamp(m, 1, 1440) : null, MaxClipboardSeconds = p.MaxClipboardSeconds is { } c ? Math.Clamp(c, 5, 3600) : null,
                HelloPasswordMaxAgeDays = p.HelloPasswordMaxAgeDays is { } h ? Math.Clamp(h, 1, 90) : 14, Organization = p.Organization, Source = path,
            };
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return Default; }
    }

    /// <summary>Règles de l'administrateur : %PROGRAMDATA%\asukey\policy.json, ou l'ancien %PROGRAMDATA%\Coffre\policy.json.</summary>
    public static string DefaultPath
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            var now = Path.Combine(root, "asukey", "policy.json");
            var old = Path.Combine(root, "Coffre", "policy.json");
            return !File.Exists(now) && File.Exists(old) ? old : now;
        }
    }

    public void CheckMasterPassword(string pw)
    {
        if (string.IsNullOrEmpty(pw) || pw.Length < MinMasterPasswordLength)
            throw new VaultException("WEAK", $"Le mot de passe maître doit contenir au moins {MinMasterPasswordLength} caractères");
        if (Strength.Evaluate(pw).Score < MinMasterPasswordScore)
            throw new VaultException("WEAK", "Ce mot de passe maître est trop facile à deviner. Allonge-le ou ajoute des mots.");
    }
}

/* ======================= TOTP ======================= */
public sealed record OtpConfig(byte[] Secret, int Digits, int Period, string Algorithm, string Issuer, string Account);

public static class Totp
{
    public static OtpConfig Parse(string raw)
    {
        raw = (raw ?? "").Trim();
        string secret = raw, alg = "SHA1", issuer = "", account = "";
        int digits = 6, period = 30;
        if (raw.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            var u = new Uri(raw);
            if (!u.Host.Equals("totp", StringComparison.OrdinalIgnoreCase)) throw new FormatException("Seuls les codes TOTP sont pris en charge");
            var q = System.Web.HttpUtility.ParseQueryString(u.Query);
            secret = q["secret"] ?? "";
            if (int.TryParse(q["digits"], out var d) && d is >= 6 and <= 10) digits = d;
            if (int.TryParse(q["period"], out var p) && p is >= 10 and <= 300) period = p;
            alg = (q["algorithm"] ?? "SHA1").ToUpperInvariant();
            issuer = q["issuer"] ?? "";
            var label = Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/'));
            var colon = label.IndexOf(':');
            account = colon >= 0 ? label[(colon + 1)..].Trim() : label;
            if (issuer.Length == 0 && colon > 0) issuer = label[..colon];
        }
        var bytes = Base32(new string(secret.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '=').ToArray()).ToUpperInvariant());
        if (bytes.Length < 10) throw new FormatException("Clé 2FA trop courte");
        if (alg is not ("SHA1" or "SHA256" or "SHA512")) throw new FormatException("Algorithme 2FA inconnu");
        return new OtpConfig(bytes, digits, period, alg, issuer, account);
    }

    public static byte[] Base32(string s)
    {
        const string A = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = 0; var val = 0; var outp = new List<byte>();
        foreach (var c in s)
        {
            var v = A.IndexOf(c);
            if (v < 0) throw new FormatException("Clé 2FA invalide (base32 attendu)");
            val = (val << 5) | v; bits += 5;
            if (bits >= 8) { outp.Add((byte)((val >> (bits - 8)) & 255)); bits -= 8; }
        }
        return [.. outp];
    }

    public static (string Code, int SecondsLeft) Generate(string raw, long? unixMs = null)
    {
        var c = Parse(raw);
        var t = (unixMs ?? Clock.Now()) / 1000;
        var counter = t / c.Period;
        Span<byte> msg = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(msg, counter);
#pragma warning disable CA5350 // HMAC-SHA1 imposé par la RFC 6238 (TOTP) pour la compatibilité avec les sites
        var h = c.Algorithm switch { "SHA256" => HMACSHA256.HashData(c.Secret, msg), "SHA512" => HMACSHA512.HashData(c.Secret, msg), _ => HMACSHA1.HashData(c.Secret, msg) };
#pragma warning restore CA5350
        var o = h[^1] & 15;
        var bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        // long : 10^10 dépasse int.MaxValue (sinon code faux / négatif selon l'architecture).
        long mod = 1;
        for (var i = 0; i < c.Digits; i++) mod *= 10;
        return ((bin % mod).ToString().PadLeft(c.Digits, '0'), (int)(c.Period - t % c.Period));
    }
}

/* ======================= Générateur ======================= */
public sealed record GeneratorOptions(string Mode = "random", int Length = 20, bool Upper = true, bool Digits = true, bool Symbols = true, bool AvoidAmbiguous = false,
    int Words = 5, string Separator = "-", bool Capitalize = true, bool AddNumber = true, int PinLength = 6);

public static class Generator
{
    private const string Lower = "abcdefghijklmnopqrstuvwxyz", UpperSet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ", DigitSet = "0123456789", SymbolSet = "!@#$%^&*()-_=+[]{};:,.?/~";
    private const string Ambiguous = "Il1O0o|`'\"";

    public static string Generate(GeneratorOptions o) => o.Mode switch
    {
        "memorable" => Memorable(o.Words, o.Separator, o.Capitalize, o.AddNumber),
        "pin" => new string(Enumerable.Range(0, Math.Clamp(o.PinLength, 4, 12)).Select(_ => DigitSet[RandomNumberGenerator.GetInt32(10)]).ToArray()),
        _ => Random(o),
    };

    public static string Random(GeneratorOptions o)
    {
        var sets = new List<string> { Lower };
        if (o.Upper) sets.Add(UpperSet);
        if (o.Digits) sets.Add(DigitSet);
        if (o.Symbols) sets.Add(SymbolSet);
        if (o.AvoidAmbiguous) sets = sets.Select(s => new string(s.Where(c => !Ambiguous.Contains(c)).ToArray())).ToList();
        var pool = string.Concat(sets);
        var len = Math.Clamp(o.Length, 8, 128);
        var chars = sets.Select(s => s[RandomNumberGenerator.GetInt32(s.Length)]).ToList();
        while (chars.Count < len) chars.Add(pool[RandomNumberGenerator.GetInt32(pool.Length)]);
        for (var i = chars.Count - 1; i > 0; i--) { var j = RandomNumberGenerator.GetInt32(i + 1); (chars[i], chars[j]) = (chars[j], chars[i]); }
        return new string(chars.Take(len).ToArray());
    }

    public static string Memorable(int words, string sep, bool cap, bool number)
    {
        var list = Enumerable.Range(0, Math.Clamp(words, 3, 12)).Select(_ =>
        {
            var w = WordList.Words[RandomNumberGenerator.GetInt32(WordList.Words.Length)];
            return cap ? char.ToUpperInvariant(w[0]) + w[1..] : w;
        }).ToList();
        if (number) { var i = RandomNumberGenerator.GetInt32(list.Count); list[i] += RandomNumberGenerator.GetInt32(10); }
        return string.Join(sep, list);
    }
}

/* ======================= Robustesse ======================= */
public sealed record StrengthResult(int Score, int Bits, string Label);

public static partial class Strength
{
    // Résultats déjà calculés (0.1.5) : la Sentinelle réévalue tous les mots de passe après chaque modification ;
    // seuls les nouveaux sont recalculés. Vidé au verrouillage (ClearCache), et limité en taille.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, StrengthResult> Cache = new(StringComparer.Ordinal);

    /// <summary>Oublie les évaluations gardées en mémoire (au verrouillage).</summary>
    public static void ClearCache() => Cache.Clear();

    [System.Text.RegularExpressions.GeneratedRegex(@"(.)\1{2,}")]
    private static partial System.Text.RegularExpressions.Regex Repeated();
    [System.Text.RegularExpressions.GeneratedRegex("(0123|1234|2345|3456|4567|5678|6789|abcd|bcde|qwer|azer|asdf|wxcv)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Sequence();
    [System.Text.RegularExpressions.GeneratedRegex(@"^[a-zA-Z]+\d{1,4}[!.?]?$")]
    private static partial System.Text.RegularExpressions.Regex WordThenDigits();

    private static readonly string[] Common = ["password", "motdepasse", "azerty", "qwerty", "123456", "admin", "soleil", "bonjour", "loulou", "chouchou", "doudou", "marseille", "football", "iloveyou", "welcome", "dragon", "monkey", "letmein", "princesse", "nicolas", "jetaime", "coucou"];
    private static readonly string[] Labels = ["Très faible", "Faible", "Correct", "Fort", "Excellent"];
    private static readonly HashSet<string> Words = new(WordList.Words);

    public static StrengthResult Evaluate(string pw)
    {
        if (string.IsNullOrEmpty(pw)) return new StrengthResult(0, 0, "");
        if (Cache.TryGetValue(pw, out var known)) return known;
        var r = Compute(pw);
        if (Cache.Count > 20_000) Cache.Clear();
        Cache[pw] = r;
        return r;
    }

    private static StrengthResult Compute(string pw)
    {
        var pool = 0;
        if (pw.Any(char.IsAsciiLetterLower)) pool += 26;
        if (pw.Any(char.IsAsciiLetterUpper)) pool += 26;
        if (pw.Any(char.IsAsciiDigit)) pool += 10;
        if (pw.Any(c => !char.IsAsciiLetterOrDigit(c))) pool += 33;
        var bits = pw.Length * Math.Log2(Math.Max(pool, 2));
        var parts = pw.Split(['-', '_', '.', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3 && parts.All(p => Words.Contains(p.TrimEnd("0123456789".ToCharArray()).ToLowerInvariant())))
            bits = Math.Min(bits, parts.Length * Math.Log2(WordList.Words.Length) + (pw.Any(char.IsAsciiDigit) ? Math.Log2(parts.Length * 10) : 0) + (pw.Any(char.IsAsciiLetterUpper) ? 1 : 0));
        if (pw.All(char.IsAsciiDigit)) bits = pw.Length * Math.Log2(10);
        var low = pw.ToLowerInvariant();
        if (Common.Any(low.Contains)) bits *= 0.45;
        if (Repeated().IsMatch(pw)) bits -= 10;
        if (Sequence().IsMatch(pw)) bits -= 12;
        if (WordThenDigits().IsMatch(pw)) bits *= 0.7;
        var b = (int)Math.Max(0, Math.Round(bits));
        var score = b < 30 ? 0 : b < 45 ? 1 : b < 64 ? 2 : b < 85 ? 3 : 4;
        return new StrengthResult(score, b, Labels[score]);
    }

    /// <summary>Temps estimé pour casser le mot de passe hors ligne (10 milliards d'essais par seconde).</summary>
    public static string CrackTime(int bits)
    {
        var s = Math.Pow(2, bits) / 2 / 1e10;
        if (s < 1) return Strings.T("cassé instantanément");
        // Une phrase entière par unité : l'ordre des mots et le pluriel changent d'une langue à l'autre.
        (double d, string one, string many)[] u =
        [
            (3153600000, "≈ {0} siècle pour le casser", "≈ {0} siècles pour le casser"),
            (31536000, "≈ {0} an pour le casser", "≈ {0} ans pour le casser"),
            (2592000, "≈ {0} mois pour le casser", "≈ {0} mois pour le casser"),
            (86400, "≈ {0} jour pour le casser", "≈ {0} jours pour le casser"),
            (3600, "≈ {0} heure pour le casser", "≈ {0} heures pour le casser"),
            (60, "≈ {0} minute pour le casser", "≈ {0} minutes pour le casser"),
            (1, "≈ {0} seconde pour le casser", "≈ {0} secondes pour le casser"),
        ];
        if (s / u[0].d > 1e6) return Strings.T("des millions de siècles pour le casser");
        foreach (var (d, one, many) in u)
        {
            if (s < d) continue;
            var r = Math.Round(s / d);
            return Strings.T(r > 1 ? many : one, r.ToString("N0", Strings.Culture));
        }
        return "";
    }
}

/* ======================= Watchtower ======================= */
public sealed class WatchtowerReport
{
    public List<string> Weak { get; } = [];
    public List<string> Reused { get; } = [];
    public List<string> Old { get; } = [];
    public List<string> Breached { get; } = [];
    public List<string> TwoFactor { get; } = [];
    public List<string> Insecure { get; } = [];
    public List<string> Expiring { get; } = [];
    /// <summary>Sites qui acceptent les passkeys, pour des identifiants qui n'en ont pas encore (0.0.7).</summary>
    public List<string> PasskeyAvailable { get; } = [];
    /// <summary>Éléments en double (même site et même identifiant, ou même titre et même mot de passe), 0.1.0.</summary>
    public List<string> Duplicates { get; } = [];
    /// <summary>Mots de passe contenant le nom du site, du domaine ou l'identifiant.</summary>
    public List<string> Predictable { get; } = [];
    /// <summary>Mots de passe très proches d'un autre mot de passe du coffre (variantes à chiffres/symboles).</summary>
    public List<string> NearDuplicates { get; } = [];
    /// <summary>Alertes ignorées : (élément, type d'alerte).</summary>
    public List<(string Id, string Kind)> Ignored { get; } = [];
    /// <summary>Répartition de la robustesse : Fantastique, Très bon, Bon, Faible, Très faible.</summary>
    public int[] StrengthBuckets { get; } = new int[5];
    public int Total { get; set; }
    public int Score { get; set; }
    public static readonly string[] BucketLabels = ["Fantastique", "Très bon", "Bon", "Faible", "Très faible"];
    /// <summary>Appréciation du score affichée sur le cadran.</summary>
    public string Verdict => Score >= 90 ? "Fantastique" : Score >= 75 ? "Très bon" : Score >= 55 ? "Bon" : Score >= 35 ? "Moyen" : "Faible";
    public int Alerts => Weak.Union(Reused).Union(Breached).Union(Predictable).Union(NearDuplicates).Count();
    public IEnumerable<string> IssuesFor(string id)
    {
        if (Breached.Contains(id)) yield return "breached";
        if (Weak.Contains(id)) yield return "weak";
        if (Reused.Contains(id)) yield return "reused";
        if (Predictable.Contains(id)) yield return "predictable";
        if (NearDuplicates.Contains(id)) yield return "similar";
        if (TwoFactor.Contains(id)) yield return "twofa";
        if (Insecure.Contains(id)) yield return "insecure";
        if (Old.Contains(id)) yield return "old";
        if (Expiring.Contains(id)) yield return "expiring";
        if (Duplicates.Contains(id)) yield return "duplicate";
    }
}

/// <summary>Mot court pour la liste : le problème le plus grave, dans l'ordre de « Réparer ma sécurité » (Fuite, Réutilisé, Faible), sinon À corriger. La 2FA disponible n'est pas un problème de liste.</summary>
public static class ListIssues
{
    public static string? Word(IEnumerable<string> issues)
    {
        var real = issues.Where(x => x != "twofa").ToList();
        if (real.Count == 0) return null;
        return real.Contains("breached") ? "Fuite"
            : real.Contains("reused") ? "Réutilisé"
            : real.Contains("weak") ? "Faible"
            : real.Contains("predictable") ? "Prévisible"
            : real.Contains("similar") ? "Similaire"
            : "À corriger";
    }
}

/// <summary>Étape de la file « Réparer ma sécurité » (0.4.2) : un élément et la raison prioritaire (compromis › réutilisé › faible › prévisible › similaire).</summary>
public readonly record struct RepairStep(string Id, string Kind);

public static partial class Watchtower
{
    public static readonly string[] TwoFactorSites = ["google.com", "gmail.com", "github.com", "gitlab.com", "microsoft.com", "live.com", "outlook.com", "amazon.fr", "amazon.com", "facebook.com", "instagram.com", "apple.com", "icloud.com", "dropbox.com", "x.com", "twitter.com", "paypal.com", "discord.com", "linkedin.com", "steampowered.com", "epicgames.com", "twitch.tv", "ovh.com", "ovhcloud.com", "proton.me", "cloudflare.com", "wordpress.com", "reddit.com", "nintendo.com", "playstation.com", "xbox.com", "ubisoft.com", "ea.com", "battle.net", "slack.com", "notion.so", "figma.com", "shopify.com", "stripe.com", "brevo.com", "adobe.com", "zoom.us", "binance.com", "coinbase.com", "boursorama.com", "impots.gouv.fr", "ameli.fr"];

    private static readonly HashSet<string> StopTokens = new(["http", "https", "mail", "login", "signin", "auth", "account", "compte", "admin", "user", "example", "test", "localhost", "portal", "espace", "client", "clients", "secure"], StringComparer.Ordinal);

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+")]
    private static partial System.Text.RegularExpressions.Regex DigitsRun();

    /// <summary>
    /// File de réparation guidée (0.4.2) : compromis, puis réutilisés, puis faibles, puis prévisibles et similaires.
    /// Un élément n'apparaît qu'une fois (raison la plus grave). Les éléments illisibles, sans mot de passe ou en lecture seule sont exclus.
    /// </summary>
    public static List<RepairStep> RepairQueue(WatchtowerReport report, Func<string, VaultItem?> get, Func<string, bool> canEdit)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new List<RepairStep>();
        void Add(IEnumerable<string> ids, string kind)
        {
            foreach (var id in ids)
            {
                if (!seen.Add(id)) continue;
                if (get(id) is not { } it || !canEdit(it.VaultId) || it.Field("password").Length == 0) continue;
                queue.Add(new RepairStep(id, kind));
            }
        }
        Add(report.Breached, "breached");
        Add(report.Reused.GroupBy(id => get(id)?.Field("password") ?? "").SelectMany(g => g), "reused"); // les comptes qui partagent un mot de passe se suivent
        Add(report.Weak, "weak");
        Add(report.Predictable, "predictable");
        Add(report.NearDuplicates, "similar");
        return [.. queue.OrderBy(q => get(q.Id)?.Pending == null)]; // un changement commencé se termine d'abord
    }

    /// <summary>Autres éléments actifs qui ont le même mot de passe (« Même mot de passe que… »).</summary>
    public static List<VaultItem> SamePassword(IEnumerable<VaultItem> items, VaultItem it) =>
        it.Field("password") is { Length: > 0 } pw ? items.Where(x => x.IsActive && x.Id != it.Id && x.Field("password") == pw).ToList() : [];

    /// <summary>Autres éléments actifs dont le mot de passe est une variante très proche (ex. chiffres de fin différents).</summary>
    public static List<VaultItem> SimilarPasswords(IEnumerable<VaultItem> items, VaultItem it)
    {
        var pw = it.Field("password");
        if (PasswordStem(pw) is not { } stem) return [];
        return items.Where(x => x.IsActive && x.Id != it.Id && x.Field("password") is { Length: > 0 } other && other != pw && PasswordStem(other) == stem).ToList();
    }

    /// <summary>Tous les éléments qui ont une variante proche, en un seul passage (liste de l'extension, redemandée à chaque frappe).</summary>
    public static HashSet<string> SimilarIds(IEnumerable<VaultItem> items) =>
        items.Where(x => x.IsActive && x.Field("password").Length > 0).Select(x => (x.Id, Pw: x.Field("password"), Stem: PasswordStem(x.Field("password"))))
            .Where(x => x.Stem != null).GroupBy(x => x.Stem!, StringComparer.Ordinal)
            .Where(g => g.Select(x => x.Pw).Distinct(StringComparer.Ordinal).Skip(1).Any()).SelectMany(g => g.Select(x => x.Id)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Normalise un texte en minuscules ASCII sans accents.</summary>
    private static string Fold(string s)
    {
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var ch in norm)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    /// <summary>Jetons contextuels issus du titre, du site ou de l'identifiant (≥ 4 caractères, hors mots génériques).</summary>
    public static string? PredictableToken(VaultItem it, string pw)
    {
        if (pw.Length < 4) return null;
        var lowPw = Fold(pw);
        IEnumerable<string> SplitTokens(string raw) =>
            Fold(raw).Split(['.', '-', '_', '@', ' ', '/', ':', '+'], StringSplitOptions.RemoveEmptyEntries);

        var candidates = new List<string>();
        var host = HostOf(it.Field("url"));
        if (host.Length > 0)
        {
            var labels = host.Split('.');
            candidates.AddRange(labels.Length >= 2 ? labels[..^1] : labels);
            foreach (var l in labels.Length >= 2 ? labels[..^1] : labels) candidates.AddRange(l.Split('-'));
        }
        candidates.AddRange(SplitTokens(it.Title));
        var user = it.Field("username");
        if (user.Length > 0)
        {
            var local = user.Contains('@', StringComparison.Ordinal) ? user[..user.IndexOf('@')] : user;
            candidates.Add(Fold(local));
            candidates.AddRange(SplitTokens(local));
        }
        var email = it.Field("email");
        if (email.Length > 0)
        {
            var local = email.Contains('@', StringComparison.Ordinal) ? email[..email.IndexOf('@')] : email;
            candidates.Add(Fold(local));
            candidates.AddRange(SplitTokens(local));
        }
        foreach (var tok in candidates)
            if (tok.Length >= 4 && !StopTokens.Contains(tok) && !tok.All(char.IsAsciiDigit) && lowPw.Contains(tok, StringComparison.Ordinal))
                return tok;
        return null;
    }

    /// <summary>Racine normalisée d'un mot de passe (chiffres remplacés par '#') pour repérer les variantes proches en O(N).</summary>
    internal static string? PasswordStem(string pw)
    {
        if (pw.Length < 6) return null;
        var folded = Fold(pw);
        var templated = DigitsRun().Replace(folded, "#").TrimEnd('!', '?', '.', '@', '#', '*', '_', '-');
        var coreLen = templated.Count(char.IsLetter);
        return coreLen >= 5 ? templated : null;
    }

    /// <summary>L'élément figure-t-il encore parmi les alertes urgentes ?</summary>
    public static bool StillNeedsRepair(WatchtowerReport report, string id) =>
        report.Breached.Contains(id) || report.Reused.Contains(id) || report.Weak.Contains(id)
        || report.Predictable.Contains(id) || report.NearDuplicates.Contains(id);

    public static string HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        if (Hosts.TryGetValue(url, out var known)) return known;
        var u = url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;
        var host = Uri.TryCreate(u, UriKind.Absolute, out var x) ? (x.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? x.Host[4..] : x.Host).ToLowerInvariant() : "";
        if (Hosts.Count > 20_000) Hosts.Clear();
        Hosts[url] = host;
        return host;
    }

    // Hôtes déjà extraits (0.1.5) : la liste, la recherche et la Sentinelle demandent l'hôte des mêmes adresses en boucle.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Hosts = new(StringComparer.Ordinal);
    private static readonly HashSet<string> TwoFactorSet = new(TwoFactorSites, StringComparer.Ordinal);

    /// <summary>L'hôte ou l'un de ses domaines parents est-il un site connu pour proposer la double authentification ?</summary>
    private static bool KnownTwoFactor(string host)
    {
        for (var s = host; ; )
        {
            if (TwoFactorSet.Contains(s)) return true;
            var dot = s.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0) return false;
            s = s[(dot + 1)..];
        }
    }

    /// <summary>Indique si une adresse correspond à un service connu pour proposer la double authentification.</summary>
    public static bool SupportsTwoFactor(string? url)
    {
        var h = HostOf(url ?? "");
        if (h.Length == 0) return false;
        return Asukey.Core.Tools.ServiceCatalog.ForUrl(url!)?.TwoFactor == true || KnownTwoFactor(h);
    }

    /// <summary>Indique si une adresse correspond à un service connu pour proposer les clés d'accès (passkeys).</summary>
    public static bool SupportsPasskey(string? url)
    {
        var h = HostOf(url ?? "");
        if (h.Length == 0) return false;
        return Asukey.Core.Tools.ServiceCatalog.ForUrl(url!)?.Passkey == true || Asukey.Core.Tools.PasskeyDirectory.ForUrl(url!) != null;
    }

    private static int BucketOf(int bits) => bits >= 100 ? 0 : bits >= 80 ? 1 : bits >= 60 ? 2 : bits >= 40 ? 3 : 4;

    public static WatchtowerReport Analyse(IEnumerable<VaultItem> all, IReadOnlyDictionary<string, int>? breaches = null, BreachCache? savedBreaches = null)
    {
        var r = new WatchtowerReport();
        var items = all.Where(i => i.IsActive).ToList();
        var withPw = items.Where(i => i.Category is Categories.Login or Categories.Password or Categories.Wifi && i.Field("password").Length > 0).ToList();
        var counts = withPw.GroupBy(i => i.Field("password")).ToDictionary(g => g.Key, g => g.Count());
        var stemDistinct = withPw
            .Select(i => (Pw: i.Field("password"), Stem: PasswordStem(i.Field("password"))))
            .Where(x => x.Stem != null)
            .GroupBy(x => x.Stem!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Pw).Distinct(StringComparer.Ordinal).Count(), StringComparer.Ordinal);
        var savedSet = savedBreaches is { Hashes.Count: > 0 } ? new HashSet<string>(savedBreaches.Hashes, StringComparer.Ordinal) : null;
        var yearAgo = Clock.Now() - 365L * 86_400_000;
        // Alerte ajoutée sauf si l'utilisateur l'a ignorée pour cet élément.
        void Add(List<string> list, VaultItem it, string kind)
        {
            if (it.Ignore?.Contains(kind) == true) r.Ignored.Add((it.Id, kind));
            else list.Add(it.Id);
        }
        foreach (var it in withPw)
        {
            var pw = it.Field("password");
            var strength = Strength.Evaluate(pw);
            r.StrengthBuckets[BucketOf(strength.Bits)]++;
            if (strength.Score < 2) Add(r.Weak, it, "weak");
            if (counts[pw] > 1) Add(r.Reused, it, "reused");
            if (PredictableToken(it, pw) != null) Add(r.Predictable, it, "predictable");
            if (PasswordStem(pw) is { } stem && stemDistinct.GetValueOrDefault(stem) > 1) Add(r.NearDuplicates, it, "similar");
            if ((it.PwChanged ?? it.Created) < yearAgo && it.Category != Categories.Wifi) Add(r.Old, it, "old");
            var leakedNow = breaches != null && breaches.TryGetValue(pw, out var n) && n > 0;
            var leakedBefore = breaches == null && savedSet != null && savedSet.Contains(VaultSession.BreachHash(pw));
            if (leakedNow || leakedBefore) Add(r.Breached, it, "breached");
        }
        foreach (var it in items)
        {
            if (it.Category == Categories.Login)
            {
                var h = HostOf(it.Field("url"));
                var hasOtp = it.Field("totp").Length > 0 || it.Custom.Any(c => c.Type == "totp" && c.Value.Length > 0) || (it.Passkeys?.Count ?? 0) > 0;
                var known = Asukey.Core.Tools.ServiceCatalog.ForUrl(it.Field("url"));
                if (h.Length > 0 && !hasOtp && (known?.TwoFactor == true || KnownTwoFactor(h))) Add(r.TwoFactor, it, "twofa");
                // Catalogue intégré, ou liste publique des sites à passkeys téléchargée sur cet ordinateur (0.3.1).
                if ((it.Passkeys?.Count ?? 0) == 0 && h.Length > 0 && (known?.Passkey == true || Asukey.Core.Tools.PasskeyDirectory.ForUrl(it.Field("url")) != null))
                    Add(r.PasskeyAvailable, it, "passkey");
                if (it.Field("url").StartsWith("http://", StringComparison.OrdinalIgnoreCase)) Add(r.Insecure, it, "insecure");
            }
            if (ExpiryOf(it) is { } exp && (exp - DateTime.Now).TotalDays < 60) Add(r.Expiring, it, "expiring");
        }
        // Doublons : même coffre, même catégorie, et soit même site + même identifiant, soit même titre + même mot de passe.
        foreach (var g in items.Where(i => i.Category is Categories.Login or Categories.Password)
                     .GroupBy(i => (i.VaultId, Key: HostOf(i.Field("url")) is { Length: > 0 } host && i.Field("username").Length > 0
                         ? "u|" + host + "|" + i.Field("username").ToLowerInvariant()
                         : "t|" + i.Title.Trim().ToLowerInvariant() + "|" + i.Field("password")))
                     .Where(g => g.Count() > 1 && !g.Key.Key.EndsWith('|')))
            foreach (var it in g.OrderBy(i => i.Created).Skip(1)) Add(r.Duplicates, it, "duplicate");
        r.Total = withPw.Count;
        var pen = r.Weak.Count * 3 + r.Reused.Count * 2 + r.Breached.Count * 4 + r.Predictable.Count * 2 + r.NearDuplicates.Count * 1.5 + r.Old.Count * 0.7 + r.TwoFactor.Count * 0.8 + r.Insecure.Count + r.Expiring.Count * 0.5;
        r.Score = (int)Math.Clamp(Math.Round(100 - pen / Math.Max(1, withPw.Count * 5) * 100), 0, 100);
        return r;
    }

    /// <summary>Date d'expiration d'un élément : carte (MM/AA), document, clé d'API, pièce d'identité (AAAA-MM-JJ ou JJ/MM/AAAA).</summary>
    public static DateTime? ExpiryOf(VaultItem it)
    {
        if (it.Category == Categories.Card)
        {
            var m = System.Text.RegularExpressions.Regex.Match(it.Field("expiry"), @"^(\d{1,2})\s*/\s*(\d{2,4})$");
            if (!m.Success) return null;
            var y = int.Parse(m.Groups[2].Value); if (y < 100) y += 2000;
            var mo = int.Parse(m.Groups[1].Value);
            return mo is < 1 or > 12 || y > 9000 ? null : new DateTime(y, mo, 1).AddMonths(1).AddDays(-1);
        }
        var raw = it.Category == Categories.Identity ? it.Field("idExpires") : it.Field("expires");
        if (raw.Length == 0) raw = it.Custom.FirstOrDefault(c => c.Type == "date" || c.Label.StartsWith("Expir", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
        return ParseDate(raw);
    }

    public static DateTime? ParseDate(string raw)
    {
        raw = raw.Trim();
        string[] formats = ["yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "yyyy/MM/dd"];
        return DateTime.TryParseExact(raw, formats, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>Éléments qui expirent dans les <paramref name="days"/> prochains jours (ou déjà expirés depuis moins d'un an).</summary>
    public static List<(VaultItem Item, DateTime When)> Upcoming(IEnumerable<VaultItem> items, int days = 30) =>
        items.Where(i => i.IsActive).Select(i => (Item: i, When: ExpiryOf(i)))
            .Where(x => x.When is { } w && (w - DateTime.Today).TotalDays <= days && (DateTime.Today - w).TotalDays < 365)
            .Select(x => (x.Item, x.When!.Value)).OrderBy(x => x.Item2).ToList();
}

/// <summary>Have I Been Pwned, par k-anonymat : seuls les 5 premiers caractères du SHA-1 sont envoyés.</summary>
public sealed class Hibp(HttpClient http)
{
    public async Task<Dictionary<string, int>> CheckAsync(IEnumerable<string> passwords, CancellationToken ct = default)
    {
        var result = new Dictionary<string, int>();
#pragma warning disable CA5350 // SHA-1 imposé par l'API Pwned Passwords (k-anonymat)
        var byPrefix = passwords.Distinct().Select(p => (p, h: Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(p))))).GroupBy(x => x.h[..5]);
#pragma warning restore CA5350
        foreach (var g in byPrefix)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.pwnedpasswords.com/range/" + g.Key);
            req.Headers.Add("Add-Padding", "true");
            req.Headers.UserAgent.ParseAdd("asukey-password-manager");
            using var res = await http.SendAsync(req, ct);
            res.EnsureSuccessStatusCode();
            var counts = (await res.Content.ReadAsStringAsync(ct)).Split('\n')
                .Select(l => l.Trim().Split(':')).Where(a => a.Length == 2).ToDictionary(a => a[0], a => int.TryParse(a[1], out var n) ? n : 0);
            foreach (var (p, h) in g) result[p] = counts.GetValueOrDefault(h[5..]);
        }
        return result;
    }
}
