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
/// Écran de verrouillage (0.1.4) : épuré, sans encadré. Au centre, la photo du profil ou le logo, entourée d'une vague pendant la saisie (LockScene.cs), puis Windows Hello
/// en bouton principal quand il est autorisé, puis le mot de passe ;
/// avertissement Verr. Maj, secousse en cas d'erreur, rappel du verrouillage automatique en bas.
/// Rien de personnel n'est affiché : ni prénom, ni photo, ni compte Windows, ni nom du fichier du coffre.
/// </summary>
public sealed partial class LockView : Grid
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly PasswordBox _pw = new();
    private readonly TextBlock _caps = new() { Text = T("Verr. Maj est activée"), FontSize = Theme.Caption, Foreground = Theme.Warn, Visibility = Visibility.Collapsed, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TranslateTransform _shake = new();
    private readonly LockScene _scene; // photo et vague (1.0.0)
    private TextBlock _title = null!;
    private readonly TextBlock _subtitle;
    private readonly Border _box;
    private readonly TextBlock _error = new() { FontSize = Theme.Body, Foreground = Theme.Bad, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ProgressRing _busy = new() { IsActive = false, Width = 16, Height = 16 };
    private readonly Button _unlock;
    private readonly Button _hello;
    private readonly Button _securityKey; // clé de sécurité FIDO2 (0.4.1)
    private readonly TextBlock _helloHint = new() { FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed };
    private int _failures;

    public LockView(AppHost host, MainWindow window, bool afterLock = false)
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
        var vaultBadge = new Border
        {
            CornerRadius = Theme.Pill(28), Height = 28, Padding = new Thickness(11, 0, 12, 0), Margin = new Thickness(0, 10, 20, 0),
            Background = Theme.Tonal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Child = Ui.H(6, Ui.Icon("\uE72E", 12, Theme.Muted), new TextBlock { Text = T("Coffre chiffré"), FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center }),
        };
        Children.Add(drag);
        Children.Add(head);
        Children.Add(vaultBadge);
        window.SetDragRegion(drag, menu);

        /* ---------- Contenu centré, sans encadré ---------- */
        // Photo du profil (copie gardée hors du coffre), sinon le logo de Coffre. Jamais le nom.
        FrameworkElement logo;
        double corner;
        if (_host.Settings.LockShowPhoto && _host.Settings.LockPhoto is { } photo)
        {
            // Même carré arrondi que partout ailleurs (barre latérale, page Profil).
            logo = Ui.Avatar("", photo, 96); corner = Theme.Tile(96).TopLeft;
            AutomationProperties.SetName(logo, T("Photo du profil"));
        }
        else
        {
            // Logo d'asukey (0.1.6, refait en 0.3.2) : le même dessin que l'icône de l'application (tuile blanche, grande serrure).
            var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-256.png");
            if (File.Exists(file))
            {
                // L'image a une marge de 2 % : à 100 px, la tuile en fait 96, et ses coins 14/64 de sa taille.
                logo = new Image { Width = 100, Height = 100, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(file)) { DecodePixelWidth = 200 } };
                corner = 21;
            }
            else
            {
                corner = Theme.Tile(96).TopLeft;
                logo = new Border
                {
                    Width = 96, Height = 96, CornerRadius = Theme.Tile(96), Background = Theme.Accent,
                    Child = new FontIcon { Glyph = "\uE72E", FontFamily = Theme.Icons, FontSize = 36, Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
            }
            AutomationProperties.SetName(logo, "asukey");
        }
        _scene = new LockScene(logo, corner);
        _pw.PasswordChanged += (_, _) => _scene.Typing(_pw.Password.Length > 0);
        // Fenêtre basse : la scène rétrécit pour laisser la place aux boutons.
        var halo = new Viewbox { Child = _scene, Height = _scene.Height, HorizontalAlignment = HorizontalAlignment.Center };
        SizeChanged += (_, e) => halo.Height = _scene.Height * Math.Clamp((e.NewSize.Height - 480) / 220, 0.55, 1);
        _title = new TextBlock { Text = T("asukey est verrouillé"), FontFamily = Theme.Display, FontSize = Theme.Subtitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Center };
        var title = _title;
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var subtitle = _subtitle = new TextBlock { Text = T("Déverrouille pour accéder à tes éléments"), FontSize = Theme.Body, Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -8, 0, 4) };

        // Windows Hello : bouton principal.
        _hello = new Button
        {
            Content = Ui.H(8, Ui.Icon("", 16, Theme.OnAccentFill), new TextBlock { Text = T("Déverrouiller avec Windows Hello"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }),
            Height = 36, MinHeight = 36, Padding = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0), Visibility = Visibility.Collapsed,
        };
        Ui.Paint(_hello, Theme.AccentFill, new SolidColorBrush(Theme.Mix(Theme.AccentFill.Color, Theme.OnAccentFill.Color, 0.14)), Theme.OnAccentFill, Theme.HighContrast ? Theme.Ink : null);
        _hello.Click += (_, _) => _ = HelloAsync();
        // Clé de sécurité FIDO2 : bouton secondaire tonal bordé.
        _securityKey = new Button
        {
            Content = Ui.H(8, Ui.Icon("\uE8D7", 16, Theme.Ink), new TextBlock { Text = T("Déverrouiller avec une clé de sécurité"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }),
            Height = 36, MinHeight = 36, Padding = new Thickness(14, 0, 14, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed,
        };
        Ui.Paint(_securityKey, Theme.Tonal, Theme.TonalHover, Theme.Ink, Theme.HighContrast ? Theme.Ink : Theme.LayerStroke);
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

        // Champ : saisie sans cadre | séparateur | flèche bleue, dans un champ Fluent 8 px.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled", "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "TextControlBorderBrushDisabled" })
            _pw.Resources[key] = Theme.Transparent;
        _pw.PlaceholderText = T("Mot de passe maître");
        _pw.BorderThickness = new Thickness(0); _pw.Background = Theme.Transparent; _pw.FontSize = Theme.Body; _pw.Padding = new Thickness(12, 5, 6, 6); _pw.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(_pw, T("Mot de passe maître"));
        _pw.KeyDown += (sender, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; _ = _pw.Password.Length == 0 && _hello.Visibility == Visibility.Visible ? HelloAsync() : UnlockAsync(); } };
        _unlock = new Button
        {
            Width = 38, Height = 36, Padding = new Thickness(0), CornerRadius = new CornerRadius(0, 7, 7, 0), BorderThickness = new Thickness(0),
            Content = new Grid { Children = { Ui.Icon("", 15, Theme.Accent), _busy } },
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
        var divider = new Border { Background = Theme.Hairline, Margin = new Thickness(0, 7, 0, 7) };
        Grid.SetColumn(divider, 1); field.Children.Add(divider);
        Grid.SetColumn(_unlock, 2); field.Children.Add(_unlock);
        _box = new Border { Height = 38, CornerRadius = Theme.RadiusControl, Background = Theme.Layer, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1), Child = field, RenderTransform = _shake };
        _pw.GotFocus += (_, _) => { _box.BorderBrush = Theme.AccentFill; _box.BorderThickness = new Thickness(2); UpdateCapsLock(); };
        _pw.LostFocus += (_, _) => { _box.BorderBrush = Theme.LayerStroke; _box.BorderThickness = new Thickness(1); _caps.Visibility = Visibility.Collapsed; };
        _pw.KeyUp += (_, _) => UpdateCapsLock();

        // Aide : Windows Hello exigeant d'abord le mot de passe, oubli.
        var hint = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var keys = _host.SecurityKeysForVault.Count > 0;
        if (_host.HelloAllowedNow) { _hello.Visibility = Visibility.Visible; orLine.Visibility = Visibility.Visible; hint.Visibility = Visibility.Collapsed; _helloHint.Text = T("Appuie sur Entrée pour Windows Hello, ou saisis ton mot de passe."); _helloHint.Visibility = Visibility.Visible; }
        if (_host.SecurityKeyAllowedNow) { _securityKey.Visibility = Visibility.Visible; orLine.Visibility = Visibility.Visible; hint.Visibility = Visibility.Collapsed; }
        if (_hello.Visibility == Visibility.Visible || _securityKey.Visibility == Visibility.Visible) hint.Visibility = Visibility.Collapsed;
        else if (_host.Settings.HelloBlob != null && keys) hint.Text = T("Saisis ton mot de passe maître pour réactiver Windows Hello et ta clé de sécurité.");
        else if (_host.Settings.HelloBlob != null) hint.Text = T("Saisis ton mot de passe maître pour réactiver Windows Hello.");
        else if (keys) hint.Text = T("Saisis ton mot de passe maître pour réactiver ta clé de sécurité.");
        else hint.Visibility = Visibility.Collapsed;
        var forgot = new HyperlinkButton { Content = T("Mot de passe oublié ?"), FontSize = Theme.Body, Padding = new Thickness(8, 4, 8, 4), Foreground = Theme.AccentText, HorizontalAlignment = HorizontalAlignment.Center };
        forgot.Click += (_, _) => _ = RecoveryAsync();

        var stack = new StackPanel { Spacing = 14 };
        stack.Children.Add(halo);
        stack.Children.Add(title);
        stack.Children.Add(subtitle);
        stack.Children.Add(Ui.V(14, Ui.V(8, _hello, _helloHint, _securityKey), orLine, Ui.V(8, _box, _caps, _error), hint));
        stack.Children.Add(forgot);
        var card = new Border
        {
            Width = 376, Background = Theme.CardBg, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1),
            CornerRadius = Theme.RadiusCard, Padding = new Thickness(24, 22, 24, 22),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 48, 16, 56), Child = stack,
        };
        Children.Add(card);

        /* ---------- Pied : verrouillage automatique et raccourci ---------- */
        var footText = _host.Settings.AutoLockMinutes > 0
            ? T("Verrouillé automatiquement après {0} min d'inactivité · Ctrl+Q pour quitter", _host.Settings.AutoLockMinutes)
            : T("Ctrl+Q pour quitter");
        if (_host.Policy.Organization is { Length: > 0 } org) footText = T("Géré par {0}", org) + " · " + footText;
        Children.Add(new TextBlock { Text = footText, FontSize = Theme.Caption, Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 14), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });

        var close = new KeyboardAccelerator { Key = Windows.System.VirtualKey.W, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        close.Invoked += (_, e) => { e.Handled = true; _window.Close(); };
        var quit = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Q, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        quit.Invoked += (_, e) => { e.Handled = true; _window.Quit(); };
        KeyboardAccelerators.Add(close); KeyboardAccelerators.Add(quit);
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;

        Loaded += (_, _) =>
        {
            if (_hello.Visibility != Visibility.Visible) { _pw.Focus(FocusState.Programmatic); return; }
            if (!afterLock) { _ = HelloAsync(); return; }
            // Coffre qu'on vient de verrouiller (1.0.1) : Windows Hello ne se lance pas tout de suite. La caméra le
            // rouvrait aussitôt quand on restait devant l'écran. Entrée le lance tant que le champ est
            // vide, et on peut aussi taper son mot de passe sans cliquer.
            _pw.Focus(FocusState.Programmatic);
            _left = Native.GetForegroundWindow() != _window.Hwnd; // verrouillé en réduisant la fenêtre, ou pendant qu'elle est derrière
            _window.Activated += OnReturn;
        };
        Unloaded += (_, _) => _window.Activated -= OnReturn;
    }

    private bool _left;

    /// <summary>La fenêtre a été quittée puis reprise depuis le verrouillage : Windows Hello se lance, une seule fois.</summary>
    private void OnReturn(object sender, WindowActivatedEventArgs e)
    {
        if (e.WindowActivationState == WindowActivationState.Deactivated) { _left = true; return; }
        if (!_left) return;
        _window.Activated -= OnReturn;
        if (_hello.IsEnabled && _pw.Password.Length == 0) _ = HelloAsync();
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
        Item(T("Quitter"), () => _window.Quit(), "Ctrl+Q");
        return m;
    }

    private void Busy(bool on)
    {
        _busy.IsActive = on; ((Grid)_unlock.Content).Children[0].Opacity = on ? 0 : 1;
        _unlock.IsEnabled = !on; _hello.IsEnabled = !on; _securityKey.IsEnabled = !on; _pw.IsEnabled = !on;
        _scene.Checking(on);
        // Un champ désactivé ne prend pas le focus (1.0.1) : après une erreur, il lui revient ici, et on retape sans cliquer.
        if (!on && _refocus) { _refocus = false; _pw.Focus(FocusState.Programmatic); }
    }

    private bool _refocus;

    /// <summary>Le curseur revient dans le mot de passe, tout de suite ou dès que le champ est réactivé.</summary>
    private void FocusPassword()
    {
        if (_pw.IsEnabled) _pw.Focus(FocusState.Programmatic); else _refocus = true;
    }

    /// <summary>Déverrouillé : la vague s'élargit, puis le coffre s'affiche.</summary>
    private async Task CelebrateAsync()
    {
        _title.Text = T("asukey déverrouillé");
        await _scene.WakeAsync();
    }

    private void Fail(string message)
    {
        _error.Text = message; _error.Visibility = Visibility.Visible; _pw.Password = ""; FocusPassword();
        Shake();
        _scene.Fail();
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

    private async Task UnlockAsync(string? secretKey = null, bool allowOlder = false, bool pull = true)
    {
        if (_pw.Password.Length == 0) return;
        Busy(true); _error.Visibility = Visibility.Collapsed;
        try
        {
            await _host.WhenLockFinished;
            if (pull) await _host.Cloud.PullBeforeUnlockAsync(); // version la plus récente du cloud (0.1.5.1)
            var s = await VaultSession.OpenAsync(_host.Settings.VaultPath, _pw.Password, _host.Policy, secretKey, allowOlder);
            _pw.Password = "";
            await CelebrateAsync();
            _host.Opened(s, viaPassword: true);
            if (s.MigratedExamples > 0) _host.Notify(T("{0} exemples de démonstration retirés du coffre.", s.MigratedExamples));
        }
        catch (VaultRollbackException e)
        {
            Busy(false);
            if (await ConfirmOlderAsync(e)) await UnlockAsync(secretKey, allowOlder: true, pull: false);
            else if (IsLoaded) { _pw.Password = ""; Fail(T("Ancienne version du coffre : non ouverte.")); }
            return;
        }
        catch (VaultException e) when (e.Code is "SECRET_KEY" or "SECRET_KEY_WRONG")
        {
            // Nouvel appareil : la clé secrète du kit d'urgence est demandée une fois, puis mémorisée.
            Busy(false);
            var key = await Dialogs.PromptAsync(T("Clé secrète"),
                (e.Code == "SECRET_KEY_WRONG" ? T("Cette clé secrète ne correspond pas à ce coffre.") + "\n\n" : "")
                + T("Ce coffre est protégé par une clé secrète. Saisis celle de ton kit d'urgence (C7-XXXXXX-…)."), action: "Déverrouiller");
            if (string.IsNullOrWhiteSpace(key)) { _pw.Password = ""; if (IsLoaded) _pw.Focus(FocusState.Programmatic); return; }
            await UnlockAsync(key, allowOlder, pull: false);
            return;
        }
        catch (VaultException e) when (e.Code == "PASSWORD")
        {
            _failures++;
            // Délai croissant après plusieurs échecs (le coût d'Argon2id protège déjà contre les attaques hors ligne).
            if (_failures >= 3) await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, _failures - 2))));
            if (IsLoaded) Fail(T("Mot de passe incorrect."));
        }
        catch (Exception e) when (e is VaultException or IOException or UnauthorizedAccessException)
        {
            if (IsLoaded) Fail(e is FileNotFoundException ? T("Fichier du coffre introuvable.") : SaveErrors.Explain(e));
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
        if (_host.Settings.HelloBlob == null || _busy.IsActive) return; // déjà en cours (navigateur et ouverture de l'écran en même temps)
        Busy(true); _error.Visibility = Visibility.Collapsed;
        try
        {
            var s = await _host.OpenWithHelloAsync(allowOlder);
            if (_host.Session != null) { s.Dispose(); return; } // ouvert entre-temps par la pilule de Suki
            await CelebrateAsync();
            _host.Opened(s, viaPassword: false);
        }
        catch (OperationCanceledException) { FocusPassword(); }
        catch (VaultRollbackException e)
        {
            Busy(false);
            if (await ConfirmOlderAsync(e)) await HelloAsync(allowOlder: true);
            else Fail(T("Ancienne version du coffre : non ouverte."));
        }
        catch (Exception e)
        {
            Diagnostics.Log("Windows Hello : " + e.Message);
            Fail(T("Échec de Windows Hello. Utilise ton mot de passe maître."));
        }
        finally { Busy(false); }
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
        catch (OperationCanceledException) { FocusPassword(); }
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
        VaultSession? opened = null;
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
            opened = s;
            string? next;
            while (true)
            {
                next = await Dialogs.PromptAsync(T("Nouveau mot de passe maître"), T("Choisis un nouveau mot de passe maître (au moins {0} caractères).", _host.Policy.MinMasterPasswordLength), secret: true, action: "Enregistrer");
                if (next == null) { s.Dispose(); return; }
                // Deux saisies (1.0.1) : une faute de frappe cachée refermerait le coffre aussitôt.
                var again = await Dialogs.PromptAsync(T("Nouveau mot de passe maître"), T("Confirme le nouveau mot de passe"), secret: true, action: "Enregistrer");
                if (again == null) { s.Dispose(); return; }
                if (again != next) { await Dialogs.ErrorAsync(T("Les deux mots de passe ne correspondent pas.")); continue; }
                try { await s.ChangePasswordAsync(null, next); break; }
                catch (VaultException e) { await Dialogs.ErrorAsync(e.Message); }
                catch (Exception e) when (SaveErrors.IsFileProblem(e)) { await Dialogs.ErrorAsync(SaveErrors.Explain(e)); }
            }
            opened = null;
            _host.Opened(s, viaPassword: true);
            await Dialogs.InfoAsync(T("Accès rétabli"), T("Mot de passe maître modifié. Ta clé de récupération reste valable."));
        }
        catch (VaultException e) { Fail(e.Code is "RECOVERY_CODE" ? T("Clé de récupération incorrecte.") : e.Message); }
        catch (Exception e) when (SaveErrors.IsFileProblem(e)) { Fail(e is FileNotFoundException ? T("Fichier du coffre introuvable.") : SaveErrors.Explain(e)); }
        finally { opened?.Dispose(); }
    }
}
