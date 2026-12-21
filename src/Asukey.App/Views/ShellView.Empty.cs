using Asukey.App.Services;
using Asukey.Core.Model;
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

/// <summary>Fiche vide : illustration quand rien n'est sélectionné.</summary>
public sealed partial class ShellView
{
    private void ShowEmptyDetail()
    {
        StopOtpTimers(); _selected = null; _multi.Clear();
        HighlightSelection();
        if (_narrowDetail) { _narrowDetail = false; ApplyBrowseLayout(); } // fenêtre étroite : rien à afficher, la liste revient
        // Zone utile (0.2.0) : l'illustration, une invitation, trois raccourcis et les éléments ouverts récemment.
        var panel = new StackPanel { Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, Margin = new Thickness(24) };
        panel.Children.Add(new Viewbox { Width = 160, Height = 160, HorizontalAlignment = HorizontalAlignment.Center, Child = SafeIllustration() });
        var title = Ui.Text(T("Sélectionne un élément"), 18, bold: true); title.HorizontalAlignment = HorizontalAlignment.Center;
        var sub = Ui.Text(T("Ou commence par l'un de ces raccourcis."), 13, muted: true); sub.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(Ui.V(4, title, sub));

        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        keys.Children.Add(Shortcut("Ctrl+N", T("Nouvel élément"), () => _ = NewItemPickerAsync()));
        keys.Children.Add(Shortcut("Ctrl+F", T("Rechercher"), FocusSearch));
        panel.Children.Add(keys);

        var recent = _history.Select(h => h.Selected).Where(id => id != null).Reverse().Distinct()
            .Select(id => S.Items.FirstOrDefault(i => i.Id == id && i.IsActive)).OfType<VaultItem>().Take(4).ToList();
        if (recent.Count > 0)
        {
            var list = new StackPanel { Spacing = 2 };
            list.Children.Add(new TextBlock { Text = T("Ouverts récemment"), FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(10, 0, 0, 4) });
            foreach (var it in recent)
            {
                var id = it.Id;
                var row = Ui.H(12, ItemIcon(it, 24), Ui.Text(it.Title.Length > 0 ? it.Title : Ui.CategoryLabel(it.Category), 14, wrap: false));
                var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6, 10, 6), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
                Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
                b.Click += (_, _) => OpenItem(id);
                list.Children.Add(b);
            }
            panel.Children.Add(list);
        }
        var fromItem = _detail.Content is ItemDetail; // fondu quand on quitte une fiche, pas à chaque rafraîchissement
        _detail.Content = SlimScroll.Wrap(new ScrollViewer { Content = panel });
        if (fromItem) Motion.Enter(_detail.Content as UIElement, Motion.SwapMs, 4);
        AutomationProperties.SetName(_detail, T("Aucun élément sélectionné"));
    }

    /// <summary>Raccourci cliquable : touche dessinée façon clavier, puis son action.</summary>
    private static Button Shortcut(string keys, string label, Action run)
    {
        var cap = new Border
        {
            Padding = new Thickness(7, 2, 7, 3), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1, 1, 1, 2),
            BorderBrush = Theme.Line2, Background = Theme.Surface, Child = new TextBlock { Text = keys, FontSize = Theme.Caption, FontFamily = Theme.Mono, Foreground = Theme.Ink },
        };
        var b = new Button
        {
            Content = Ui.V(6, cap, new TextBlock { Text = label, FontSize = Theme.Caption, Foreground = Theme.Ink2, HorizontalAlignment = HorizontalAlignment.Center }),
            Padding = new Thickness(12, 10, 12, 10), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), MinWidth = 104,
        };
        ((FrameworkElement)((StackPanel)b.Content).Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>
    /// Illustration quand rien n'est sélectionné (0.1.4, refaite en 0.3.2) : la serrure du logo seule, en grand et
    /// semi-transparente pour rester discrète (tête bleue, corps violet, sans tuile ni décor ni animation). Dessin vectoriel,
    /// net à toutes les échelles.
    /// </summary>
    private static Canvas SafeIllustration()
    {
        LinearGradientBrush Grad(Windows.UI.Color a, Windows.UI.Color b, bool vertical)
        {
            var g = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = vertical ? new Windows.Foundation.Point(0, 1) : new Windows.Foundation.Point(1, 1) };
            g.GradientStops.Add(new GradientStop { Color = a, Offset = 0 });
            g.GradientStops.Add(new GradientStop { Color = b, Offset = 1 });
            return g;
        }
        // Grille 64 du logo × 2, recadrée sur la serrure (x 34 → 94, y 18 → 111).
        var c = new Canvas { Width = 128, Height = 128, Opacity = Theme.Dark ? 0.3 : 0.22 };
        c.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Fill = Grad(Windows.UI.Color.FromArgb(0xFF, 0x8A, 0x6B, 0xFF), Windows.UI.Color.FromArgb(0xFF, 0x5B, 0x3B, 0xEF), vertical: true),
            Data = KeyholeBody(),
        });
        var head = new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 60, Height = 60,
            Fill = Grad(Windows.UI.Color.FromArgb(0xFF, 0x2A, 0x8B, 0xFF), Windows.UI.Color.FromArgb(0xFF, 0x6A, 0x45, 0xF5), vertical: false),
        };
        Canvas.SetLeft(head, 34); Canvas.SetTop(head, 18);
        c.Children.Add(head);
        AutomationProperties.SetAccessibilityView(c, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw); // décor
        return c;
    }

    /// <summary>Corps de la serrure (trapèze aux coins bas arrondis), dans la tuile de 128 px : grille 64 du logo × 2.</summary>
    private static PathGeometry KeyholeBody()
    {
        static Windows.Foundation.Point P(double x, double y) => new(x, y);
        var f = new PathFigure { StartPoint = P(50, 60), IsClosed = true, IsFilled = true };
        f.Segments.Add(new LineSegment { Point = P(78, 60) });
        f.Segments.Add(new LineSegment { Point = P(86.2, 106) });
        f.Segments.Add(new QuadraticBezierSegment { Point1 = P(87.2, 111), Point2 = P(82.4, 111) });
        f.Segments.Add(new LineSegment { Point = P(45.6, 111) });
        f.Segments.Add(new QuadraticBezierSegment { Point1 = P(40.8, 111), Point2 = P(41.8, 106) });
        return new PathGeometry { Figures = { f } };
    }
}
