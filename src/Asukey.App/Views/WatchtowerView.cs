using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Sentinelle : combien de comptes sont en ordre, ce qu'il faut changer (du plus urgent au moins urgent), puis ce qui peut
/// attendre. Refaite en 1.0.0 : plus de score sur 100 ni de tuiles, un anneau avec un trait par compte. « Changer » ouvre
/// le parcours pas à pas (WatchtowerView.Repair.cs) ; chaque sujet « Quand tu auras le temps » ouvre sa liste.
/// </summary>
public sealed partial class WatchtowerView : UserControl // ScrollViewer est scellé dans WinUI 3
{
    private readonly AppHost _host;
    private readonly ShellView _shell;
    // Liste ouverte par-dessus la page (un sujet, ou les alertes ignorées). La page entière est reconstruite à chaque fois :
    // garder un panneau d'une page à l'autre plantait dans WinUI (0x800F1000).
    private string? _listShown;
    private bool _allAlerts; // « Tout afficher » dans « À changer »
    private WatchtowerReport _report;

    // Parcours guidé (0.4.2) : file d'attente visible dans la Sentinelle, pas seulement l'éditeur en boucle.
    private List<RepairStep>? _repairQueue;
    private int _repairIndex;
    private int _repairFixed;
    private string _proposed = "";
    private bool _siteOpened;          // page du site ouverte pour l'élément en cours
    private string? _forcedRepair;     // élément choisi par l'utilisateur : proposé même sans alerte urgente

    public WatchtowerView(AppHost host, ShellView shell, WatchtowerReport report)
    {
        _host = host; _shell = shell; _report = report;
        Background = Theme.Bg;
        Build();
    }

    private void Rebuild()
    {
        var s = _host.Session!;
        _report = Watchtower.Analyse(s.Items.Where(i => i.IsActive), _host.Breaches);
        _shell.InvalidateReport();
        Build();
    }

    private void Build()
    {
        if (_repairQueue != null) { BuildRepair(); return; }

        if (_listShown != null && BuildList(_listShown)) return;
        _listShown = null;

        var s = _host.Session!;
        var report = _report;
        var root = Page();
        if (report.Total == 0)
        {
            var add = Suki.PillButton(T("Ajouter un identifiant"), () => _host.Run(_shell.NewItemAsync(Asukey.Core.Model.Categories.Login)), height: 44);
            root.Children.Add(Top(Mood.Calm, T("Rien à surveiller pour l'instant"),
                SukiShown ? T("Ajoute ou importe des identifiants : je te dirai lesquels changer.") : T("Ajoute ou importe des identifiants : la Sentinelle te dira lesquels changer."), add));
            Content = Scrolled(root);
            return;
        }

        var alerts = report.Alerts;
        var queue = Watchtower.RepairQueue(report, s.Get, s.CanEdit); // un élément compte une fois, même avec deux alertes
        root.Children.Add(Header(report, alerts, queue, s));

        /* ---------- À changer ---------- */
        if (alerts > 0)
        {
            var steps = queue.Concat(ReadOnlyAlerts(report, queue)).ToList();
            var rows = Group(root, T("À changer"));
            const int First = 8;
            foreach (var step in _allAlerts ? steps : steps.Take(First))
            {
                var it = s.Get(step.Id)!;
                var target = step.Id;
                Button? change = null;
                if (s.CanEdit(it.VaultId))
                {
                    change = Ui.Tonal(it.Pending != null ? T("Reprendre") : T("Changer"), () => StartRepairFor(target));
                    AutomationProperties.SetName(change, (it.Pending != null ? T("Reprendre") : T("Changer")) + " · " + it.Title);
                }
                AddRow(rows, ItemRow(it, Reason(it, step.Kind, s), change));
            }
            if (!_allAlerts && steps.Count > First)
                AddRow(rows, LinkRow(T("Tout afficher ({0})", steps.Count), () => { _allAlerts = true; Build(); }));
        }

        /* ---------- Quand tu auras le temps ---------- */
        var later = new List<(string Glyph, string Title, string Line, Action Open)>();
        void Topic(string kind, string glyph, int n, string one, string many, string text)
        {
            if (n > 0) later.Add((glyph, n == 1 ? one : T(many, n), text, () => ShowList(kind)));
        }
        if (!s.HasRecovery)
            later.Add(("\uEB51", T("Créer ton kit d'urgence"), T("Pour retrouver ton coffre si tu oublies le mot de passe maître"), () => _shell.ShowSettings(T("Sécurité"))));
        Topic("expiring", "\uE823", report.Expiring.Count, T("1 élément expire bientôt"), "{0} éléments expirent bientôt", T("Cartes, papiers, documents ou clés"));
        Topic("twofa", "\uE916", report.TwoFactor.Count, T("Activer la 2FA sur 1 site"), "Activer la 2FA sur {0} sites", T("Un code en plus du mot de passe"));
        Topic("passkey", "\uE8D7", report.PasskeyAvailable.Count, T("Créer une clé d'accès sur 1 site"), "Créer une clé d'accès sur {0} sites", T("Plus sûre qu'un mot de passe, et rien à retenir"));
        Topic("insecure", "\uE774", report.Insecure.Count, T("1 adresse de site non sécurisée"), "{0} adresses de site non sécurisées", T("En http://, ce que tu saisis circule en clair"));
        Topic("old", "\uE81C", report.Old.Count, T("1 mot de passe a plus d'un an"), "{0} mots de passe ont plus d'un an", T("À renouveler pour tes comptes importants"));
        Topic("duplicate", "\uE8C8", report.Duplicates.Count, T("1 doublon à ranger"), "{0} doublons à ranger", T("Éléments identiques, tu peux n'en garder qu'un"));
        if (later.Count > 0)
        {
            var rows = Group(root, T("Quand tu auras le temps"));
            foreach (var (glyph, title, text, open) in later) AddRow(rows, TopicRow(glyph, title, text, open));
        }

        /* ---------- Fuites et alertes ignorées ---------- */
        root.Children.Add(Footer(report, s));
        Content = Scrolled(root);
    }

    /// <summary>Tête de page : la pilule de Suki, ou un simple titre quand elle est repliée.</summary>
    private SukiPill Top(Mood mood, string title, string detail, Button? action, int step = 0, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel level = Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1, int? rollFrom = null) =>
        Suki.Hero(SukiShown && !_shell.SukiFolded, mood, title, detail, action, step, level, () => _shell.FoldSuki(true), _shell.SukiFolded, rollFrom);

    internal void Redraw() => Build();

    private bool SukiShown => _host.Settings.Suki != Suki.Never;

    /// <summary>En-tête (1.0.0) : Suki dit où en sont les comptes et par lequel commencer, avec un bloc par compte dessous.</summary>
    private StackPanel Header(WatchtowerReport report, int alerts, List<RepairStep> toChange, VaultSession s)
    {
        var (ok, total) = (report.Total - alerts, report.Total);
        var title = alerts == 0 ? T("Tout est en ordre") : ok < 2 ? T("{0} compte sur {1} en ordre", ok, total) : T("{0} comptes sur {1} en ordre", ok, total);
        var detail = alerts == 0 ? (SukiShown ? T("Aucun mot de passe à changer. Je te préviens si ça change.") : T("Aucun mot de passe à changer."))
            : toChange.Count == 0 ? T("Le reste est dans des coffres en lecture seule : leur propriétaire peut changer ces mots de passe.")
            : T("Commence par {0}.", s.Get(toChange[0].Id)!.Title);
        var mood = alerts == 0 ? Mood.Happy : report.Breached.Count > 0 ? Mood.Worried : Mood.Curious;
        var start = toChange.Count == 0 ? null : Suki.PillButton(T("Commencer"), () => _host.Run(StartRepairAsync()), height: 44);
        var from = Motion.Enabled ? Math.Min(_shell.SafeShown, total) : ok;
        var head = Ui.V(18, Top(mood, title, detail, start, rollFrom: alerts > 0 && from != ok ? from : null), Blocks(ok, total, from));
        head.Loaded += (_, _) => _shell.SafeShown = ok;
        return head;
    }

    /// <summary>Page défilante. La grille autour garde la colonne centrée : posée seule dans le ScrollViewer, elle débordait à droite.</summary>
    private static Grid Scrolled(StackPanel page) => SlimScroll.Wrap(new ScrollViewer { Content = new Grid { Children = { page } } });

    private static StackPanel Page() => new() { Padding = new Thickness(32, 40, 32, 48), MaxWidth = 744, HorizontalAlignment = HorizontalAlignment.Stretch };

    /// <summary>Alertes d'éléments qu'on ne peut pas modifier (coffre partagé en lecture seule) : montrées, sans bouton.</summary>
    private IEnumerable<RepairStep> ReadOnlyAlerts(WatchtowerReport r, List<RepairStep> queue)
    {
        var s = _host.Session!;
        var seen = queue.Select(q => q.Id).ToHashSet();
        foreach (var (ids, kind) in new[] { (r.Breached, "breached"), (r.Reused, "reused"), (r.Weak, "weak") })
            foreach (var id in ids)
                if (s.Get(id) != null && seen.Add(id)) yield return new RepairStep(id, kind);
    }

    /// <summary>Raison en quelques mots, sous le nom du compte.</summary>
    private static string Reason(VaultItem it, string kind, VaultSession s)
    {
        if (it.Pending != null) return T("Changement commencé, à confirmer");
        if (kind == "breached") return T("Trouvé dans une fuite de données");
        if (kind == "weak") return T("Facile à deviner");
        var same = Watchtower.SamePassword(s.Items, it);
        return same.Count switch
        {
            0 => T("Mot de passe utilisé sur plusieurs sites"),
            1 => T("Même mot de passe que {0}", same[0].Title),
            _ => Plural(same.Count - 1, "Même mot de passe que {0} et {1} autre", "Même mot de passe que {0} et {1} autres", same[0].Title, same.Count - 1),
        };
    }

    /// <summary>Bas de page : vérification des fuites, et alertes ignorées.</summary>
    private StackPanel Footer(WatchtowerReport report, VaultSession s)
    {
        var foot = new StackPanel { Spacing = 10, Margin = new Thickness(0, 28, 0, 0) };
        if (_host.Settings.BreachCheck)
        {
            var status = Ui.Text("", 12, muted: true); status.VerticalAlignment = VerticalAlignment.Center;
            var check = Ui.Tonal(T("Vérifier les fuites maintenant"), () => { });
            check.Click += (_, _) => _host.Run(CheckBreachesAsync(s, check, status));
            foot.Children.Add(Ui.H(12, check, status));
        }
        else foot.Children.Add(Ui.Text(T("Active « Vérifier les fuites » dans Réglages › Confidentialité."), 12, muted: true));
        if (report.Ignored.Count > 0)
        {
            var see = Ui.Tonal(T("Afficher les alertes ignorées ({0})", report.Ignored.Count), () => ShowList("ignored"));
            see.HorizontalAlignment = HorizontalAlignment.Left; foot.Children.Add(see);
        }
        foot.Children.Add(Ui.Text(T("L'analyse est faite sur cet ordinateur."), 12, muted: true));
        return foot;
    }

    private async Task CheckBreachesAsync(VaultSession s, Button check, TextBlock status)
    {
        check.IsEnabled = false;
        status.Text = T("Vérification…");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var pws = s.Items.Where(i => i.IsActive && i.Field("password").Length > 0).Select(i => i.Field("password")).Distinct().ToList();
            var found = await new Hibp(http).CheckAsync(pws);
            if (_host.Session is not { } now) return;
            _host.Breaches = found;
            Rebuild();
            // Résultat annoncé (0.1.8) : la page se reconstruit sans rien dire sinon.
            var leaked = found.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToHashSet();
            var items = now.Items.Count(i => i.IsActive && leaked.Contains(i.Field("password")));
            if (leaked.Count == 0)
                await Dialogs.InfoAsync(T("Aucune fuite détectée"), T("Aucun de tes {0} mots de passe n'apparaît dans les fuites de données connues.", pws.Count));
            else
                await Dialogs.InfoAsync(T("Mots de passe dans des fuites"), Plural(items, "{0} élément utilise un mot de passe apparu dans des fuites de données. Change-le en priorité.", "{0} éléments utilisent un mot de passe apparu dans des fuites de données. Change-les en priorité."));
        }
        catch (HttpRequestException e) { status.Text = ""; check.IsEnabled = true; await Dialogs.ErrorAsync(T("Service indisponible : {0}", e.Message)); }
        catch (TaskCanceledException) { status.Text = ""; check.IsEnabled = true; await Dialogs.ErrorAsync(T("Délai dépassé.")); }
    }

    /* ---------------- Comptes en ordre ---------------- */

    /// <summary>
    /// Un bloc par compte, plein s'il est en ordre, gris sinon. Au-delà de 60 comptes les blocs se toucheraient : une seule
    /// barre, à la même proportion. Les comptes remis en ordre depuis le dernier passage se remplissent un à un (1.0.1).
    /// </summary>
    private static Grid Blocks(int ok, int total, int from)
    {
        var on = Theme.HighContrast ? Theme.Ink : Theme.PillFill; // comme les pilules : noir en clair, blanc en sombre
        Brush off = Theme.HighContrast ? Theme.Muted : Theme.Soft(Theme.Ink, Theme.Dark ? (byte)0x38 : (byte)0x24);
        var g = new Grid { Height = 20, Margin = new Thickness(6, 0, 6, 0) };
        void Block(int column, double weight, Brush brush)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
            var block = new Border { CornerRadius = new CornerRadius(5), Background = brush };
            Grid.SetColumn(block, column); g.Children.Add(block);
        }
        if (total <= 60)
        {
            g.ColumnSpacing = total <= 30 ? 6 : 3;
            for (var i = 0; i < total; i++)
            {
                Block(i, 1, i < ok && i < from ? on : off);
                if (i >= ok || i < from) continue;
                var fill = new Border { CornerRadius = new CornerRadius(5), Background = on };
                Grid.SetColumn(fill, i); g.Children.Add(fill);
                Motion.Enter(fill, 300, 0, 200 + (i - from) * Math.Min(60, 700 / Math.Max(1, ok - from)));
            }
        }
        else
        {
            g.ColumnSpacing = 3;
            if (ok > 0) Block(0, ok, on);
            if (ok < total) Block(ok > 0 ? 1 : 0, total - ok, off);
        }
        AutomationProperties.SetName(g, T("Comptes en ordre : {0} sur {1}.", ok, total));
        return g;
    }

    /* ---------------- Lignes ---------------- */
    /// <summary>Titre de groupe et sa liste, séparée par des traits fins.</summary>
    private static StackPanel Group(StackPanel root, string title)
    {
        var t = Ui.Text(title, 15, bold: true);
        t.Margin = new Thickness(0, 40, 0, 10);
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        root.Children.Add(t);
        var rows = new StackPanel { Children = { Ui.Rule() } };
        root.Children.Add(rows);
        return rows;
    }

    private static void AddRow(StackPanel rows, FrameworkElement row) { rows.Children.Add(row); rows.Children.Add(Ui.Rule()); }

    /// <summary>Bouton sur toute la largeur ; le survol déborde de 12 px, le texte reste aligné avec les titres.</summary>
    private static Button RowButton(UIElement content, string name, Action click)
    {
        var b = new Button
        {
            Content = content, MinHeight = 60, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(-12, 0, -12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, name);
        return b;
    }

    private static StackPanel TwoLines(string title, string line, bool strong)
    {
        var m = Ui.V(1, Ui.Text(title, 14, bold: strong, wrap: false), Ui.Text(line, 12.5, muted: true, wrap: false));
        m.VerticalAlignment = VerticalAlignment.Center;
        return m;
    }

    private static Button TopicRow(string glyph, string title, string line, Action open)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(glyph, 16, Theme.Ink2); icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = Theme.Pill(36), Background = Theme.QuietTile, VerticalAlignment = VerticalAlignment.Center, Child = icon });
        var text = TwoLines(title, line, strong: false);
        Grid.SetColumn(text, 1); g.Children.Add(text);
        var chevron = Ui.Icon("\uE76C", 14, Theme.Muted); chevron.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chevron, 2); g.Children.Add(chevron);
        return RowButton(g, $"{title}. {line}", open);
    }

    private static Button LinkRow(string text, Action click)
    {
        var b = RowButton(new TextBlock { Text = text, FontSize = Theme.Body, Foreground = Theme.AccentText }, text, click);
        b.MinHeight = 48;
        return b;
    }

    /// <summary>Un élément : icône, nom, une ligne de texte ; un clic ouvre sa fiche. <paramref name="action"/> à droite.</summary>
    private Grid ItemRow(VaultItem it, string line, FrameworkElement? action)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = ShellView.ItemIcon(it, 36); icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var m = TwoLines(it.Title, line, strong: true);
        Grid.SetColumn(m, 1); g.Children.Add(m);
        var id = it.Id;
        var open = RowButton(g, $"{it.Title}. {line}", () => _shell.OpenItem(id));
        // L'action est à côté du bouton de la ligne, pas dedans : deux arrêts distincts au clavier.
        var row = new Grid { ColumnSpacing = 20 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(open);
        if (action != null) { action.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(action, 1); row.Children.Add(action); }
        return row;
    }

    /* ---------------- Listes ---------------- */
    private static string KindLabel(string kind) => kind switch
    {
        "breached" => T("Mots de passe compromis"), "reused" => T("Mots de passe réutilisés"), "weak" => T("Mots de passe faibles"),
        "insecure" => T("Sites non sécurisés"), "duplicate" => T("Doublons"), "passkey" => T("Clés d'accès possibles"),
        "twofa" => T("2FA disponible"), "expiring" => T("Expirent bientôt"), "old" => T("Mots de passe anciens"), _ => kind,
    };

    /// <summary>Liste du rapport qui correspond à un sujet.</summary>
    private static List<string>? IdsFor(WatchtowerReport r, string kind) => kind switch
    {
        "breached" => r.Breached, "reused" => r.Reused, "weak" => r.Weak, "insecure" => r.Insecure,
        "duplicate" => r.Duplicates, "passkey" => r.PasskeyAvailable, "twofa" => r.TwoFactor,
        "expiring" => r.Expiring, "old" => r.Old, _ => null,
    };

    private void ShowList(string kind)
    {
        _listShown = kind;
        Build();
    }

    /// <summary>
    /// Liste d'un sujet (ou des alertes ignorées), à la place de la page, avec « ← Sentinelle ». Faux si elle est vide :
    /// la page principale s'affiche (dernière alerte ignorée ou corrigée).
    /// </summary>
    private bool BuildList(string kind)
    {
        var s = _host.Session!;
        var ignored = kind == "ignored";
        var ids = (ignored ? _report.Ignored : (IdsFor(_report, kind) ?? []).Select(id => (Id: id, Kind: kind))).Where(x => s.Get(x.Id) != null).ToList();
        if (ids.Count == 0) return false;

        var root = Page();
        root.Padding = new Thickness(32, 14, 32, 48);
        var back = BackButton(() => { _listShown = null; Build(); });
        root.Children.Add(back);
        var title = Ui.PageTitle(ignored ? T("Alertes ignorées") : KindLabel(kind), 20);
        title.Margin = new Thickness(0, 16, 0, 6);
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        root.Children.Add(title);
        var intro = Ui.Text(ignored ? T("asukey ne te signale plus ces problèmes.") : KindHelp(kind), 14, muted: true);
        intro.Margin = new Thickness(0, 0, 0, 18);
        root.Children.Add(intro);
        var rows = new StackPanel { Children = { Ui.Rule() } };
        foreach (var (id, k) in ids)
        {
            var it = s.Get(id)!;
            var acts = Ui.H(4);
            if (s.CanEdit(it.VaultId))
            {
                // De l'alerte au changement pas à pas (1.0.0) : copier le nouveau, le changer sur le site, confirmer.
                if (!ignored && k == "old") acts.Children.Add(Ui.Tonal(it.Pending != null ? T("Reprendre") : T("Changer"), () => StartRepairFor(id)));
                var toggle = Ui.Subtle(ignored ? T("Ne plus ignorer") : T("Ignorer"), () => _host.Run(IgnoreAsync(s, id, k, !ignored)));
                if (!ignored) ToolTipService.SetToolTip(toggle, T("Ne plus signaler ce problème pour cet élément"));
                acts.Children.Add(toggle);
            }
            var line = ignored ? KindLabel(k) : k == "expiring" && Watchtower.ExpiryOf(it) is { } when
                ? (when < DateTime.Today ? T("Expiré le {0}", when.ToString("d MMMM yyyy", Culture)) : T("Expire le {0}", when.ToString("d MMMM yyyy", Culture)))
                : RowView.SubtitleOf(it);
            AddRow(rows, ItemRow(it, line, acts.Children.Count > 0 ? acts : null));
        }
        root.Children.Add(rows);
        Content = Scrolled(root);
        _ = DispatcherQueue.TryEnqueue(() => back.Focus(FocusState.Programmatic));
        return true;
    }

    private static string KindHelp(string kind) => kind switch
    {
        "insecure" => T("Sites en http:// : ce que tu y saisis circule en clair."),
        "duplicate" => T("Éléments identiques. Supprime les doublons."),
        "passkey" => T("Ces sites acceptent les clés d'accès, plus sûres que les mots de passe."),
        "twofa" => T("Sites qui proposent la 2FA, pas encore configurée."),
        "expiring" => T("Cartes, pièces d'identité, documents ou clés expirés ou bientôt expirés."),
        "old" => T("Inchangés depuis plus d'un an."),
        _ => "",
    };

    private static Button BackButton(Action click)
    {
        var b = new Button
        {
            Content = Ui.H(8, Ui.Icon("\uE72B", 14, Theme.AccentText), new TextBlock { Text = T("Sentinelle"), FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center }),
            MinHeight = 32, Padding = new Thickness(10, 5, 12, 6), Margin = new Thickness(-10, 0, 0, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left,
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.AccentText);
        AutomationProperties.SetName(b, T("Revenir à la Sentinelle"));
        b.Click += (_, _) => click();
        return b;
    }

    private async Task IgnoreAsync(VaultSession s, string id, string kind, bool ignored)
    {
        await _host.VaultAsync(() => s.SetAlertIgnored(id, kind, ignored));
        Rebuild();
    }
}
