using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Coffre ouvert :
/// barre latérale bleu nuit (compte, éléments, Watchtower, coffres, tags, archives) |
/// barre d'outils (précédent/suivant, recherche, aide, nouvel élément) au-dessus de la liste et de la fiche.
/// Raccourcis : Ctrl+F ou Ctrl+K rechercher, Ctrl+Maj+P mode présentation, Ctrl+N nouvel élément, Ctrl+L verrouiller, Alt+← / Alt+→, flèches dans la liste.
/// </summary>
public sealed partial class ShellView : Grid
{
    private const double TopHeight = 56;
    private readonly AppHost _host;
    private readonly MainWindow _window;

    // Barre latérale
    private readonly StackPanel _side = new() { Spacing = Theme.NavSpacing, Padding = new Thickness(10, 7, 10, 12) }; // 1re rubrique centrée sur l'en-tête de la liste (0.1.6)
    private readonly StackPanel _sideBottom = new() { Spacing = 4, Padding = new Thickness(10, 6, 10, 12) };
    private bool _vaultsOpen = true, _sharedOpen = true, _pinsOpen = true; // groupes de la barre latérale (0.4.2)

    // Barre d'outils
    public TextBox Search { get; } = new() { MaxWidth = 520, Height = 34, MinHeight = 34, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(34, 6, 10, 0), CornerRadius = new CornerRadius(4), FontSize = Theme.Body };
    private readonly Button _back, _forward;

    // Liste et fiche
    private readonly Border _main = new();
    private readonly Grid _browse = new();
    // Liste virtualisée (0.1.4) : seules les lignes visibles sont créées, puis recyclées en défilant.
    private readonly ItemsRepeater _repeater = new() { Layout = new StackLayout { Spacing = 2 }, Margin = new Thickness(10, 0, 10, 8) };
    private readonly ContentControl _emptyList = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ItemListFactory _factory;
    private FontIcon? _searchIcon;
    private Button? _presentingPill; // loupe de la recherche : prend la couleur du coffre ouvert (0.2.0)
    private List<object> _entries = [];
    private List<string> _itemIds = [];                       // éléments affichés, dans l'ordre
    private readonly Dictionary<string, int> _entryIndex = [];   // identifiant → position dans _entries
    private readonly ItemSearch _itemSearch = new(Ui.CategoryLabel); // recherche commune à toutes les apps (0.4.2)
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _searchTimer;
    private bool _reportDirty = true, _reportInFlight;
    private int _reportGeneration;
    private readonly ScrollViewer _rowsScroll = new();
    private readonly Button _categoryButton;
    private readonly Button _vaultChip = new() { Padding = new Thickness(10, 4, 8, 4), CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed }; // coffre en puce (0.4.2)
    private readonly StackPanel _drafts = new() { Spacing = 6, Padding = new Thickness(14, 0, 14, 6) };
    private readonly ContentControl _detail = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    // État
    private string _filter = "all";
    private string? _category;           // filtre « Toutes les catégories »
    private string _sort = "updated";    // updated (groupes par mois) | title | created
    private string? _selected;
    private WatchtowerReport? _report;
    private readonly List<DispatcherTimerSlim> _otpTimers = [];
    private readonly List<(string Filter, string? Selected)> _history = [];
    private int _historyIndex = -1;
    private bool _navigating;
    /// <summary>« Plus tard » sur le bandeau d'association navigateur : masqué jusqu'au prochain déverrouillage.</summary>
    private bool _browserHintDismissed;

    private VaultSession S => _host.Session!;
    private string Query => Search.Text.Trim();

    public ShellView(AppHost host, MainWindow window)
    {
        _host = host; _window = window;
        _factory = new ItemListFactory(IsRowSelected, () => _report, it => ItemMenus.ForRow(_host, this, it), OnRowClick, RowVaultColor);
        _repeater.ItemTemplate = _factory;
        // Transition de Windows 11 (0.1.9) : la fiche apparaît en glissant légèrement vers le haut à chaque élément ouvert
        // (désactivée d'elle-même quand Windows coupe les animations).
        // Changement de page : Sentinelle, Profil, Partage, Réglages et la liste entrent par un fondu court avec une
        // montée de quelques pixels (0.4.2, Views/Motion.cs ; avant : glissement de 16 px des transitions de thème). Voir ShowMain.
        _sideCol = new ColumnDefinition { Width = new GridLength(SideWidth) };
        ColumnDefinitions.Add(_sideCol);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(TopHeight) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RequestedTheme = ElementTheme.Default;
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // pas d'infobulle « Ctrl+F » flottante

        /* ---------- Fonds (0.1.6, Fluent) : barre latérale et barre d'outils posées sur le fond Mica de la fenêtre ;
           liste et fiche sur une couche claire translucide, coin en haut à gauche arrondi. Sans Mica : fonds unis. ---------- */
        var sideBg = new Border { Background = Theme.SideBg, BorderBrush = Theme.SideLine, BorderThickness = new Thickness(0, 0, Theme.Glass ? 0 : 1, 0) };
        Grid.SetRowSpan(sideBg, 2);
        if (!Theme.Glass) _sideParts.Add(sideBg);
        if (Theme.Glass) Grid.SetColumnSpan(sideBg, 2); // fond translucide : barre latérale et barre du haut forment un seul bloc
        Children.Add(sideBg);
        var mainBg = Theme.Glass
            ? new Border { Background = Theme.Layer, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1, 1, 0, 0), CornerRadius = Theme.RadiusLayer }
            : new Border { Background = Theme.Surface };
        if (Theme.Glass) _glassLayer = (Border)mainBg;
        Grid.SetColumn(mainBg, 1);
        if (Theme.Glass) Grid.SetRow(mainBg, 1); else Grid.SetRowSpan(mainBg, 2);
        Children.Add(mainBg);

        // Zone de déplacement de la fenêtre : toute la bande du haut (les contrôles restent cliquables).
        var drag = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        Grid.SetColumnSpan(drag, 2); Children.Add(drag);

        /* ---------- En-tête de la barre latérale : « Coffre » ⋮ ---------- */
        // Largeur fixe calée à droite (0.3.1) : quand la colonne se replie, la barre glisse vers la gauche au lieu de se tasser.
        var sideHead = new Grid { Padding = new Thickness(22, 0, 10, 0), Width = SideWidth, HorizontalAlignment = HorizontalAlignment.Right }; // logo aligné sur les icônes des rubriques
        sideHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sideHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var appName = new TextBlock { Text = "asukey", FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = Theme.Caption, Foreground = Theme.SideText, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        // Petit logo devant le nom (0.1.6), comme la barre de titre des apps de Windows 11.
        // 0.3.2 : la serrure seule, sans la tuile blanche (même image que la barre des tâches).
        var logoFile = Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-32_altform-unplated.png");
        if (File.Exists(logoFile))
        {
            appName.Margin = new Thickness(26, 0, 0, 0);
            sideHead.Children.Add(new Image { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(logoFile)) { DecodePixelWidth = 32 } });
        }
        sideHead.Children.Add(appName);
        var appMenu = SideIconButton("", T("Menu"));
        appMenu.Flyout = AppMenu();
        // Bouton du volet (0.3.1) : masque la barre latérale ; le même bouton revient en haut à gauche quand elle est masquée.
        var hidePane = SideIconButton("\uE89F", T("Masquer la barre latérale"));
        hidePane.Click += (_, _) => SetSidebarCollapsed(true);
        var headTools = Ui.H(2, appMenu, hidePane);
        headTools.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(headTools, 1); sideHead.Children.Add(headTools);
        Children.Add(sideHead);
        _sideParts.Add(sideHead);

        var sideBody = new Grid { Width = SideWidth, HorizontalAlignment = HorizontalAlignment.Right };
        sideBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sideBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sideBody.Children.Add(SlimScroll.Wrap(new ScrollViewer { Content = _side }));
        Grid.SetRow(_sideBottom, 1); sideBody.Children.Add(_sideBottom);
        Grid.SetRow(sideBody, 1); Children.Add(sideBody);
        _sideParts.Add(sideBody);

        /* ---------- Barre d'outils : ← → [ Rechercher… ] ...... Aide  [+ Nouvel élément] ---------- */
        var top = new Grid { Padding = new Thickness(14, 0, MainWindow.CaptionWidth / Theme.Zoom, 0), ColumnSpacing = 4 }; // boutons de la fenêtre, quelle que soit la taille de l'interface
        _topBar = top;
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // ⋮ et volet quand la barre latérale est masquée (0.3.1)
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _back = Ui.IconButton("", T("Précédent (Alt+←)"), () => GoHistory(-1), Theme.Ink2);
        _forward = Ui.IconButton("", T("Suivant (Alt+→)"), () => GoHistory(1), Theme.Ink2);
        var paneMenu = SideIconButton("", T("Menu"));
        paneMenu.Flyout = AppMenu();
        var showPane = SideIconButton("\uE8A0", T("Afficher la barre latérale"));
        showPane.Click += (_, _) => SetSidebarCollapsed(false);
        _paneTools.Children.Add(paneMenu); _paneTools.Children.Add(showPane);
        top.Children.Add(_paneTools);
        Grid.SetColumn(_back, 1); top.Children.Add(_back);
        Grid.SetColumn(_forward, 2); top.Children.Add(_forward);
        Search.PlaceholderText = T("Rechercher dans asukey");
        if (!Theme.Glass) { Search.BorderBrush = Theme.Line2; Search.Background = Theme.Surface; } // sur Mica : champ de recherche de Windows 11
        // Champ de recherche de Windows 11 (0.1.6) : raccourci « Ctrl+F » et loupe à droite, masqués pendant la saisie.
        // Encadré foncé bien visible (fond clair, contour gris foncé de 1 px, coins de 6 px), loupe à gauche.
        Search.Padding = new Thickness(34, 6, 60, 0);
        Search.CornerRadius = Theme.RadiusControl;
        Search.BorderThickness = new Thickness(1);
        var searchBorder = Theme.Soft(Theme.Ink, 0x8C);
        foreach (var k in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver" }) Search.Resources[k] = searchBorder;
        Search.Resources["TextControlBorderBrushFocused"] = Theme.Accent;
        foreach (var k in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) Search.Resources[k] = Theme.Surface;
        Search.BorderBrush = searchBorder; Search.Background = Theme.Surface;
        var searchIcon = _searchIcon = Ui.Icon("\uE721", 14, Theme.Ink2);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left; searchIcon.VerticalAlignment = VerticalAlignment.Center; searchIcon.Margin = new Thickness(12, 0, 0, 0); searchIcon.IsHitTestVisible = false;
        // Raccourci en touche de clavier (0.3.0), comme dans les menus de Windows 11 : fond léger, contour fin, coins de 4 px.
        var searchHint = new Border
        {
            Child = new TextBlock { Text = "Ctrl+F", FontSize = Theme.Caption, Foreground = Theme.Muted }, Padding = new Thickness(6, 1, 6, 2),
            CornerRadius = Theme.RadiusSmall, Background = Theme.Surface2, BorderBrush = Theme.Line2, BorderThickness = new Thickness(1),
        };
        searchHint.HorizontalAlignment = HorizontalAlignment.Right; searchHint.VerticalAlignment = VerticalAlignment.Center; searchHint.Margin = new Thickness(0, 0, 12, 0); searchHint.IsHitTestVisible = false;
        Search.TextChanged += (_, _) => searchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(Search, T("Rechercher (Ctrl+F)"));
        var searchBox = new Grid { Margin = new Thickness(10, 0, 16, 0), HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 520, Children = { Search, searchIcon, searchHint } };
        searchBox.HorizontalAlignment = HorizontalAlignment.Stretch; searchBox.Width = double.NaN; // jusqu'à 520 px puis centrée, comme la recherche des apps de Windows 11 (0.1.6)
        Search.HorizontalAlignment = HorizontalAlignment.Stretch;
        Search.MinWidth = 260;
        Grid.SetColumn(searchBox, 3); top.Children.Add(searchBox);
        InitSuggestions(searchBox);
        // Aide (0.3.1) : lien texte « Aide » dans la couleur d'accent, sans cadre, à gauche de « Nouvel élément ».
        var help = new Button
        {
            Content = new TextBlock { Text = T("Aide"), FontSize = Theme.Body }, Height = 32, MinHeight = 32, Padding = new Thickness(10, 0, 10, 1),
            CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        Ui.Paint(help, Theme.Transparent, Theme.Hover, Theme.AccentText);
        help.Click += (_, _) => _ = GuideDialog.ShowAsync();
        ToolTipService.SetToolTip(help, T("Aide (F1)"));
        AutomationProperties.SetName(help, T("Aide"));
        // Mode présentation (0.2.0) : rappel bien visible en haut, un clic pour en sortir.
        // Même forme que « Nouvel élément », en orange comme le contour de la fenêtre ; la croix arrête le mode.
        var pillInk = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x1F, 0x14, 0x00));
        SolidColorBrush PillAmber(byte r, byte g, byte b) => new(Windows.UI.Color.FromArgb(0xFF, r, g, b));
        FontIcon PillGlyph(string g, double size) => new() { Glyph = g, FontSize = size, FontFamily = Theme.Icons, Foreground = pillInk, VerticalAlignment = VerticalAlignment.Center };
        _presentingPill = Ui.Button(T("Mode présentation"), () => _host.SetPresenting(false), accent: true);
        _presentingPill.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center,
            Children = { PillGlyph("\uE7F4", 14), new TextBlock { Text = T("Mode présentation"), Foreground = pillInk, VerticalAlignment = VerticalAlignment.Center }, PillGlyph("\uE711", 10) },
        };
        _presentingPill.Height = 32; _presentingPill.MinHeight = 32; _presentingPill.Margin = new Thickness(0, 0, 4, 0); _presentingPill.VerticalAlignment = VerticalAlignment.Center;
        _presentingPill.Visibility = _host.Presenting ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (pillKey, pillBrush) in new[] { ("AccentButtonBackground", PillAmber(0xF5, 0x9E, 0x0B)), ("AccentButtonBackgroundPointerOver", PillAmber(0xF7, 0xAD, 0x2E)), ("AccentButtonBackgroundPressed", PillAmber(0xD9, 0x8A, 0x06)),
                     ("AccentButtonForeground", pillInk), ("AccentButtonForegroundPointerOver", pillInk), ("AccentButtonForegroundPressed", pillInk),
                     ("AccentButtonBorderBrush", PillAmber(0xF5, 0x9E, 0x0B)), ("AccentButtonBorderBrushPointerOver", PillAmber(0xF7, 0xAD, 0x2E)), ("AccentButtonBorderBrushPressed", PillAmber(0xD9, 0x8A, 0x06)) })
            _presentingPill.Resources[pillKey] = pillBrush;
        ToolTipService.SetToolTip(_presentingPill, T("Secrets masqués, asukey visible dans les partages d'écran. Cliquer pour quitter (Ctrl+Maj+P)."));
        var helpArea = Ui.H(4, _presentingPill, help);
        helpArea.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(helpArea, 4); top.Children.Add(helpArea);
        _help = help;
        var newItem = _newItem = Ui.Button(T("Nouvel élément"), () => _ = NewItemPickerAsync(), accent: true, glyph: "");
        newItem.Height = 32; newItem.MinHeight = 32; newItem.Margin = new Thickness(8, 0, 14, 0);
        ToolTipService.SetToolTip(newItem, T("Nouvel élément (Ctrl+N)"));
        Grid.SetColumn(newItem, 5); top.Children.Add(newItem);
        Grid.SetColumn(top, 1); Children.Add(top);

        /* ---------- Liste | fiche ---------- */
        _browse.ColumnDefinitions.Add(_listCol);
        _browse.ColumnDefinitions.Add(_detailCol);
        var listPane = _listPane = new Grid { BorderBrush = Theme.Divider, BorderThickness = new Thickness(0, 0, 1, 0) }; // séparation nette liste | fiche (0.3.1)
        listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // titre de la vue, barre latérale masquée (0.3.1)
        listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        listPane.Children.Add(_listTitle);
        var listHead = new Grid { Padding = new Thickness(14, 0, 10, 0), Height = Theme.HeaderHeight, ColumnSpacing = 2 };
        listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _categoryButton = new Button { Padding = new Thickness(6, 6, 8, 6), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        Ui.Paint(_categoryButton, Theme.Transparent, Theme.Hover, Theme.Ink);
        // Filtres de la liste (0.4.2) : catégorie, puis le coffre ouvert en puce qu'on retire d'un clic.
        _vaultChip.Click += (_, _) => Navigate("all");
        listHead.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { _categoryButton, _vaultChip } });
        var find = Ui.IconButton("", T("Rechercher dans la liste (Ctrl+F)"), FocusSearch, Theme.Ink2);
        find.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(find, 1); listHead.Children.Add(find);
        var sort = Ui.IconButton("", T("Trier"), () => { }, Theme.Ink2);
        sort.Flyout = SortMenu();
        sort.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(sort, 2); listHead.Children.Add(sort);
        Grid.SetRow(listHead, 1); listPane.Children.Add(listHead);
        Grid.SetRow(_drafts, 2); listPane.Children.Add(_drafts);
        _rowsScroll.Content = new StackPanel { Children = { _emptyList, _repeater } };
        var rowsHost = SlimScroll.Wrap(_rowsScroll);
        Grid.SetRow(rowsHost, 3); listPane.Children.Add(rowsHost); // barre de défilement fine (0.3.1)
        _browse.Children.Add(listPane);
        WatchListFocus(listPane);
        var detailHost = BuildDetailHost(); // fiche, avec « ← liste » en fenêtre étroite (0.4.1)
        Grid.SetColumn(detailHost, 1); _browse.Children.Add(detailHost);
        _repeater.KeyDown += OnListKey;
        AutomationProperties.SetName(_repeater, T("Éléments"));
        Grid.SetColumn(_main, 1); Grid.SetRow(_main, 1); Children.Add(_main);

        _window.SetDragRegion(drag, appMenu, hidePane, paneMenu, showPane, _back, _forward, Search, helpArea, help, _presentingPill, newItem);
        InitSidebarPane();
        InitNarrow(); // fenêtre étroite (0.4.1)

        // Recherche : la liste se met à jour 150 ms après la dernière frappe, pas à chaque lettre (0.1.4).
        var searchTimer = DispatcherQueue.CreateTimer();
        searchTimer.Interval = TimeSpan.FromMilliseconds(150); searchTimer.IsRepeating = false;
        searchTimer.Tick += (_, _) => { if (ReferenceEquals(_main.Child, _browse)) RefreshList(); };
        _searchTimer = searchTimer;
        Search.TextChanged += (sender, e) => { if (!ReferenceEquals(_main.Child, _browse)) Navigate("all"); else { searchTimer.Stop(); searchTimer.Start(); } };
        KeyboardAccelerators.Add(Accel(VirtualKey.F, VirtualKeyModifiers.Control, FocusSearch));
        KeyboardAccelerators.Add(Accel(VirtualKey.K, VirtualKeyModifiers.Control, FocusSearch)); // même geste que dans les autres apps
        KeyboardAccelerators.Add(Accel(VirtualKey.N, VirtualKeyModifiers.Control, () => _ = NewItemPickerAsync()));
        KeyboardAccelerators.Add(Accel(VirtualKey.L, VirtualKeyModifiers.Control, () => _host.Lock()));
        KeyboardAccelerators.Add(Accel(VirtualKey.F1, VirtualKeyModifiers.None, () => _ = GuideDialog.ShowAsync()));
        KeyboardAccelerators.Add(Accel((VirtualKey)188, VirtualKeyModifiers.Control, ShowSettings)); // Ctrl+, : Réglages (0.1.6)
        KeyboardAccelerators.Add(Accel(VirtualKey.Q, VirtualKeyModifiers.Control, Quit));
        // Taille de l'interface (0.1.5.1) : Ctrl+= / Ctrl++ agrandit, Ctrl+− réduit, Ctrl+0 revient à 100 %.
        KeyboardAccelerators.Add(Accel((VirtualKey)187, VirtualKeyModifiers.Control, () => Zoom(10)));
        KeyboardAccelerators.Add(Accel(VirtualKey.Add, VirtualKeyModifiers.Control, () => Zoom(10)));
        KeyboardAccelerators.Add(Accel((VirtualKey)189, VirtualKeyModifiers.Control, () => Zoom(-10)));
        KeyboardAccelerators.Add(Accel(VirtualKey.Subtract, VirtualKeyModifiers.Control, () => Zoom(-10)));
        KeyboardAccelerators.Add(Accel(VirtualKey.Number0, VirtualKeyModifiers.Control, () => Zoom(0)));
        KeyboardAccelerators.Add(Accel(VirtualKey.Left, VirtualKeyModifiers.Menu, () => GoHistory(-1)));
        KeyboardAccelerators.Add(Accel(VirtualKey.Right, VirtualKeyModifiers.Menu, () => GoHistory(1)));
        _host.DataChanged += OnDataChanged;
        _host.PresentingChanged += OnPresentingChanged;
        KeyboardAccelerators.Add(Accel(VirtualKey.P, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _host.SetPresenting(!_host.Presenting)));
        Unloaded += (_, _) => { _host.DataChanged -= OnDataChanged; _host.PresentingChanged -= OnPresentingChanged; StopOtpTimers(); _searchTimer?.Stop(); _reportGeneration++; };
        Loaded += async (_, _) =>
        {
            _window.RefreshRegions();
            // Liste des sites à clés d'accès (0.3.1) : mise à jour hebdomadaire en arrière-plan, puis nouvelle analyse.
            PasskeyList.Start(_host, DispatcherQueue, () =>
            {
                if (_host.Session == null) return;
                InvalidateReport();
                if (_selected != null && ReferenceEquals(_main.Child, _browse) && !BulkActive) Select(_selected, record: false);
            });
            if (S.MustChangePassword) await Dialogs.InfoAsync(T("Nouveau mot de passe requis"), T("Choisis un nouveau mot de passe maître dans Réglages › Sécurité."));
            if (_host.Policy.RequireWindowsHello && _host.Settings.HelloBlob == null && await WindowsHello.IsAvailableAsync()
                && await Dialogs.ConfirmAsync(null, T("Windows Hello"), T("Ton organisation exige Windows Hello pour déverrouiller asukey."), T("Activer Windows Hello")))
            {
                try { await _host.EnableHelloAsync(); }
                catch (Exception e) when (e is OperationCanceledException or NotSupportedException or InvalidOperationException) { await Dialogs.ErrorAsync(e.Message); }
            }
            if (!S.MustChangePassword && !_host.Settings.NavTipsShown)
            {
                await Task.Delay(800); // la barre latérale et la liste ont leur taille
                ShowNavTips();
            }
        };

        Navigate("all");
    }

    private static KeyboardAccelerator Accel(VirtualKey key, VirtualKeyModifiers mods, Action a)
    {
        var k = new KeyboardAccelerator { Key = key, Modifiers = mods };
        k.Invoked += (sender, e) => { e.Handled = true; a(); };
        return k;
    }

    /// <summary>Mode présentation activé ou arrêté : rappel en haut, fiche redessinée (secrets masqués ou non).</summary>
    private void OnPresentingChanged()
    {
        if (_presentingPill != null) _presentingPill.Visibility = _host.Presenting ? Visibility.Visible : Visibility.Collapsed;
        if (_selected != null && ReferenceEquals(_main.Child, _browse)) Select(_selected, record: false);
        _host.Notify(_host.Presenting ? T("Mode présentation : secrets masqués, asukey visible dans les partages d'écran.") : T("Mode présentation arrêté."));
    }

    private void OnDataChanged()
    {
        if (_host.Session == null) return;
        MarkReportDirty(); _expiring = null;
        BuildSidebar();
        if (ReferenceEquals(_main.Child, _browse))
        {
            RefreshList(); PruneMulti();
            if (BulkActive) { HighlightSelection(); ShowBulk(); } // actions groupées en cours (0.1.9)
            else { _multi.Clear(); if (_selected != null) Select(_selected, record: false); }
        }
        else if (_main.Child is SharingView sharing) sharing.Refresh();
    }

    public void FocusSearch() => Search.Focus(FocusState.Keyboard);

    /// <summary>Ouvre une rubrique (« sharing », « vault:… », « all »…) depuis une autre page (0.1.5.2).</summary>
    public void Go(string tag) => Navigate(tag);

    /// <summary>Ouvre le changement de mot de passe pas à pas pour un élément (0.4.4), depuis sa fiche ou une alerte.</summary>
    public void ChangePasswordGuided(string id)
    {
        Navigate("watchtower");
        if (_main.Child is WatchtowerView w) w.StartRepairFor(id);
    }

    /// <summary>Rapport Watchtower à jour, calculé tout de suite s'il le faut (page Watchtower).</summary>
    public WatchtowerReport Report()
    {
        if (_report == null || _reportDirty) { _report = Watchtower.Analyse(S.Items.Where(i => i.IsActive), _host.Breaches); _reportDirty = false; _reportGeneration++; _reportInFlight = false; }
        return _report;
    }

    /// <summary>Dernier rapport connu, éventuellement en cours de recalcul (liste, fiche, barre latérale) : jamais de gel.</summary>
    public WatchtowerReport? CurrentReport() { if (_reportDirty && !_reportInFlight) ScheduleReport(); return _report; }

    public void InvalidateReport() { MarkReportDirty(); _expiring = null; BuildSidebar(); }

    private void MarkReportDirty() { _reportDirty = true; ScheduleReport(); }

    /// <summary>
    /// Analyse Watchtower en arrière-plan (0.1.4) : ~0,2 s pour 2 000 éléments, qui gelaient l'interface après chaque
    /// enregistrement. Le résultat met à jour les pastilles visibles, la barre latérale et la fiche ouverte.
    /// </summary>
    private void ScheduleReport()
    {
        if (_host.Session is not { } session) return;
        var generation = ++_reportGeneration;
        _reportInFlight = true;
        var snapshot = session.Items.Where(i => i.IsActive).ToList();
        var breaches = _host.Breaches;
        var ui = DispatcherQueue;
        _ = Task.Run(() =>
        {
            WatchtowerReport? r = null;
            try { r = Watchtower.Analyse(snapshot, breaches); }
            catch (InvalidOperationException) { } // élément modifié pendant l'analyse : une nouvelle analyse suivra
            ui.TryEnqueue(() =>
            {
                if (generation != _reportGeneration || _host.Session == null) return;
                _reportInFlight = false;
                if (r == null) { ScheduleReport(); return; }
                var before = _selected != null && _report != null ? string.Join(",", _report.IssuesFor(_selected)) : null;
                _report = r; _reportDirty = false;
                foreach (var row in _factory.Realized.Values) row.SetIssues(r);
                BuildSidebar();
                if (_selected != null && ReferenceEquals(_main.Child, _browse) && before != string.Join(",", r.IssuesFor(_selected))) Select(_selected, record: false);
            });
        });
    }
    private List<(VaultItem Item, DateTime When)>? _expiring;
    public List<(VaultItem Item, DateTime When)> Expiring() => _expiring ??= Watchtower.Upcoming(S.Items, 30);

    /// <summary>Affiche une page dans la zone principale, avec un fondu court si elle change.</summary>
    private void ShowMain(UIElement page)
    {
        if (ReferenceEquals(_main.Child, page)) return;
        _main.Child = page;
        Motion.Enter(page, Motion.PageMs, 8);
    }

    /* ======================= Fiche ======================= */
    private void Select(string id, bool record = true)
    {
        var it = S.Get(id);
        if (it == null) { ShowEmptyDetail(); return; }
        _multi.Clear();
        // Fondu seulement quand on change de fiche : une fiche rafraîchie (après une modification, une analyse de la
        // Sentinelle…) se remplace sur place, sans bouger.
        var other = _selected != id || _detail.Content is not ItemDetail;
        _selected = id;
        HighlightSelection();
        StopOtpTimers();
        _detail.Content = new ItemDetail(_host, it, this, t => _otpTimers.Add(t));
        if (other) Motion.Enter(_detail.Content as UIElement, Motion.SwapMs, 4);
        Record(record);
    }

    private void StopOtpTimers()
    {
        foreach (var t in _otpTimers) t.Stop();
        _otpTimers.Clear();
    }

    public async Task<EditorResult> NewItemAsync(string category, string? vaultId = null, Asukey.Core.Tools.CatalogEntry? service = null, bool canGoBack = false)
    {
        var vid = vaultId ?? (_filter.StartsWith("vault:", StringComparison.Ordinal) && S.CanEdit(_filter[6..]) ? _filter[6..] : null);
        var it = S.NewItem(category, vid);
        if (_filter.StartsWith("tag:", StringComparison.Ordinal)) it.Tags.Add(_filter[4..]);
        if (service != null) { it.Title = service.Name; if (service.Url.Length > 0) it.Fields["url"] = service.Url; }
        var r = await ItemEditor.ShowAsync(_host, it, isNew: true, canGoBack);
        if (r == EditorResult.Saved) { MarkReportDirty(); _expiring = null; OpenItem(it.Id); }
        return r;
    }

    public async Task EditAsync(VaultItem it)
    {
        var copy = it.Clone();
        if (await ItemEditor.EditAsync(_host, copy, isNew: false)) { MarkReportDirty(); _expiring = null; BuildSidebar(); RefreshList(); Select(copy.Id, record: false); }
    }

    public void AfterRemoval()
    {
        MarkReportDirty(); _expiring = null; _selected = null; BuildSidebar(); RefreshList();
        if (_itemIds.Count > 0) Select(_itemIds[0], record: false); else ShowEmptyDetail();
    }
}

/// <summary>Minuterie répétitive sur le fil de l'interface.</summary>
public sealed class DispatcherTimerSlim
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _t;
    public DispatcherTimerSlim(Microsoft.UI.Dispatching.DispatcherQueue q, TimeSpan every, Action tick)
    {
        _t = q.CreateTimer(); _t.Interval = every; _t.IsRepeating = true; _t.Tick += (_, _) => tick(); _t.Start();
    }
    public void Stop() => _t.Stop();
}
