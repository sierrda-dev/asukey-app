using Asukey.App.Services;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Watchtower (0.1.0) : titre, explication et « Partager mon score », cadran du score
/// à droite ; barre de robustesse globale ; grandes tuiles (nombre, titre, explication, icône pâle) avec
/// « Afficher les éléments → » ; alertes ignorées. Depuis 0.4.2 : parcours guidé « Réparer les alertes »
/// (file compromis → réutilisés → faibles, générateur intégré).
/// </summary>
public sealed partial class WatchtowerView : UserControl // ScrollViewer est scellé dans WinUI 3
{
    private readonly AppHost _host;
    private readonly ShellView _shell;
    // Panneau de détail (liste d'une tuile, alertes ignorées) : recréé à chaque construction de la page. Le garder
    // d'une page à l'autre plantait au retour du parcours « Réparer » (0x800F1000, « Aucun composant installé
    // n'a été détecté ») : l'ancienne page, détachée, pouvait encore le retenir pour WinUI. On retient seulement
    // ce qu'il affichait, et on le réaffiche à partir du nouveau rapport.
    private StackPanel _detail = new() { Spacing = 8 };
    private (string Title, string Kind)? _detailShown;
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

        var s = _host.Session!;
        var report = _report;
        var empty = report.Total == 0;
        var root = new StackPanel { Spacing = 16, Padding = new Thickness(32, 22, 32, 48), MaxWidth = 1160, HorizontalAlignment = HorizontalAlignment.Stretch };

        /* ---------- En-tête : titre, explication, partage | cadran ---------- */
        var head = new Grid { ColumnSpacing = 24 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = Ui.V(10,
            Ui.H(12, Ui.Icon("", 26, Theme.Ink2), Ui.Heading(T("Sentinelle"), 28)),
            new TextBlock { Text = T("Alertes sur la sécurité de tes éléments. L'analyse est faite sur cet ordinateur."), FontSize = Theme.Body, Foreground = Theme.Ink2, TextWrapping = TextWrapping.Wrap, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, LineHeight = 20 });
        var actions = Ui.H(8);
        // Réparer d'abord (parcours guidé) ; partager le score reste un lien secondaire.
        if (!empty)
        {
            var urgentIds = Watchtower.RepairQueue(report, s.Get, s.CanEdit).Count; // un élément compte une fois, même avec deux alertes
            if (urgentIds > 0)
                actions.Children.Add(Ui.Button(urgentIds == 1 ? T("Changer 1 mot de passe") : T("Changer {0} mots de passe", urgentIds), () => _ = StartRepairAsync(), accent: true, glyph: "\uE90F"));
            var shareScore = new HyperlinkButton { Content = T("Partager mon score"), FontSize = Theme.Body, Padding = new Thickness(8, 4, 8, 4), Foreground = Theme.AccentText, VerticalAlignment = VerticalAlignment.Center };
            shareScore.Click += (_, _) => _host.CopyPublic(
                T("Mon score de sécurité asukey : {0}/100 ({1}). {2} mots de passe analysés, {3} alerte(s).", report.Score, T(report.Verdict), report.Total, report.Alerts),
                T("Score copié. Il ne contient aucune information sur tes éléments."));
            actions.Children.Add(shareScore);
        }
        if (_host.Settings.BreachCheck)
        {
            var status = Ui.Text("", 12, muted: true); status.VerticalAlignment = VerticalAlignment.Center;
            actions.Children.Add(Ui.Button(T("Vérifier les fuites maintenant"), async () =>
            {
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
                        await Dialogs.InfoAsync(T("Mots de passe dans des fuites"), T("{0} élément(s) utilisent un mot de passe apparu dans des fuites de données. Change-les en priorité.", items));
                }
                catch (HttpRequestException e) { status.Text = ""; await Dialogs.ErrorAsync(T("Service indisponible : {0}", e.Message)); }
                catch (TaskCanceledException) { status.Text = ""; await Dialogs.ErrorAsync(T("Délai dépassé.")); }
            }, glyph: ""));
            actions.Children.Add(status);
        }
        left.Children.Add(actions);
        if (!_host.Settings.BreachCheck)
            left.Children.Add(Ui.Text(T("Active « Vérifier les fuites » dans Réglages › Confidentialité."), 12, muted: true));
        head.Children.Add(left);
        var dial = Gauge(empty ? null : report.Score, empty ? T("PAS DE SCORE") : T(report.Verdict).ToUpper(Culture));
        Grid.SetColumn(dial, 1); head.Children.Add(dial);
        root.Children.Add(head);

        if (empty)
        {
            root.Children.Add(Ui.Card(Ui.V(6, Ui.Text(T("Pas encore de score"), 16, bold: true),
                Ui.Text(T("Ajoute ou importe des identifiants pour les analyser."), 14, muted: true)), 22));
            Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
            return;
        }

        /* ---------- Robustesse globale ---------- */
        root.Children.Add(StrengthCard(report));

        /* ---------- Tuiles ---------- */
        var tiles = new Grid { ColumnSpacing = 14, RowSpacing = 14 };
        for (var c = 0; c < 3; c++) tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var red = Windows.UI.Color.FromArgb(0xFF, 0xE5, 0x48, 0x4D);
        var purple = Windows.UI.Color.FromArgb(0xFF, 0x8E, 0x5C, 0xE6);
        var grey = Windows.UI.Color.FromArgb(0xFF, 0x8A, 0x8F, 0x98);
        var amber = Windows.UI.Color.FromArgb(0xFF, 0xE0, 0x8A, 0x1E);
        void Tile(int count, string title, string desc, string glyph, Windows.UI.Color tint, string link, Action open)
        {
            if (count == 0) return;
            var n = tiles.Children.Count;
            if (n % 3 == 0) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var t = TileCard(count, title, desc, glyph, tint, link, open);
            Grid.SetRow(t, n / 3); Grid.SetColumn(t, n % 3);
            tiles.Children.Add(t);
        }
        void List(string title, string desc, List<string> ids, string kind) => ShowList(title, desc, ids, kind);
        var show = T("Afficher les éléments");
        if (!s.HasRecovery)
            Tile(1, T("Clé de récupération manquante"), T("Crée ton kit d'urgence. Sans clé de récupération, un mot de passe maître oublié est irrécupérable."), "", red, T("Configurer"), () => _shell.ShowSettings(T("Sécurité")));
        Tile(report.Breached.Count, T("Mots de passe compromis"), T("Mots de passe apparus dans des fuites de données. Change-les en priorité."), "", red, show, () => List(T("Mots de passe compromis"), "", report.Breached, "breached"));
        Tile(report.Reused.Count, T("Mots de passe réutilisés"), T("Mots de passe utilisés sur plusieurs sites. Remplace-les par des mots de passe uniques."), "", red, show, () => List(T("Mots de passe réutilisés"), "", report.Reused, "reused"));
        Tile(report.Weak.Count, T("Mots de passe faibles"), T("Mots de passe faciles à deviner. Remplace-les par des mots de passe robustes."), "", red, show, () => List(T("Mots de passe faibles"), "", report.Weak, "weak"));
        Tile(report.Insecure.Count, T("Sites non sécurisés"), T("Sites en http:// : ce que tu y saisis circule en clair."), "", red, show, () => List(T("Sites non sécurisés"), "", report.Insecure, "insecure"));
        Tile(report.Duplicates.Count, T("Doublons"), T("Éléments identiques. Supprime les doublons."), "", grey, show, () => List(T("Doublons"), "", report.Duplicates, "duplicate"));
        Tile(report.PasskeyAvailable.Count, T("Clés d'accès possibles"), T("Ces sites acceptent les passkeys, plus sûres que les mots de passe."), "", purple, show, () => List(T("Clés d'accès possibles"), "", report.PasskeyAvailable, "passkey"));
        Tile(report.TwoFactor.Count, T("2FA disponible"), T("Sites qui proposent la 2FA, pas encore configurée."), "", purple, show, () => List(T("2FA disponible"), "", report.TwoFactor, "twofa"));
        Tile(report.Expiring.Count, T("Expirent bientôt"), T("Cartes, pièces d'identité, documents ou clés expirés ou bientôt expirés."), "", amber, show, () => List(T("Expirent bientôt"), "", report.Expiring, "expiring"));
        Tile(report.Old.Count, T("Mots de passe anciens"), T("Inchangés depuis plus d'un an."), "", amber, show, () => List(T("Mots de passe anciens"), "", report.Old, "old"));
        // Dernière ligne incomplète (0.2.0) : la dernière tuile prend la place restante, plutôt qu'une carte seule
        // au milieu d'un grand vide.
        if (tiles.Children.Count % 3 != 0 && tiles.Children[^1] is Border lastTile)
        {
            Grid.SetColumnSpan(lastTile, 3 - (tiles.Children.Count - 1) % 3);
            if (lastTile.Child is Grid tg && tg.Children.OfType<Grid>().FirstOrDefault() is { } tb) tb.MinHeight = 0; // carte large : pas de vide en hauteur
        }
        if (tiles.Children.Count > 0) root.Children.Add(tiles);
        else root.Children.Add(Ui.Banner(T("Aucun problème détecté."), "good"));

        // Panneau de détail neuf à chaque construction (voir _detail), rouvert sur ce qu'il montrait.
        _detail = new StackPanel { Spacing = 8 };
        root.Children.Add(_detail);
        ReopenDetail(report);

        /* ---------- Alertes ignorées ---------- */
        if (report.Ignored.Count > 0)
        {
            var ignored = new HyperlinkButton { HorizontalAlignment = HorizontalAlignment.Right, Foreground = Theme.AccentText };
            ignored.Content = Ui.H(8, Ui.Icon("", 14, Theme.AccentText), new TextBlock { Text = T("Afficher les alertes ignorées ({0})", report.Ignored.Count), FontSize = Theme.Body });
            ignored.Click += (_, _) => ShowIgnored();
            root.Children.Add(ignored);
        }

        Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
    }

    /* ---------------- Cadran ---------------- */

    /// <summary>Cadran en arc de 270° : graduations, arc dégradé bleu jusqu'au score, repère triangulaire, score et appréciation.</summary>
    private static Grid Gauge(int? score, string label)
    {
        const double size = 190, cx = 95, cy = 95, r = 80;
        var c = new Canvas { Width = size, Height = size };
        static Windows.Foundation.Point P(double cx, double cy, double r, double deg) => new(cx + r * Math.Cos(deg * Math.PI / 180), cy + r * Math.Sin(deg * Math.PI / 180));
        Microsoft.UI.Xaml.Shapes.Path Arc(double from, double to, double radius, Brush brush, double thickness) => new()
        {
            Stroke = brush, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Data = new PathGeometry { Figures = { new PathFigure { StartPoint = P(cx, cy, radius, from), IsClosed = false, Segments = { new ArcSegment { Point = P(cx, cy, radius, to), Size = new Windows.Foundation.Size(radius, radius), SweepDirection = SweepDirection.Clockwise, IsLargeArc = to - from > 180 } } } } },
        };
        c.Children.Add(Arc(135, 405, r, Theme.Line, 14));
        var value = score ?? 0;
        if (score != null && value > 0)
        {
            var grad = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 1), EndPoint = new Windows.Foundation.Point(1, 0) };
            grad.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x7C, 0xC4, 0xF7), Offset = 0 });
            grad.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x0B, 0x6C, 0xF2), Offset = 0.6 });
            grad.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x2A, 0x3B, 0x8F), Offset = 1 });
            c.Children.Add(Arc(135, 135 + 270 * Math.Max(value, 1) / 100.0, r, grad, 14));
        }
        // Graduations
        for (var i = 0; i <= 30; i++)
        {
            var deg = 135 + 270.0 * i / 30;
            var a = P(cx, cy, r - 3, deg); var b = P(cx, cy, r + 3, deg);
            c.Children.Add(new Microsoft.UI.Xaml.Shapes.Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), StrokeThickness = 1 });
        }
        // Repère triangulaire à l'intérieur de l'arc, à la position du score
        if (score != null)
        {
            var deg = 135 + 270 * value / 100.0;
            var tip = P(cx, cy, r - 16, deg); var b1 = P(cx, cy, r - 30, deg - 6); var b2 = P(cx, cy, r - 30, deg + 6);
            c.Children.Add(new Microsoft.UI.Xaml.Shapes.Polygon { Points = { tip, b1, b2 }, Fill = Theme.Accent });
        }
        var g = new Grid { Width = size, Height = size };
        g.Children.Add(c);
        var text = Ui.V(0,
            new TextBlock { Text = score?.ToString(Culture) ?? "—", FontSize = Theme.TitleLarge, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontFamily = Theme.Display, Foreground = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Center },
            new TextBlock { Text = label, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 40, Foreground = Theme.Ink2, HorizontalAlignment = HorizontalAlignment.Center });
        text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(0, 12, 0, 0);
        g.Children.Add(text);
        AutomationProperties.SetName(g, score == null ? label : T("Score de sécurité : {0} sur 100, {1}", score.Value, label));
        return g;
    }

    /* ---------------- Robustesse globale ---------------- */
    private static Border StrengthCard(WatchtowerReport r)
    {
        var colors = new[] { "#1a9e0b", "#2fbf2f", "#86d93a", "#f5d623", "#f59e0b" };
        var bar = new Grid { Height = 16, ColumnSpacing = 3 };
        var total = Math.Max(1, r.StrengthBuckets.Sum());
        var legend = Ui.H(18);
        for (var i = 0; i < 5; i++)
        {
            var n = r.StrengthBuckets[i];
            if (n == 0) continue;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(n, total / 40.0), GridUnitType.Star) });
            var seg = new Border { CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Theme.Parse(colors[i])) };
            ToolTipService.SetToolTip(seg, $"{T(WatchtowerReport.BucketLabels[i])} : {n}");
            Grid.SetColumn(seg, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(seg);
            legend.Children.Add(Ui.H(6, new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Theme.Parse(colors[i])), VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = $"{T(WatchtowerReport.BucketLabels[i])} ({n})", FontSize = Theme.Caption, Foreground = Theme.Ink2 }));
        }
        return new Border
        {
            CornerRadius = Theme.RadiusCard, Background = Theme.CardBg, BorderBrush = Theme.Glass ? Theme.LayerStroke : Theme.Line2, BorderThickness = new Thickness(1), Padding = new Thickness(18, 16, 18, 16),
            Child = Ui.V(12, Ui.Text(T("Robustesse globale des mots de passe"), 17, bold: true), bar, legend),
        };
    }

    /* ---------------- Tuiles ---------------- */
    private static Border TileCard(int count, string title, string desc, string glyph, Windows.UI.Color tint, string link, Action open)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var body = new Grid { Padding = new Thickness(16, 14, 16, 14), MinHeight = 168 };
        body.Background = new LinearGradientBrush
        {
            StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
            GradientStops = { new GradientStop { Color = Windows.UI.Color.FromArgb(0x16, tint.R, tint.G, tint.B), Offset = 0 }, new GradientStop { Color = Windows.UI.Color.FromArgb(0x00, tint.R, tint.G, tint.B), Offset = 0.7 } },
        };
        // Gravité visible (0.2.0) : icône dans la couleur de la gravité, et pastille « Urgent / À faire / Conseil ».
        var tintBrush = new SolidColorBrush(tint);
        var icon = new FontIcon { Glyph = glyph, FontFamily = Theme.Icons, FontSize = 40, Foreground = Theme.HighContrast ? Theme.Ink : new SolidColorBrush(Windows.UI.Color.FromArgb(0xB0, tint.R, tint.G, tint.B)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0) };
        body.Children.Add(icon);
        var severity = tint.R > 0xD0 && tint.G < 0x60 ? T("Urgent") : tint.R > 0xD0 ? T("À faire") : tint.B > 0xD0 ? T("Conseil") : T("Rangement");
        var chip = Ui.Chip(severity, Theme.HighContrast ? Theme.Ink : tintBrush, Theme.HighContrast ? Theme.Transparent : Theme.Soft(tintBrush, 0x26));
        chip.HorizontalAlignment = HorizontalAlignment.Left;
        var number = Ui.H(10, new TextBlock { Text = count.ToString(Culture), FontSize = 40, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontFamily = Theme.Display, Foreground = Theme.Ink }, chip);
        chip.VerticalAlignment = VerticalAlignment.Center;
        var text = Ui.V(6,
            number,
            new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) },
            new TextBlock { Text = desc, FontSize = Theme.Caption, Foreground = Theme.Ink2, TextWrapping = TextWrapping.Wrap, LineHeight = 16 });
        body.Children.Add(text);
        g.Children.Add(body);
        var footContent = new Grid();
        footContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footContent.Children.Add(new TextBlock { Text = link, FontSize = Theme.Body, Foreground = Theme.AccentText });
        var arrow = Ui.Icon("", 14, Theme.AccentText); Grid.SetColumn(arrow, 1); footContent.Children.Add(arrow);
        var foot = new Button { Content = footContent, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(16, 11, 16, 12), CornerRadius = new CornerRadius(0, 0, 8, 8), BorderThickness = new Thickness(0, 1, 0, 0) };
        Ui.Paint(foot, Theme.Surface, Theme.Surface2, Theme.AccentText, Theme.Line);
        foot.Click += (_, _) => open();
        AutomationProperties.SetName(foot, $"{title} ({count}) : {link}");
        Grid.SetRow(foot, 1); g.Children.Add(foot);
        return new Border { CornerRadius = Theme.RadiusCard, Background = Theme.CardBg, BorderBrush = Theme.Glass ? Theme.LayerStroke : Theme.Line2, BorderThickness = new Thickness(1), Child = g };
    }

    /* ---------------- Listes ---------------- */
    private static string KindLabel(string kind) => kind switch
    {
        "breached" => T("Mots de passe compromis"), "reused" => T("Mots de passe réutilisés"), "weak" => T("Mots de passe faibles"),
        "insecure" => T("Sites non sécurisés"), "duplicate" => T("Doublons"), "passkey" => T("Clés d'accès possibles"),
        "twofa" => T("2FA disponible"), "expiring" => T("Expirent bientôt"), "old" => T("Mots de passe anciens"), _ => kind,
    };

    private Button ItemRow(string id, FrameworkElement? action)
    {
        var s = _host.Session!;
        var it = s.Get(id)!;
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(ShellView.ItemIcon(it, 32));
        var m = Ui.V(0, Ui.Text(it.Title, 14, bold: true, wrap: false), Ui.Text(it.Field("username").Length > 0 ? it.Field("username") : Ui.CategoryLabel(it.Category), 12.5, muted: true, wrap: false));
        m.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(m, 1); g.Children.Add(m);
        if (action != null) { action.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(action, 2); g.Children.Add(action); }
        var b = new Button { Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 10, 10, 10), CornerRadius = new CornerRadius(0), BorderThickness = new Thickness(0, 0, 0, 1) };
        Ui.Paint(b, Theme.Transparent, Theme.Surface2, Theme.Ink, Theme.Line);
        b.Click += (_, _) => _shell.OpenItem(id);
        AutomationProperties.SetName(b, it.Title);
        return b;
    }

    /// <summary>Liste du rapport qui correspond à une tuile.</summary>
    private static List<string>? IdsFor(WatchtowerReport r, string kind) => kind switch
    {
        "breached" => r.Breached, "reused" => r.Reused, "weak" => r.Weak, "insecure" => r.Insecure,
        "duplicate" => r.Duplicates, "passkey" => r.PasskeyAvailable, "twofa" => r.TwoFactor,
        "expiring" => r.Expiring, "old" => r.Old, _ => null,
    };

    /// <summary>Après une reconstruction (ex. « Ignorer »), réaffiche le détail ouvert avec les données à jour.</summary>
    private void ReopenDetail(WatchtowerReport report)
    {
        if (_detailShown is not { } shown) return;
        if (shown.Kind == "ignored")
        {
            if (report.Ignored.Count > 0) ShowIgnored(); else _detailShown = null;
            return;
        }
        if (IdsFor(report, shown.Kind) is { Count: > 0 } ids) ShowList(shown.Title, "", ids, shown.Kind);
        else _detailShown = null;
    }

    private void CloseDetail()
    {
        _detailShown = null;
        _detail.Children.Clear();
    }

    private void ShowList(string title, string desc, List<string> ids, string kind)
    {
        var s = _host.Session!;
        _detailShown = (title, kind);
        _detail.Children.Clear();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Ui.Text($"{title} ({ids.Count})", 15, bold: true));
        var close = Ui.IconButton("", T("Fermer"), CloseDetail, Theme.Ink2);
        Grid.SetColumn(close, 1); head.Children.Add(close);
        _detail.Children.Add(head);
        var box = new StackPanel();
        foreach (var id in ids.Where(i => s.Get(i) != null))
        {
            var it = s.Get(id)!;
            FrameworkElement? ignore = null;
            if (s.CanEdit(it.VaultId))
            {
                var b = new Button { Content = T("Ignorer"), Padding = new Thickness(10, 4, 10, 4), FontSize = Theme.Caption };
                ToolTipService.SetToolTip(b, T("Ne plus signaler ce problème pour cet élément"));
                var itemId = id;
                b.Click += (_, _) => _ = IgnoreAsync(s, itemId, kind, true);
                ignore = b;
            }
            // De l'alerte au changement pas à pas (0.4.4) : copier le nouveau, le changer sur le site, confirmer.
            if (kind is "breached" or "reused" or "weak" or "old" && s.CanEdit(it.VaultId))
            {
                var change = new Button { Content = it.Pending != null ? T("Reprendre") : T("Changer"), Padding = new Thickness(10, 4, 10, 4), FontSize = Theme.Caption };
                ToolTipService.SetToolTip(change, T("Changer ce mot de passe pas à pas"));
                var target = id;
                change.Click += (_, _) => StartRepairFor(target);
                ignore = ignore == null ? change : (FrameworkElement)Ui.H(8, change, ignore);
            }
            box.Children.Add(ItemRow(id, ignore));
        }
        _detail.Children.Add(Ui.Card(box, 0));
        _detail.StartBringIntoView();
        _ = desc;
    }

    private void ShowIgnored()
    {
        var s = _host.Session!;
        _detailShown = ("", "ignored"); // titre recalculé par ShowIgnored
        _detail.Children.Clear();
        _detail.Children.Add(Ui.Text(T("Alertes ignorées ({0})", _report.Ignored.Count), 15, bold: true));
        var box = new StackPanel();
        foreach (var (id, kind) in _report.Ignored.Where(x => s.Get(x.Id) != null))
        {
            var restore = new Button { Content = T("Ne plus ignorer"), Padding = new Thickness(10, 4, 10, 4), FontSize = Theme.Caption };
            restore.Click += (_, _) => _ = IgnoreAsync(s, id, kind, false);
            var right = Ui.H(10, Ui.Text(KindLabel(kind), 12.5, muted: true), restore);
            box.Children.Add(ItemRow(id, right));
        }
        _detail.Children.Add(Ui.Card(box, 0));
        _detail.StartBringIntoView();
    }

    private async Task IgnoreAsync(VaultSession s, string id, string kind, bool ignored)
    {
        await _host.VaultAsync(() => s.SetAlertIgnored(id, kind, ignored));
        Rebuild();
    }

}
