using Android.App.Assist;
using Android.Text;
using Android.Views;
using Android.Views.Autofill;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Droid.Autofill;

/// <summary>Nature d'un champ de formulaire reconnu.</summary>
enum FieldKind { Username, Password, NewPassword, Otp, Card, Identity }

/// <summary>Champ reconnu. Slot = emplacement d'une carte ou d'une identité (FormFill), ou l'e-mail / téléphone d'un identifiant.</summary>
sealed record FormField(AutofillId Id, FieldKind Kind, string Value, bool Focused, string? Slot = null, int MaxLength = 0);

/// <summary>Ce que le formulaire demande : un identifiant, une carte bancaire ou une identité (adresse, nom…).</summary>
enum FormKind { Login, Card, Identity }

/// <summary>
/// Formulaire de connexion lu dans la structure d'une app ou d'une page : champs reconnus, domaine web (navigateurs)
/// et nom du paquet de l'app. Les indices officiels (autofillHints, autocomplete) passent avant le type de saisie, puis
/// les mots-clés de l'identifiant et de l'indication du champ, en français et en anglais.
/// </summary>
sealed class ParsedForm
{
    public List<FormField> Fields { get; } = [];
    public string Package { get; set; } = "";
    public string? WebDomain { get; set; }
    public string WebScheme { get; set; } = "https";

    public bool IsEmpty => Fields.Count == 0;
    public IEnumerable<FormField> Of(FieldKind k) => Fields.Where(f => f.Kind == k);
    public AutofillId[] Ids => [.. Fields.Select(f => f.Id)];
    public bool HasPassword => Fields.Any(f => f.Kind is FieldKind.Password or FieldKind.NewPassword);
    public bool IsSignUp => Fields.Any(f => f.Kind == FieldKind.NewPassword) && !Fields.Any(f => f.Kind == FieldKind.Password);

    /// <summary>Carte ou identité seulement sans mot de passe : un formulaire de connexion reste un formulaire de connexion.</summary>
    public FormKind Kind => HasPassword ? FormKind.Login
        : Fields.Any(f => f.Kind == FieldKind.Card) ? FormKind.Card
        : Fields.Any(f => f.Kind == FieldKind.Identity) ? FormKind.Identity
        : FormKind.Login;

    /// <summary>Origine https de la page (navigateurs) ou null pour une app native.</summary>
    public string? Origin => WebDomain is { Length: > 0 } d ? $"{(WebScheme is "http" ? "http" : "https")}://{d}" : null;

    /// <summary>Clé pour « Jamais pour ce site » : domaine enregistrable de la page, sinon « app:paquet ».</summary>
    public string NeverKey => WebDomain is { Length: > 0 } d ? AutofillRules.SiteOf(new Uri("https://" + d).IdnHost.ToLowerInvariant()) : "app:" + Package;

    /// <summary>Nom lisible : le domaine, sinon le nom de l'app installée.</summary>
    public string DisplayName(Android.Content.Context c)
    {
        if (WebDomain is { Length: > 0 } d) return AutofillRules.Normalize(d);
        try
        {
            var pm = c.PackageManager!;
            return pm.GetApplicationLabel(pm.GetApplicationInfo(Package, 0)) ?? Package;
        }
        catch (Exception) { return Package; }
    }

    public string Username => Of(FieldKind.Username).Select(f => f.Value).FirstOrDefault(v => v.Length > 0) ?? "";
    public string Password => Of(FieldKind.NewPassword).Concat(Of(FieldKind.Password)).Select(f => f.Value).FirstOrDefault(v => v.Length > 0) ?? "";

    public static ParsedForm Parse(AssistStructure structure)
    {
        var form = new ParsedForm { Package = structure.ActivityComponent?.PackageName ?? "" };
        var texts = new List<(AssistStructure.ViewNode Node, (FieldKind Kind, string? Slot)? Kind)>();
        for (var i = 0; i < structure.WindowNodeCount; i++)
            if (structure.GetWindowNodeAt(i)?.RootViewNode is { } root) Walk(root, form, texts);

        foreach (var (node, kind) in texts)
            if (kind is { } k && node.AutofillId is { } id) form.Fields.Add(new FormField(id, k.Kind, Value(node), node.IsFocused, k.Slot, MaxLength(node)));

        // Formulaire d'adresse ou de paiement (sans mot de passe) : son e-mail et son téléphone sont ceux de l'identité.
        if (form.Kind is FormKind.Card or FormKind.Identity)
            for (var i = 0; i < form.Fields.Count; i++)
                if (form.Fields[i] is { Kind: FieldKind.Username, Slot: FormFill.Email or FormFill.Tel } f) form.Fields[i] = f with { Kind = FieldKind.Identity };

        // Pas de champ d'identifiant reconnu : le champ texte juste avant le premier mot de passe.
        if (form.HasPassword && !form.Of(FieldKind.Username).Any())
        {
            var first = texts.FindIndex(t => t.Kind?.Kind is FieldKind.Password or FieldKind.NewPassword);
            for (var i = first - 1; i >= 0; i--)
                if (texts[i].Kind == null && texts[i].Node.AutofillId is { } id)
                {
                    form.Fields.Insert(0, new FormField(id, FieldKind.Username, Value(texts[i].Node), texts[i].Node.IsFocused));
                    break;
                }
        }
        // Un seul champ « identifiant » sans mot de passe (connexion en deux étapes) : gardé tel quel.
        return form;
    }

    static int MaxLength(AssistStructure.ViewNode n) => OperatingSystem.IsAndroidVersionAtLeast(28) && n.MaxTextLength > 0 ? n.MaxTextLength : 0;

    static string Value(AssistStructure.ViewNode n) => n.AutofillValue is { IsText: true } v ? v.TextValue ?? "" : n.Text ?? "";

    static void Walk(AssistStructure.ViewNode node, ParsedForm form, List<(AssistStructure.ViewNode, (FieldKind, string?)?)> texts)
    {
        if (node.WebDomain is { Length: > 0 } d && form.WebDomain == null)
        {
            form.WebDomain = d;
            if (OperatingSystem.IsAndroidVersionAtLeast(28) && node.WebScheme is { Length: > 0 } s) form.WebScheme = s;
        }
        if (node.Visibility == ViewStates.Visible && node.AutofillType == AutofillType.Text && node.AutofillId != null
            && node.ImportantForAutofill is not (ImportantForAutofill.No or ImportantForAutofill.NoExcludeDescendants))
            texts.Add((node, Classify(node)));
        for (var i = 0; i < node.ChildCount; i++) if (node.GetChildAt(i) is { } child) Walk(child, form, texts);
    }

    static readonly string[] PasswordWords = ["password", "passwd", "pass", "pwd", "motdepasse", "mot_de_passe", "mdp", "passwort", "contrasena", "senha", "pin"];
    static readonly string[] UserWords = ["username", "user", "login", "email", "mail", "identifiant", "identifier", "courriel", "account", "compte", "utilisateur", "phone", "telephone", "nom_utilisateur"];
    static readonly string[] OtpWords = ["otp", "totp", "2fa", "mfa", "onetimecode", "one-time-code", "verification", "verificationcode", "authcode", "codesecurite", "code"];
    static readonly string[] SearchWords = ["search", "recherche", "query", "q", "find", "filter"];

    /// <summary>Indices Android (View.AUTOFILL_HINT_*, androidx HintConstants) des cartes et des identités.</summary>
    static readonly Dictionary<string, string> HintSlots = new(StringComparer.Ordinal)
    {
        ["creditcardnumber"] = FormFill.CardNumber, ["creditcardsecuritycode"] = FormFill.CardCsc,
        ["creditcardexpirationdate"] = FormFill.CardExp, ["creditcardexpirationmonth"] = FormFill.CardExpMonth,
        ["creditcardexpirationyear"] = FormFill.CardExpYear,
        ["name"] = FormFill.Name, ["personname"] = FormFill.Name, ["persongivenname"] = FormFill.GivenName, ["personfamilyname"] = FormFill.FamilyName,
        ["postalcode"] = FormFill.PostalCode, ["addresslocality"] = FormFill.City, ["addresscountry"] = FormFill.Country,
        ["streetaddress"] = FormFill.Line1, ["postaladdress"] = FormFill.Line1, ["extendedaddress"] = FormFill.Line2, ["birthdatefull"] = FormFill.Birthday,
    };

    static (FieldKind, string?)? Slotted(string? slot) => slot == null ? null
        : FormFill.IsCard(slot) ? (FieldKind.Card, slot)
        : slot is FormFill.Email or FormFill.Tel ? (FieldKind.Username, slot)
        : (FieldKind.Identity, slot);

    static (FieldKind, string?)? Classify(AssistStructure.ViewNode n)
    {
        // 1. Indices déclarés par l'app.
        foreach (var raw in n.GetAutofillHints() ?? [])
        {
            var h = raw.ToLowerInvariant();
            if (h.Contains("newpassword", StringComparison.Ordinal) || h == "new-password") return (FieldKind.NewPassword, null);
            if (h.Contains("password", StringComparison.Ordinal)) return (FieldKind.Password, null);
            if (h.Contains("otp", StringComparison.Ordinal) || h == "one-time-code") return (FieldKind.Otp, null);
            if (h is "emailaddress" or "email") return (FieldKind.Username, FormFill.Email);
            if (h is "phone" or "phonenumber") return (FieldKind.Username, FormFill.Tel);
            if (h is "username" or "newusername") return (FieldKind.Username, null);
            if ((HintSlots.GetValueOrDefault(h) ?? FormFill.SlotOfAutocomplete(h)) is { } hs) return Slotted(hs);
        }
        // 2. Attributs HTML (pages dans un navigateur ou une WebView).
        string type = "", auto = "", names = "";
        if (n.HtmlInfo is { } html)
        {
            if (!string.Equals(html.Tag, "input", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (var p in html.Attributes ?? [])
            {
                var key = p.First?.ToString()?.ToLowerInvariant() ?? ""; var val = p.Second?.ToString()?.ToLowerInvariant() ?? "";
                if (key == "type") type = val;
                else if (key == "autocomplete") auto = val;
                else if (key is "name" or "id" or "placeholder" or "aria-label") names += " " + val;
            }
            if (type is "hidden" or "submit" or "button" or "checkbox" or "radio" or "search") return null;
            if (auto.Contains("new-password", StringComparison.Ordinal)) return (FieldKind.NewPassword, null);
            if (auto.Contains("current-password", StringComparison.Ordinal)) return (FieldKind.Password, null);
            if (auto.Contains("one-time-code", StringComparison.Ordinal)) return (FieldKind.Otp, null);
            if (auto.Contains("username", StringComparison.Ordinal)) return (FieldKind.Username, null);
            if (FormFill.SlotOfAutocomplete(auto) is { } slot) return Slotted(slot);
            if (type == "password") return (Has(names, ["new", "nouveau", "confirm", "register", "signup"]) ? FieldKind.NewPassword : FieldKind.Password, null);
            if (type is "email") return (FieldKind.Username, FormFill.Email);
            if (type is "tel") return (FieldKind.Username, FormFill.Tel);
        }
        // 3. Type de saisie.
        var input = n.InputType;
        var cls = input & InputTypes.MaskClass;
        var variation = input & InputTypes.MaskVariation;
        if (cls == InputTypes.ClassText && (variation == InputTypes.TextVariationPassword || variation == InputTypes.TextVariationWebPassword || variation == InputTypes.TextVariationVisiblePassword))
            return (FieldKind.Password, null);
        if (cls == InputTypes.ClassNumber && variation == InputTypes.NumberVariationPassword) return (FieldKind.Password, null);
        if (cls == InputTypes.ClassText && (variation == InputTypes.TextVariationEmailAddress || variation == InputTypes.TextVariationWebEmailAddress))
            return (FieldKind.Username, FormFill.Email);
        // 4. Mots-clés de l'identifiant du champ et de son indication.
        var label = $"{names} {n.IdEntry} {n.Hint} {n.ContentDescription}";
        var words = Fold(label);
        if (words.Trim().Length == 0) return null;
        if (Has(words, SearchWords) && !Has(words, UserWords)) return null;
        if (Has(words, PasswordWords)) return (FieldKind.Password, null);
        // Carte et adresse avant le code à usage unique : « cryptogramme », « code postal » ne sont pas des codes 2FA.
        var guess = FormFill.SlotOfWords(label);
        if (guess != null && (FormFill.IsCard(guess) || guess is not (FormFill.Name or FormFill.Email or FormFill.Tel) && !Has(words, UserWords))) return Slotted(guess);
        if (Has(words, OtpWords) && (cls == InputTypes.ClassNumber || Has(words, ["otp", "2fa", "totp", "mfa", "authenticator", "authentification"]))) return (FieldKind.Otp, null);
        if (Has(words, UserWords)) return (FieldKind.Username, guess is FormFill.Email or FormFill.Tel ? guess : null);
        return Slotted(guess);
    }

    static string Fold(string s) => UI.Search.Fold(s).Replace(" ", "_", StringComparison.Ordinal);

    static bool Has(string text, string[] words)
    {
        foreach (var w in words)
        {
            var i = text.IndexOf(w, StringComparison.Ordinal);
            while (i >= 0)
            {
                // Mot entier, ou collé à « _ », « - », un chiffre… mais pas au milieu d'un mot (« compass », « bypass »).
                var before = i == 0 || !char.IsLetter(text[i - 1]);
                var after = i + w.Length >= text.Length || !char.IsLetter(text[i + w.Length]);
                if ((before && after) || (w.Length >= 5 && (before || after))) return true;
                i = text.IndexOf(w, i + 1, StringComparison.Ordinal);
            }
        }
        return false;
    }
}

/// <summary>Identifiants du coffre qui correspondent à une page ou à une app.</summary>
static class AutofillMatch
{
    public static bool Usable(VaultItem it) => it.Category == Categories.Login && it.IsActive;

    public static List<VaultItem> Find(ParsedForm form)
    {
        if (App.Session is not { } s) return [];
        var items = s.Items.Where(Usable);
        IEnumerable<VaultItem> found;
        if (form.Origin is { } origin) found = items.Where(i => BridgeServer.Matches(i, origin));
        else
        {
            // App native : uniquement l'association apprise (choix explicite « Rechercher dans asukey »).
            // Plus d'heuristique sur le nom du paquet (com.paypal… ↔ paypal.com) : trop facile à imiter.
            var learnt = App.Prefs.AppSites.TryGetValue(form.Package, out var host) ? host : null;
            string? learntItem = null;
            if (learnt != null && learnt.StartsWith("item:", StringComparison.Ordinal)) { learntItem = learnt[5..]; learnt = null; }
            found = items.Where(i =>
            {
                if (i.Id == learntItem) return true;
                if (learnt == null) return false;
                return AutofillRules.Urls(i).Any(u =>
                {
                    var h = Watchtower.HostOf(u.Url);
                    return h.Length > 0 && u.Mode != AutofillRules.Never && AutofillRules.HostMatches(h, learnt, null);
                });
            });
        }
        return [.. found.OrderByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(20)];
    }

    /// <summary>Alerte de site trompeur : seulement pour une page web sans identifiant correspondant.</summary>
    public static LookalikeHit? Lookalike(ParsedForm form)
    {
        if (App.Session is not { } s || form.WebDomain is not { Length: > 0 } d) return null;
        if (App.Prefs.TrustedLookalikes.Contains(AutofillRules.SiteOf(d))) return null;
        var saved = s.Items.Where(Usable).SelectMany(it => AutofillRules.Urls(it).Select(u => (Watchtower.HostOf(u.Url), it.Title)));
        return Core.Bridge.Lookalike.Check(d, saved);
    }

    /// <summary>Retient l'identifiant choisi pour une app native (son site, sinon l'élément lui-même).</summary>
    public static void Learn(ParsedForm form, VaultItem it)
    {
        if (form.Origin != null || form.Package.Length == 0) return;
        var host = AutofillRules.Urls(it).Select(u => Watchtower.HostOf(u.Url)).FirstOrDefault(h => h.Length > 0);
        App.Prefs.AppSites[form.Package] = host ?? "item:" + it.Id;
        App.SavePrefs();
    }

    public static string UserOf(VaultItem it) => it.Field("username").Length > 0 ? it.Field("username") : it.Field("email");
}
