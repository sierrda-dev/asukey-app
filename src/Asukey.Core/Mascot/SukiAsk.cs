using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Mascot;

/// <summary>Ce qu'une phrase demande.</summary>
public enum SukiIntent
{
    /// <summary>Rien de reconnu.</summary>
    Nothing,
    /// <summary>Code 2FA, mot de passe, ou fiche sans mot de passe d'un élément.</summary>
    Code, Password, Item,
    /// <summary>Un code est demandé pour un élément qui n'en a pas.</summary>
    NoCode,
    /// <summary>Plusieurs éléments correspondent : à la personne de choisir.</summary>
    Several,
    Create, Expiring, Generate, Lock,
    /// <summary>Changer un mot de passe : celui de cet élément, ou ceux de la Sentinelle.</summary>
    Change,
}

/// <summary>
/// « Demande à Suki » (1.0.1) : ce que veut dire une phrase courte, par mots-clés et sur cet ordinateur. Suki propose, la
/// personne confirme : comprendre une phrase ne copie, n'ouvre et ne change rien. Mêmes règles que sur Mac (SukiAsk.swift),
/// avec les mots anglais ou espagnols en plus quand asukey est dans cette langue.
/// </summary>
public sealed record SukiAsk(SukiIntent Intent, IReadOnlyList<string> Ids, string? Category = null)
{
    private static readonly SukiAsk Nothing = Of(SukiIntent.Nothing);

    private static readonly HashSet<string> CodeWords = ["code", "codes", "2fa", "otp", "totp"];
    private static readonly HashSet<string> NewWords = ["nouveau", "nouvel", "nouvelle", "cree", "creer", "ajoute", "ajouter", "enregistre", "enregistrer"];
    private static readonly HashSet<string> StrongWords = ["solide", "robuste", "aleatoire"];
    private static readonly HashSet<string> ChangeWords =
        ["change", "changer", "remplace", "remplacer", "repare", "reparer", "renouvelle", "renouveler", "faible", "faibles", "fuite", "fuites"];

    private static readonly HashSet<string> NewEnglish = ["new", "create", "add", "save"];
    private static readonly HashSet<string> StrongEnglish = ["strong", "random"];
    private static readonly HashSet<string> ChangeEnglish = ["replace", "repair", "fix", "renew", "update", "weak", "leak", "leaked"];

    // Sans accents : ItemSearch.Fold les a déjà retirés (« contraseña » devient « contrasena »).
    private static readonly HashSet<string> NewSpanish = ["nuevo", "nueva", "crea", "crear", "anade", "anadir", "agrega", "agregar", "guarda", "guardar"];
    private static readonly HashSet<string> StrongSpanish = ["segura", "seguro", "fuerte", "aleatoria", "aleatorio"];
    private static readonly HashSet<string> ChangeSpanish =
        ["cambia", "cambiar", "sustituye", "sustituir", "reemplaza", "reemplazar", "corrige", "corregir", "renueva", "renovar", "debil", "debiles", "filtrada", "filtradas"];

    /// <summary>Mots qui ne désignent pas un élément.</summary>
    private static readonly HashSet<string> Filler =
    [
        "le", "la", "les", "un", "une", "des", "du", "de", "mon", "ma", "mes", "ton", "ta", "tes", "pour", "sur", "chez", "avec", "et", "au", "aux", "en",
        "dans", "est", "ce", "cette", "ces", "que", "qu", "quoi", "qui", "quel", "quelle", "quels", "quelles", "je", "tu", "me", "moi", "il", "te", "plait",
        "stp", "suki", "donne", "montre", "affiche", "trouve", "cherche", "ouvre", "ouvrir", "veux", "voudrais", "besoin", "ai", "faut", "copie", "copier",
        "mot", "mots", "passe", "passes", "mdp", "password", "compte", "identifiant", "connexion", "connecter", "genere", "generer",
        .. CodeWords, .. NewWords, .. StrongWords, .. ChangeWords,
    ];

    private static readonly HashSet<string> FillerEnglish =
    [
        "the", "my", "an", "for", "of", "on", "with", "and", "to", "in", "is", "it", "this", "that", "what", "whats", "which", "please", "show", "give",
        "find", "open", "copy", "need", "want", "get", "passwords", "account", "login", "generate", .. NewEnglish, .. StrongEnglish, .. ChangeEnglish,
    ];

    private static readonly HashSet<string> FillerSpanish =
    [
        "el", "los", "las", "una", "uno", "unos", "unas", "del", "mi", "mis", "tu", "tus", "para", "por", "en", "con", "al", "que", "cual", "cuales", "es", "esta",
        "este", "esto", "dame", "muestra", "mostrar", "busca", "buscar", "abre", "abrir", "copia", "copiar", "quiero", "necesito", "favor", "pronto",
        "contrasena", "contrasenas", "clave", "codigo", "codigos", "cuenta", "usuario", "credencial", "genera", "generar",
        .. NewSpanish, .. StrongSpanish, .. ChangeSpanish,
    ];

    public static SukiAsk Understand(string query, IEnumerable<VaultItem> items, string language = "fr")
    {
        var words = Tokens(query); var set = new HashSet<string>(words, StringComparer.Ordinal);
        bool en = language == "en", es = language == "es";
        bool Starts(params ReadOnlySpan<string> stems)
        {
            foreach (var w in words) foreach (var s in stems) if (w.StartsWith(s, StringComparison.Ordinal)) return true;
            return false;
        }

        var active = items.Where(i => i.IsActive).ToList();
        var password = Has(set, "mdp", "password") || (Has(set, "mot", "mots") && Has(set, "passe", "passes")) || (en && set.Contains("passwords")) || (es && Has(set, "contrasena", "contrasenas", "clave"));
        var isNew = set.Overlaps(NewWords) || (en && set.Overlaps(NewEnglish)) || (es && set.Overlaps(NewSpanish));
        var generate = Starts("gener");
        var names = words.Where(w => w.Length > 1 && !Filler.Contains(w) && !(en && FillerEnglish.Contains(w)) && !(es && FillerSpanish.Contains(w))).ToList();
        var found = names.Count == 0 ? [] : Matches(names, active);

        if (Starts("verrouill") || (en && set.Contains("lock")) || (es && Starts("bloque"))) return Of(SukiIntent.Lock);
        if (Starts("expir", "perim", "echeance") || (es && Starts("caduc", "venc"))) return Of(SukiIntent.Expiring);
        if (isNew && !password) return New(CategoryOf(set, language) ?? Categories.Login);
        if (WantsChange(set, language))
        {
            if (names.Count == 0) return Of(SukiIntent.Change);
            var logins = found.Where(i => i.Field("password").Length > 0).ToList();
            return logins.Count switch { 0 => Nothing, 1 => Of(SukiIntent.Change, logins[0].Id), _ => Several(logins) };
        }
        if (generate && isNew && password) return Of(SukiIntent.Generate);
        // « nouveau mot de passe pour X » : une fiche à créer pour X.
        if (isNew && password && names.Count > 0) return New(CategoryOf(set, language) == Categories.Wifi ? Categories.Wifi : Categories.Login);
        var strong = set.Overlaps(StrongWords) || (en && set.Overlaps(StrongEnglish)) || (es && set.Overlaps(StrongSpanish));
        if (found.Count == 0 && (generate || strong || (password && isNew && names.Count == 0))) return Of(SukiIntent.Generate);

        var code = WantsCode(set, language);
        if (code && names.Count == 0)
        {
            var all = active.Where(i => TotpOf(i).Length > 0).ToList();
            return all.Count switch { 0 => Nothing, 1 => Of(SukiIntent.Code, all[0].Id), _ => Several(all) };
        }
        if (found.Count == 0) return Nothing;
        // Un code demandé : une seule de ces fiches en donne un, c'est elle (pas la note « Codes de secours »).
        if (code && found.Count > 1 && found.Where(i => TotpOf(i).Length > 0).Take(2).ToList() is [var coded]) return Of(SukiIntent.Code, coded.Id);
        return found.Count > 1 ? Several(found) : Answer(found[0], code);
    }

    /// <summary>Élément choisi parmi plusieurs : la demande de départ (code, changement…) est gardée.</summary>
    public static SukiAsk Choose(VaultItem item, string query, string language = "fr")
    {
        var set = new HashSet<string>(Tokens(query), StringComparer.Ordinal);
        if (WantsChange(set, language) && item.Field("password").Length > 0) return Of(SukiIntent.Change, item.Id);
        return Answer(item, WantsCode(set, language));
    }

    /// <summary>Clé 2FA de l'élément : son champ, sinon un champ personnalisé de ce type.</summary>
    public static string TotpOf(VaultItem item) =>
        item.Field("totp") is { Length: > 0 } own ? own : item.Custom.FirstOrDefault(c => c.Type == "totp" && c.Value.Length > 0)?.Value ?? "";

    private static SukiAsk Of(SukiIntent intent, params string[] ids) => new(intent, ids);
    private static SukiAsk Several(IEnumerable<VaultItem> items) => new(SukiIntent.Several, items.Select(i => i.Id).ToArray());
    private static SukiAsk New(string category) => new(SukiIntent.Create, [], category);

    private static SukiAsk Answer(VaultItem item, bool code)
    {
        if (code && TotpOf(item).Length > 0) return Of(SukiIntent.Code, item.Id);
        if (code && item.Category == Categories.Login) return Of(SukiIntent.NoCode, item.Id);
        return Of(item.Field("password").Length == 0 ? SukiIntent.Item : SukiIntent.Password, item.Id);
    }

    private static bool WantsCode(HashSet<string> set, string language) => set.Overlaps(CodeWords) || (language == "es" && Has(set, "codigo", "codigos"));
    private static bool WantsChange(HashSet<string> set, string language) => set.Overlaps(ChangeWords) || (language == "en" && set.Overlaps(ChangeEnglish)) || (language == "es" && set.Overlaps(ChangeSpanish));

    private static bool Has(HashSet<string> set, params ReadOnlySpan<string> list)
    {
        foreach (var w in list) if (set.Contains(w)) return true;
        return false;
    }

    private static List<string> Tokens(string? text)
    {
        var fold = ItemSearch.Fold(text);
        var list = new List<string>();
        var start = -1;
        for (var i = 0; i <= fold.Length; i++)
        {
            var part = i < fold.Length && char.IsLetterOrDigit(fold[i]);
            if (part && start < 0) start = i;
            else if (!part && start >= 0) { list.Add(fold[start..i]); start = -1; }
        }
        return list;
    }

    /// <summary>Éléments dont le titre ou le site porte tous ces mots ; à défaut, ceux que la recherche trouverait.</summary>
    private static List<VaultItem> Matches(List<string> names, List<VaultItem> active)
    {
        var exact = active.Where(i => Tokens(i.Title) is var t && t.Count == names.Count && names.All(t.Contains)).ToList();
        if (exact.Count > 0) return exact;
        var close = active.Where(i =>
        {
            var known = Tokens(i.Title);
            known.AddRange(Tokens(Watchtower.HostOf(i.Field("url"))).SkipLast(1)); // sans « .com »
            return names.All(n => known.Any(k => k.StartsWith(n, StringComparison.Ordinal)));
        }).ToList();
        if (close.Count > 0) return close;
        var terms = names.ToArray();
        return active.Where(i => ItemSearch.Contains(ItemSearch.Fold(ItemSearch.RawText(i)), terms)).ToList();
    }

    private static string? CategoryOf(HashSet<string> set, string language)
    {
        if (Has(set, "identite", "passeport", "permis") || (language == "en" && Has(set, "identity", "passport", "licence", "license")) || (language == "es" && Has(set, "identidad", "pasaporte", "dni", "carnet"))) return Categories.Identity;
        if (Has(set, "carte", "cb") || (language == "en" && Has(set, "card")) || (language == "es" && Has(set, "tarjeta"))) return Categories.Card;
        if (Has(set, "note") || (language == "es" && Has(set, "nota"))) return Categories.Note;
        if (Has(set, "wifi") || (Has(set, "wi") && Has(set, "fi"))) return Categories.Wifi;
        if (Has(set, "banque", "bancaire", "iban", "rib") || (language == "en" && Has(set, "bank")) || (language == "es" && Has(set, "banco", "bancaria"))) return Categories.Bank;
        if (Has(set, "ssh")) return Categories.SshKey;
        if (Has(set, "api")) return Categories.ApiKey;
        return Has(set, "document") || (language == "es" && Has(set, "documento")) ? Categories.Document : null;
    }
}
