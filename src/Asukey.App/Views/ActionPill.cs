using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Pilule d'actions (1.0.0) : des icônes avec un mot dessous, sur une ligne. Sert à la sélection de plusieurs éléments ; les
/// menus sont des listes (<see cref="ActionList"/>).
/// </summary>
internal sealed partial class ActionPill : Grid
{
    private const double Inner = 52;
    public const double Outer = 62;

    private readonly Grid _row = new() { Height = Inner, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled }; // flèches ← → entre les actions
    private readonly List<TextBlock> _labels = [];
    private double _wanted = 18; // marges et contour

    /// <summary>Largeur où chaque libellé tient à l'aise.</summary>
    public double Wanted => _wanted;

    public ActionPill()
    {
        Background = Theme.MenuFill; BorderBrush = Theme.PillLine; BorderThickness = new Thickness(1); CornerRadius = Theme.Pill(Outer); Padding = new Thickness(8, 4, 8, 4);
        RequestedTheme = ElementTheme.Dark; // contour de focus lisible sur la pilule
        Children.Add(_row);
        SizeChanged += (_, e) => FitLabels(e.NewSize.Width);
    }

    /// <summary>Place réduite : texte plus petit, puis les icônes seules (le libellé reste dans l'infobulle).</summary>
    private void FitLabels(double width)
    {
        var ratio = width / _wanted;
        foreach (var l in _labels)
        {
            l.FontSize = ratio < 0.85 ? 12 : Theme.Caption;
            l.Visibility = ratio < 0.68 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>
    /// <paramref name="on"/> : choix en vigueur (catégorie, tri), en gras sur un fond à peine teinté.
    /// </summary>
    public void Add(string label, string tip, string glyph, Action run, bool danger = false, MenuFlyout? menu = null, bool on = false)
    {
        var ink = Theme.MenuInk;
        var text = new TextBlock { Text = label, FontSize = Theme.Caption, FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center };
        _labels.Add(text);
        var icon = Ui.Icon(glyph, 18, ink); icon.HorizontalAlignment = HorizontalAlignment.Center;
        var b = new Button
        {
            Content = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { icon, text } },
            Height = Inner, MinWidth = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(0), // 16 : un arrondi plus grand coupait la première lettre
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        Ui.Paint(b, on ? Theme.MenuOn : Theme.Transparent, on ? Theme.MenuOn : Theme.MenuHover, ink);
        AutomationProperties.SetName(b, on ? T("{0} (choisi)", tip) : tip); ToolTipService.SetToolTip(b, tip);
        if (menu != null) b.Flyout = menu;
        else b.Click += (_, _) => run();
        // Largeur selon le libellé : « Remplissage » a besoin de plus de place que « Aide ».
        var weight = label.Length + 5;
        _wanted += weight * 6;
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
        SetColumn(b, _row.ColumnDefinitions.Count - 1); _row.Children.Add(b);
    }

    /// <summary>Texte à gauche des actions (« 3 éléments »), avec une précision facultative dessous.</summary>
    public void Caption(string text, string? detail = null)
    {
        var s = Ui.V(0, new TextBlock { Text = text, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.MenuInk });
        if (detail != null) s.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = Theme.MenuInk, Opacity = 0.75 });
        s.Margin = new Thickness(12, 0, 10, 0); s.VerticalAlignment = VerticalAlignment.Center;
        s.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        _wanted += Math.Max(s.DesiredSize.Width, 40);
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(s, _row.ColumnDefinitions.Count - 1); _row.Children.Add(s);
    }

    /// <summary>Trait fin entre deux groupes d'actions.</summary>
    public void Separator()
    {
        _wanted += 9;
        var line = new Border { Width = 1, Height = 32, Margin = new Thickness(4, 0, 4, 0), Background = Theme.MenuRule, VerticalAlignment = VerticalAlignment.Center };
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(line, _row.ColumnDefinitions.Count - 1); _row.Children.Add(line);
    }
}
