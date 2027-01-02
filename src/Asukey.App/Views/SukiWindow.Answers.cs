using Asukey.App.Services;
using Asukey.Core.Mascot;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// « Demande à Suki » : le champ, une petite phrase et des propositions. ↑ ↓ choisissent, Entrée ou un clic agit. Rien ne se
/// copie et rien ne s'ouvre avant.
/// </summary>
internal sealed partial class SukiWindow
{
    /// <summary>Une proposition. <paramref name="Code"/> : clé 2FA, le titre est alors le code du moment.</summary>
    private sealed record Row(string Id, VaultItem? Icon, string Glyph, string Title, string Detail, string Action, Action Run, VaultItem? Item = null, string? Code = null, bool Mono = false);

    private const double RowHeight = 56;
    private static readonly ItemSearch Index = new(Ui.CategoryLabel); // recherche commune à toutes les apps (0.4.2)

    private List<Row> _rows = [];
    private readonly List<(Button Button, TextBlock Title, TextBlock Detail, TextBlock Action)> _lines = [];
    // Refaits à chaque ouverture : garder un panneau d'une page à l'autre plante dans WinUI (0x800F1000).
    private StackPanel _list = new();
    private ScrollViewer _scroll = new();
    private TextBlock _lead = new(), _keys = new();
    private int _pick;
    private Native.Point _mouse;

    private Row? Picked => _pick >= 0 && _pick < _rows.Count ? _rows[_pick] : null;

    private StackPanel BuildAsk()
    {
        var head = Columns(2, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        head.Height = 60;
        FrameworkElement lead = HasFace ? new Border { Width = _stage.Room - 12 } : Ui.Icon("\uE721", 18, Theme.PillInk);
        lead.VerticalAlignment = VerticalAlignment.Center;
        if (!HasFace) lead.Margin = new Thickness(16, 0, 12, 0);
        head.Children.Add(lead);
        _box = new TextBox
        {
            FontSize = 19, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(2, 6, 2, 7),
            PlaceholderText = HasFace ? T("Demande à Suki…") : T("Demande quelque chose…"), IsSpellCheckEnabled = false, IsTextPredictionEnabled = false,
        };
        foreach (var part in new[] { "Background", "BorderBrush" })
            foreach (var state in new[] { "", "PointerOver", "Focused" }) _box.Resources["TextControl" + part + state] = Theme.Transparent;
        foreach (var state in new[] { "", "PointerOver", "Focused" }) _box.Resources["TextControlForeground" + state] = Theme.PillInk;
        _box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        AutomationProperties.SetName(_box, HasFace ? T("Demander à Suki") : T("Recherche rapide"));
        var box = _box;
        _box.TextChanged += (_, _) => { if (ReferenceEquals(box, _box)) { _notice = null; Refresh(keepPick: false); } };
        Put(head, _box, 1);
        var close = new Button { Content = Ui.Icon("\uE711", 12), Width = 44, Height = 44, Padding = new Thickness(0), CornerRadius = Theme.Pill(44), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        Ui.Paint(close, Theme.Transparent, Theme.PillHover, Theme.PillInk);
        AutomationProperties.SetName(close, T("Fermer"));
        close.Click += (_, _) => Dismiss();
        Put(head, close, 2);

        _lead = Line("", 13, quiet: true); _lead.Margin = new Thickness(18, 0, 18, 4);
        _keys = Line("", 12, quiet: true); _keys.Margin = new Thickness(18, 8, 18, 4);
        _list = new StackPanel();
        _scroll = new ScrollViewer { MaxHeight = 6 * RowHeight, Margin = new Thickness(0, 2, 0, 0), Content = _list };
        Native.GetCursorPos(out _mouse); // une ligne qui arrive sous une souris immobile n'est pas choisie
        Refresh(keepPick: false);
        return new StackPanel { Padding = new Thickness(8, 2, 8, 10), Children = { head, _lead, _scroll, _keys } };
    }

    private void Refresh(bool keepPick)
    {
        if (_page != Page.Ask || _host.Session is not { } s) return;
        var picked = keepPick ? Picked?.Id : null;
        var (lead, rows) = Answer(s);
        _rows = rows;
        _pick = picked != null && rows.FindIndex(r => r.Id == picked) is >= 0 and var same ? same : 0;
        _lead.Text = _notice ?? lead;
        _list.Children.Clear(); _lines.Clear();
        for (var i = 0; i < rows.Count; i++) _list.Children.Add(BuildRow(rows[i], i));
        UpdateCodes();
        Highlight();
        if (!keepPick) _scroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    private Button BuildRow(Row row, int index)
    {
        var g = Columns(12, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        FrameworkElement icon = row.Icon is { } it ? ShellView.ItemIcon(it, 36)
            : new Border { Width = 36, Height = 36, CornerRadius = Theme.Tile(36), Background = Theme.PillHover, Child = Ui.Icon(row.Glyph, 16, Theme.PillInk) };
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        TextBlock One(string text, double size, bool strong, bool quiet)
        {
            var t = Line(text, size, strong, quiet);
            t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis;
            return t;
        }
        var title = One(row.Title, 15, true, false); var detail = One(row.Detail, 13, false, true); var action = One(row.Action, 13, false, false);
        if (row.Mono) title.FontFamily = Theme.Mono;
        if (row.Code != null) Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(title, FontNumeralAlignment.Tabular);
        var text = row.Detail.Length > 0 ? Ui.V(0, title, detail) : Ui.V(0, title);
        text.VerticalAlignment = VerticalAlignment.Center;
        Put(g, text, 1);
        action.FontWeight = FontWeights.Medium; action.VerticalAlignment = VerticalAlignment.Center;
        Put(g, action, 2);
        var b = new Button
        {
            Content = g, Height = RowHeight, Padding = new Thickness(10, 0, 18, 0), CornerRadius = Theme.Pill(RowHeight), BorderThickness = new Thickness(0), IsTabStop = false,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(b, Spoken(row));
        b.Click += (_, _) => { if (index < _rows.Count && ReferenceEquals(_rows[index], row)) { _pick = index; row.Run(); } };
        b.PointerMoved += (_, _) =>
        {
            if (!Native.GetCursorPos(out var now) || (now.X == _mouse.X && now.Y == _mouse.Y)) return;
            _mouse = now;
            if (_pick != index) { _pick = index; Highlight(scroll: false); }
        };
        _lines.Add((b, title, detail, action));
        return b;
    }

    private static string Spoken(Row row) => string.Join(", ", new[] { row.Title, row.Detail, row.Action }.Where(t => t.Length > 0));

    private void Highlight(bool scroll = true)
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            var on = i == _pick;
            Ui.Paint(_lines[i].Button, on ? Theme.PillOn : Theme.Transparent, on ? Theme.PillOn : Theme.PillHover, Theme.PillInk);
            _lines[i].Action.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        if (scroll && _pick < _lines.Count) _lines[_pick].Button.StartBringIntoView();
        // Les autres gestes, seulement pour un élément.
        var keys = new List<string>();
        if (Picked?.Item is { } it)
        {
            if (it.Field("username").Length + it.Field("email").Length > 0) keys.Add(T("Maj+Entrée : identifiant"));
            if (SukiAsk.TotpOf(it).Length > 0) keys.Add(T("Ctrl+Entrée : code"));
            if (_previous != 0) keys.Add(T("Ctrl+Maj+Entrée : remplir"));
            keys.Add(T("Ctrl+O : fiche"));
        }
        _keys.Text = string.Join("  ·  ", keys);
        _keys.Visibility = keys.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Move(int by)
    {
        if (_rows.Count == 0) return;
        _notice = null;
        Native.GetCursorPos(out _mouse);
        _pick = (Math.Min(_pick, _rows.Count - 1) + by + _rows.Count) % _rows.Count;
        Highlight();
        Say(Spoken(_rows[_pick]));
    }

    /// <summary>Codes 2FA affichés : celui du moment, et le temps qu'il lui reste.</summary>
    private void UpdateCodes()
    {
        for (var i = 0; i < _rows.Count && i < _lines.Count; i++)
        {
            if (_rows[i] is not { Code: { } key, Item: { } it }) continue;
            string title, detail;
            try
            {
                var (code, left) = Totp.Generate(key);
                title = code.Length == 6 ? code[..3] + " " + code[3..] : code;
                detail = Plural(left, "{0}, encore {1} seconde", "{0}, encore {1} secondes", TitleOf(it), left);
            }
            catch (FormatException) { title = TitleOf(it); detail = T("Clé 2FA invalide"); }
            _lines[i].Title.Text = title; _lines[i].Detail.Text = detail;
            AutomationProperties.SetName(_lines[i].Button, $"{title}, {detail}, {_rows[i].Action}");
        }
    }

    /* ================= Réponses ================= */

    private (string Lead, List<Row> Rows) Answer(VaultSession s)
    {
        var text = _box?.Text.Trim() ?? "";
        if (text.Length == 0) return AtHand(s);
        var english = Language == "en";
        // Une ou deux lettres : la recherche ordinaire suffit.
        var ask = text.Length > 2 ? SukiAsk.Understand(text, s.Items, english) : null;
        var one = ask is { Ids.Count: 1 } ? s.Get(ask.Ids[0]) : null;
        switch (ask?.Intent)
        {
            case SukiIntent.Code when one != null: return (T("Voilà ton code"), [CodeRow(one), OpenRow(one)]);
            case SukiIntent.Password or SukiIntent.Item when one != null: return (T("Le voilà"), Main(one) == null ? [OpenRow(one)] : [ItemRow(s, one), OpenRow(one)]);
            case SukiIntent.NoCode when one != null: return (T("{0} n'a pas de code", TitleOf(one)), [OpenRow(one, T("Active la 2FA sur le site, puis ajoute la clé ici"))]);
            case SukiIntent.Several:
                var found = ask.Ids.Select(s.Get).OfType<VaultItem>().ToList();
                return (Count(found.Count), [.. found.Select(it => SukiAsk.Choose(it, text, english).Intent switch
                {
                    SukiIntent.Code => CodeRow(it),
                    SukiIntent.Change => ChangeRow(s, it),
                    _ => ItemRow(s, it),
                })]);
            case SukiIntent.Create:
                var category = ask.Category!;
                return (HasFace ? T("Je m'en occupe ?") : T("Nouvel élément"), [new Row("create", null, "\uE710", T("Ajouter : {0}", Ui.CategoryLabel(category)),
                    HasFace ? T("Je prépare la fiche, tu n'as plus qu'à la remplir") : T("La fiche s'ouvre, prête à remplir"), T("Préparer"), () => New(category))]);
            case SukiIntent.Expiring:
                var soon = Watchtower.Upcoming(s.Items, 30);
                return (soon.Count == 0 ? T("Rien n'expire bientôt") : Plural(soon.Count, "Un élément expire bientôt", "{0} éléments expirent bientôt"),
                    [.. soon.Select(x => OpenRow(x.Item, x.When < DateTime.Today ? T("Expiré le {0}", x.When.ToString("d MMM yyyy", Culture)) : T("Expire le {0}", x.When.ToString("d MMM yyyy", Culture))))]);
            case SukiIntent.Generate:
                return (T("Un mot de passe neuf"),
                [
                    new Row("new", null, "\uE8D7", _generated, Plural(_generated.Length, "{0} caractère, jamais utilisé", "{0} caractères, jamais utilisé"), T("Copier"),
                        () => Copy(_generated, null, "generated", T("Mot de passe copié")), Mono: true),
                    new Row("other", null, "\uE72C", T("Un autre"), T("Selon les réglages du générateur"), "", () => { _generated = Generator.Generate(_host.Settings.Generator); Refresh(keepPick: true); }),
                ]);
            case SukiIntent.Change when one != null: return (T("Changer un mot de passe"), [ChangeRow(s, one)]);
            case SukiIntent.Change:
                var change = ToChange(s).ToList();
                return (change.Count == 0 ? T("Aucun mot de passe à changer") : T("À changer"), [.. change.Select(it => ChangeRow(s, it))]);
            case SukiIntent.Lock:
                return (HasFace ? T("Je peux le faire tout de suite") : T("Verrouiller"), [new Row("lock", null, "\uE72E", T("Verrouiller asukey"),
                    HasFace ? T("Je me rendors jusqu'à ton retour") : T("Le coffre se referme"), T("Verrouiller"), () => { Dismiss(); _host.Lock(); })]);
        }
        var hits = s.Items.Where(i => i.IsActive && Index.Matches(i, text))
            .OrderBy(i => Ui.StartsLike(i.Title, text) ? 0 : 1).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(30).ToList();
        if (hits.Count == 0)
            hits = s.Items.Where(i => i.IsActive && Index.MatchesFuzzy(i, text))
                .OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(30).ToList();
        if (hits.Count > 0) return (hits.Count > 1 ? Count(hits.Count) : T("Le voilà"), [.. hits.Select(it => ItemRow(s, it))]);
        return (HasFace ? T("Je n'ai rien trouvé. Essaie plutôt :") : T("Aucun résultat. Essaie plutôt :"), Examples(s));
    }

    private string Count(int n) => HasFace ? T("J'en ai trouvé {0}", n) : Plural(n, "{0} élément", "{0} éléments");

    /// <summary>Avant la première lettre : identifiants pour l'application active, changement commencé, favoris et récents.</summary>
    private (string, List<Row>) AtHand(VaultSession s)
    {
        var active = s.Items.Where(i => i.IsActive).ToList();
        if (active.Count == 0)
            return (T("Ton coffre est vide"), [new Row("first", null, "\uE710", T("Ajouter un premier identifiant"), T("La fiche s'ouvre dans asukey"), T("Ajouter"), () => New(Categories.Login))]);
        var appMatches = Asukey.Core.Bridge.AppMatch.IsTargetableProcess(_previousProcess)
            ? active.Where(i => Asukey.Core.Bridge.AppMatch.Matches(i, _previousProcess, _previousTitle))
                .OrderByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(4).ToList()
            : [];
        var used = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var a in s.Data.Audit.ToArray()) if (a.Id is { } id) used[id] = a.T;
        var seen = appMatches.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var rows = new List<Row>(appMatches.Select(it => AutoTypeRow(it)));
        rows.AddRange(active.Where(i => !seen.Contains(i.Id))
            .OrderByDescending(i => i.Fav).ThenByDescending(i => used.GetValueOrDefault(i.Id)).ThenByDescending(i => i.Updated)
            .Take(Math.Max(1, 4 - rows.Count)).Select(it => ItemRow(s, it)));
        if (active.FirstOrDefault(i => i.Pending != null && s.CanEdit(i.VaultId)) is { } started) rows.Insert(0, ChangeRow(s, started));
        else if (appMatches.Count == 0 && ToChange(s).FirstOrDefault() is { } next) rows.Add(ChangeRow(s, next));
        var appName = Asukey.Core.Bridge.AppMatch.DisplayName(_previousProcess, _previousTitle);
        var lead = appMatches.Count > 0 && appName.Length > 0 ? T("Pour {0}", appName) : T("À portée de main");
        return (lead, rows);
    }

    private Row AutoTypeRow(VaultItem it)
    {
        var detail = DetailOf(it);
        return new Row("app-" + it.Id, it, "", TitleOf(it), detail, T("Remplir"), () => _ = AutoTypeAsync(it), it);
    }

    private static WatchtowerReport? Report => App.Window.Shell?.CurrentReport();

    private static IEnumerable<VaultItem> ToChange(VaultSession s) =>
        Report is { } report ? Watchtower.RepairQueue(report, s.Get, s.CanEdit).Select(q => s.Get(q.Id)).OfType<VaultItem>().Where(i => i.IsActive) : [];

    private void New(string category) => InMain(shell => _host.Run(shell.NewItemAsync(category)));

    /* ---------- Lignes ---------- */

    private Row ItemRow(VaultSession s, VaultItem it)
    {
        if (Main(it) is not { } main) return OpenRow(it);
        var detail = DetailOf(it);
        if (s.Vaults is { Count: > 1 } vaults && vaults.FirstOrDefault(v => v.Id == it.VaultId) is { } vault) detail += " · " + vault.Name;
        return new Row(it.Id, it, "", TitleOf(it), detail, main.Action, () => Copy(main.Value, it, main.What, main.Done, main.Secret), it);
    }

    private Row OpenRow(VaultItem it, string? detail = null) =>
        new("open-" + it.Id, detail == null ? null : it, "\uE8A7", detail == null ? T("Ouvrir la fiche") : TitleOf(it), detail ?? TitleOf(it), detail == null ? "" : T("Ouvrir la fiche"), () => OpenItem(it), it);

    private Row CodeRow(VaultItem it) => new("code-" + it.Id, it, "", TitleOf(it), TitleOf(it), T("Copier"), () => CopyCode(it), it, SukiAsk.TotpOf(it));

    private Row ChangeRow(VaultSession s, VaultItem it)
    {
        var (id, name) = ("change-" + it.Id, TitleOf(it));
        if (!s.CanEdit(it.VaultId)) return new Row(id, it, "", name, T("Coffre en lecture seule : son propriétaire peut le changer"), "", () => { }, it);
        var started = it.Pending != null;
        var report = Report;
        var why = started ? T("{0} : le nouveau attend d'être confirmé", name)
            : report?.Breached.Contains(it.Id) == true ? T("{0} : il a fuité", name)
            : report?.Reused.Contains(it.Id) == true ? T("{0} : il sert aussi sur un autre site", name)
            : report?.Weak.Contains(it.Id) == true ? T("{0} : il est facile à deviner", name)
            : T("{0} : en quelques clics", name);
        return new Row(id, it, "", started ? T("Finir le changement") : T("Changer le mot de passe"), why, started ? T("Reprendre") : T("Commencer"), () => _host.Run(BeginAsync(it)), it);
    }

    private List<Row> Examples(VaultSession s)
    {
        var coded = s.Items.Where(i => i.IsActive && SukiAsk.TotpOf(i).Length > 0).OrderByDescending(i => i.Fav).FirstOrDefault();
        var list = new List<string>();
        if (coded != null) list.Add(T("Code {0}", coded.Title));
        list.Add(T("Un mot de passe solide")); list.Add(T("Qu'est-ce qui expire bientôt ?"));
        return list.ConvertAll(text => new Row(text, null, "\uE8BD", text, "", "", () => { if (_box != null) { _box.Text = text; _box.Select(text.Length, 0); } }));
    }

    /* ---------- Champs ---------- */

    private static string TitleOf(VaultItem it) => it.Title.Length > 0 ? it.Title : Ui.CategoryLabel(it.Category);

    private static string DetailOf(VaultItem it) => it.Field("username") is { Length: > 0 } user ? user : it.Field("email") is { Length: > 0 } mail ? mail
        : Watchtower.HostOf(it.Field("url")) is { Length: > 0 } site ? site : Ui.CategoryLabel(it.Category);

    /// <summary>Le champ principal de chaque catégorie ; null si la fiche n'a rien à copier.</summary>
    private static (string Action, string Value, string What, string Done, bool Secret)? Main(VaultItem it)
    {
        var user = it.Field("username") is { Length: > 0 } name ? name : it.Field("email");
        (string Action, string Value, string What, string Done, bool Secret) main = it.Category switch
        {
            Categories.Card => (T("Copier le numéro"), it.Field("number"), "password", T("Numéro copié"), true),
            Categories.Bank => (T("Copier l'IBAN"), it.Field("iban"), "password", T("IBAN copié"), true),
            Categories.ApiKey => (T("Copier la clé"), it.Field("credential"), "password", T("Clé copiée"), true),
            Categories.SshKey => (T("Copier la clé publique"), it.Field("publicKey"), "publicKey", T("Clé publique copiée"), false),
            Categories.Note => (T("Copier la note"), it.Notes, "notes", T("Note copiée"), true),
            _ when it.Field("password").Length == 0 => (T("Copier l'identifiant"), user, "username", T("Nom d'utilisateur copié"), false),
            _ => (T("Copier le mot de passe"), it.Field("password"), "password", T("Mot de passe copié"), true),
        };
        return main.Value.Length == 0 ? null : main;
    }
}
