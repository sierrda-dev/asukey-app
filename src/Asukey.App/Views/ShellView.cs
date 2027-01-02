using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Settings;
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
/// barre latérale (éléments, favoris, Sentinelle, coffres, profil) |
/// barre d'outils (précédent, recherche, nouvel élément) au-dessus de la liste et de la fiche.
/// Raccourcis : Ctrl+F rechercher, Ctrl+K commandes, Ctrl+N nouvel élément, Ctrl+L verrouiller, Alt+← / Alt+→, flèches dans la liste.
/// </summary>
public sealed partial class ShellView : Grid
{
    private const double TopHeight = 56;
    private readonly AppHost _host;
    private readonly MainWindow _window;

    // Barre latérale
    private readonly StackPanel _side = new() { Spacing = Theme.NavSpacing, Padding = new Thickness(10, 7, 10, 12) }; // 1re rubrique centrée sur l'en-tête de la liste (0.1.6)
    private readonly StackPanel _sideBottom = new() { Spacing = 4, Padding = new Thickness(10, 6, 10, Theme.DockBottom) };

    // Barre d'outils
    public TextBox Search { get; } = new() { Height = 32, MinHeight = 32, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(34, 5, 12, 0), CornerRadius = Theme.RadiusControl, FontSize = Theme.Body };
    private readonly Button _back;

    // Liste et fiche
    private readonly Border _main = new();
    private readonly Grid _browse = new();
    // Liste virtualisée (0.1.4) : seules les lignes visibles sont créées, puis recyclées en défilant.
    private readonly ItemsRepeater _repeater = new() { Layout = new StackLayout { Spacing = 2 }, Margin = new Thickness(10, 0, 10, 8) };
    private readonly ContentControl _emptyList = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly ItemListFactory _factory;
    private List<object> _entries = [];
    private List<string> _itemIds = [];                       // éléments affichés, dans l'ordre
    private readonly Dictionary<string, int> _entryIndex = [];   // identifiant → position dans _entries
    private readonly ItemSearch _itemSearch = new(Ui.CategoryLabel); // recherche commune à toutes les apps (0.4.2)
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _searchTimer;
    private bool _reportDirty = true, _reportInFlight;
    private int _reportGeneration;
    private readonly ScrollViewer _rowsScroll = new();
    private readonly Button _filterButton; // « Filtrer » : catégories, tags et tri (1.0.0)
    private Grid _listHead = null!;
    private TextBlock? _filterLabel;
    private readonly StackPanel _drafts = new() { Spacing = 6, Padding = new Thickness(14, 0, 14, 6) };
    private readonly ContentControl _detail = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };

    // État
    private string _filter = "all";
    private string? _category;           // filtre « Toutes les catégories »
    private string _sort = ItemSort.Updated; // gardé dans les réglages (1.0.1)
    private bool _reversed;
    private string? _only;                   // « Seulement » : passkey | twofa | change
    private Button _sortButton = null!;
    private string? _selected;
    private WatchtowerReport? _report;
    private readonly List<DispatcherTimerSlim> _otpTimers = [];
    private readonly List<(string Filter, string? Selected)> _history = [];
    private int _historyIndex = -1;
    private bool _navigating;

    private VaultSession S => _host.Session!;
    private string Query => Search.Text.Trim();

    public ShellView(AppHost host, MainWindow window)
    {
        _host = host; _window = window;
        _factory = new ItemListFactory(IsRowSelected, _multi.Contains, () => _report, it => ItemMenus.ForRow(_host, this, it), OnRowClick, TogglePick, (it, what) =>
        {
            if (what == "password")
            {
                var pw = it.Field("password");
                if (pw.Length > 0) _host.Copy(pw, it, "password", T("Mot de passe"));
                return;
            }
            var user = it.Field("username") is { Length: > 0 } u ? u : it.Field("email");
            if (user.Length > 0) _host.Copy(user, it, "username", T("Nom d'utilisateur"));
        });
        _repeater.ItemTemplate = _factory;
        // Transition de Windows 11 (0.1.9) : la fiche apparaît en glissant légèrement vers le haut à chaque élément ouvert
        // (désactivée d'elle-même quand Windows coupe les animations).
        // Changement de page : Sentinelle, Profil, Partage, Réglages et la liste entrent par un fondu court avec une
        // montée de quelques pixels (0.4.2, Views/Motion.cs ; avant : glissement de 16 px des transitions de thème). Voir ShowMain.
        _sideCol = new ColumnDefinition { Width = new GridLength(SideWidth) };
        ColumnDefinitions.Add(_sideCol);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(TopHeight) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // destinations en fenêtre étroite
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RequestedTheme = ElementTheme.Default;
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // pas d'infobulle « Ctrl+F » flottante

        /* ---------- Fonds (0.1.6, Fluent) : barre latérale et barre d'outils posées sur le fond Mica de la fenêtre ;
           liste et fiche sur une couche claire translucide, coin en haut à gauche arrondi. Sans Mica : fonds unis. ---------- */
        var sideBg = new Border { Background = Theme.SideBg, BorderBrush = Theme.SideLine, BorderThickness = new Thickness(0, 0, Theme.Glass ? 0 : 1, 0) };
        Grid.SetRowSpan(sideBg, 3);
        if (!Theme.Glass) _sideParts.Add(sideBg);
        if (Theme.Glass) Grid.SetColumnSpan(sideBg, 2); // fond translucide : barre latérale et barre du haut forment un seul bloc
        Children.Add(sideBg);
        var mainBg = Theme.Glass
            ? new Border { Background = Theme.Layer, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1, 1, 0, 0), CornerRadius = Theme.RadiusLayer }
            : new Border { Background = Theme.Surface };
        if (Theme.Glass) _glassLayer = (Border)mainBg;
        Grid.SetColumn(mainBg, 1);
        if (Theme.Glass) Grid.SetRow(mainBg, 2); else Grid.SetRowSpan(mainBg, 3);
        _mainBg = mainBg;
        Children.Add(mainBg);

        // Zone de déplacement de la fenêtre : toute la bande du haut (les contrôles restent cliquables).
        var drag = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        Grid.SetColumnSpan(drag, 2); Children.Add(drag);

        /* ---------- En-tête de la barre latérale : asukey et le bouton du volet ---------- */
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
        // Bouton du volet (0.3.1) : masque la barre latérale ; le même bouton revient en haut à gauche quand elle est masquée.
        var hidePane = SideIconButton("\uE89F", T("Masquer la barre latérale"));
        hidePane.Click += (_, _) => SetSidebarCollapsed(true);
        Grid.SetColumn(hidePane, 1); sideHead.Children.Add(hidePane);
        Children.Add(sideHead);
        _sideParts.Add(sideHead);

        var sideBody = new Grid { Width = SideWidth, HorizontalAlignment = HorizontalAlignment.Right };
        sideBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sideBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sideBody.Children.Add(SlimScroll.Wrap(new ScrollViewer { Content = _side }));
        Grid.SetRow(_sideBottom, 1); sideBody.Children.Add(_sideBottom);
        Grid.SetRow(sideBody, 1); Grid.SetRowSpan(sideBody, 2); Children.Add(sideBody);
        _sideParts.Add(sideBody);

        /* ---------- Barre d'outils : ← [ Rechercher ] ......  [+ Nouvel élément] ---------- */
        var top = new Grid { Padding = new Thickness(14, 0, MainWindow.CaptionWidth / Theme.Zoom, 0), ColumnSpacing = 4 }; // boutons de la fenêtre, quelle que soit la taille de l'interface
        _topBar = top;
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // ⋮ et volet quand la barre latérale est masquée (0.3.1)
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1000, GridUnitType.Star), MaxWidth = 680 }); // recherche calée à gauche, 660 px au plus
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _back = Ui.IconButton("", T("Précédent (Alt+←)"), () => GoHistory(-1), Theme.Ink2);
        var paneMenu = SideIconButton("", T("Menu"));
        paneMenu.Flyout = AppMenu(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft);
        var showPane = SideIconButton("\uE8A0", T("Afficher la barre latérale"));
        showPane.Click += (_, _) => SetSidebarCollapsed(false);
        _paneTools.Children.Add(paneMenu); _paneTools.Children.Add(showPane);
        top.Children.Add(_paneTools);
        Grid.SetColumn(_back, 1); top.Children.Add(_back);
        Search.PlaceholderText = T("Rechercher");
        // Contour gris toujours visible (1.0.0).
        Search.BorderThickness = new Thickness(1);
        Brush searchBorder = Theme.SearchLine;
        Brush searchBg = Theme.HighContrast ? Theme.Surface : Theme.Dark ? Theme.Soft(Theme.White, 0x14) : Theme.White;
        foreach (var k in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver" }) Search.Resources[k] = searchBorder;
        Search.Resources["TextControlBackground"] = searchBg;
        Search.Resources["TextControlBackgroundPointerOver"] = Theme.HighContrast || !Theme.Dark ? searchBg : Theme.Soft(Theme.White, 0x1C);
        // Pendant une recherche (1.0.1) : le contour prend le bleu de « Nouvel élément », l'intérieur ne change pas.
        Search.Resources["TextControlBorderBrushFocused"] = Theme.AccentFill;
        Search.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(2); // un trait fin se verrait à peine
        Search.Resources["TextControlBackgroundFocused"] = searchBg;
        Search.BorderBrush = searchBorder; Search.Background = searchBg;
        var searchIcon = Ui.Icon("\uE721", 14, Theme.Ink2);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left; searchIcon.VerticalAlignment = VerticalAlignment.Center; searchIcon.Margin = new Thickness(12, 0, 0, 0); searchIcon.IsHitTestVisible = false;
        // Quand le bouton utilisé disparaît (changement de page), Windows donne le focus au premier champ venu :
        // la recherche ne doit prendre son contour bleu et s'ouvrir que si on l'a demandée. Clic, tabulation et lecteur d'écran passent.
        Search.GettingFocus += (_, e) =>
        {
            if (_searchWanted || e.InputDevice != FocusInputDeviceKind.None || e.Direction != FocusNavigationDirection.None) return;
            if (e.OldFocusedElement is FrameworkElement { IsLoaded: true }) return;
            e.TryCancel();
        };
        ToolTipService.SetToolTip(Search, T("Rechercher (Ctrl+F)"));
        var searchBox = new Grid { Margin = new Thickness(6, 0, 14, 0), Children = { Search, searchIcon } };
        Search.HorizontalAlignment = HorizontalAlignment.Stretch;
        Search.MinWidth = 220;
        Grid.SetColumn(searchBox, 2); top.Children.Add(searchBox);
        InitSuggestions(searchBox);
        var newItem = _newItem = Ui.Button(T("Nouvel élément"), () => { }, accent: true, glyph: "");
        Ui.AccentResources(newItem, blue: true);
        newItem.Flyout = ActionList.Floating(FillNewItemMenu, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight);
        newItem.Height = 32; newItem.MinHeight = 32; newItem.Margin = new Thickness(8, 0, 14, 0);
        ToolTipService.SetToolTip(newItem, T("Nouvel élément (Ctrl+N)"));
        Grid.SetColumn(newItem, 5); top.Children.Add(newItem);
        Grid.SetColumn(top, 1); Children.Add(top);

        /* ---------- Liste | fiche ---------- */
        _browse.ColumnDefinitions.Add(_listCol);
        _browse.ColumnDefinitions.Add(_detailCol);
        var listPane = _listPane = new Grid { BorderBrush = Theme.Divider, BorderThickness = new Thickness(0, 0, 1, 0) }; // séparation nette liste | fiche (0.3.1)
        listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        listPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        // En-tête (1.0.0) : le titre de la vue à gauche, « Filtrer » et le tri (1.0.1) à droite.
        // Le titre garde sa largeur ; un filtre actif raccourcit son libellé si la colonne est trop étroite.
        var listHead = _listHead = new Grid { Padding = new Thickness(22, 0, 12, 0), Height = Theme.HeaderHeight, ColumnSpacing = 4 };
        listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        AutomationProperties.SetHeadingLevel(_listTitle, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        _listTitle.TextWrapping = TextWrapping.NoWrap;
        listHead.Children.Add(_listTitle);
        _filterButton = new Button { Height = 32, MinHeight = 32, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        Ui.Paint(_filterButton, Theme.Transparent, Theme.Hover, Theme.Ink2);
        _filterButton.Flyout = ActionList.Floating(FillFilterMenu, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight);
        Grid.SetColumn(_filterButton, 1); listHead.Children.Add(_filterButton);
        (_sort, _reversed) = (ItemSort.All.Contains(_host.Settings.ListSort) ? _host.Settings.ListSort : ItemSort.Updated, _host.Settings.ListReversed);
        _sortButton = Ui.IconButton("\uE8CB", T("Trier"), () => { }, Theme.Ink2);
        _sortButton.Flyout = ActionList.Floating(FillSortMenu, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight);
        Grid.SetColumn(_sortButton, 2); listHead.Children.Add(_sortButton);
        listPane.Children.Add(listHead);
        listHead.SizeChanged += (_, _) => FitListHead();
        Grid.SetRow(_drafts, 1); listPane.Children.Add(_drafts);
        _rowsScroll.Content = new StackPanel { Children = { _emptyList, _repeater } };
        var rowsHost = SlimScroll.Wrap(_rowsScroll);
        Grid.SetRow(rowsHost, 2); listPane.Children.Add(rowsHost); // barre de défilement fine (0.3.1)
        FadeUnderHeader(rowsHost);
        _browse.Children.Add(listPane);
        WatchListFocus(listPane);
        var detailHost = BuildDetailHost(); // fiche, avec « ← liste » en fenêtre étroite (0.4.1)
        Grid.SetColumn(detailHost, 1); _browse.Children.Add(detailHost);
        InitBulk(); // pilule de la sélection, par-dessus la liste et la fiche
        _repeater.KeyDown += OnListKey;
        AutomationProperties.SetName(_repeater, T("Éléments"));
        InitNarrowDest();
        Grid.SetColumn(_narrowDest, 1); Grid.SetRow(_narrowDest, 1); Children.Add(_narrowDest);
        Grid.SetColumn(_main, 1); Grid.SetRow(_main, 2); Children.Add(_main);

        _window.SetDragRegion(drag, hidePane, paneMenu, showPane, _back, Search, newItem);
        InitSidebarPane();
        InitNarrow(); // fenêtre étroite (0.4.1)

        // Recherche : la liste se met à jour 150 ms après la dernière frappe, pas à chaque lettre (0.1.4).
        var searchTimer = DispatcherQueue.CreateTimer();
        searchTimer.Interval = TimeSpan.FromMilliseconds(150); searchTimer.IsRepeating = false;
        searchTimer.Tick += (_, _) => { if (!ReferenceEquals(_main.Child, _browse)) return; RefreshList(); if (BulkActive) ShowBulk(); };
        _searchTimer = searchTimer;
        Search.TextChanged += (sender, e) =>
        {
            if (Search.Text.TrimStart().StartsWith('>')) return;
            if (!ReferenceEquals(_main.Child, _browse)) Navigate("all");
            else { searchTimer.Stop(); searchTimer.Start(); }
        };
        KeyboardAccelerators.Add(Accel(VirtualKey.F, VirtualKeyModifiers.Control, FocusSearch));
        KeyboardAccelerators.Add(Accel(VirtualKey.K, VirtualKeyModifiers.Control, OpenCommandPalette));
        KeyboardAccelerators.Add(Accel(VirtualKey.N, VirtualKeyModifiers.Control, OpenNewItemMenu));
        KeyboardAccelerators.Add(Accel(VirtualKey.L, VirtualKeyModifiers.Control, () => _host.Lock()));
        InitItemKeys(); // copier et modifier la fiche ouverte (1.0.1)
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
        _host.Cloud.StatusChanged += OnCloudStatus;
        Unloaded += (_, _) => { _host.DataChanged -= OnDataChanged; _host.Cloud.StatusChanged -= OnCloudStatus; StopOtpTimers(); _searchTimer?.Stop(); _reportGeneration++; };
        Loaded += async (_, _) =>
        {
            _window.RefreshRegions();
            // Liste des sites à clés d'accès (0.3.1) : mise à jour hebdomadaire en arrière-plan, puis nouvelle analyse.
            PasskeyList.Start(_host, DispatcherQueue, () =>
            {
                if (_host.Session == null) return;
                InvalidateReport();
                if (ReferenceEquals(_main.Child, _browse)) RefreshDetail();
            });
            if (S.MustChangePassword) await Dialogs.InfoAsync(T("Nouveau mot de passe requis"), T("Choisis un nouveau mot de passe maître dans Réglages › Sécurité."));
            if (_host.Policy.RequireWindowsHello && _host.Settings.HelloBlob == null && await WindowsHello.IsAvailableAsync()
                && await Dialogs.ConfirmAsync(null, T("Windows Hello"), T("Ton organisation exige Windows Hello pour déverrouiller asukey."), T("Activer Windows Hello")))
            {
                try { await _host.EnableHelloAsync(); }
                catch (Exception e) when (e is OperationCanceledException or NotSupportedException or InvalidOperationException) { await Dialogs.ErrorAsync(e.Message); }
            }
        };

        Navigate("home");
        InitSuki();
    }

    private static KeyboardAccelerator Accel(VirtualKey key, VirtualKeyModifiers mods, Action a)
    {
        var k = new KeyboardAccelerator { Key = key, Modifiers = mods };
        k.Invoked += (sender, e) => { e.Handled = true; a(); };
        return k;
    }

    private void OnDataChanged()
    {
        if (_host.Session == null) return;
        MarkReportDirty();
        BuildSidebar();
        if (ReferenceEquals(_main.Child, _browse))
        {
            RefreshList(); PruneMulti();
            if (BulkActive) { HighlightSelection(); ShowBulk(); } // actions groupées en cours (0.1.9)
            RefreshDetail();
        }
        else if (_main.Child is HomeView home) home.Refresh();
        else if (_main.Child is SharingView sharing) sharing.Refresh();
        else if (_main.Child is WatchtowerView watchtower) watchtower.OnDataChanged();
    }

    private bool _searchWanted;

    public void FocusSearch()
    {
        _searchWanted = true;
        try { Search.Focus(FocusState.Keyboard); } finally { _searchWanted = false; }
    }

    /// <summary>Ouvre une rubrique (« sharing », « vault:… », « all »…) depuis une autre page (0.1.5.2).</summary>
    public void Go(string tag) => Navigate(tag);

    /// <summary>Ouvre le changement de mot de passe pas à pas pour un élément (1.0.0), depuis sa fiche ou une alerte.</summary>
    public void ChangePasswordGuided(string id)
    {
        Navigate("watchtower");
        if (_main.Child is WatchtowerView w) w.StartRepairFor(id);
    }

    /// <summary>Rapport Watchtower à jour, calculé tout de suite s'il le faut (page Watchtower).</summary>
    public WatchtowerReport Report()
    {
        if (_report == null || _reportDirty) { _report = Watchtower.Analyse(S.Items.Where(i => i.IsActive), _host.Breaches, _host.SavedBreaches); _reportDirty = false; _reportGeneration++; _reportInFlight = false; }
        return _report;
    }

    /// <summary>Dernier rapport connu, éventuellement en cours de recalcul (liste, fiche, barre latérale) : jamais de gel.</summary>
    public WatchtowerReport? CurrentReport() { if (_reportDirty && !_reportInFlight) ScheduleReport(); return _report; }

    public void InvalidateReport() { MarkReportDirty(); BuildSidebar(); }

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
        var savedBreaches = _host.SavedBreaches;
        var ui = DispatcherQueue;
        _ = Task.Run(() =>
        {
            WatchtowerReport? r = null;
            try { r = Watchtower.Analyse(snapshot, breaches, savedBreaches); }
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
                (_main.Child as HomeView)?.Refresh();
                if (_selected != null && ReferenceEquals(_main.Child, _browse) && before != string.Join(",", r.IssuesFor(_selected))) RefreshDetail();
                else UpdateSuki();
            });
        });
    }

    /// <summary>L'accueil a déjà fait son entrée depuis l'ouverture du coffre.</summary>
    internal bool HomeShown { get; set; }

    /// <summary>Comptes en ordre, au dernier passage dans la Sentinelle : le score roule jusqu'au nouveau.</summary>
    internal int SafeShown { get; set; }

    /// <summary>Affiche une page dans la zone principale, avec un fondu court si elle change.</summary>
    private void ShowMain(UIElement page)
    {
        if (ReferenceEquals(_main.Child, page)) return;
        _main.Child = page;
        UpdateSuki();
        Motion.Enter(page, Motion.PageMs, 8);
    }

    /* ======================= Fiche ======================= */
    private void Select(string id, bool record = true)
    {
        var it = S.Get(id);
        if (it == null) { ShowEmptyDetail(); return; }
        EndBulk();
        // Fondu seulement quand on change de fiche : une fiche rafraîchie (après une modification, une analyse de la
        // Sentinelle…) se remplace sur place, sans bouger.
        var other = _selected != id || _detail.Content is not ItemDetail;
        _selected = id;
        HighlightSelection();
        ShowDetail(it);
        NoteViewed(id);
        if (other) Motion.Enter(_detail.Content as UIElement, Motion.SwapMs, 4);
        Record(record);
    }

    private string? _viewing;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _viewTimer;

    /// <summary>Pour « Récents » et « Souvent utilisés » sur l'accueil : une fiche restée ouverte un instant, pas celles qu'on traverse aux flèches.</summary>
    private void NoteViewed(string id)
    {
        if (_viewing == id || !ReferenceEquals(_main.Child, _browse)) return;
        _viewing = id;
        _viewTimer?.Stop();
        var timer = _viewTimer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(1200); timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (_host.Session == null || _viewing != id || _selected != id) return;
            _host.Settings.Home.Viewed(id);
            _host.SaveSettings();
        };
        timer.Start();
    }

    private void ShowDetail(VaultItem it)
    {
        StopOtpTimers();
        var before = _detail.Content as ItemDetail;
        var page = new ItemDetail(_host, it, this, t => _otpTimers.Add(t));
        if (before != null) page.KeepScrollOf(before);
        _detail.Content = page;
        UpdateSuki();
    }

    /// <summary>Fiche ouverte remise à jour sur place, sans toucher à une sélection de plusieurs éléments.</summary>
    private void RefreshDetail()
    {
        if (_selected == null) return;
        if (S.Get(_selected) is { } it) ShowDetail(it); else ShowEmptyDetail();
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
        if (r == EditorResult.Saved) { MarkReportDirty(); OpenItem(it.Id); }
        return r;
    }

    public async Task EditAsync(VaultItem it)
    {
        var copy = it.Clone();
        if (await ItemEditor.EditAsync(_host, copy, isNew: false)) { MarkReportDirty(); BuildSidebar(); RefreshList(); Select(copy.Id, record: false); }
    }

    /// <summary>
    /// L'élément ouvert vient de quitter la liste (corbeille, archives…) : son voisin s'ouvre, là où on en était (1.0.1),
    /// au lieu du premier de la liste. Un autre élément retiré : la fiche ouverte reste.
    /// </summary>
    /// <param name="at">Place de l'élément dans la liste, notée avant l'action (<see cref="PlaceOf"/>).</param>
    public void AfterRemoval(int at = 0)
    {
        if (_host.Session == null) return;
        if (_main.Child is HomeView) { _selected = null; InvalidateReport(); return; } // depuis l'accueil : pas de voisin à ouvrir
        MarkReportDirty(); BuildSidebar(); RefreshList();
        if (_selected != null && _itemIds.Contains(_selected)) { Select(_selected, record: false); return; }
        _selected = null;
        if (_itemIds.Count > 0) Select(_itemIds[Math.Clamp(at, 0, _itemIds.Count - 1)], record: false); else ShowEmptyDetail();
    }

    /// <summary>Place d'un élément dans la liste affichée, à noter avant de le retirer.</summary>
    public int PlaceOf(string id) => Math.Max(0, _itemIds.IndexOf(id));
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
