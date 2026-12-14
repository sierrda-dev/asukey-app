using Asukey.App.Services;
using Asukey.Core.Settings;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Réglages › Apparence (0.1.5.1) : thème, densité, taille de l'interface, rubriques de la barre latérale, couleur de
/// la barre latérale et couleur d'accent. Chaque changement s'applique tout de suite, sans redémarrer.
/// </summary>
public sealed partial class SettingsView
{
    private static readonly (string Hex, string Name)[] SidebarPresets =
    [
        ("", "Par défaut"), ("#E8EEF6", "Brume"), ("#ECE8F7", "Lavande"), ("#E3F2EC", "Menthe"), ("#F3EDE3", "Sable"), ("#F8E8EE", "Pétale"),
        ("#2B3240", "Ardoise"), ("#111827", "Nuit"), ("#3B2346", "Prune"), ("#1F3A32", "Forêt"),
    ];

    private static readonly (string Hex, string Name)[] AccentPresets =
    [
        ("", "Bleu asukey"), ("#7C3AED", "Violet"), ("#DB2777", "Rose"), ("#DC2626", "Rouge"), ("#EA580C", "Orange"),
        ("#CA8A04", "Ambre"), ("#16A34A", "Vert"), ("#0D9488", "Turquoise"), ("#475569", "Graphite"),
    ];

    /// <summary>Enregistre puis applique l'apparence à toute la fenêtre (les réglages se rouvrent sur Apparence).</summary>
    private void ApplyAppearance()
    {
        Save();
        _window.ReloadAppearance(T("Apparence"));
    }

    private static bool AppearanceIsDefault(AppSettings st) =>
        st.Density == "comfortable" && st.Zoom == 100 && !st.SidebarCategories && st.SidebarTags && !st.SidebarCounts && st.SidebarColor.Length == 0 && st.AccentColor.Length == 0 && st.Backdrop == "mica";

    private void SubHeading(string text) =>
        _root.Children.Add(new TextBlock { Text = text, FontSize = Theme.Body, FontWeight = FontWeights.SemiBold, Foreground = Theme.Ink, Margin = new Thickness(1, 20, 0, 4) });

    private void BuildAppearance(AppSettings st)
    {
        if (!_active) return;

        // Thème : liste à côté du libellé.
        var theme = Ui.Combo(new[] { ("system", T("Comme Windows")), ("light", T("Clair")), ("dark", T("Sombre")) }, st.Theme, v => { st.Theme = v; ApplyAppearance(); });
        var themeLabel = Ui.Text(T("Thème :"), 14.5); themeLabel.VerticalAlignment = VerticalAlignment.Center;
        _root.Children.Add(Ui.H(10, themeLabel, theme));

        // Transparence : toujours Mica depuis 0.3.0 (Acrylique de 0.1.8 à 0.2.1) (plus de choix ; Windows passe seul à un fond uni si besoin).

        // Densité : deux aperçus cliquables.
        SubHeading(T("Densité"));
        _root.Children.Add(Ui.H(16,
            DensityChoice(T("Confortable"), false, st.Density != "compact", () => { st.Density = "comfortable"; ApplyAppearance(); }),
            DensityChoice(T("Compact"), true, st.Density == "compact", () => { st.Density = "compact"; ApplyAppearance(); })));

        // Taille de l'interface : − 100 % +  [Rétablir les valeurs par défaut]
        SubHeading(T("Réduire/agrandir l'interface"));
        var zoom = Math.Clamp(st.Zoom, 80, 150);
        var minus = RoundButton("", T("Réduire"), () => { st.Zoom = Math.Max(80, zoom - 10); ApplyAppearance(); });
        minus.IsEnabled = zoom > 80;
        var plus = RoundButton("", T("Agrandir"), () => { st.Zoom = Math.Min(150, zoom + 10); ApplyAppearance(); });
        plus.IsEnabled = zoom < 150;
        var value = new TextBlock { Text = $"{zoom} %", FontSize = Theme.Body, MinWidth = 48, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Ink };
        var reset = Ui.Button(T("Rétablir les valeurs par défaut"), () =>
        {
            st.Density = "comfortable"; st.Zoom = 100; st.SidebarCategories = false; st.SidebarTags = true; st.SidebarCounts = false; st.SidebarColor = ""; st.AccentColor = ""; st.Backdrop = "mica";
            ApplyAppearance();
        });
        reset.IsEnabled = !AppearanceIsDefault(st);
        reset.Margin = new Thickness(12, 0, 0, 0);
        ToolTipService.SetToolTip(reset, T("Densité, taille, transparence, barre latérale et couleurs. Le thème et la langue sont conservés."));
        _root.Children.Add(Ui.H(6, minus, value, plus, reset));
        _root.Children.Add(Ui.Text(T("Taille de la fenêtre d'asukey, hors menus et boîtes de dialogue. Raccourcis : Ctrl+= et Ctrl+−."), 12.5, muted: true));

        // Barre latérale : rubriques affichées.
        SubHeading(T("Toujours afficher dans la barre latérale"));
        _root.Children.Add(Check(T("Catégories"), st.SidebarCategories, v => { st.SidebarCategories = v; ApplyAppearance(); }));
        _root.Children.Add(Check(T("Tags"), st.SidebarTags, v => { st.SidebarTags = v; ApplyAppearance(); }));
        _root.Children.Add(Check(T("Nombre d'éléments à côté de chaque rubrique"), st.SidebarCounts, v => { st.SidebarCounts = v; ApplyAppearance(); }));

        // Couleurs.
        SubHeading(T("Couleur de la barre latérale"));
        _root.Children.Add(Swatches(SidebarPresets, st.SidebarColor, v => { st.SidebarColor = v; ApplyAppearance(); }, Theme.Parse(Theme.Dark ? "#1C1C1F" : "#F3F3F3")));
        _root.Children.Add(Ui.Text(T("Le texte s'adapte à la couleur choisie."), 12.5, muted: true));

        SubHeading(T("Couleur d'accent"));
        _root.Children.Add(Swatches(AccentPresets, st.AccentColor, v => { st.AccentColor = v; ApplyAppearance(); }, Theme.Parse(Theme.DefaultAccentHex)));
        _root.Children.Add(Ui.Text(T("Boutons, sélection et liens. Les interrupteurs et cases à cocher changent au prochain démarrage."), 12.5, muted: true));

        SubHeading(T("Langue et raccourci"));
        _group = null; // les lignes suivantes (langue, raccourci) dans une nouvelle carte
    }

    /// <summary>Aperçu d'une densité : trois lignes « Aa », bordure bleue si choisie.</summary>
    private static Button DensityChoice(string label, bool compact, bool selected, Action choose)
    {
        var rows = new StackPanel();
        for (var i = 0; i < 3; i++)
        {
            var row = new Grid { Height = compact ? 22 : 30, Padding = new Thickness(8, 0, 8, 0), ColumnSpacing = 8, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, i < 2 ? 1 : 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Border { Width = compact ? 12 : 15, Height = compact ? 12 : 15, CornerRadius = new CornerRadius(3), Background = Theme.Surface2, VerticalAlignment = VerticalAlignment.Center });
            var aa = new TextBlock { Text = "Aa", FontSize = compact ? 11.5 : 14, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(aa, 1); row.Children.Add(aa);
            rows.Children.Add(row);
        }
        var card = new Border
        {
            Width = 104, Height = 78, CornerRadius = Theme.RadiusControl, Background = Theme.Surface, Child = rows, Padding = new Thickness(0, 2, 0, 0),
            BorderBrush = selected ? Theme.Accent : Theme.Line2, BorderThickness = new Thickness(selected ? 2 : 1),
        };
        var caption = new TextBlock { Text = label, FontSize = Theme.Body, Foreground = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        var b = new Button { Content = new StackPanel { Children = { card, caption } }, Padding = new Thickness(2), BorderThickness = new Thickness(0), CornerRadius = Theme.RadiusControl };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => { if (!selected) choose(); };
        AutomationProperties.SetName(b, selected ? T("{0} (choisi)", label) : label);
        return b;
    }

    private static Button RoundButton(string glyph, string name, Action click)
    {
        var b = new Button { Content = Ui.Icon(glyph, 12), Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = new CornerRadius(16) };
        Ui.Paint(b, Theme.Surface, Theme.Surface2, Theme.Ink, Theme.Line2);
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, name); ToolTipService.SetToolTip(b, name);
        return b;
    }

    private static CheckBox Check(string label, bool value, Action<bool> changed)
    {
        var c = new CheckBox { Content = label, IsChecked = value, FontSize = Theme.Body, MinWidth = 0, Margin = new Thickness(0, 0, 0, -4) };
        c.Click += (_, _) => changed(c.IsChecked == true);
        return c;
    }

    /// <summary>Pastilles de couleur (carré arrondi), la choisie entourée ; la dernière ouvre un nuancier personnalisé.</summary>
    private static StackPanel Swatches((string Hex, string Name)[] presets, string current, Action<string> choose, Windows.UI.Color defaultColor)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var isPreset = presets.Any(p => string.Equals(p.Hex, current, StringComparison.OrdinalIgnoreCase));
        foreach (var (hex, name) in presets)
        {
            var color = hex.Length == 0 ? defaultColor : Theme.Parse(hex);
            var on = string.Equals(hex, current, StringComparison.OrdinalIgnoreCase);
            row.Children.Add(Swatch(new SolidColorBrush(color), T(name), on, hex.Length == 0, () => choose(hex)));
        }
        // Personnalisée : nuancier dans une bulle.
        var custom = isPreset ? Theme.Parse("#808080") : Theme.Parse(current);
        var picker = new ColorPicker
        {
            Color = custom, IsAlphaEnabled = false, IsColorPreviewVisible = true, IsMoreButtonVisible = false, IsHexInputVisible = true,
            IsColorSliderVisible = true, IsColorChannelTextInputVisible = false, ColorSpectrumShape = ColorSpectrumShape.Ring,
        };
        var apply = Ui.Button(T("Utiliser cette couleur"), () => choose(Theme.Hex(picker.Color)), accent: true);
        apply.HorizontalAlignment = HorizontalAlignment.Right;
        var fly = new Flyout { Content = Ui.V(10, picker, apply) };
        var rainbow = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        foreach (var (stop, c) in new[] { (0.0, "#F43F5E"), (0.33, "#F59E0B"), (0.66, "#10B981"), (1.0, "#3B82F6") }) rainbow.GradientStops.Add(new GradientStop { Offset = stop, Color = Theme.Parse(c) });
        var customButton = Swatch(isPreset ? rainbow : new SolidColorBrush(custom), T("Personnalisée…"), !isPreset, false, null);
        customButton.Flyout = fly;
        row.Children.Add(customButton);
        return row;
    }

    private static Button Swatch(Brush fill, string name, bool selected, bool isDefault, Action? click)
    {
        var tile = new Border { Width = 28, Height = 28, CornerRadius = Theme.Tile(28), Background = fill, BorderBrush = Theme.Line2, BorderThickness = new Thickness(1) };
        if (isDefault) tile.Child = Ui.Icon("", 12, Theme.Muted); // couleur d'origine, selon le thème
        if (selected) tile.Child = Ui.Icon("", 13, fill is SolidColorBrush sb && Theme.Luminance(sb.Color) < 0.55 ? Theme.White : new SolidColorBrush(Theme.Parse("#18181B")));
        var ring = new Border { Padding = new Thickness(2), CornerRadius = Theme.Tile(36), BorderThickness = new Thickness(2), BorderBrush = selected ? Theme.Accent : Theme.Transparent, Child = tile };
        var b = new Button { Content = ring, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = Theme.Tile(36) };
        Ui.Paint(b, Theme.Transparent, Theme.Transparent, Theme.Ink);
        if (click != null) b.Click += (_, _) => { if (!selected) click(); };
        AutomationProperties.SetName(b, selected ? T("{0} (choisie)", name) : name);
        ToolTipService.SetToolTip(b, name);
        return b;
    }
}
