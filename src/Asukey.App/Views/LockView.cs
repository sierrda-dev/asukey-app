using System.Security.Cryptography;
using Asukey.App.Services;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Écran de verrouillage (0.1.4) : épuré, sans encadré. Au centre, la photo du profil (ou Suki endormie, ou le logo si elle est désactivée), puis Windows Hello
/// en bouton principal quand il est autorisé, puis le mot de passe ;
/// avertissement Verr. Maj, secousse en cas d'erreur, rappel du verrouillage automatique en bas.
/// Rien de personnel n'est affiché : ni prénom, ni photo, ni compte Windows, ni nom du fichier du coffre.
/// </summary>
public sealed class LockView : Grid
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly PasswordBox _pw = new();
    private readonly TextBlock _caps = new() { Text = T("Verr. Maj est activée"), FontSize = Theme.Caption, Foreground = Theme.Warn, Visibility = Visibility.Collapsed };
    private readonly TranslateTransform _shake = new();
    private const double RingSize = 106;
    private readonly Border _ring = new() { Width = RingSize, Height = RingSize, BorderThickness = new Thickness(3), Opacity = 0, IsHitTestVisible = false };
    private readonly LinearGradientBrush _ringBrush = new() { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
    // Anneau : rotation et échelle sur l'élément lui-même (0.2.1). Animer le dégradé du pinceau était une animation
    // « dépendante », calculée sur le fil de l'interface à chaque image : sans fin, elle l'occupait en continu.
    private readonly CompositeTransform _ringScale = new() { ScaleX = 1, ScaleY = 1 };
    private bool _roundRing;
    private readonly ScaleTransform _logoScale = new() { ScaleX = 1, ScaleY = 1 };
    private SukiFace? _suki; // endormie tant que le coffre est verrouillé (1.0.0) ; absente si la photo du profil est affichée
    private bool _opened;
    private Storyboard? _spinning;
    private TextBlock _title = null!;
    private readonly TextBlock _subtitle;
    private readonly Border _box;
    private readonly TextBlock _error = new() { FontSize = Theme.Body, Foreground = Theme.Bad, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly ProgressRing _busy = new() { IsActive = false, Width = 16, Height = 16 };
    private readonly Button _unlock;
    private readonly Button _hello;
    private readonly Button _securityKey; // clé de sécurité FIDO2 (0.4.1)
    private int _failures;

    public LockView(AppHost host, MainWindow window)
    {
        _host = host; _window = window;
        Background = Theme.Bg;

        /* ---------- Barre du haut : « asukey » et le menu ⋯ ; toute la bande sert à déplacer la fenêtre ---------- */
        var drag = new Grid { Height = 48, VerticalAlignment = VerticalAlignment.Top, Background = Theme.Transparent };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Height = 48, Padding = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
        head.Children.Add(new TextBlock { Text = "asukey", FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        var menu = new Button { Content = Ui.Icon("", 15), Width = 30, Height = 30, Padding = new Thickness(0), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Ui.Paint(menu, Theme.Transparent, Theme.Hover, Theme.Muted);
        AutomationProperties.SetName(menu, T("Menu"));
        menu.Flyout = Menu();
        head.Children.Add(menu);
        Children.Add(drag);
        Children.Add(head);
        window.SetDragRegion(drag, menu);

        /* ---------- Contenu centré, sans encadré ---------- */
        // Photo du profil (copie gardée hors du coffre), sinon le logo de Coffre. Jamais le nom.
        FrameworkElement logo;
        var roundLogo = false;
        var tileLogo = false; // logo d'asukey en image (0.3.2) : coins de la tuile = 14/64 de sa taille
        if (_host.Settings.LockShowPhoto && _host.Settings.LockPhoto is { } photo)
        {
            // Même carré arrondi que partout ailleurs (barre latérale, page Profil).
            logo = Ui.Avatar("", photo, 88);
            logo.HorizontalAlignment = HorizontalAlignment.Center; logo.Margin = new Thickness(0, 0, 0, 4);
            AutomationProperties.SetName(logo, T("Photo du profil"));
        }
        else if (_host.Settings.Suki != Suki.Never)
        {
            _suki = new SukiFace(140, Mood.Asleep) { VerticalAlignment = VerticalAlignment.Center };
            logo = new Border { Width = 148, Height = 86, CornerRadius = Theme.Pill(86), Background = Theme.PillFill, BorderBrush = Theme.PillLine, BorderThickness = new Thickness(1), Child = _suki };
            AutomationProperties.SetAccessibilityView(logo, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            // Elle regarde ailleurs pendant la saisie du mot de passe maître.
            _pw.PasswordChanged += (_, _) =>
            {
                if (!_opened) _suki.Set(_pw.Password.Length > 0 ? Mood.Away : _error.Visibility == Visibility.Visible ? Mood.Worried : Mood.Asleep);
            };
        }
        else
        {
            // Logo d'asukey (0.1.6, refait en 0.3.2) : le même dessin que l'icône de l'application (tuile blanche, grande serrure).
            // La tuile est carrée : l'anneau suit ses coins et « respire » au lieu de tourner.
            var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-256.png");
            if (File.Exists(file))
            {
                logo = new Image { Width = 96, Height = 96, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(file)) { DecodePixelWidth = 192 }, HorizontalAlignment = HorizontalAlignment.Center };
                tileLogo = true;
            }
            else
                logo = new Border
            {
                Width = 88, Height = 88, CornerRadius = Theme.Tile(88), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
                Child = new FontIcon { Glyph = "", FontFamily = Theme.Icons, FontSize = 36, Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            AutomationProperties.SetName(logo, "asukey");
        }
        // Anneau d'animation autour de la photo (0.1.4) : il tourne pendant la vérification, s'élargit et
        // s'efface au déverrouillage, rougit brièvement en cas d'erreur.
        logo.Margin = new Thickness(0);
        logo.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        logo.RenderTransform = _logoScale;
        _roundRing = roundLogo;
        _ringBrush.GradientStops.Add(new GradientStop { Color = Theme.Accent.Color, Offset = 0 });
        _ringBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x8B, 0x5C, 0xF6), Offset = 0.45 });
        _ringBrush.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0x00, Theme.Accent.Color.R, Theme.Accent.Color.G, Theme.Accent.Color.B), Offset = 0.9 });
        _ring.CornerRadius = roundLogo ? new CornerRadius(RingSize / 2)
            : tileLogo ? new CornerRadius(Math.Round(96 * 0.94 * 14 / 64.0 + (RingSize - 96 * 0.94) / 2)) // concentrique à la tuile (marge de 3 % dans l'image)
            : Theme.Tile(RingSize); _ring.BorderBrush = _ringBrush;
        if (_suki != null) { _ring.Width = 160; _ring.Height = 98; _ring.CornerRadius = Theme.Pill(98); }
        _ring.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5); _ring.RenderTransform = _ringScale;
        var halo = new Grid { Width = _ring.Width, Height = _ring.Height, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2), Children = { _ring, logo } };
        logo.HorizontalAlignment = HorizontalAlignment.Center; logo.VerticalAlignment = VerticalAlignment.Center;
        _title = new TextBlock { Text = T("asukey est verrouillé"), FontFamily = Theme.Display, FontSize = Theme.Subtitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Center };
        var title = _title;
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var subtitle = _subtitle = new TextBlock { Text = T("Déverrouille pour accéder à tes éléments"), FontSize = Theme.Body, Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -8, 0, 4) };

        // Windows Hello : bouton principal quand il est autorisé.
        _hello = new Button
        {
            Content = Ui.H(8, Ui.Icon("", 16, Theme.White), new TextBlock { Text = T("Déverrouiller avec Windows Hello"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }),
            Height = 40, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = Theme.Pill(40), BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed,
        };
        Ui.Paint(_hello, Theme.PillFill, new SolidColorBrush(Theme.Mix(Theme.PillFill.Color, Theme.PillInk.Color, 0.18)), Theme.PillInk);
        _hello.Click += (_, _) => _ = HelloAsync();
        // Clé de sécurité FIDO2 (0.4.1) : bouton secondaire, sous Windows Hello (ou seul s'il n'y a pas Hello).
        _securityKey = new Button
        {
            Content = Ui.H(8, Ui.Icon("\uE8D7", 16, Theme.AccentText), new TextBlock { Text = T("Déverrouiller avec une clé de sécurité"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }),
            Height = 40, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = Theme.Pill(40), BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0), Visibility = Visibility.Collapsed,
        };
        Ui.Paint(_securityKey, Theme.Tonal, Theme.TonalHover, Theme.AccentText, Theme.HighContrast ? Theme.Ink : null);
        _securityKey.Click += (_, _) => _ = SecurityKeyAsync();
        ToolTipService.SetToolTip(_securityKey, T("YubiKey ou autre clé FIDO2 : insère-la, saisis son code PIN et touche-la."));
        var orLine = new Grid { ColumnSpacing = 10, Visibility = Visibility.Collapsed };
        orLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        orLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        orLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        orLine.Children.Add(new Border { Height = 1, Background = Theme.Hairline, VerticalAlignment = VerticalAlignment.Center });
        var orText = new TextBlock { Text = T("ou"), FontSize = Theme.Caption, Foreground = Theme.Muted };
        Grid.SetColumn(orText, 1); orLine.Children.Add(orText);
        var orRight = new Border { Height = 1, Background = Theme.Hairline, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(orRight, 2); orLine.Children.Add(orRight);

        // Champ : saisie sans cadre | séparateur | flèche bleue, dans un rectangle arrondi.
        // « Disabled » aussi : pendant Windows Hello, le champ est désactivé et Windows lui remettait un fond gris.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "TextControlBorderBrushDisabled" })
            _pw.Resources[key] = Theme.Transparent;
        _pw.PlaceholderText = T("Mot de passe maître");
        _pw.BorderThickness = new Thickness(0); _pw.Background = Theme.Transparent; _pw.FontSize = Theme.Body; _pw.Padding = new Thickness(18, 5, 6, 6); _pw.VerticalAlignment = VerticalAlignment.Center; // marges de Windows (5 en haut, 6 en bas) : texte et indication centrés, le champ étant lui-même centré dans le cadre
        AutomationProperties.SetName(_pw, T("Mot de passe maître"));
        _pw.KeyDown += (sender, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = UnlockAsync(); } };
        _unlock = new Button
        {
            Width = 44, Height = 42, Padding = new Thickness(0), CornerRadius = new CornerRadius(0, 21, 21, 0), BorderThickness = new Thickness(0),
            Content = new Grid { Children = { Ui.Icon("", 16, Theme.Accent), _busy } },
        };
        Ui.Paint(_unlock, Theme.Transparent, Theme.Hover, Theme.Accent);
        _unlock.Click += (_, _) => _ = UnlockAsync();
        AutomationProperties.SetName(_unlock, T("Déverrouiller"));
        ToolTipService.SetToolTip(_unlock, T("Déverrouiller (Entrée)"));
        var field = new Grid();
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        field.Children.Add(_pw);
        var divider = new Border { Background = Theme.Line2, Margin = new Thickness(0, 9, 0, 9) };
        Grid.SetColumn(divider, 1); field.Children.Add(divider);
        Grid.SetColumn(_unlock, 2); field.Children.Add(_unlock);
        _box = new Border { Height = 44, CornerRadius = Theme.Pill(44), Background = Theme.Surface, BorderBrush = Theme.Line2, BorderThickness = new Thickness(1), Child = field, RenderTransform = _shake };
        _pw.GotFocus += (_, _) => { _box.BorderBrush = Theme.Ink; UpdateCapsLock(); };
        _pw.LostFocus += (_, _) => { _box.BorderBrush = Theme.Line2; _caps.Visibility = Visibility.Collapsed; };
        _pw.KeyUp += (_, _) => UpdateCapsLock();

        // Aide : Windows Hello exigeant d'abord le mot de passe, oubli.
        var hint = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var keys = _host.SecurityKeysForVault.Count > 0;
        if (_host.HelloAllowedNow) { _hello.Visibility = Visibility.Visible; orLine.Visibility = Visibility.Visible; hint.Visibility = Visibility.Collapsed; }
        if (_host.SecurityKeyAllowedNow) { _securityKey.Visibility = Visibility.Visible; orLine.Visibility = Visibility.Visible; hint.Visibility = Visibility.Collapsed; }
        if (_hello.Visibility == Visibility.Visible || _securityKey.Visibility == Visibility.Visible) hint.Visibility = Visibility.Collapsed;
        else if (_host.Settings.HelloBlob != null && keys) hint.Text = T("Saisis ton mot de passe maître pour réactiver Windows Hello et ta clé de sécurité.");
        else if (_host.Settings.HelloBlob != null) hint.Text = T("Saisis ton mot de passe maître pour réactiver Windows Hello.");
        else if (keys) hint.Text = T("Saisis ton mot de passe maître pour réactiver ta clé de sécurité.");
        else hint.Visibility = Visibility.Collapsed;
        var forgot = new HyperlinkButton { Content = T("Mot de passe oublié ?"), FontSize = Theme.Body, Padding = new Thickness(4, 2, 4, 2), Foreground = Theme.AccentText, HorizontalAlignment = HorizontalAlignment.Center };
        forgot.Click += (_, _) => _ = RecoveryAsync();

        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(halo);
        stack.Children.Add(title);
        stack.Children.Add(subtitle);
        stack.Children.Add(Ui.V(14, Ui.V(8, _hello, _securityKey), orLine, Ui.V(8, _box, _caps, _error), hint)); // sans carte depuis 1.0.0
        stack.Children.Add(forgot);
        stack.Width = 340;
        stack.HorizontalAlignment = HorizontalAlignment.Center; stack.VerticalAlignment = VerticalAlignment.Center;
        stack.Margin = new Thickness(16, 48, 16, 56);
        Children.Add(stack);

        /* ---------- Pied : verrouillage automatique et raccourci ---------- */
        var footText = _host.Settings.AutoLockMinutes > 0
            ? T("Verrouillé automatiquement après {0} min d'inactivité · Ctrl+Q pour quitter", _host.Settings.AutoLockMinutes)
            : T("Ctrl+Q pour quitter");
        if (_host.Policy.Organization is { Length: > 0 } org) footText = T("Géré par {0}", org) + " · " + footText;
        Children.Add(new TextBlock { Text = footText, FontSize = Theme.Caption, Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 14), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });

        var close = new KeyboardAccelerator { Key = Windows.System.VirtualKey.W, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        close.Invoked += (_, e) => { e.Handled = true; _window.Close(); };
        var quit = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Q, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        quit.Invoked += (_, e) => { e.Handled = true; _window.Close(); };
        KeyboardAccelerators.Add(close); KeyboardAccelerators.Add(quit);
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        Loaded += (_, _) =>
        {
            if (_hello.Visibility == Visibility.Visible) _ = HelloAsync();
            else _pw.Focus(FocusState.Programmatic);
        };
    }

    /// <summary>Menu ⋮ du coffre verrouillé : seulement ce qui marche sans ouvrir le coffre (entrées grisées retirées en 0.3.1).</summary>
    private MenuFlyout Menu()
    {
        var m = new MenuFlyout();
        MenuFlyoutItem Item(string text, Action? click, string? keys = null)
        {
            var i = new MenuFlyoutItem { Text = text, IsEnabled = click != null };
            if (keys != null) i.KeyboardAcceleratorTextOverride = keys;
            if (click != null) i.Click += (_, _) => click();
            m.Items.Add(i);
            return i;
        }
        Item(T("Ouvrir un autre coffre…"), async () =>
        {
            var f = await Ui.PickOpenAsync(".vault");
            if (f == null) return;
            _host.Settings.VaultPath = f; _host.SaveSettings(); _window.ShowLockScreen();
        });
        Item(T("Créer un nouveau coffre…"), () => _window.ShowOnboarding());
        Item(T("Mot de passe oublié…"), () => _ = RecoveryAsync());
        m.Items.Add(new MenuFlyoutSeparator());
        Item(T("Rechercher une mise à jour"), () => _ = Updates.CheckAsync(_host));
        var help = new MenuFlyoutSubItem { Text = T("Aide") };
        var docs = new MenuFlyoutItem { Text = T("Guide de démarrage") };
        docs.Click += (_, _) => _ = GuideDialog.ShowAsync();
        help.Items.Add(docs);
        m.Items.Add(help);
        m.Items.Add(new MenuFlyoutSeparator());
        Item(T("Fermer"), () => _window.Close(), "Ctrl+W");
        Item(T("Quitter"), () => _window.Close(), "Ctrl+Q");
        return m;
    }

    private void Busy(bool on)
    {
        _busy.IsActive = on; ((Grid)_unlock.Content).Children[0].Opacity = on ? 0 : 1;
        _unlock.IsEnabled = !on; _hello.IsEnabled = !on; _securityKey.IsEnabled = !on; _pw.IsEnabled = !on;
        if (on) StartSpin(); else StopSpin();
    }

    private static bool Animations => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    private static DoubleAnimation Anim(DependencyObject target, string property, double to, double ms, bool dependent = false, EasingFunctionBase? ease = null)
    {
        var a = new DoubleAnimation { To = to, Duration = new Duration(TimeSpan.FromMilliseconds(ms)), EnableDependentAnimation = dependent, EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(a, target); Storyboard.SetTargetProperty(a, property);
        return a;
    }

    private static Storyboard Play(params Timeline[] animations)
    {
        var sb = new Storyboard();
        foreach (var a in animations) sb.Children.Add(a);
        sb.Begin();
        return sb;
    }

    /// <summary>Vérification en cours : l'anneau apparaît et son dégradé tourne autour de la photo.</summary>
    private void StartSpin()
    {
        _ringScale.ScaleX = _ringScale.ScaleY = 1; _flashing = false;
        _ringBrush.GradientStops[0].Color = Theme.Accent.Color;
        if (!Animations) { _ring.Opacity = 1; return; }
        Play(Anim(_ring, "Opacity", 1, 180));
        // Animations indépendantes (fil de composition) : photo ronde, l'anneau tourne ; photo carrée, il respire.
        _spinning = new Storyboard();
        if (_roundRing)
        {
            var spin = new DoubleAnimation { From = 0, To = 360, Duration = new Duration(TimeSpan.FromMilliseconds(1100)), RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTarget(spin, _ringScale); Storyboard.SetTargetProperty(spin, "Rotation");
            _spinning.Children.Add(spin);
        }
        else
            foreach (var axis in new[] { "ScaleX", "ScaleY" })
            {
                var pulse = new DoubleAnimation { From = 1, To = 1.06, Duration = new Duration(TimeSpan.FromMilliseconds(650)), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                Storyboard.SetTarget(pulse, _ringScale); Storyboard.SetTargetProperty(pulse, axis);
                _spinning.Children.Add(pulse);
            }
        _spinning.Begin();
    }

    private void StopSpin()
    {
        _spinning?.Stop(); _spinning = null;
        if (_flashing) return; // l'anneau rouge de l'erreur s'efface de lui-même
        if (Animations) Play(Anim(_ring, "Opacity", 0, 220)); else _ring.Opacity = 0;
    }

    /// <summary>
    /// Déverrouillé : la photo grossit un peu puis revient, l'anneau s'élargit en s'effaçant, le titre devient
    /// « Coffre déverrouillé » ; le coffre s'ouvre ensuite (environ 0,5 s ; immédiat si les animations sont coupées).
    /// </summary>
    private async Task CelebrateAsync()
    {
        _spinning?.Stop(); _spinning = null;
        _title.Text = T("asukey déverrouillé");
        _opened = true; _suki?.Set(Mood.Happy);
        if (!Animations) return;
        _ring.Opacity = 1; _ringScale.Rotation = 0;
        var bounce = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 };
        Play(Anim(_logoScale, "ScaleX", 1.08, 220, ease: bounce), Anim(_logoScale, "ScaleY", 1.08, 220, ease: bounce),
             Anim(_ringScale, "ScaleX", 1.35, 480), Anim(_ringScale, "ScaleY", 1.35, 480), Anim(_ring, "Opacity", 0, 480));
        await Task.Delay(220);
        Play(Anim(_logoScale, "ScaleX", 1, 200), Anim(_logoScale, "ScaleY", 1, 200));
        await Task.Delay(280);
    }

    /// <summary>Erreur : l'anneau rougit brièvement autour de la photo.</summary>
    private bool _flashing;

    private async Task FlashAsync()
    {
        _spinning?.Stop(); _spinning = null;
        _flashing = true;
        _ringBrush.GradientStops[0].Color = ((SolidColorBrush)Theme.Bad).Color;
        _ringScale.Rotation = 0; _ring.Opacity = 1;
        if (Animations) { Play(Anim(_ring, "Opacity", 0, 700)); await Task.Delay(700); } else _ring.Opacity = 0;
        _flashing = false;
    }

    private void Fail(string message)
    {
        _error.Text = message; _error.Visibility = Visibility.Visible; _suki?.Set(Mood.Worried); _pw.Password = ""; _pw.Focus(FocusState.Programmatic);
        Shake();
        _ = FlashAsync();
    }

    /// <summary>Avertissement « Verr. Maj est activée » pendant la saisie du mot de passe.</summary>
    private void UpdateCapsLock()
    {
        var state = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.CapitalLock);
        _caps.Visibility = (state & Windows.UI.Core.CoreVirtualKeyStates.Locked) != 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Petite secousse du champ après une erreur (sauf si les animations sont désactivées dans Windows).</summary>
    private void Shake()
    {
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) return;
        var anim = new DoubleAnimationUsingKeyFrames();
        var t = 0.0;
        foreach (var x in new[] { -8.0, 8, -6, 6, -3, 0 })
        {
            t += 55;
            anim.KeyFrames.Add(new LinearDoubleKeyFrame { Value = x, KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(t)) });
        }
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(anim, _shake);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(anim, "X");
        var sb = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        sb.Children.Add(anim);
        sb.Begin();
    }

    /// <summary>
    /// Fichier plus ancien que la dernière version vue sur ce PC (0.1.5) : ancienne copie remise à la place du coffre
    /// (dossier synchronisé compromis, historique de OneDrive…). On ne l'ouvre qu'avec l'accord explicite.
    /// </summary>
    private static Task<bool> ConfirmOlderAsync(VaultRollbackException e)
    {
        string When(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.ToString("d MMMM yyyy, HH:mm", Culture);
        Diagnostics.Log($"Coffre plus ancien que prévu : fichier du {When(e.FileUpdated)}, déjà vu au {When(e.LastSeen)}");
        return Dialogs.ConfirmAsync(null, T("Ce coffre est une ancienne version"),
            T("Ce fichier date du {0}. Ce PC a déjà ouvert une version plus récente, du {1}.", When(e.FileUpdated), When(e.LastSeen)) + "\n\n"
            + T("Si tu n'as pas restauré une ancienne copie toi-même, quelqu'un a pu remplacer ton coffre, par exemple par une version avec un ancien mot de passe maître. N'ouvre pas ce fichier. Récupère la version la plus récente dans l'historique de ton dossier synchronisé (OneDrive, Dropbox…)."),
            T("Ouvrir quand même"), destructive: true);
    }

    private async Task UnlockAsync(string? secretKey = null, bool allowOlder = false)
    {
        if (_pw.Password.Length == 0) return;
        Busy(true); _error.Visibility = Visibility.Collapsed;
        try
        {
            await _host.WhenLockFinished;
            await _host.Cloud.PullBeforeUnlockAsync(); // version la plus récente du cloud (0.1.5.1)
            var s = await VaultSession.OpenAsync(_host.Settings.VaultPath, _pw.Password, _host.Policy, secretKey, allowOlder);
            _pw.Password = "";
            await CelebrateAsync();
            _host.Opened(s, viaPassword: true);
            if (s.MigratedExamples > 0) _host.Notify(T("{0} exemples de démonstration retirés du coffre.", s.MigratedExamples));
        }
        catch (VaultRollbackException e)
        {
            Busy(false);
            if (await ConfirmOlderAsync(e)) await UnlockAsync(secretKey, allowOlder: true);
            else { _pw.Password = ""; Fail(T("Ancienne version du coffre : non ouverte.")); }
            return;
        }
        catch (VaultException e) when (e.Code is "SECRET_KEY" or "SECRET_KEY_WRONG")
        {
            // Nouvel appareil : la clé secrète du kit d'urgence est demandée une fois, puis mémorisée.
            Busy(false);
            var key = await Dialogs.PromptAsync(T("Clé secrète"),
                (e.Code == "SECRET_KEY_WRONG" ? T("Cette clé secrète ne correspond pas à ce coffre.") + "\n\n" : "")
                + T("Ce coffre est protégé par une clé secrète. Saisis celle de ton kit d'urgence (C7-XXXXXX-…)."), action: "Déverrouiller");
            if (string.IsNullOrWhiteSpace(key)) { _pw.Password = ""; _pw.Focus(FocusState.Programmatic); return; }
            await UnlockAsync(key, allowOlder);
            return;
        }
        catch (VaultException e) when (e.Code == "PASSWORD")
        {
            _failures++;
            // Délai croissant après plusieurs échecs (le coût d'Argon2id protège déjà contre les attaques hors ligne).
            if (_failures >= 3) await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, _failures - 2))));
            Fail(T("Mot de passe incorrect."));
        }
        catch (Exception e) when (e is VaultException or IOException or UnauthorizedAccessException)
        {
            Fail(e is FileNotFoundException ? T("Fichier du coffre introuvable.") : e.Message);
        }
        finally { Busy(false); }
    }

    /// <summary>
    /// Un champ de connexion attend asukey dans le navigateur (0.4.0) : on le dit sous le titre et Windows Hello se lance
    /// tout de suite (sinon, le champ du mot de passe maître prend le focus).
    /// </summary>
    public void BrowserRequest(string site)
    {
        if (site.Length > 0) _subtitle.Text = T("{0} attend asukey : déverrouille pour remplir.", site);
        if (_hello.Visibility == Visibility.Visible && _hello.IsEnabled) _ = HelloAsync();
        else if (_pw.IsEnabled) _pw.Focus(FocusState.Programmatic);
    }

    private async Task HelloAsync(bool allowOlder = false)
    {
        if (_host.Settings.HelloBlob is not { } blob || _busy.IsActive) return; // déjà en cours (navigateur et ouverture de l'écran en même temps)
        Busy(true); _error.Visibility = Visibility.Collapsed;
        byte[]? dek = null;
        try
        {
            dek = await WindowsHello.UnlockAsync(blob);
            await _host.WhenLockFinished;
            await _host.Cloud.PullBeforeUnlockAsync();
            var s = await VaultSession.OpenWithKeyAsync(_host.Settings.VaultPath, dek, _host.Policy, allowOlder);
            await CelebrateAsync();
            _host.Opened(s, viaPassword: false);
        }
        catch (OperationCanceledException) { _pw.Focus(FocusState.Programmatic); }
        catch (VaultRollbackException e)
        {
            if (dek != null) CryptographicOperations.ZeroMemory(dek);
            dek = null; Busy(false);
            if (await ConfirmOlderAsync(e)) await HelloAsync(allowOlder: true);
            else Fail(T("Ancienne version du coffre : non ouverte."));
        }
        catch (Exception e)
        {
            Diagnostics.Log("Windows Hello : " + e.Message);
            Fail(T("Échec de Windows Hello. Utilise ton mot de passe maître."));
        }
        finally { if (dek != null) CryptographicOperations.ZeroMemory(dek); Busy(false); }
    }

    /// <summary>Clé de sécurité FIDO2 (0.4.1) : Windows demande la clé, son code PIN et un toucher, puis le coffre s'ouvre.</summary>
    private async Task SecurityKeyAsync(bool allowOlder = false)
    {
        if (_busy.IsActive) return;
        Busy(true); _error.Visibility = Visibility.Collapsed;
        byte[]? dek = null;
        try
        {
            dek = await _host.UnlockWithSecurityKeyAsync();
            await _host.WhenLockFinished;
            await _host.Cloud.PullBeforeUnlockAsync();
            var s = await VaultSession.OpenWithKeyAsync(_host.Settings.VaultPath, dek, _host.Policy, allowOlder, audit: "unlock_security_key");
            await CelebrateAsync();
            _host.Opened(s, viaPassword: false);
        }
        catch (OperationCanceledException) { _pw.Focus(FocusState.Programmatic); }
        catch (VaultRollbackException e)
        {
            if (dek != null) CryptographicOperations.ZeroMemory(dek);
            dek = null; Busy(false);
            if (await ConfirmOlderAsync(e)) await SecurityKeyAsync(allowOlder: true);
            else Fail(T("Ancienne version du coffre : non ouverte."));
        }
        catch (Asukey.Core.Passkeys.SecurityKeyException e) { Fail(e.Message); }
        catch (VaultException e) when (e.Code is "SECURITY_KEY") { Fail(e.Message); }
        catch (VaultException e) when (e.Code is "STALE") { Fail(T("Cette clé de sécurité ne correspond plus au coffre : déverrouille avec ton mot de passe maître, puis enregistre-la à nouveau.")); }
        catch (Exception e)
        {
            Diagnostics.Log("Clé de sécurité : " + e.Message);
            Fail(T("Échec de la clé de sécurité. Utilise ton mot de passe maître."));
        }
        finally { if (dek != null) CryptographicOperations.ZeroMemory(dek); Busy(false); }
    }

    private async Task RecoveryAsync()
    {
        var code = await Dialogs.PromptAsync(T("Clé de récupération"), T("Saisis la clé de ton kit d'urgence (XXXXX-XXXXX-…)"), action: "Continuer");
        if (string.IsNullOrWhiteSpace(code)) return;
        try
        {
            VaultSession s;
            await _host.WhenLockFinished;
            try { s = await VaultSession.OpenWithRecoveryAsync(_host.Settings.VaultPath, code, _host.Policy); }
            catch (VaultRollbackException e)
            {
                if (!await ConfirmOlderAsync(e)) { Fail(T("Ancienne version du coffre : non ouverte.")); return; }
                s = await VaultSession.OpenWithRecoveryAsync(_host.Settings.VaultPath, code, _host.Policy, allowOlder: true);
            }
            string? next;
            while (true)
            {
                next = await Dialogs.PromptAsync(T("Nouveau mot de passe maître"), T("Choisis un nouveau mot de passe maître (au moins {0} caractères).", _host.Policy.MinMasterPasswordLength), secret: true, action: "Enregistrer");
                if (next == null) { s.Dispose(); return; }
                try { await s.ChangePasswordAsync(null, next); break; }
                catch (VaultException e) { await Dialogs.ErrorAsync(e.Message); }
            }
            _host.Opened(s, viaPassword: true);
            await Dialogs.InfoAsync(T("Accès rétabli"), T("Mot de passe maître modifié. Ta clé de récupération reste valable."));
        }
        catch (VaultException e) { Fail(e.Code is "RECOVERY_CODE" ? T("Clé de récupération incorrecte.") : e.Message); }
    }
}
