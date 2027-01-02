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
    private string _alertFilter = "all"; // filtre rapide : all | breached | reused | weak | predictable | similar
    private string? _vaultFilter; // null = tous | "editable" = modifiables | VaultId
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
        _report = Watchtower.Analyse(s.Items.Where(i => i.IsActive), _host.Breaches, s.Data.Breaches);
        _shell.InvalidateReport();
        Build();
    }

    private bool InScope(VaultSession s, VaultItem it) => _vaultFilter switch
    {
        null => true,
        "editable" => s.CanEdit(it.VaultId),
        var vid => it.VaultId == vid,
    };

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

        if (_vaultFilter != null && _vaultFilter != "editable" && s.Vaults.All(v => v.Id != _vaultFilter))
            _vaultFilter = null;

        var queue = Watchtower.RepairQueue(report, s.Get, s.CanEdit)
            .Where(st => s.Get(st.Id) is { } it && InScope(s, it)).ToList();
        var readOnly = ReadOnlyAlerts(report, queue)
            .Where(st => s.Get(st.Id) is { } it && InScope(s, it)).ToList();
        var steps = queue.Concat(readOnly).ToList();

        var scopedTotal = _vaultFilter == null
            ? report.Total
            : s.Items.Count(i => i.IsActive && InScope(s, i) && i.Category is Categories.Login or Categories.Password or Categories.Wifi && i.Field("password").Length > 0);
        var scopedAlerts = steps.Count;

        if (VaultFilterBar(s) is { } vbar) root.Children.Add(vbar);
        root.Children.Add(Header(scopedTotal, scopedAlerts, steps, queue, s));

        /* ---------- À changer ---------- */
        if (scopedAlerts > 0)
        {
            if (_alertFilter != "all" && steps.All(x => x.Kind != _alertFilter)) _alertFilter = "all";
            var shownSteps = _alertFilter == "all" ? steps : steps.Where(x => x.Kind == _alertFilter).ToList();
            var rows = Group(root, T("À changer"), FilterPills(steps));

            var reusedGroups = shownSteps
                .Where(st => st.Kind == "reused")
                .Select(st => (Step: st, Item: s.Get(st.Id)!))
                .GroupBy(x => x.Item.Field("password"), StringComparer.Ordinal)
                .Where(g => g.Key.Length > 0 && g.Count() >= 2)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Item).ToList(), StringComparer.Ordinal);
            var renderedReused = new HashSet<string>(StringComparer.Ordinal);

            const int First = 8;
            var displayed = 0;
            var truncated = false;
            foreach (var step in shownSteps)
            {
                var it = s.Get(step.Id)!;
                if (step.Kind == "reused" && reusedGroups.TryGetValue(it.Field("password"), out var groupItems))
                {
                    var pw = it.Field("password");
                    if (!renderedReused.Add(pw)) continue;
                    if (!_allAlerts && displayed >= First) { truncated = true; break; }
                    rows.Children.Add(ReusedGroupCard(groupItems, s));
                    rows.Children.Add(Ui.Rule());
                    displayed += groupItems.Count;
                    continue;
                }
                if (!_allAlerts && displayed >= First) { truncated = true; break; }
                var target = step.Id;
                Button? change = null;
                if (s.CanEdit(it.VaultId))
                {
                    change = Ui.Tonal(it.Pending != null ? T("Reprendre") : T("Changer"), () => StartRepairFor(target));
                    AutomationProperties.SetName(change, (it.Pending != null ? T("Reprendre") : T("Changer")) + " · " + it.Title);
                }
                AddRow(rows, ItemRow(it, Reason(it, step.Kind, s), change, step.Kind == "breached" ? Theme.Bad : Theme.Warn));
                displayed++;
            }
            if (truncated)
                AddRow(rows, LinkRow(T("Tout afficher ({0})", shownSteps.Count), () => { _allAlerts = true; Build(); }));
        }

        /* ---------- Quand tu auras le temps ---------- */
        int ScopedCount(List<string> ids) => _vaultFilter == null ? ids.Count : ids.Count(id => s.Get(id) is { } it && InScope(s, it));
        var later = new List<(string Glyph, string Title, string Line, Action Open)>();
        void Topic(string kind, string glyph, int n, string one, string many, string text)
        {
            if (n > 0) later.Add((glyph, n == 1 ? one : T(many, n), text, () => ShowList(kind)));
        }
        if (!s.HasRecovery)
            later.Add(("\uEB51", T("Créer ton kit d'urgence"), T("Pour retrouver ton coffre si tu oublies le mot de passe maître"), () => _shell.ShowSettings(T("Sécurité"))));
        Topic("expiring", "\uE823", ScopedCount(report.Expiring), T("1 élément expire bientôt"), "{0} éléments expirent bientôt", T("Cartes, papiers, documents ou clés"));
        Topic("twofa", "\uE916", ScopedCount(report.TwoFactor), T("Activer la 2FA sur 1 site"), "Activer la 2FA sur {0} sites", T("Un code en plus du mot de passe"));
        Topic("passkey", "\uE8D7", ScopedCount(report.PasskeyAvailable), T("Créer une clé d'accès sur 1 site"), "Créer une clé d'accès sur {0} sites", T("Plus sûre qu'un mot de passe, et rien à retenir"));
        Topic("insecure", "\uE774", ScopedCount(report.Insecure), T("1 adresse de site non sécurisée"), "{0} adresses de site non sécurisées", T("En http://, ce que tu saisis circule en clair"));
        Topic("old", "\uE81C", ScopedCount(report.Old), T("1 mot de passe a plus d'un an"), "{0} mots de passe ont plus d'un an", T("À renouveler pour tes comptes importants"));
        Topic("duplicate", "\uE8C8", ScopedCount(report.Duplicates), T("1 doublon à ranger"), "{0} doublons à ranger", T("Éléments identiques, tu peux n'en garder qu'un"));
        if (later.Count > 0)
        {
            var rows = Group(root, T("Quand tu auras le temps"));
            foreach (var (glyph, title, text, open) in later) AddRow(rows, TopicRow(glyph, title, text, open));
        }

        /* ---------- Fuites et alertes ignorées ---------- */
        root.Children.Add(Footer(report, s));
        Content = Scrolled(root);
    }

    private FrameworkElement? VaultFilterBar(VaultSession s)
    {
        if (s.Vaults.Count < 2) return null;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 14) };
        void Chip(string? id, string label, string? hexColor = null)
        {
            var active = _vaultFilter == id;
            FrameworkElement content = hexColor == null
                ? new TextBlock { Text = label, FontSize = Theme.Caption, VerticalAlignment = VerticalAlignment.Center }
                : Ui.H(6, new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = active ? Theme.Layer : new SolidColorBrush(Theme.Parse(hexColor)), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = label, FontSize = Theme.Caption, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button
            {
                Content = content, Height = 30, Padding = new Thickness(12, 0, 12, 1), CornerRadius = Theme.Pill(30),
                BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0),
                FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium,
            };
            Ui.Paint(b, active ? Theme.Ink : Theme.Tonal, active ? Theme.Ink : Theme.TonalHover, active ? Theme.Layer : Theme.Ink, Theme.HighContrast ? Theme.Ink : null);
            AutomationProperties.SetName(b, active ? T("{0} (filtre actif)", label) : label);
            b.Click += (_, _) => { _vaultFilter = id; _allAlerts = false; Build(); };
            bar.Children.Add(b);
        }
        Chip(null, T("Tous les coffres"));
        foreach (var v in s.Vaults) Chip(v.Id, v.Name, v.Color);
        if (s.Vaults.Any(v => !s.CanEdit(v.Id))) Chip("editable", T("Modifiables"));
        return new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = bar };
    }

    private Border ReusedGroupCard(List<VaultItem> groupItems, VaultSession s)
    {
        var firstEditable = groupItems.FirstOrDefault(x => s.CanEdit(x.VaultId));
        var head = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 0, 0, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Ui.H(8,
            new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Theme.Warn, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = T("Même mot de passe sur {0} comptes", groupItems.Count), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(title);
        if (firstEditable != null)
        {
            var allBtn = Ui.Tonal(T("Tout changer"), () => StartRepairFor(firstEditable.Id));
            AutomationProperties.SetName(allBtn, T("Tout changer") + " · " + groupItems[0].Title);
            Grid.SetColumn(allBtn, 1); head.Children.Add(allBtn);
        }
        var list = new StackPanel { Spacing = 2 };
        foreach (var it in groupItems)
        {
            var id = it.Id;
            var sub = RowView.SubtitleOf(it);
            var vaultName = s.Vaults.FirstOrDefault(v => v.Id == it.VaultId)?.Name;
            var line = string.IsNullOrEmpty(vaultName) ? sub : $"{vaultName} · {sub}";
            Button? act = s.CanEdit(it.VaultId)
                ? Ui.Subtle(it.Pending != null ? T("Reprendre") : T("Changer"), () => StartRepairFor(id))
                : null;
            if (act == null)
            {
                var ro = Ui.Text(T("Lecture seule"), 12, muted: true);
                ro.VerticalAlignment = VerticalAlignment.Center;
                list.Children.Add(ItemRow(it, line, ro, Theme.Warn));
            }
            else list.Children.Add(ItemRow(it, line, act, Theme.Warn));
        }
        var stack = Ui.V(0, head, list);
        return new Border
        {
            Background = Theme.Surface, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1),
            CornerRadius = Theme.RadiusCard, Padding = new Thickness(16, 14, 16, 10), Margin = new Thickness(0, 8, 0, 8), Child = stack,
        };
    }

    private FrameworkElement? FilterPills(List<RepairStep> steps)
    {
        var breached = steps.Count(x => x.Kind == "breached");
        var reused = steps.Count(x => x.Kind == "reused");
        var weak = steps.Count(x => x.Kind == "weak");
        var predictable = steps.Count(x => x.Kind == "predictable");
        var similar = steps.Count(x => x.Kind == "similar");
        var kinds = (breached > 0 ? 1 : 0) + (reused > 0 ? 1 : 0) + (weak > 0 ? 1 : 0) + (predictable > 0 ? 1 : 0) + (similar > 0 ? 1 : 0);
        if (kinds < 2) return null;

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        void Chip(string key, string label)
        {
            var active = _alertFilter == key;
            var b = new Button
            {
                Content = label, Height = 28, Padding = new Thickness(11, 0, 11, 1), CornerRadius = Theme.Pill(28),
                BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0), FontSize = Theme.Caption,
                FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Medium,
            };
            Ui.Paint(b, active ? Theme.Ink : Theme.Tonal, active ? Theme.Ink : Theme.TonalHover, active ? Theme.Layer : Theme.Ink, Theme.HighContrast ? Theme.Ink : null);
            AutomationProperties.SetName(b, active ? T("{0} (filtre actif)", label) : label);
            b.Click += (_, _) => { _alertFilter = key; _allAlerts = false; Build(); };
            bar.Children.Add(b);
        }
        Chip("all", T("Tous ({0})", steps.Count));
        if (breached > 0) Chip("breached", T("Fuites ({0})", breached));
        if (reused > 0) Chip("reused", T("Réutilisés ({0})", reused));
        if (weak > 0) Chip("weak", T("Faibles ({0})", weak));
        if (predictable > 0) Chip("predictable", T("Prévisibles ({0})", predictable));
        if (similar > 0) Chip("similar", T("Similaires ({0})", similar));
        return bar;
    }

    /// <summary>Tête de page : la pilule de Suki, ou un simple titre quand elle est repliée.</summary>
    private SukiPill Top(Mood mood, string title, string detail, Button? action, int step = 0, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel level = Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1, int? rollFrom = null) =>
        Suki.Hero(SukiShown && !_shell.SukiFolded, mood, title, detail, action, step, level, () => _shell.FoldSuki(true), _shell.SukiFolded, rollFrom);

    internal void Redraw() => Build();

    private bool SukiShown => _host.Settings.HasSuki;

    /// <summary>En-tête (polish UI) : carte claire/élevée avec bouclier sémantique, barre de progression colorée et légende.</summary>
    private Border Header(int total, int alerts, List<RepairStep> allSteps, List<RepairStep> toChange, VaultSession s)
    {
        var ok = Math.Max(0, total - alerts);
        var breached = allSteps.Count(x => x.Kind == "breached");
        var warned = Math.Max(0, alerts - breached);

        var title = alerts == 0 ? T("Tout est en ordre") : ok < 2 ? T("{0} compte sur {1} en ordre", ok, total) : T("{0} comptes sur {1} en ordre", ok, total);
        var detail = alerts == 0 ? (SukiShown ? T("Aucun mot de passe à changer. Je te préviens si ça change.") : T("Aucun mot de passe à changer."))
            : toChange.Count == 0 ? T("Le reste est dans des coffres en lecture seule : leur propriétaire peut changer ces mots de passe.")
            : T("Commence par {0}.", s.Get(toChange[0].Id)!.Title);
        var from = Motion.Enabled ? Math.Min(_shell.SafeShown, total) : ok;

        var badgeBg = alerts == 0 ? Theme.GoodBg : breached > 0 ? Theme.AlertBg : Theme.WarnBg;
        var badgeFg = alerts == 0 ? Theme.Good : breached > 0 ? Theme.Bad : Theme.Warn;
        var icon = new Border
        {
            Width = 44, Height = 44, CornerRadius = Theme.Tile(44), Background = badgeBg, VerticalAlignment = VerticalAlignment.Center,
            Child = SukiShown && !_shell.SukiFolded
                ? new SukiFace(32, alerts == 0 ? Mood.Happy : breached > 0 ? Mood.Worried : Mood.Curious, bare: true)
                : Ui.Icon(alerts == 0 ? "\uE73E" : "\uEA18", 20, badgeFg),
        };
        if (icon.Child is FrameworkElement fe) { fe.HorizontalAlignment = HorizontalAlignment.Center; fe.VerticalAlignment = VerticalAlignment.Center; }

        var heading = Ui.Heading(title, Theme.Subtitle);
        heading.Foreground = Theme.Ink; heading.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        FrameworkElement topText = heading;
        var number = title.TakeWhile(char.IsDigit).Count();
        if (alerts > 0 && from != ok && number > 0)
        {
            var score = new RollText(() => { var d = Ui.Heading("", Theme.Subtitle); d.Foreground = Theme.Ink; return d; })
            { Text = from.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(number, '0')[^number..] };
            AutomationProperties.SetAccessibilityView(score, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            AutomationProperties.SetName(heading, title);
            heading.Text = title[number..].TrimStart();
            var line = new Grid { ColumnSpacing = 5, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }, Children = { score, heading } };
            Grid.SetColumn(heading, 1);
            line.Loaded += async (_, _) => { await Task.Delay(140); score.Text = title[..number]; };
            topText = line;
        }
        var copy = Ui.V(2, topText, new TextBlock { Text = detail, FontSize = Theme.Body, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap });
        copy.VerticalAlignment = VerticalAlignment.Center;

        var top = new Grid { ColumnSpacing = 14 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(icon);
        Grid.SetColumn(copy, 1); top.Children.Add(copy);
        if (toChange.Count > 0)
        {
            var start = new Button
            {
                Content = T("Commencer"), Height = 40, Padding = new Thickness(20, 0, 20, 1), CornerRadius = Theme.Pill(40),
                BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            };
            Ui.Paint(start, Theme.AccentFill, new SolidColorBrush(Theme.Mix(Theme.AccentFill.Color, Theme.OnAccentFill.Color, 0.14)), Theme.OnAccentFill, Theme.HighContrast ? Theme.Ink : null);
            start.Click += (_, _) => _host.Run(StartRepairAsync());
            Grid.SetColumn(start, 2); top.Children.Add(start);
        }

        var legend = Ui.H(16);
        void Dot(Brush color, string text) => legend.Children.Add(Ui.H(6,
            new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = color, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = text, FontSize = Theme.Caption, Foreground = Theme.Muted }));
        Dot(Theme.GoodFill, T("{0} en ordre", ok));
        if (warned > 0) Dot(Theme.WarnFill, warned == 1 ? T("1 faible ou réutilisé") : T("{0} faibles ou réutilisés", warned));
        if (breached > 0) Dot(Theme.BadFill, breached == 1 ? T("1 fuite") : T("{0} fuites", breached));

        var stack = Ui.V(16, top, Blocks(ok, warned, breached, total, from), legend);
        var card = new Border
        {
            Background = Theme.HeroBg, BorderBrush = Theme.HeroLine, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(24), Padding = new Thickness(22, 20, 22, 18), Child = stack,
        };
        card.Loaded += (_, _) => _shell.SafeShown = ok;
        return card;
    }

    /// <summary>Page défilante. La grille autour garde la colonne centrée : posée seule dans le ScrollViewer, elle débordait à droite.</summary>
    private static Grid Scrolled(StackPanel page) => SlimScroll.Wrap(new ScrollViewer { Content = new Grid { Children = { page } } });

    private static StackPanel Page() => new() { Padding = new Thickness(32, 40, 32, 48), MaxWidth = 744, HorizontalAlignment = HorizontalAlignment.Stretch };

    /// <summary>Alertes d'éléments qu'on ne peut pas modifier (coffre partagé en lecture seule) : montrées, sans bouton.</summary>
    private IEnumerable<RepairStep> ReadOnlyAlerts(WatchtowerReport r, List<RepairStep> queue)
    {
        var s = _host.Session!;
        var seen = queue.Select(q => q.Id).ToHashSet();
        foreach (var (ids, kind) in new[] { (r.Breached, "breached"), (r.Reused, "reused"), (r.Weak, "weak"), (r.Predictable, "predictable"), (r.NearDuplicates, "similar") })
            foreach (var id in ids)
                if (s.Get(id) != null && seen.Add(id)) yield return new RepairStep(id, kind);
    }

    /// <summary>Raison en quelques mots, sous le nom du compte.</summary>
    private static string Reason(VaultItem it, string kind, VaultSession s)
    {
        if (it.Pending != null) return T("Changement commencé, à confirmer");
        if (kind == "breached") return T("Trouvé dans une fuite de données");
        if (kind == "weak") return T("Facile à deviner");
        if (kind == "predictable")
        {
            var tok = Watchtower.PredictableToken(it, it.Field("password"));
            return tok != null ? T("Contient « {0} » (mot de passe prévisible)", tok) : T("Reprend le nom du site ou l'identifiant");
        }
        if (kind == "similar")
        {
            var sim = Watchtower.SimilarPasswords(s.Items, it);
            return sim.Count switch
            {
                0 => T("Variante proche d'un autre mot de passe"),
                1 => T("Proche du mot de passe de {0}", sim[0].Title),
                _ => Plural(sim.Count - 1, "Proche de {0} et {1} autre", "Proche de {0} et {1} autres", sim[0].Title, sim.Count - 1),
            };
        }
        var same = Watchtower.SamePassword(s.Items, it);
        return same.Count switch
        {
            0 => T("Mot de passe utilisé sur plusieurs sites"),
            1 => T("Même mot de passe que {0}", same[0].Title),
            _ => Plural(same.Count - 1, "Même mot de passe que {0} et {1} autre", "Même mot de passe que {0} et {1} autres", same[0].Title, same.Count - 1),
        };
    }

    /// <summary>Bas de page : vérification des fuites (avec horodatage), et alertes ignorées.</summary>
    private StackPanel Footer(WatchtowerReport report, VaultSession s)
    {
        var foot = new StackPanel { Spacing = 10, Margin = new Thickness(0, 28, 0, 0) };
        if (_host.Settings.BreachCheck)
        {
            var status = Ui.Text("", 12, muted: true); status.VerticalAlignment = VerticalAlignment.Center;
            if (s.Data.Breaches is { CheckedAt: > 0 } cached)
            {
                var when = DateTimeOffset.FromUnixTimeMilliseconds(cached.CheckedAt).ToLocalTime();
                status.Text = T("Dernière vérification {0}", ItemDetail.Moment(when));
            }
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
            try { await _host.VaultAsync(() => now.SaveBreaches(found)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException) { }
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
    /// Un bloc par compte (vert en ordre, ambre faible ou réutilisé, rouge fuite). Au-delà de 60 comptes les blocs se
    /// toucheraient : barre proportionnelle à trois segments.
    /// </summary>
    private static Grid Blocks(int ok, int warned, int breached, int total, int from)
    {
        var good = Theme.HighContrast ? Theme.Ink : Theme.GoodFill;
        var warn = Theme.HighContrast ? Theme.Muted : Theme.WarnFill;
        var bad = Theme.HighContrast ? Theme.Muted : Theme.BadFill;
        var idle = Theme.HighContrast ? Theme.Muted : Theme.BlockIdleSoft;
        var g = new Grid { Height = 14 };
        void Block(int column, double weight, Brush brush)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
            var block = new Border { CornerRadius = Theme.Pill(14), Background = brush };
            Grid.SetColumn(block, column); g.Children.Add(block);
        }
        if (total <= 60)
        {
            g.ColumnSpacing = total <= 30 ? 6 : 3;
            for (var i = 0; i < total; i++)
            {
                var target = i < ok ? good : i < ok + warned ? warn : i < ok + warned + breached ? bad : idle;
                Block(i, 1, i < ok && i < from ? good : i >= ok ? target : idle);
                if (i >= ok || i < from) continue;
                var fill = new Border { CornerRadius = Theme.Pill(14), Background = good };
                Grid.SetColumn(fill, i); g.Children.Add(fill);
                Motion.Enter(fill, 300, 0, 200 + (i - from) * Math.Min(60, 700 / Math.Max(1, ok - from)));
            }
        }
        else
        {
            g.ColumnSpacing = 3;
            var col = 0;
            if (ok > 0) Block(col++, ok, good);
            if (warned > 0) Block(col++, warned, warn);
            if (breached > 0) Block(col++, breached, bad);
            if (ok + warned + breached < total) Block(col, total - ok - warned - breached, idle);
        }
        AutomationProperties.SetName(g, T("Comptes en ordre : {0} sur {1}.", ok, total));
        return g;
    }

    /* ---------------- Lignes ---------------- */
    /// <summary>Titre de groupe, actions optionnelles à droite, et sa liste séparée par des traits fins.</summary>
    private static StackPanel Group(StackPanel root, string title, FrameworkElement? right = null)
    {
        var t = Ui.Text(title, 15, bold: true);
        t.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        if (right == null)
        {
            t.Margin = new Thickness(0, 40, 0, 10);
            root.Children.Add(t);
        }
        else
        {
            var head = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 36, 0, 10) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.Children.Add(t);
            right.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(right, 1); head.Children.Add(right);
            root.Children.Add(head);
        }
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

    private static StackPanel TwoLines(string title, string line, bool strong, Brush? dot = null)
    {
        var heading = Ui.Text(title, 14, bold: strong, wrap: false);
        FrameworkElement top = dot == null ? heading : Ui.H(7, heading, new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Background = dot, VerticalAlignment = VerticalAlignment.Center });
        var m = Ui.V(1, top, Ui.Text(line, 12.5, muted: true, wrap: false));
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
    private Grid ItemRow(VaultItem it, string line, FrameworkElement? action, Brush? dot = null)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = ShellView.ItemIcon(it, 36); icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var m = TwoLines(it.Title, line, strong: true, dot: dot);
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
        "predictable" => T("Mots de passe prévisibles"), "similar" => T("Mots de passe similaires"),
        "insecure" => T("Sites non sécurisés"), "duplicate" => T("Doublons"), "passkey" => T("Clés d'accès possibles"),
        "twofa" => T("2FA disponible"), "expiring" => T("Expirent bientôt"), "old" => T("Mots de passe anciens"), _ => kind,
    };

    /// <summary>Liste du rapport qui correspond à un sujet.</summary>
    private static List<string>? IdsFor(WatchtowerReport r, string kind) => kind switch
    {
        "breached" => r.Breached, "reused" => r.Reused, "weak" => r.Weak,
        "predictable" => r.Predictable, "similar" => r.NearDuplicates, "insecure" => r.Insecure,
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
        var ids = (ignored ? _report.Ignored : (IdsFor(_report, kind) ?? []).Select(id => (Id: id, Kind: kind)))
            .Where(x => s.Get(x.Id) is { } it && (ignored || InScope(s, it))).ToList();
        if (ids.Count == 0) return false;

        var root = Page();
        root.Padding = new Thickness(32, 14, 32, 48);
        var back = BackButton(() => { _listShown = null; Build(); });
        root.Children.Add(back);
        var title = Ui.Heading(ignored ? T("Alertes ignorées") : KindLabel(kind), 20);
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
            if (!ignored && k == "passkey" && ItemDetail.PasskeyOffer(it).Go is { } pkUri)
            {
                var create = Ui.Tonal(T("Créer une clé"), () => _ = Windows.System.Launcher.LaunchUriAsync(pkUri));
                ToolTipService.SetToolTip(create, T("Crée-la dans les réglages de sécurité du site : l'extension asukey l'enregistrera ici."));
                acts.Children.Add(create);
            }
            if (s.CanEdit(it.VaultId))
            {
                if (!ignored && k == "old") acts.Children.Add(Ui.Tonal(it.Pending != null ? T("Reprendre") : T("Changer"), () => StartRepairFor(id)));
                if (!ignored && k == "twofa")
                {
                    var add2fa = Ui.Tonal(T("Ajouter la 2FA"), () => _host.Run(EditAndRebuildAsync(it)));
                    ToolTipService.SetToolTip(add2fa, T("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément."));
                    acts.Children.Add(add2fa);
                }
                if (!ignored && k == "insecure")
                {
                    Button? httpsBtn = null;
                    httpsBtn = Ui.Tonal(T("Passer en https://"), () => _host.Run(UpgradeToHttpsAsync(it, httpsBtn!)));
                    acts.Children.Add(httpsBtn);
                }
                if (!ignored && k == "duplicate")
                    acts.Children.Add(Ui.Tonal(T("Corbeille"), () => _host.Run(TrashDuplicateAsync(it))));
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

    private async Task EditAndRebuildAsync(VaultItem it)
    {
        await _shell.EditAsync(it);
        if (_host.Session != null) Rebuild();
    }

    private async Task TrashDuplicateAsync(VaultItem it)
    {
        if (_host.Session is not { } s) return;
        var id = it.Id;
        try
        {
            await _host.VaultAsync(() => s.Trash(id));
            _host.NotifyUndo(T("Doublon mis à la corbeille."), () => _host.Run(RestoreDuplicateAsync(id)));
            Rebuild();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException)
        {
            await Dialogs.ErrorAsync(SaveErrors.Explain(e));
        }
    }

    private async Task RestoreDuplicateAsync(string id)
    {
        if (_host.Session is not { } s) return;
        try { await _host.VaultAsync(() => s.Restore(id)); Rebuild(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException)
        {
            await Dialogs.ErrorAsync(SaveErrors.Explain(e));
        }
    }

    private async Task UpgradeToHttpsAsync(VaultItem it, Button button)
    {
        if (_host.Session is not { } s) return;
        var oldUrl = it.Field("url");
        if (!oldUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return;
        var httpsUrl = "https://" + oldUrl[7..];
        button.IsEnabled = false;
        var ok = false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
            using var req = new HttpRequestMessage(HttpMethod.Head, httpsUrl);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            ok = (int)res.StatusCode < 500;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException) { ok = false; }
        button.IsEnabled = true;
        if (!ok && !await Dialogs.ConfirmAsync(XamlRoot, T("HTTPS non vérifié"), T("Ce site n'a pas répondu en https://. Veux-tu quand même mettre à jour l'adresse ?"), T("Mettre en https://")))
            return;
        try
        {
            var copy = it.Clone();
            copy.Fields["url"] = httpsUrl;
            await _host.VaultAsync(() => s.Upsert(copy));
            _host.NotifyUndo(T("Adresse mise à jour en https://."), () => _host.Run(RevertUrlAsync(it.Id, oldUrl)));
            Rebuild();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException)
        {
            await Dialogs.ErrorAsync(SaveErrors.Explain(e));
        }
    }

    private async Task RevertUrlAsync(string id, string oldUrl)
    {
        if (_host.Session is not { } s || s.Get(id) is not { } now) return;
        try
        {
            var copy = now.Clone();
            copy.Fields["url"] = oldUrl;
            await _host.VaultAsync(() => s.Upsert(copy));
            Rebuild();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException)
        {
            await Dialogs.ErrorAsync(SaveErrors.Explain(e));
        }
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
