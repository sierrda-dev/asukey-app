using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Vault;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Accueil (1.0.1, comme sur iPhone et iPad) : la pilule de Suki avec une phrase utile, les champs épinglés à copier d'un
/// clic, puis une carte par rubrique, à replier. Les coffres sont déjà dans la barre latérale. Un seul conseil, en bas.
/// </summary>
internal sealed partial class HomeView : Grid
{
    private const double Gap = 14, Side = 28, Widest = 1320, FaceSize = 28, PillHeight = 68;

    private readonly AppHost _host;
    private readonly ShellView _shell;
    private readonly MainWindow _window;
    private readonly StackPanel _body = new() { Spacing = Gap };
    private readonly Grid _head = new() { ColumnSpacing = 24, RowSpacing = 6 };
    private readonly TextBlock _title;
    private readonly SukiPill _suki = new();
    private readonly List<Action> _codes = [];
    private readonly Dictionary<string, FrameworkElement> _places = []; // blocs et lignes à suivre d'un affichage à l'autre
    private DispatcherTimerSlim? _clock;
    private int _columns = 3;
    private bool _stacked;

    private VaultSession S => _host.Session!;
    private HomeLayout Layout => _host.Settings.Home;
    private bool HasFace => _host.Settings.Suki != Suki.Never;

    public HomeView(AppHost host, ShellView shell, MainWindow window)
    {
        _host = host; _shell = shell; _window = window;
        Background = Theme.Glass ? Theme.Transparent : Theme.Surface; // sur Mica : la couche de contenu de la fenêtre, comme les autres pages

        _title = Ui.Heading(T("Accueil"));
        _title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
        _head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _head.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _suki.Pill.MinHeight = PillHeight; _suki.Pill.CornerRadius = Theme.Pill(PillHeight);
        _suki.Fold = () => _shell.FoldSuki(true);
        _suki.Wear(HasFace ? Mood.Calm : null, FaceSize, 22);
        SetColumn(_suki, 1);
        _head.Children.Add(_title); _head.Children.Add(_suki);

        var page = new StackPanel { Spacing = 20, MaxWidth = Widest, Padding = new Thickness(Side, 14, Side, 44), Children = { _head, _body } };
        // Dans une grille, comme les autres pages : posée seule, elle se décalait et sortait à droite dès que la fenêtre dépassait sa largeur maximale.
        var viewer = new ScrollViewer { Content = new Grid { Children = { page } } };
        Children.Add(SlimScroll.Wrap(viewer));
#if CAPTURES
        CaptureBare = () => { ((Grid)viewer.Content).Children.Clear(); viewer.Content = page; };
#endif
        SizeChanged += (_, e) => Fit(e.NewSize.Width);
        Loaded += (_, _) => { if (!_shell.HomeShown) { _shell.HomeShown = true; Unfold(); } Arrive(); RunClock(); };
        Unloaded += (_, _) => { _clock?.Stop(); _clock = null; };
        Fit(1000);
        Refresh();
    }

    /// <summary>Les données ou l'analyse de la Sentinelle ont changé.</summary>
    public void Refresh()
    {
        if (_host.Session == null) return;
        _suki.Visibility = _shell.SukiFolded ? Visibility.Collapsed : Visibility.Visible;
        FillPill();
        BuildBody();
    }

    /// <summary>Colonnes et place de la pilule selon la largeur de la page.</summary>
    private void Fit(double width)
    {
        if (width <= 0) return;
        var room = Math.Min(width, Widest) - 2 * Side;
        var stacked = room < 860;
        _suki.Width = stacked ? Math.Max(200, room) : 680;
        if (stacked != _stacked)
        {
            _stacked = stacked;
            SetRow(_suki, stacked ? 1 : 0); SetColumn(_suki, stacked ? 0 : 1); SetColumnSpan(_suki, stacked ? 2 : 1);
        }
        var columns = room < 560 ? 1 : room < 860 ? 2 : 3;
        if (columns == _columns) return;
        _columns = columns;
        if (_body.Children.Count > 0) BuildBody(glide: false);
    }

#if CAPTURES
    /// <summary>Bords gauche et droit de ce que la page affiche.</summary>
    internal (double Left, double Right) CaptureEdges()
    {
        var left = _body.TransformToVisual(this).TransformPoint(default).X;
        return (left, left + _body.ActualWidth);
    }

    /// <summary>L'ancienne structure, page posée seule dans la zone qui défile.</summary>
    internal Action CaptureBare { get; }
#endif

    /* ================= Suki ================= */

    private void FillPill()
    {
        var advice = _shell.HomeAdvice();
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock Line(string text, double size, bool strong) => new()
        {
            Text = text, FontSize = size, Foreground = Theme.PillInk, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var text = Ui.V(1, Line(advice.Title, 16, true), Line(advice.Detail, Theme.Caption, false));
        text.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(text.Children[0], (HasFace ? "Suki. " : "") + advice.Title);
        g.Children.Add(text);
        var buttons = Ui.H(4);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        var ask = Suki.PillButton(T("Demander"), () => _window.Pill.Call(null), main: false);
        ToolTipService.SetToolTip(ask, (HasFace ? T("Demande à Suki") : T("Demande quelque chose")) + Shortcut());
        buttons.Children.Add(ask);
        if (advice is { Action: { } label, Go: { } go }) buttons.Children.Add(Suki.PillButton(label, go));
        if (HasFace) buttons.Children.Add(Suki.FoldButton(() => _shell.FoldSuki(true)));
        SetColumn(buttons, 1); g.Children.Add(buttons);
        _suki.Pill.Padding = new Thickness(HasFace ? _suki.Room : 26, 8, 12, 8);
        _suki.Pill.Child = g;
    }

    private string Shortcut() => _host.Settings.QuickAccessHotKey is { Length: > 0 } keys ? $" ({keys.Replace("Shift", T("Maj"), StringComparison.Ordinal).Replace("Space", T("Espace"), StringComparison.Ordinal)})" : "";

    /// <summary>À l'ouverture du coffre, une seule fois : les champs épinglés se posent un à un, puis les cartes.</summary>
    private void Unfold()
    {
        var delay = 60;
        foreach (var block in _body.Children.OfType<FrameworkElement>())
        {
            if (block.Tag is "pins" && block is Grid pins)
                foreach (var pin in pins.Children) { Motion.Enter(pin, 360, 26, delay); delay += 55; }
            else { Motion.Enter(block, 360, 18, delay); delay += 70; }
        }
    }

    /// <summary>Elle arrive du premier démarrage, ou revient des réglages : elle sourit, puis se remet à surveiller.</summary>
    private void Arrive()
    {
        if (_suki.Face is not { } face || _shell.SukiFolded) { _window.Suki.TakeReturn(); return; }
        UpdateLayout();
        if (_window.Suki.TakeReturn()) Motion.Pop(_suki, open: true, 60, fromLeft: true);
        else if (!_window.Suki.LandOn(face, _window.Root)) return;
        if (Motion.Enabled) _ = FaceForAsync(Mood.Happy, 1300);
    }

    private int _turn;

    private async Task FaceForAsync(Mood mood, int ms)
    {
        if (_suki.Face is not { } face) return;
        var turn = ++_turn;
        face.Set(mood);
        await Task.Delay(ms);
        if (turn == _turn) face.Set(Mood.Calm);
    }

    /* ================= Rubriques ================= */

    private void BuildBody(bool glide = true)
    {
        var before = _places.ToDictionary(p => p.Key, p => p.Value.ActualOffset);
        _places.Clear(); FillBody();
        if (glide && IsLoaded && before.Count > 0 && Motion.Enabled) Settle(before);
    }

    /// <summary>
    /// Ce qui était déjà là glisse jusqu'à sa nouvelle place (1.0.1), ce qui est nouveau apparaît. Chaque place est comptée
    /// dans son bloc : une ligne ne bouge pas deux fois quand sa carte se déplace.
    /// </summary>
    private void Settle(Dictionary<string, System.Numerics.Vector3> before)
    {
        UpdateLayout();
        foreach (var (key, e) in _places)
        {
            if (!before.TryGetValue(key, out var old)) Motion.Enter(e, Motion.PageMs, 0, 60);
            else if (System.Numerics.Vector3.Distance(old, e.ActualOffset) > 1) Motion.Move(e, old - e.ActualOffset);
        }
    }

    private void FillBody()
    {
        _body.Children.Clear(); _codes.Clear();
        foreach (var draft in _shell.DraftBanners()) _body.Children.Add(draft);
        if (!S.Items.Any(i => i.DeletedAt == null)) { _body.Children.Add(Empty()); return; }

        var any = false;
        foreach (var section in Layout.Visible)
        {
            var block = section == HomeLayout.Pinned ? (FrameworkElement?)Pins() : Card(section);
            if (block == null) continue;
            any = true;
            _places[section] = block;
            _body.Children.Add(block);
        }
        if (!any) _body.Children.Add(Ui.Text(T("Tes favoris et les éléments que tu ouvres apparaîtront ici."), Theme.Body, muted: true));
        if (Tip() is { } tip) _body.Children.Add(tip);

        var custom = Ui.Subtle(T("Personnaliser l'accueil"), () => _host.Run(CustomizeAsync()), "\uE70F");
        custom.HorizontalAlignment = HorizontalAlignment.Left; custom.Margin = new Thickness(-6, 0, 0, 0);
        _body.Children.Add(custom);
        foreach (var update in _codes) update();
        if (IsLoaded) RunClock();
    }

    /// <summary>Des blocs de même largeur, sur autant de colonnes que la page en contient.</summary>
    private static Grid Tiles(IReadOnlyList<FrameworkElement> tiles, int columns, double gapX, double gapY)
    {
        var g = new Grid { ColumnSpacing = gapX, RowSpacing = gapY };
        for (var c = 0; c < columns; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < (tiles.Count + columns - 1) / columns; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < tiles.Count; i++) { SetColumn(tiles[i], i % columns); SetRow(tiles[i], i / columns); g.Children.Add(tiles[i]); }
        return g;
    }

    internal static (string Title, string Glyph) NameOf(string section) => section switch
    {
        HomeLayout.Pinned => (T("Champs épinglés"), "\uE718"),
        HomeLayout.Favorites => (T("Favoris"), "\uE734"),
        HomeLayout.Recent => (T("Récents"), "\uE823"),
        HomeLayout.Frequent => (T("Souvent utilisés"), "\uE945"),
        _ => (T("Créés récemment"), "\uE710"),
    };

    private Border? Card(string section)
    {
        var items = Layout.Items(section, S.Items, _columns == 1 ? 4 : 6);
        if (items.Count == 0) return null;
        var tiles = items.Select(Row).ToList();
        for (var i = 0; i < tiles.Count; i++) { tiles[i].Tag = items[i].Id; _places[section + "/" + items[i].Id] = tiles[i]; }
        var rows = Tiles(tiles, _columns, 8, 2);
        if (section == HomeLayout.Favorites)
            _ = new DragSort(rows, tiles, _columns, order => { Layout.ArrangeFavorites(S.Items, order.Select(t => (string)t.Tag).ToList()); _host.SaveSettings(); });
        rows.Margin = new Thickness(8, 0, 8, 10);
        var panel = new Unroll(rows);
        var chevron = Ui.Icon("\uE70D", 12, Theme.AccentText); chevron.VerticalAlignment = VerticalAlignment.Center;
        var open = !Layout.Folded.Contains(section);
        if (open) panel.Toggle();
        Motion.Turn(chevron, open, 12);

        var (title, glyph) = NameOf(section);
        var star = section == HomeLayout.Favorites; // un seul éclat jaune ; le reste de la page est bleu
        var hue = Theme.AccentHue;
        var head = new Grid { ColumnSpacing = 12 };
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) head.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        head.Children.Add(new Border { Width = 32, Height = 32, CornerRadius = Theme.Pill(32), Background = star ? Theme.Spark : Theme.Solid(hue), Child = Ui.Icon(glyph, 16, star ? Theme.OnSpark : Theme.OnAccentFill) });
        var name = new TextBlock { Text = title, FontSize = Theme.Body + 1, FontWeight = FontWeights.SemiBold, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center };
        SetColumn(name, 1); head.Children.Add(name);
        SetColumn(chevron, 2); head.Children.Add(chevron);
        var b = new Button
        {
            Content = head, MinHeight = 56, Padding = new Thickness(16, 0, 20, 0), CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        AutomationProperties.SetName(b, title); AutomationProperties.SetHeadingLevel(b, AutomationHeadingLevel.Level2);
        AutomationProperties.SetItemStatus(b, open ? T("Déplié") : T("Replié"));
        b.Click += (_, _) =>
        {
            panel.Toggle(); Motion.Turn(chevron, panel.IsOpen, 12);
            AutomationProperties.SetItemStatus(b, panel.IsOpen ? T("Déplié") : T("Replié"));
            HomeLayout.Flip(Layout.Folded, section);
            _host.SaveSettings();
        };
        return new Border { Background = Theme.Wash(hue), BorderBrush = Theme.WashLine(hue), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Child = new StackPanel { Children = { b, panel } } };
    }

    private Button Row(VaultItem it)
    {
        var id = it.Id;
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = ShellView.ItemIcon(it, 36); icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var name = it.Title.Length > 0 ? it.Title : Ui.CategoryLabel(it.Category);
        var detail = RowView.SubtitleOf(it);
        var text = Ui.V(0, One(name, Theme.Body, Theme.Ink, FontWeights.Medium), One(detail, Theme.Caption, Theme.Muted, FontWeights.Normal));
        text.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(text, 1); g.Children.Add(text);
        var b = new Button
        {
            Content = g, Height = 56, Padding = new Thickness(10, 0, 10, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, ContextFlyout = ItemMenus.ForRow(_host, _shell, it),
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        AutomationProperties.SetName(b, $"{name}, {detail}");
        b.Click += (_, _) => { if (!DragSort.Busy) _shell.OpenItem(id); };
        return b;
    }

    private static TextBlock One(string text, double size, Brush color, Windows.UI.Text.FontWeight weight) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap,
    };

    /* ================= Champs épinglés ================= */

    private Grid? Pins()
    {
        var pins = Layout.PinnedFields(S.Items);
        if (pins.Count == 0) return null;
        // Quelques champs : ils se partagent la largeur, sans devenir démesurés.
        var columns = _columns == 1 ? 2 : Math.Max(_columns, Math.Min(4, pins.Count));
        var fields = pins.Select(p => Pin(p.Item, p.Field, p.Value, p.Custom)).ToList();
        for (var i = 0; i < pins.Count; i++) { var key = HomeLayout.PinOf(pins[i].Item.Id, pins[i].Field); fields[i].Tag = key; _places[key] = fields[i]; }
        var tiles = Tiles(fields, columns, Gap, Gap);
        tiles.Tag = "pins";
        _ = new DragSort(tiles, fields, columns, order => { HomeLayout.Arrange(Layout.Pins, order.Select(t => (string)t.Tag).ToList()); _host.SaveSettings(); });
        return tiles;
    }

    /// <summary>Un champ épinglé : un clic copie la valeur, ou le code 2FA du moment.</summary>
    private Button Pin(VaultItem it, string field, string value, CustomField? custom)
    {
        var def = custom == null ? FieldDefs.For(it.Category).FirstOrDefault(d => d.Key == field) : null;
        var totp = custom?.Type == "totp" || def?.Kind == FieldKind.Totp;
        var secret = custom?.Type is "secret" or "totp" || (def != null && FieldDefs.IsSecret(def));
        var label = custom != null ? (custom.Label.Length > 0 ? custom.Label : T("Champ")) : totp ? T("Code 2FA") : def?.Label ?? field;

        var icon = ShellView.ItemIcon(it, 24); icon.VerticalAlignment = VerticalAlignment.Center;
        var top = new Grid { ColumnSpacing = 9 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var name = One(it.Title, Theme.Caption + 1, Theme.PinInk, FontWeights.SemiBold); name.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(name, 1); top.Children.Add(icon); top.Children.Add(name);

        var shown = One(it.Category == Categories.Card && field == "number" && value.Length >= 4 ? "•••• " + value[^4..] : secret ? "••••••••••" : value, 16, Theme.PinInk, FontWeights.Normal);
        var current = value;
        Grid? time = null;
        FrameworkElement line = shown;
        if (totp)
        {
            var digits = new RollText(() => One("", 18, Theme.PinInk, FontWeights.SemiBold));
            shown.Visibility = Visibility.Collapsed;
            line = new Grid { Children = { digits, shown } };
            // Le temps qui reste au code, en jaune : il se vide vers la gauche.
            var rest = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }; var gone = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
            time = new Grid { Height = 4, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, ColumnDefinitions = { rest, gone }, Children = { new Border { Background = Theme.Spark, CornerRadius = new CornerRadius(2) } } };
            _codes.Add(() =>
            {
                try
                {
                    (current, var left) = Totp.Generate(value);
                    digits.Text = current.Length == 6 ? current[..3] + " " + current[3..] : current;
                    var part = Math.Clamp((double)left / Totp.Parse(value).Period, 0, 1);
                    rest.Width = new GridLength(part, GridUnitType.Star); gone.Width = new GridLength(1 - part, GridUnitType.Star);
                }
                catch (FormatException) { current = ""; digits.Visibility = Visibility.Collapsed; shown.Visibility = Visibility.Visible; shown.Text = T("Clé 2FA invalide"); time.Visibility = Visibility.Collapsed; }
            });
        }
        var bottom = new Grid { ColumnSpacing = 6 };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.Children.Add(Ui.V(2, One(label, Theme.Caption, Theme.PinInk, FontWeights.Normal), line));
        var copy = new CopyMark(_host, "\uE8C8", Theme.PinInk, Theme.HighContrast ? Theme.PinInk : Theme.Spark) { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -5, -2) };
        SetColumn(copy, 1); bottom.Children.Add(copy);

        var face = new Grid { Children = { Ui.V(10, top, bottom) } };
        if (time != null) { time.Margin = new Thickness(0, 0, 0, -9); face.Children.Add(time); }
        var b = new Button
        {
            Content = face, Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Paint(b, Theme.PinFill, Theme.PinHover, Theme.PinInk, Theme.HighContrast ? Theme.PinInk : Theme.Transparent);
        AutomationProperties.SetName(b, T("Copier {0}", $"{label} · {it.Title}"));
        ToolTipService.SetToolTip(b, T("Copier"));
        b.Click += (_, _) =>
        {
            if (current.Length == 0 || DragSort.Busy) return;
            var before = _host.CopyCount;
            _host.Copy(current, it, totp ? "totp" : custom != null ? "custom:" + label : field, label);
            if (_host.CopyCount != before) copy.Done();
        };
        var menu = new MenuFlyout();
        void Add(string text, string glyph, Action run) { var m = new MenuFlyoutItem { Text = text, Icon = Ui.Icon(glyph) }; m.Click += (_, _) => run(); menu.Items.Add(m); }
        Add(T("Ouvrir la fiche"), "\uE8A7", () => _shell.OpenItem(it.Id));
        if (current.Length is > 0 and <= 64)
            Add(T("Afficher en grand"), "\uE8A3", () => { _host.Session?.LogAccess("large_type", it, field); LargeTypeWindow.Show(_host, $"{it.Title} · {label}", current); });
        Add(T("Retirer de l'accueil"), "\uE020", () => { Layout.TogglePin(it.Id, field); _host.SaveSettings(); BuildBody(); });
        b.ContextFlyout = menu;
        return b;
    }

    private void RunClock()
    {
        if (_codes.Count == 0) { _clock?.Stop(); _clock = null; return; }
        _clock ??= new DispatcherTimerSlim(DispatcherQueue, TimeSpan.FromSeconds(1), () => { foreach (var update in _codes) update(); });
    }

    /* ================= Coffre vide, conseil ================= */

    private StackPanel Empty()
    {
        var panel = Ui.V(8, Ui.Heading(T("Ton coffre est vide"), 18), Ui.Text(T("Crée un élément ou importe tes mots de passe depuis un autre gestionnaire."), Theme.Body, muted: true),
            Ui.H(8, Ui.Button(T("Nouvel élément"), () => _host.Run(_shell.NewItemPickerAsync()), accent: true, glyph: "\uE710"), Ui.Button(T("Importer"), () => _shell.ShowSettings(T("Importer et exporter")), glyph: "\uE896")));
        foreach (var c in panel.Children.OfType<FrameworkElement>()) c.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.OfType<StackPanel>().Last().Margin = new Thickness(0, 10, 0, 0);
        panel.Margin = new Thickness(0, 90, 0, 0);
        return panel;
    }

    /// <summary>Le seul conseil de l'accueil : connecter le navigateur, tant que ce n'est pas fait. Fermé, il ne revient pas.</summary>
    private Grid? Tip()
    {
        if (Layout.TipClosed || !_host.Settings.BrowserBridge || _host.Settings.Browsers.Count > 0) return null;
        TextBlock Line(string text, double size, bool strong) => new() { Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Theme.IdInk, TextWrapping = TextWrapping.Wrap };
        var go = Suki.PillButton(T("Connecter…"), () => _host.Run(ConnectAsync()));
        if (!Theme.HighContrast) Ui.Paint(go, Theme.White, new SolidColorBrush(Theme.Parse("#E9E4FF")), new SolidColorBrush(Theme.Parse("#3A2AA8")));
        go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new Thickness(0, 10, 0, 0);
        var text = Ui.V(4, Line(HasFace ? T("Le conseil de Suki") : T("Conseil"), Theme.Caption, true), Line(T("Connecte ton navigateur pour remplir tes identifiants automatiquement."), Theme.BodyLarge, true), go);
        text.Margin = new Thickness(22, 18, HasFace ? 190 : 60, 20);
        var g = new Grid { Background = Theme.HighContrast ? Theme.PillFill : Theme.IdFill, CornerRadius = new CornerRadius(20), Children = { text } };
        if (HasFace) g.Children.Add(new SukiFace(64, Mood.Happy, bare: true) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 64, 18) });
        var close = new Button { Content = Ui.Icon("\uE711", 12), Width = 36, Height = 36, Padding = new Thickness(0), CornerRadius = Theme.Pill(36), BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6) };
        Ui.Paint(close, Theme.Transparent, Theme.Soft(Theme.White, 0x2E), Theme.IdInk);
        AutomationProperties.SetName(close, T("Ne plus afficher ce conseil")); ToolTipService.SetToolTip(close, T("Ne plus afficher ce conseil"));
        close.Click += (_, _) => { Layout.TipClosed = true; _host.SaveSettings(); BuildBody(); };
        g.Children.Add(close);
        return g;
    }

    private async Task ConnectAsync()
    {
        await ExtensionsDialog.ShowAsync(_host);
        if (_host.Session != null) BuildBody();
    }

    /* ================= Personnaliser ================= */

    private async Task CustomizeAsync()
    {
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            var visible = Layout.Order;
            foreach (var section in visible.ToList())
            {
                var (title, _) = NameOf(section);
                var on = Ui.Toggle(!Layout.Hidden.Contains(section), _ => { HomeLayout.Flip(Layout.Hidden, section); BuildBody(); });
                list.Children.Add(Line(title, visible, section, on));
            }
            var pins = Layout.PinnedFields(S.Items);
            var note = Ui.Text(pins.Count == 0 ? T("Pour copier un champ depuis l'accueil, ouvre une fiche, passe la souris sur le champ et clique sur l'épingle.") : T("Champs épinglés"), pins.Count == 0 ? Theme.Caption : Theme.Body, bold: pins.Count > 0, muted: pins.Count == 0);
            note.Margin = new Thickness(0, 18, 0, 4);
            list.Children.Add(note);
            foreach (var p in pins)
            {
                var pin = HomeLayout.PinOf(p.Item.Id, p.Field);
                var label = p.Custom?.Label ?? FieldDefs.For(p.Item.Category).FirstOrDefault(d => d.Key == p.Field)?.Label ?? p.Field;
                list.Children.Add(Line($"{p.Item.Title} · {label}", Layout.Pins, pin, Ui.IconButton("\uE020", T("Retirer de l'accueil"), () => { Layout.Pins.Remove(pin); Fill(); BuildBody(); })));
            }
            if (Layout.RecentItems.Count > 0)
            {
                var forget = Ui.Subtle(T("Oublier les éléments ouverts récemment"), () => { Layout.ForgetViewed(); Fill(); BuildBody(); });
                forget.HorizontalAlignment = HorizontalAlignment.Left; forget.Margin = new Thickness(-10, 12, 0, 0);
                list.Children.Add(forget);
            }
        }
        Grid Line(string text, List<string> order, string key, FrameworkElement end)
        {
            var arrows = Ui.H(0);
            foreach (var (glyph, name, by) in new[] { ("\uE70E", T("Monter"), -1), ("\uE70D", T("Descendre"), 1) })
            {
                var b = Ui.IconButton(glyph, name, () => { if (HomeLayout.Move(order, key, by)) { Fill(); BuildBody(); } }, Theme.Ink2);
                AutomationProperties.SetName(b, $"{name} · {text}");
                b.IsEnabled = by < 0 ? order.IndexOf(key) > 0 : order.IndexOf(key) < order.Count - 1;
                arrows.Children.Add(b);
            }
            var g = new Grid { ColumnSpacing = 12, MinHeight = 48 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name0 = One(text, Theme.Body, Theme.Ink, FontWeights.Normal); name0.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(name0);
            SetColumn(arrows, 1); arrows.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(arrows);
            end.VerticalAlignment = VerticalAlignment.Center; AutomationProperties.SetName(end, text);
            SetColumn(end, 2); g.Children.Add(end);
            return g;
        }
        Fill();
        await Dialogs.ShowAsync(new ContentDialog { Title = T("Personnaliser l'accueil"), Content = Ui.DialogScroll(list, minWidth: 440), PrimaryButtonText = T("Terminer") });
        _host.SaveSettings();
    }

#if CAPTURES
    internal Task CaptureCustomizeAsync() => CustomizeAsync();
#endif
}
