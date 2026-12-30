using Asukey.App.Services;
using Asukey.App.Views;
using Asukey.Core.L10n;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace Asukey.App;

/// <summary>
/// Fenêtre principale sans barre de titre visible : la barre latérale et la barre
/// d'outils montent jusqu'en haut. Chaque écran indique sa zone de déplacement et ses contrôles cliquables.
/// </summary>
public sealed class MainWindow : Window
{
    public Grid Root { get; } = new();
    public nint Hwnd { get; }
    private readonly AppHost _host;
    private readonly ContentControl _content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    /// <summary>Suki (1.0.0), en bas à droite : conseils et messages courts, par-dessus tous les écrans.</summary>
    internal Suki Suki { get; } = new();
    /// <summary>Couche de Suki, à la même taille que le contenu.</summary>
    private readonly Grid _sukiLayer = new();
    private readonly Native.SubclassProc _proc; // gardé en vie pour le ramasse-miettes
    /// <summary>Source des changements de thème de Windows (0.3.0), gardée en vie pour que l'abonnement tienne.</summary>
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private FrameworkElement[] _interactive = [];
    private FrameworkElement? _cover; // menu ouvert sur la barre de titre
    public ShellView? Shell { get; private set; }

    private readonly TrayIcon _tray;
    private SukiWindow? _pill;
    private bool _quitting;
    /// <summary>Suki au-dessus des autres applications (1.0.1) ; créée au premier appel.</summary>
    internal SukiWindow Pill => _pill ??= new SukiWindow(_host);

    /// <summary>Largeur réservée aux boutons Réduire / Agrandir / Fermer en haut à droite.</summary>
    public const double CaptionWidth = 140;

    public MainWindow(AppHost host)
    {
        _host = host;
        Title = "asukey";
        Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        ExtendsContentIntoTitleBar = true;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "asukey.ico"));
        AppWindow.Resize(new SizeInt32(1320, 860));
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        if (AppWindow.Presenter is OverlappedPresenter p) { p.PreferredMinimumWidth = 520; p.PreferredMinimumHeight = 520; } // fenêtre étroite possible depuis la 0.4.1

        ApplyBackdrop();
        Suki.Configure(_host.Settings.HasSuki);
        // Passage verrouillage ↔ coffre ouvert : fondu et légère montée (0.4.2, Views/Motion.cs), au lieu d'un remplacement sec.
        // Sur le contenu, pas sur _content : _content porte le RenderTransform du zoom.
        _content.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => Motion.Enter(_content.Content as UIElement, 260, 10));
        Ui.AccentResources(Root); // boutons principaux dans la couleur des pilules
        Root.Children.Add(_content);
        _sukiLayer.Children.Add(Suki);
        Root.Children.Add(_sukiLayer);
        // Échap referme le conseil de Suki, même quand le focus est ailleurs.
        Root.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape && !e.Handled && Suki.Escape()) e.Handled = true; };
        Content = Root;
        Root.SizeChanged += (_, _) => { ApplyZoom(); UpdateRegions(); };

        ApplyTheme();
        ApplyZoom();
        ApplyCaptureProtection();

        _host.Unlocked += ShowShell;
        _host.Locked += () => ShowLock(afterLock: true);
        _host.Toast += m => Suki.Say(m);
        _host.ErrorToast += Suki.Warn;
        _host.Unsaved += Suki.Unsaved;
        _host.UndoToast += (m, undo) => Suki.Say(m, undo);
        _host.SecretCopied += Suki.LookAway;

        // Messages Windows : raccourci global et verrouillage de la session.
        _proc = WndProc;
        Native.SetWindowSubclass(Hwnd, _proc, 1, 0);
        Native.WTSRegisterSessionNotification(Hwnd, 0);
        RegisterHotKey();
        // Suki près de l'heure (1.0.1). Fermer la fenêtre laisse alors asukey ouverte ; « Quitter » (ou Ctrl+Q) la ferme vraiment.
        _tray = new TrayIcon(Hwnd, _host);
        _tray.Clicked += () => Pill.Clicked(_tray.Bounds());
        _tray.OpenAsked += BringToFront;
        _tray.SettingsAsked += () => { BringToFront(); Shell?.ShowSettings(null); };
        _tray.QuitAsked += Quit;
        _host.Unlocked += RefreshTray;
        _host.Locked += RefreshTray;
        RefreshTray();
        AppWindow.Closing += (_, e) =>
        {
            if (_quitting || !_tray.Shown) return;
            e.Cancel = true;
            HideToTray();
        };
        RestorePlacement();
        AppWindow.Changed += (_, e) =>
        {
            if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } && _host.Settings.LockOnMinimize) _host.Lock();
            if (e.DidPositionChange || e.DidSizeChange || e.DidPresenterChange) TrackPlacement();
        };
        Closed += (_, _) =>
        {
            SavePlacement();
            _tray.Dispose();
            _pill?.Close(); // sinon asukey resterait ouverte sans fenêtre
            Native.UnregisterHotKey(Hwnd, 1);
            Native.WTSUnRegisterSessionNotification(Hwnd);
            Native.RemoveWindowSubclass(Hwnd, _proc, 1);
            _host.Passkeys.Stop(unregister: false);
            _host.LockAndWait();
            _host.Bridge.Dispose();
        };

        // Thème « Comme Windows » (0.3.0) : asukey suit un passage au clair ou au sombre fait pendant qu'elle est ouverte.
        // L'évènement arrive hors du fil de l'interface, et aussi quand seule la couleur d'accent change.
        _uiSettings.ColorValuesChanged += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!Theme.FollowsSystem || Theme.HighContrast || !Theme.RefreshSystemTheme()) return;
            Diagnostics.Log("Thème de Windows changé : " + (Theme.Dark ? "sombre" : "clair"));
            // Écran de verrouillage ou accueil : on ne le reconstruit pas (saisie en cours, Windows Hello) ; le nouveau
            // thème s'applique au déverrouillage.
            if (Shell == null) _themePending = true;
            else ReloadAppearance(null);
        });

        ShowLock();
    }

    /// <summary>
    /// Définit la zone qui sert de barre de titre (glisser pour déplacer, double-clic pour agrandir)
    /// et les contrôles qui doivent rester cliquables à l'intérieur.
    /// </summary>
    public void SetDragRegion(FrameworkElement drag, params FrameworkElement[] interactive)
    {
        SetTitleBar(drag);
        foreach (var e in _interactive) e.SizeChanged -= OnInteractiveSize;
        _interactive = interactive;
        foreach (var e in _interactive) e.SizeChanged += OnInteractiveSize;
        DispatcherQueue.TryEnqueue(UpdateRegions);
    }

    private void OnInteractiveSize(object sender, SizeChangedEventArgs e) => UpdateRegions();

    private void UpdateRegions()
    {
        try
        {
            var src = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            if (Root.XamlRoot == null) return;
            var scale = Root.XamlRoot.RasterizationScale;
            var rects = new List<RectInt32>();
            foreach (var e in _cover is { } cover ? [.. _interactive, cover] : _interactive)
            {
                if (e.Visibility != Visibility.Visible || e.ActualWidth <= 0 || e.XamlRoot == null) continue;
                var r = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
                rects.Add(new RectInt32((int)(r.X * scale), (int)(r.Y * scale), (int)Math.Ceiling(r.Width * scale), (int)Math.Ceiling(r.Height * scale)));
            }
            if (rects.Count == 0) src.ClearRegionRects(NonClientRegionKind.Passthrough);
            else src.SetRegionRects(NonClientRegionKind.Passthrough, [.. rects]);
        }
        catch (Exception e) when (e is ArgumentException or System.Runtime.InteropServices.COMException) { Diagnostics.Log("Barre de titre : " + e.Message); }
    }

    /// <summary>Un menu s'ouvre sur la barre de titre : il reste cliquable partout. Null quand il se ferme.</summary>
    public void Cover(FrameworkElement? menu) { _cover = menu; RefreshRegions(); }

    public void RefreshRegions() => DispatcherQueue.TryEnqueue(UpdateRegions);

    public void ApplyTheme() => CaptionOnDark(Theme.Dark);

    /// <summary>
    /// Fond translucide de Windows 11 (0.1.6) : Mica depuis 0.3.0, comme les fenêtres principales de Windows 11 (Acrylique,
    /// où le bureau se voit flouté, est réservé aux fenêtres passagères). Avant : Acrylique par défaut (le bureau se voit, flouté, derrière la barre
    /// latérale et la barre du haut), ou Mica (teinte du fond d'écran) ; les écrans posent leur contenu sur une couche
    /// claire translucide. Indisponible ou désactivé (Réglages › Apparence) : fond uni comme avant. Windows affiche
    /// lui-même une couleur unie quand la fenêtre est inactive ou que les effets de transparence sont coupés.
    /// </summary>
    private void ApplyBackdrop()
    {
        if (Theme.Glass)
        {
            try
            {
                if (Theme.Backdrop == "mica") { if (SystemBackdrop is not MicaBackdrop) SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.Base }; }
                else if (SystemBackdrop is not DesktopAcrylicBackdrop) SystemBackdrop = new DesktopAcrylicBackdrop();
            }
            catch (Exception e) { Diagnostics.Log("Fond translucide indisponible : " + e.Message); Theme.NoGlass(); }
        }
        if (!Theme.Glass && SystemBackdrop != null)
        {
            try { SystemBackdrop = null; } catch (Exception e) { Diagnostics.Log("Fond translucide : " + e.Message); }
        }
        Root.Background = Theme.Bg;
    }

    /// <summary>
    /// Taille de l'interface (0.1.5.1) : tout le contenu de la fenêtre est agrandi ou réduit, comme le zoom d'un
    /// navigateur. Les menus et fenêtres de dialogue gardent la taille de Windows.
    /// </summary>
    public void ApplyZoom()
    {
        var z = Theme.Zoom;
        foreach (FrameworkElement layer in new FrameworkElement[] { _content, _sukiLayer })
        {
            if (Math.Abs(z - 1) < 0.001)
            {
                layer.RenderTransform = null;
                layer.Width = double.NaN; layer.Height = double.NaN;
                layer.HorizontalAlignment = HorizontalAlignment.Stretch; layer.VerticalAlignment = VerticalAlignment.Stretch;
            }
            else
            {
                layer.RenderTransform = new ScaleTransform { ScaleX = z, ScaleY = z };
                layer.HorizontalAlignment = HorizontalAlignment.Left; layer.VerticalAlignment = VerticalAlignment.Top;
                if (Root.ActualWidth > 0) { layer.Width = Root.ActualWidth / z; layer.Height = Root.ActualHeight / z; }
            }
        }
        Shell?.OnZoomChanged();
        RefreshRegions();
    }

    /// <summary>Applique l'apparence choisie sans redémarrer : thème, couleurs, densité, taille (0.1.5.1).</summary>
    public void ReloadAppearance(string? settingsSection)
    {
        Theme.Configure(_host.Settings);
        RefreshTray();
        // Thème changé : boutons principaux noirs en clair, blancs en sombre.
        try { Ui.AccentResources(Root); }
        catch (System.Runtime.InteropServices.COMException e) { Diagnostics.Log("Couleur des boutons d'accent : " + e.Message); }
        ApplyBackdrop();
        Suki.Configure(_host.Settings.HasSuki);
        CaptionOnDark(Theme.Dark);
        ApplyZoom();
        if (Shell == null) { ShowLock(); return; }
        Suki.Hold(() =>
        {
            Shell = new ShellView(_host, this);
            _content.Content = Shell;
            if (settingsSection != null) Shell.ShowSettings(settingsSection); // Suki n'apparaît pas entre les deux
        });
    }

    /// <summary>Boutons de la barre de titre en blanc (écran de verrouillage « verre », thème sombre) ou en noir.</summary>
    public void CaptionOnDark(bool dark)
    {
        Root.RequestedTheme = Theme.Dark ? ElementTheme.Dark : ElementTheme.Light; // le thème choisi s'applique au démarrage
        AppWindow.TitleBar.ButtonForegroundColor = dark ? Colors.White : Colors.Black;
        AppWindow.TitleBar.ButtonInactiveForegroundColor = dark ? Windows.UI.Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x90, 0, 0, 0);
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Windows.UI.Color.FromArgb(0x14, 0, 0, 0);
        AppWindow.TitleBar.ButtonHoverForegroundColor = dark ? Colors.White : Colors.Black;
    }

    public void ApplyCaptureProtection() { Native.SetWindowDisplayAffinity(Hwnd, _host.CaptureAffinity); _pill?.ApplyCaptureProtection(); }

    /// <summary>Icône près de l'heure et tâches de la barre des tâches, après un changement de réglage.</summary>
    public void RefreshTray() { if (!App.SmokeTest) _tray.Refresh(); }

    /// <summary>Fenêtre fermée : asukey reste près de l'heure, et on le dit la première fois.</summary>
    private void HideToTray()
    {
        SavePlacement();
        if (_host.Settings.LockOnMinimize) _host.Lock();
        AppWindow.Hide();
        if (_host.Settings.TrayNoticeShown) return;
        _host.Settings.TrayNoticeShown = true; _host.SaveSettings();
        Notifications.Show(Strings.T("asukey reste ouverte"), Strings.T("Son icône est près de l'heure, parfois derrière la flèche. Pour la fermer : clic droit sur l'icône, puis Quitter asukey."));
    }

    /// <summary>Ferme vraiment asukey.</summary>
    public void Quit()
    {
        _quitting = true;
        _host.Lock();
        Close();
        Application.Current.Exit();
    }

    /// <summary>Action choisie au clic droit dans la barre des tâches (1.0.1).</summary>
    public void Run(string jump)
    {
        switch (jump)
        {
            case TaskbarJumps.Ask: Pill.Call(null); break;
            case TaskbarJumps.Generate: Pill.CopyNew(); break;
            case TaskbarJumps.Lock: _host.Lock(); break;
        }
    }

    public void RegisterHotKey()
    {
        Native.UnregisterHotKey(Hwnd, 1);
        if (Native.ParseHotKey(_host.Settings.QuickAccessHotKey) is { } hk) Native.RegisterHotKey(Hwnd, 1, hk.Mods, hk.Vk);
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (msg == Native.WM_HOTKEY && wParam == 1)
        {
            // Suki partout (1.0.1), même coffre verrouillé ; sur l'écran de verrouillage lui-même, la fenêtre suffit.
            if (_host.Session != null || Native.GetForegroundWindow() != Hwnd) Pill.Toggle();
            return 0;
        }
        if (msg == Native.WM_QUERYENDSESSION) _quitting = true;                // Windows s'arrête, ou installe une mise à jour
        else if (msg == Native.WM_ENDSESSION && wParam == 0) _quitting = false; // finalement non
        if (_tray?.Handle(msg, wParam, lParam) == true) return 0;
        if (msg == Native.WM_WTSSESSION_CHANGE && wParam == Native.WTS_SESSION_LOCK && _host.Settings.LockOnSessionLock) _host.Lock();
        return Native.DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    /* ---------- Taille, position et état agrandi retenus d'un lancement à l'autre (0.3.1) ---------- */
    private RectInt32? _normalRect;
    private bool _maximized;

    /// <summary>
    /// Reprend la dernière position et la dernière taille, si elles tiennent encore sur un écran branché (sinon, taille
    /// par défaut au centre), puis l'état agrandi.
    /// </summary>
    private void RestorePlacement()
    {
        var st = _host.Settings;
        if (st.WindowWidth >= 400 && st.WindowHeight >= 300)
        {
            var rect = new RectInt32(st.WindowX, st.WindowY, st.WindowWidth, st.WindowHeight);
            // Écran débranché ou résolution changée : la barre de titre doit rester atteignable.
            var titleBar = new RectInt32(st.WindowX + 40, st.WindowY, Math.Max(1, st.WindowWidth - 80), 40);
            if (DisplayArea.GetFromRect(titleBar, DisplayAreaFallback.None) is { } area
                && titleBar.X < area.WorkArea.X + area.WorkArea.Width && titleBar.X + titleBar.Width > area.WorkArea.X
                && titleBar.Y >= area.WorkArea.Y && titleBar.Y < area.WorkArea.Y + area.WorkArea.Height)
                AppWindow.MoveAndResize(rect);
            else CenterOn(DisplayArea.Primary);
        }
        else CenterOn(DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary));
        _normalRect = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        if (st.WindowMaximized && AppWindow.Presenter is OverlappedPresenter p) { p.Maximize(); _maximized = true; }
    }

    private void CenterOn(DisplayArea? area)
    {
        if (area == null) return;
        var w = AppWindow.Size.Width; var h = AppWindow.Size.Height;
        var wa = area.WorkArea;
        AppWindow.Move(new PointInt32(wa.X + Math.Max(0, (wa.Width - w) / 2), wa.Y + Math.Max(0, (wa.Height - h) / 2)));
    }

    /// <summary>Note la taille de la fenêtre non agrandie et l'état agrandi ; réduite, rien ne change.</summary>
    private void TrackPlacement()
    {
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        switch (p.State)
        {
            case OverlappedPresenterState.Maximized: _maximized = true; break;
            case OverlappedPresenterState.Restored:
                _maximized = false;
                _normalRect = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
                break;
        }
    }

    private void SavePlacement()
    {
        if (_normalRect is not { } r) return;
        var st = _host.Settings;
        st.WindowX = r.X; st.WindowY = r.Y; st.WindowWidth = r.Width; st.WindowHeight = r.Height; st.WindowMaximized = _maximized;
        _host.SaveSettings();
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        AppWindow.Show();
        Activate();
        Native.SetForegroundWindow(Hwnd);
    }

    /// <summary>Écrans sans barre d'outils (verrouillage, création) : une bande transparente en haut sert de barre de titre.</summary>
    private UIElement WithDragStrip(UIElement view)
    {
        var g = new Grid();
        g.Children.Add(view);
        var strip = new Grid { Height = 48, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Colors.Transparent) };
        g.Children.Add(strip);
        SetDragRegion(strip);
        return g;
    }

    private void ShowLock(bool afterLock = false)
    {
        Shell = null; Suki.Forget();
        CaptionOnDark(Theme.Dark);
        _content.Content = _host.VaultExists ? new LockView(_host, this, afterLock) : WithDragStrip(new OnboardingView(_host, this)); // l'écran de verrouillage gère sa propre bande de titre
    }

    public void ShowOnboarding() { Shell = null; Suki.Forget(); CaptionOnDark(Theme.Dark); _content.Content = WithDragStrip(new OnboardingView(_host, this)); }
    public void ShowLockScreen() => ShowLock();

    /// <summary>Déverrouillage demandé depuis le navigateur (0.4.0) : premier plan, puis Windows Hello sur l'écran de verrouillage.</summary>
    public void BrowserUnlock(string site)
    {
        BringToFront();
        if (_content.Content is LockView lv) lv.BrowserRequest(site);
    }

    private bool _themePending;

    private void ShowShell()
    {
        if (_themePending)
        {
            _themePending = false;
            Ui.AccentResources(Root);
            ApplyBackdrop();
            Suki.Configure(_host.Settings.HasSuki);
        }
        CaptionOnDark(Theme.Dark);
        Shell = new ShellView(_host, this);
        _content.Content = Shell;
    }
}
