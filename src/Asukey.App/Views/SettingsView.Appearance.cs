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
        st.Density == "comfortable" && st.Zoom == 100 && !st.SidebarCounts && st.SidebarColor.Length == 0 && st.AccentColor.Length == 0 && st.Backdrop == "mica";

    private void SubHeading(string text) =>
        _root.Children.Add(new TextBlock { Text = text, FontSize = Theme.Body, FontWeight = FontWeights.SemiBold, Foreground = Theme.Ink, Margin = new Thickness(0, 28, 0, 8) });

    private void BuildAppearance(AppSettings st)
    {
        if (!_active) return;

        // Tout est appliqué dès le clic, et tous les choix sont visibles (1.0.0).
        var zoom = Math.Clamp(st.Zoom, 80, 150);
        var minus = RoundButton("\uE738", T("Réduire"), () => { st.Zoom = Math.Max(80, zoom - 10); ApplyAppearance(); });
        minus.IsEnabled = zoom > 80;
        var plus = RoundButton("\uE710", T("Agrandir"), () => { st.Zoom = Math.Min(150, zoom + 10); ApplyAppearance(); });
        plus.IsEnabled = zoom < 150;
        var value = new TextBlock { Text = $"{zoom} %", FontSize = Theme.Body, MinWidth = 56, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Ink };
        _root.Children.Add(Ui.Group(
            Ui.SettingRow(T("Thème"), null, Ui.Segments(new[] { ("light", T("Clair")), ("dark", T("Sombre")), ("system", T("Comme Windows")) }, st.Theme is "light" or "dark" ? st.Theme : "system", v => { st.Theme = v; ApplyAppearance(); })),
            Ui.SettingRow(T("Densité"), T("Espace entre les lignes de la liste et de la barre latérale."), Ui.Segments(new[] { ("comfortable", T("Confortable")), ("compact", T("Compact")) }, st.Density == "compact" ? "compact" : "comfortable", v => { st.Density = v; ApplyAppearance(); })),
            Ui.SettingRow(T("Taille de l'interface"), T("Au clavier : Ctrl+= et Ctrl+−."), Ui.Capsule(new StackPanel { Orientation = Orientation.Horizontal, Children = { minus, value, plus } })),
            Ui.SettingRow(T("Nombre d'éléments à côté de chaque rubrique"), null, Ui.Toggle(st.SidebarCounts, v => { st.SidebarCounts = v; ApplyAppearance(); })),
            Ui.SettingRow("Suki", T("Ses conseils sont calculés sur cet ordinateur. « Toujours » : elle parle d'elle-même pour une fuite."), Ui.Segments(new[] { (Suki.Always, T("Toujours")), (Suki.OnClick, T("Si je clique")), (Suki.Never, T("Jamais")) }, st.Suki is Suki.OnClick or Suki.Never ? st.Suki : Suki.Always, v => { st.Suki = v; ApplyAppearance(); }))));

        SubHeading(T("Couleurs"));
        _root.Children.Add(Ui.Group(
            Ui.SettingRow(T("Couleur d'accent"), T("« Nouvel élément », élément ouvert et liens."), Swatches(AccentPresets, st.AccentColor, v => { st.AccentColor = v; ApplyAppearance(); }, Theme.Parse(Theme.DefaultAccentHex))),
            Ui.SettingRow(T("Barre latérale"), T("Le texte s'adapte à la couleur choisie."), Swatches(SidebarPresets, st.SidebarColor, v => { st.SidebarColor = v; ApplyAppearance(); }, Theme.Parse(Theme.Dark ? "#1C1C1F" : "#F3F3F3")))));
        var reset = Ui.Tonal(T("Rétablir les valeurs par défaut"), () =>
        {
            st.Density = "comfortable"; st.Zoom = 100; st.SidebarCategories = false; st.SidebarTags = true; st.SidebarCounts = false; st.SidebarColor = ""; st.AccentColor = ""; st.Backdrop = "mica";
            ApplyAppearance();
        });
        reset.IsEnabled = !AppearanceIsDefault(st);
        reset.Margin = new Thickness(0, 14, 0, 0);
        ToolTipService.SetToolTip(reset, T("Densité, taille, barre latérale et couleurs. Le thème et la langue sont conservés."));
        _root.Children.Add(reset);

        SubHeading(T("Langue et raccourci"));
        _group = null; // les lignes suivantes (langue, raccourci) dans un nouveau groupe
    }

    private static Button RoundButton(string glyph, string name, Action click)
    {
        var b = new Button { Content = Ui.Icon(glyph, 12), Width = 30, Height = 30, Padding = new Thickness(0), CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(0) };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, name); ToolTipService.SetToolTip(b, name);
        return b;
    }

    /// <summary>Pastilles de couleur (rondes), la choisie entourée ; la dernière ouvre un nuancier personnalisé.</summary>
    private static StackPanel Swatches((string Hex, string Name)[] presets, string current, Action<string> choose, Windows.UI.Color defaultColor)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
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
        var tile = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = fill, BorderBrush = Theme.Line2, BorderThickness = new Thickness(1) };
        if (isDefault) tile.Child = Ui.Icon("", 12, Theme.Muted); // couleur d'origine, selon le thème
        if (selected) tile.Child = Ui.Icon("", 13, fill is SolidColorBrush sb && Theme.Luminance(sb.Color) < 0.55 ? Theme.White : new SolidColorBrush(Theme.Parse("#18181B")));
        var ring = new Border { Padding = new Thickness(2), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2), BorderBrush = selected ? Theme.PillFill : Theme.Transparent, Child = tile };
        var b = new Button { Content = ring, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(18) };
        Ui.Paint(b, Theme.Transparent, Theme.Transparent, Theme.Ink);
        if (click != null) b.Click += (_, _) => { if (!selected) click(); };
        AutomationProperties.SetName(b, selected ? T("{0} (choisie)", name) : name);
        ToolTipService.SetToolTip(b, name);
        return b;
    }
}
