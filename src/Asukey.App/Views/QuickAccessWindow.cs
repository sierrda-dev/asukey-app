using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Recherche rapide (0.2.0, ex-« Accès rapide » de 0.0.7) : le raccourci global (Ctrl+Maj+Espace), depuis n'importe quelle application ; dans asukey, Ctrl+K va à la barre de recherche
/// (Ctrl+Maj+Espace par défaut) depuis n'importe quelle application. Une petite fenêtre au centre de l'écran,
/// ouverte par le raccourci global, pour chercher un élément et copier ce qu'il faut sans quitter l'application en cours.
/// Entrée : mot de passe · Maj+Entrée : identifiant · Ctrl+Entrée : code 2FA · Alt+Entrée : ouvrir le site · Échap : fermer.
/// </summary>
public sealed class QuickAccessWindow : Window
{
    private static QuickAccessWindow? _open;
    private readonly AppHost _host;
    private readonly TextBox _search = new() { PlaceholderText = T("Rechercher un élément"), FontSize = 18, BorderThickness = new Thickness(0), Background = new SolidColorBrush(Colors.Transparent), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _rows = new() { Spacing = 2, Padding = new Thickness(8) };
    private readonly TextBlock _hint = new() { FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<(VaultItem? Item, Button Row, TextBlock Title, TextBlock Sub, Action? Run)> _results = [];
    private int _index;
    private bool _closing;

    private nint _previous; // fenêtre active avant l'accès rapide : cible de la saisie automatique (0.0.9)

    public static void Toggle(AppHost host)
    {
        if (_open != null) { _open.Close(); return; }
        var previous = Native.GetForegroundWindow();
        _open = new QuickAccessWindow(host) { _previous = previous };
        _open.Activate();
    }

    private QuickAccessWindow(AppHost host)
    {
        _host = host;
        Title = T("Accès rapide — asukey");
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = false; p.IsMaximizable = false; p.IsMinimizable = false; p.IsAlwaysOnTop = true;
            p.SetBorderAndTitleBar(true, false);
        }
        var size = new SizeInt32(680, 460);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 3, size.Width, size.Height));
        Native.SetWindowDisplayAffinity(WinRT.Interop.WindowNative.GetWindowHandle(this), host.CaptureAffinity);

        var root = new Grid { Background = Theme.Surface, RequestedTheme = Theme.Dark ? ElementTheme.Dark : ElementTheme.Light };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new Grid { Padding = new Thickness(18, 12, 14, 12), ColumnSpacing = 12, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(Ui.Icon("", 18, Theme.Muted));
        Grid.SetColumn(_search, 1); head.Children.Add(_search);
        root.Children.Add(head);
        var scroll = new ScrollViewer { Content = _rows };
        Grid.SetRow(scroll, 1); root.Children.Add(SlimScroll.Wrap(scroll));
        var foot = new Border { Padding = new Thickness(18, 8, 18, 9), Background = Theme.Surface2, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = _hint };
        Grid.SetRow(foot, 2); root.Children.Add(foot);
        Content = root;
        _hint.Text = T("Entrée : copier le mot de passe · Maj : l'identifiant · Ctrl : le code 2FA · Ctrl+Maj+Entrée : taper dans l'application · Alt : ouvrir le site");
        Title = T("asukey — recherche rapide");
        AutomationProperties.SetName(_search, T("Rechercher un élément"));

        _search.PlaceholderText = T("Rechercher un élément ou une action");
        _search.TextChanged += (_, _) => Refresh();
        _search.PreviewKeyDown += OnKey;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && !_closing) Close();
            else _search.Focus(FocusState.Programmatic);
        };
        // Verrouillage auto : fermer tout de suite (les résultats gardent des références aux éléments en clair).
        void OnLock() => DispatcherQueue.TryEnqueue(Close);
        host.Locked += OnLock;
        Closed += (_, _) => { _closing = true; host.Locked -= OnLock; if (_open == this) _open = null; };
        Refresh();
    }

    private void Refresh()
    {
        var s = _host.Session;
        _rows.Children.Clear(); _results.Clear(); _index = 0;
        if (s == null) { Close(); return; }
        var q = _search.Text.Trim();
        var items = s.Items.Where(i => i.IsActive);
        items = q.Length == 0
            ? items.OrderByDescending(i => i.Fav).ThenByDescending(i => s.Data.Audit.LastOrDefault(a => a.Id == i.Id)?.T ?? 0).Take(8)
            : items.Where(i => Ui.Matches(i.Title, q) || Ui.Matches(i.Field("username"), q) // sans accents ni majuscules (0.3.1)
                    || Ui.Matches(Watchtower.HostOf(i.Field("url")), q) || i.Tags.Any(t => Ui.Matches(t, q)))
                .OrderBy(i => Ui.StartsLike(i.Title, q) ? 0 : 1).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(30);
        var several = s.Vaults.Count > 1;
        foreach (var it in items)
        {
            var vault = several ? s.Vaults.FirstOrDefault(v => v.Id == it.VaultId) : null;
            var sub = it.Field("username") is { Length: > 0 } u ? u : Ui.CategoryLabel(it.Category);
            if (vault != null) sub += " · " + vault.Name;
            AddRow(ShellView.ItemIcon(it, 32, vault != null ? Theme.Parse(vault.Color) : null), it.Title, sub, it, null);
        }
        AddActions(q);
        if (_results.Count == 0)
            _rows.Children.Add(new TextBlock { Text = q.Length > 0 ? T("Rien ne correspond à « {0} ».", q) : T("Aucun élément"), Foreground = Theme.Muted, Margin = new Thickness(12), FontSize = Theme.Body });
        Highlight();
    }

    private void AddRow(FrameworkElement icon, string title, string subText, VaultItem? item, Action? run)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(new Border { Tag = "pill", Width = 3, Height = 18, CornerRadius = new CornerRadius(1.5), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-10, 0, 0, 0), Visibility = Visibility.Collapsed });
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var t = new TextBlock { Text = title, FontSize = Theme.Body, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis };
        var sub = new TextBlock { Text = subText, FontSize = Theme.Caption, Foreground = Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
        var meta = Ui.V(0, t, sub); meta.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(meta, 1); g.Children.Add(meta);
        var b = new Button { Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 7, 10, 7), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), IsTabStop = false };
        var index = _results.Count;
        b.Click += (_, _) => { _index = index; Act(VirtualKeyModifiers.None); };
        AutomationProperties.SetName(b, $"{title}, {subText}");
        _results.Add((item, b, t, sub, run));
        _rows.Children.Add(b);
    }

    /// <summary>Actions de la recherche rapide (0.2.0), après les éléments : toujours les mêmes, filtrées par la saisie.</summary>
    private void AddActions(string q)
    {
        var actions = new List<(string Glyph, string Title, string Sub, Action Run)>
        {
            ("\uE8AC", T("Générer un mot de passe"), T("Copié, avec les réglages du générateur"), () =>
            {
                var pw = Generator.Generate(_host.Settings.Generator);
                _host.Copy(pw, null, "generated");
                Close();
            }),
            ("\uE7F4", _host.Presenting ? T("Arrêter le mode présentation") : T("Mode présentation"), T("Secrets masqués, asukey visible dans les partages d'écran"), () => { _host.SetPresenting(!_host.Presenting); Close(); }),
            ("\uE8A7", T("Ouvrir asukey"), T("Fenêtre principale"), () => { Close(); _host.ShowWindow(); }),
            ("\uE72E", T("Verrouiller asukey"), "Ctrl+L", () => { Close(); _host.Lock(); }),
        };
        var cmp = System.Globalization.CultureInfo.CurrentCulture.CompareInfo;
        const System.Globalization.CompareOptions loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        var shown = actions.Where(a => q.Length == 0 || cmp.IndexOf(a.Title, q, loose) >= 0).ToList();
        if (shown.Count == 0) return;
        _rows.Children.Add(new TextBlock { Text = T("Actions"), FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(12, 10, 0, 4) });
        foreach (var a in shown)
        {
            var tile = new Border { Width = 32, Height = 32, CornerRadius = Theme.Tile(32), Background = Theme.Surface2, Child = Ui.Icon(a.Glyph, 16, Theme.Ink2) };
            AddRow(tile, a.Title, a.Sub, null, a.Run);
        }
    }

    private void Highlight()
    {
        for (var i = 0; i < _results.Count; i++)
        {
            var (_, b, t, _, _) = _results[i];
            var on = i == _index;
            // Sélection Fluent (0.2.0) : fond discret et barre d'accent, comme la liste d'asukey et le menu Démarrer.
            Ui.Paint(b, on ? Theme.RowSelected : Theme.Transparent, on ? Theme.RowSelected : Theme.Hover, Theme.Ink);
            if (b.Content is Grid g && g.Children.OfType<Border>().FirstOrDefault(x => x.Tag as string == "pill") is { } pill) pill.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            t.FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
        if (_index < _results.Count) _results[_index].Row.StartBringIntoView();
    }

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape: Close(); e.Handled = true; break;
            case VirtualKey.Down: if (_index < _results.Count - 1) { _index++; Highlight(); } e.Handled = true; break;
            case VirtualKey.Up: if (_index > 0) { _index--; Highlight(); } e.Handled = true; break;
            case VirtualKey.Enter:
                var mods = VirtualKeyModifiers.None;
                if (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) mods |= VirtualKeyModifiers.Shift;
                if (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) mods |= VirtualKeyModifiers.Control;
                if (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) mods |= VirtualKeyModifiers.Menu;
                Act(mods); e.Handled = true; break;
        }
    }

    private void Act(VirtualKeyModifiers mods)
    {
        if (_host.Session == null) { Close(); return; }
        if (_index >= _results.Count) return;
        if (_results[_index].Run is { } run) { run(); return; }
        var it = _results[_index].Item!;
        string? value = null, what = null;
        if (mods.HasFlag(VirtualKeyModifiers.Control) && mods.HasFlag(VirtualKeyModifiers.Shift)) { _ = AutoTypeAsync(it); return; }
        if (mods.HasFlag(VirtualKeyModifiers.Menu))
        {
            var url = it.Field("url");
            if (url.Length > 0 && Uri.TryCreate(url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
                _ = Launcher.LaunchUriAsync(u);
            Close();
            return;
        }
        if (mods.HasFlag(VirtualKeyModifiers.Control))
        {
            try { if (it.Field("totp").Length > 0) { value = Totp.Generate(it.Field("totp")).Code; what = "totp"; } }
            catch (FormatException) { }
        }
        else if (mods.HasFlag(VirtualKeyModifiers.Shift)) { value = it.Field("username") is { Length: > 0 } u ? u : it.Field("email"); what = "username"; }
        else
        {
            value = it.Category switch
            {
                Categories.Card => it.Field("number"),
                Categories.Bank => it.Field("iban"),
                Categories.ApiKey => it.Field("credential"),
                Categories.SshKey => it.Field("publicKey"),
                Categories.Note => it.Notes,
                _ => it.Field("password"),
            };
            what = "password";
        }
        if (string.IsNullOrEmpty(value)) { _hint.Text = T("Ce champ est vide pour « {0} ».", it.Title); return; }
        _host.Copy(value, it, what);
        Close();
    }

    /// <summary>
    /// Saisie automatique (0.0.9) : pour remplir une application de bureau (client VPN, jeu, logiciel métier…),
    /// Coffre revient à la fenêtre précédente et tape l'identifiant, Tab, puis le mot de passe, sans passer par
    /// le presse-papiers. Rien n'est validé : c'est toi qui appuies sur Entrée.
    /// </summary>
    private async Task AutoTypeAsync(VaultItem it)
    {
        if (_host.Session == null) { Close(); return; }
        var user = it.Field("username") is { Length: > 0 } u ? u : it.Field("email");
        var secret = it.Category switch
        {
            Categories.Card => it.Field("number"), Categories.Bank => it.Field("iban"), Categories.ApiKey => it.Field("credential"),
            Categories.Note => "", _ => it.Field("password"),
        };
        var text = user.Length > 0 && secret.Length > 0 ? user + "\t" + secret : user.Length > 0 ? user : secret;
        if (text.Length == 0) { _hint.Text = T("Rien à taper pour « {0} ».", it.Title); return; }
        if (_previous == 0 || !Native.IsWindow(_previous)) { _hint.Text = T("Aucune application à remplir. Ouvre la recherche rapide depuis la fenêtre de connexion."); return; }
        var target = _previous;
        Close();
        await Task.Delay(120);
        if (_host.Session == null) return; // verrouillé pendant l'attente
        Native.SetForegroundWindow(target);
        await Task.Delay(180);
        if (_host.Session == null) return;
        if (Native.GetForegroundWindow() != target) { _host.Notify(T("Saisie annulée : impossible d'activer la fenêtre de destination.")); return; }
        if (!Native.TypeText(text)) _host.Notify(T("Saisie bloquée. L'application est peut-être lancée en administrateur."));
        else _host.Session?.LogAccess("autotype", it, null);
    }
}
