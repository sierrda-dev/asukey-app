using Asukey.App.Services;
using Asukey.App.Views;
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
    private readonly Border _toast = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22), CornerRadius = Theme.Pill(36), Padding = new Thickness(18, 8, 18, 9), MaxWidth = 560, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly HyperlinkButton _toastAction = new() { Padding = new Thickness(8, 0, 4, 0), Visibility = Visibility.Collapsed, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private Action? _toastUndo;
    private readonly TextBlock _toastText = new() { FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.Medium, TextWrapping = TextWrapping.Wrap };
    private readonly Native.SubclassProc _proc; // gardé en vie pour le ramasse-miettes
    /// <summary>Source des changements de thème de Windows (0.3.0), gardée en vie pour que l'abonnement tienne.</summary>
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _toastTimer;
    private FrameworkElement[] _interactive = [];
    public ShellView? Shell { get; private set; }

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
        _toast.Background = Theme.Ink; _toastText.Foreground = Theme.Surface;
        _toast.Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9, Children = { _toastText, _toastAction } }; // pastille sobre en bas au centre (0.2.0)
        _toastAction.Foreground = Theme.Surface;
        _toastAction.Click += (_, _) => { var a = _toastUndo; _toastUndo = null; _toast.Visibility = Visibility.Collapsed; a?.Invoke(); };
        // Passage verrouillage ↔ coffre ouvert : fondu et légère montée (0.4.2, Views/Motion.cs), au lieu d'un remplacement sec.
        // Sur le contenu, pas sur _content : _content porte le RenderTransform du zoom.
        _content.RegisterPropertyChangedCallback(ContentControl.ContentProperty, (_, _) => Motion.Enter(_content.Content as UIElement, 260, 10));
        Ui.AccentResources(Root); // boutons d'accent de la fenêtre dans le bleu d'asukey (0.3.1)
        Root.Children.Add(_content);
        Root.Children.Add(_toast);
        SetupToastAnimations();
        Content = Root;
        Root.SizeChanged += (_, _) => { ApplyZoom(); UpdateRegions(); };

        ApplyTheme();
        ApplyZoom();
        ApplyCaptureProtection();

        _host.Unlocked += ShowShell;
        _host.Locked += ShowLock;
        _host.Toast += m => ShowToast(m);
        _host.UndoToast += (m, undo) => ShowToast(m, undo);

        // Messages Windows : raccourci global et verrouillage de la session.
        _proc = WndProc;
        Native.SetWindowSubclass(Hwnd, _proc, 1, 0);
        Native.WTSRegisterSessionNotification(Hwnd, 0);
        RegisterHotKey();
        RestorePlacement();
        AppWindow.Changed += (_, e) =>
        {
            if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } && _host.Settings.LockOnMinimize) _host.Lock();
            if (e.DidPositionChange || e.DidSizeChange || e.DidPresenterChange) TrackPlacement();
        };
        Closed += (_, _) =>
        {
            SavePlacement();
            Native.UnregisterHotKey(Hwnd, 1);
            Native.WTSUnRegisterSessionNotification(Hwnd);
            Native.RemoveWindowSubclass(Hwnd, _proc, 1);
            _host.Passkeys.Stop(unregister: false);
            _host.Lock();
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
            foreach (var e in _interactive)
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
        if (Math.Abs(z - 1) < 0.001)
        {
            _content.RenderTransform = null;
            _content.Width = double.NaN; _content.Height = double.NaN;
            _content.HorizontalAlignment = HorizontalAlignment.Stretch; _content.VerticalAlignment = VerticalAlignment.Stretch;
        }
        else
        {
            _content.RenderTransform = new ScaleTransform { ScaleX = z, ScaleY = z };
            _content.HorizontalAlignment = HorizontalAlignment.Left; _content.VerticalAlignment = VerticalAlignment.Top;
            if (Root.ActualWidth > 0) { _content.Width = Root.ActualWidth / z; _content.Height = Root.ActualHeight / z; }
        }
        Shell?.OnZoomChanged();
        RefreshRegions();
    }

    /// <summary>Applique l'apparence choisie sans redémarrer : thème, couleurs, densité, taille (0.1.5.1).</summary>
    public void ReloadAppearance(string? settingsSection)
    {
        Theme.Configure(_host.Settings);
        // Couleur d'accent changée : boutons d'accent reconstruits dans le nouveau bleu.
        try { Ui.AccentResources(Root); }
        catch (System.Runtime.InteropServices.COMException e) { Diagnostics.Log("Couleur des boutons d'accent : " + e.Message); }
        ApplyBackdrop();
        _toast.Background = Theme.Ink; _toastText.Foreground = Theme.Surface; _toastAction.Foreground = Theme.Surface;
        CaptionOnDark(Theme.Dark);
        ApplyZoom();
        if (Shell == null) { ShowLock(); return; }
        Shell = new ShellView(_host, this);
        _content.Content = Shell;
        if (settingsSection != null) Shell.ShowSettings(settingsSection);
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

    public void ApplyCaptureProtection()
    {
        Native.SetWindowDisplayAffinity(Hwnd, _host.CaptureAffinity);
        ApplyPresentingFrame();
    }

    /// <summary>
    /// Mode présentation (0.2.0) : un simple contour orange autour de la fenêtre, pour voir d'un coup
    /// d'œil, comme pendant un partage d'écran, qu'asukey est visible par les autres. Rien en contraste élevé : Windows
    /// impose ses couleurs ; la pastille « Mode présentation » en haut reste là.
    /// </summary>
    private void ApplyPresentingFrame()
    {
        var on = _host.Presenting && !Theme.HighContrast;
        var color = on ? 0x0B9EF5u /* #F59E0B en 0xBBGGRR */ : Native.DWMWA_COLOR_DEFAULT;
        try { Native.DwmSetWindowAttribute(Hwnd, Native.DWMWA_BORDER_COLOR, ref color, sizeof(uint)); } catch (DllNotFoundException) { }
        if (on && (_presentFrame == null || !Root.Children.Contains(_presentFrame)))
        {
            var amber = Windows.UI.Color.FromArgb(0xFF, 0xF5, 0x9E, 0x0B);
            _presentFrame = new Grid { IsHitTestVisible = false };
            _presentFrame.Children.Add(new Border { BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(amber), CornerRadius = new CornerRadius(8) });
            Root.Children.Add(_presentFrame);
        }
        else if (!on && _presentFrame != null)
        {
            if (Root.Children.Contains(_presentFrame)) Root.Children.Remove(_presentFrame);
            _presentFrame = null;
        }
    }

    private Grid? _presentFrame;

    public void RegisterHotKey()
    {
        Native.UnregisterHotKey(Hwnd, 1);
        if (Native.ParseHotKey(_host.Settings.QuickAccessHotKey) is { } hk) Native.RegisterHotKey(Hwnd, 1, hk.Mods, hk.Vk);
    }

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (msg == Native.WM_HOTKEY && wParam == 1)
        {
            // Coffre ouvert : recherche rapide, sauf si asukey est déjà devant (une seule recherche dans l'app : la barre) ;
            // verrouillé : fenêtre principale pour déverrouiller.
            if (_host.Session != null && Native.GetForegroundWindow() == Hwnd && Shell != null) Shell.FocusSearch();
            else if (_host.Session != null) QuickAccessWindow.Toggle(_host);
            else BringToFront();
            return 0;
        }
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

    private void ShowLock()
    {
        Shell = null;
        CaptionOnDark(Theme.Dark);
        _content.Content = _host.VaultExists ? new LockView(_host, this) : WithDragStrip(new OnboardingView(_host, this)); // l'écran de verrouillage gère sa propre bande de titre
    }

    public void ShowOnboarding() { Shell = null; CaptionOnDark(Theme.Dark); _content.Content = WithDragStrip(new OnboardingView(_host, this)); }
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
            ApplyBackdrop();
            _toast.Background = Theme.Ink; _toastText.Foreground = Theme.Surface; _toastAction.Foreground = Theme.Surface;
        }
        CaptionOnDark(Theme.Dark);
        Shell = new ShellView(_host, this);
        _content.Content = Shell;
    }

    /// <summary>
    /// Toast animé (0.3.0) : entrée en fondu avec un glissement de 8 px vers le haut (250 ms), sortie en fondu (150 ms).
    /// Animations implicites de Composition, déclenchées par Visibility et jouées hors du fil de l'interface. Rien si
    /// Windows a coupé les animations (Accessibilité › Effets visuels).
    /// </summary>
    private void SetupToastAnimations()
    {
        try
        {
            if (!_uiSettings.AnimationsEnabled) return;
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(_toast, true);
            var c = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_toast).Compositor;
            var ease = c.CreateCubicBezierEasingFunction(new System.Numerics.Vector2(0.1f, 0.9f), new System.Numerics.Vector2(0.2f, 1f));
            var fadeIn = c.CreateScalarKeyFrameAnimation();
            fadeIn.Target = "Opacity"; fadeIn.Duration = TimeSpan.FromMilliseconds(250);
            fadeIn.InsertKeyFrame(0, 0); fadeIn.InsertKeyFrame(1, 1, ease);
            var slideIn = c.CreateVector3KeyFrameAnimation();
            slideIn.Target = "Translation"; slideIn.Duration = TimeSpan.FromMilliseconds(250);
            slideIn.InsertKeyFrame(0, new System.Numerics.Vector3(0, 8, 0)); slideIn.InsertKeyFrame(1, System.Numerics.Vector3.Zero, ease);
            var show = c.CreateAnimationGroup(); show.Add(fadeIn); show.Add(slideIn);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitShowAnimation(_toast, show);
            var fadeOut = c.CreateScalarKeyFrameAnimation();
            fadeOut.Target = "Opacity"; fadeOut.Duration = TimeSpan.FromMilliseconds(150);
            fadeOut.InsertKeyFrame(0, 1); fadeOut.InsertKeyFrame(1, 0);
            Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetImplicitHideAnimation(_toast, fadeOut);
        }
        catch (Exception e) { Diagnostics.Log("Animation du toast : " + e.Message); }
    }

    /// <summary>Message éphémère en bas de la fenêtre ; avec <paramref name="undo"/>, un bouton « Annuler » reste 6 secondes.</summary>
    public void ShowToast(string message, Action? undo = null)
    {
        _toastText.Text = message;
        _toastUndo = undo;
        _toastAction.Content = Asukey.Core.L10n.Strings.T("Annuler");
        _toastAction.Visibility = undo != null ? Visibility.Visible : Visibility.Collapsed;
        _toast.IsHitTestVisible = undo != null;
        _toast.Visibility = Visibility.Visible;
        _toastTimer?.Stop();
        _toastTimer = DispatcherQueue.CreateTimer();
        _toastTimer.Interval = TimeSpan.FromSeconds(undo != null ? 6 : 2.6);
        _toastTimer.IsRepeating = false;
        _toastTimer.Tick += (_, _) => { _toast.Visibility = Visibility.Collapsed; _toastUndo = null; };
        _toastTimer.Start();
    }
}
