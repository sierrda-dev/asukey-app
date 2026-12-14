using Asukey.App.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// « Afficher en grand » (0.0.9) : un champ (mot de passe, code Wi-Fi, IBAN…) en très gros caractères, numérotés,
/// chiffres en bleu et symboles en rouge, pour le recopier sur un autre appareil. La fenêtre peut être épinglée
/// au-dessus des autres ; elle est masquée des captures comme la fenêtre principale et se ferme au verrouillage.
/// </summary>
public sealed class LargeTypeWindow : Window
{
    private static readonly List<LargeTypeWindow> Open = [];

    public static void Show(AppHost host, string title, string value)
    {
        if (host.Presenting) { host.Notify(T("Affichage en grand indisponible pendant le mode présentation.")); return; }
        var w = new LargeTypeWindow(host, title, value);
        Open.Add(w);
        w.Activate();
    }

    /// <summary>Ferme toutes les fenêtres (verrouillage de Coffre).</summary>
    public static void CloseAll() { foreach (var w in Open.ToList()) w.Close(); }

    private LargeTypeWindow(AppHost host, string title, string value)
    {
        Title = title + " — asukey";
        ExtendsContentIntoTitleBar = true;
        var chars = value.EnumerateRunes().Select(r => r.ToString()).ToList();
        var perRow = Math.Min(Math.Max(chars.Count, 1), 12);
        var rows = (chars.Count + perRow - 1) / perRow;
        var cell = 64;
        var width = Math.Max(420, perRow * (cell + 6) + 64);
        var height = Math.Min(760, rows * (cell + 34) + 150);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 3, width, height));
        var presenter = AppWindow.Presenter as OverlappedPresenter;
        if (presenter != null) { presenter.IsMaximizable = false; presenter.IsMinimizable = false; }
        Native.SetWindowDisplayAffinity(WinRT.Interop.WindowNative.GetWindowHandle(this), host.CaptureAffinity);

        var root = new Grid { Background = Theme.Surface, RequestedTheme = Theme.Dark ? ElementTheme.Dark : ElementTheme.Light, Padding = new Thickness(24, 12, 24, 20), RowSpacing = 14 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = new Grid { Height = 36, Margin = new Thickness(0, 0, 120, 0) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme.Ink });
        var pin = new ToggleButton { Content = Ui.H(6, Ui.Icon("", 13), new TextBlock { Text = T("Épingler") }), Padding = new Thickness(10, 4, 10, 4), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(pin, T("Garder cette fenêtre au-dessus des autres"));
        pin.Click += (_, _) => { if (presenter != null) presenter.IsAlwaysOnTop = pin.IsChecked == true; };
        Grid.SetColumn(pin, 1); head.Children.Add(pin);
        root.Children.Add(head);
        SetTitleBar(head);

        var wrap = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = cell + 6, ItemHeight = cell + 30, MaximumRowsOrColumns = perRow, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            var brush = c.Length == 1 && char.IsDigit(c[0]) ? Theme.AccentText : c.Length == 1 && !char.IsLetter(c[0]) ? Theme.Bad : Theme.Ink;
            var glyph = c == " " ? "␣" : c;
            var box = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
            box.Children.Add(new Border
            {
                Width = cell, Height = cell, CornerRadius = new CornerRadius(8), Background = i % 2 == 0 ? Theme.Surface2 : Theme.Surface,
                Child = new TextBlock { Text = glyph, FontFamily = Theme.Mono, FontSize = 40, Foreground = brush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
            box.Children.Add(new TextBlock { Text = (i + 1).ToString(Culture), FontSize = Theme.Caption, Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center });
            wrap.Children.Add(box);
        }
        AutomationProperties.SetName(wrap, T("{0} caractères", chars.Count));
        var scroll = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1); root.Children.Add(scroll);
        root.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape) Close(); };
        Content = root;

        void OnLock() => DispatcherQueue.TryEnqueue(Close);
        host.Locked += OnLock;
        Closed += (_, _) => { host.Locked -= OnLock; Open.Remove(this); };
    }
}
