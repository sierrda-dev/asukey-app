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

/// <summary>Fiche vide, quand rien n'est sélectionné.</summary>
public sealed partial class ShellView
{
    private bool _emptyListShown; // le panneau dit que la liste est vide : à refaire dès qu'elle ne l'est plus

    private void ShowEmptyDetail()
    {
        StopOtpTimers(); _selected = null; EndBulk();
        HighlightSelection(); UpdateSuki();
        if (_narrowDetail) { _narrowDetail = false; ApplyBrowseLayout(); } // fenêtre étroite : rien à afficher, la liste revient
        // Liste vide (archives, corbeille, recherche) : le panneau reprend cet état, sans inviter à choisir une fiche
        // ni montrer des éléments ouverts récemment qui n'appartiennent pas à cette liste.
        _emptyListShown = _itemIds.Count == 0;
        if (_emptyListShown)
        {
            ShowEmptyListDetail();
            return;
        }
        // Une invitation, deux raccourcis et les éléments ouverts récemment, sans illustration (1.0.0).
        var panel = new StackPanel { Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, Margin = new Thickness(24) };
        var title = Ui.Text(T("Sélectionne un élément"), 18, bold: true); title.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(title);

        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        keys.Children.Add(Shortcut("Ctrl+N", T("Nouvel élément"), OpenNewItemMenu));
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

    /// <summary>Fiche quand la liste n'a aucun élément : même message que la liste, sans raccourcis ni récents.</summary>
    private void ShowEmptyListDetail()
    {
        var heading = Query.Length > 0 ? T("Aucun résultat") : _filter == "trash" ? T("La corbeille est vide") : _filter == "archived" ? T("Aucun élément archivé") : T("Aucun élément");
        var detail = Query.Length > 0 ? T("Rien ne correspond à « {0} ».", Query) : "";
        var panel = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, Margin = new Thickness(24) };
        var icon = Ui.Icon(Query.Length > 0 ? "" : _filter == "trash" ? "" : _filter == "archived" ? "\uE7B8" : "", 40, Theme.Muted);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(icon);
        var title = Ui.Text(heading, 18, bold: true); title.HorizontalAlignment = HorizontalAlignment.Center; title.TextAlignment = TextAlignment.Center;
        panel.Children.Add(title);
        if (detail.Length > 0)
        {
            var line = Ui.Text(detail, 13, muted: true); line.HorizontalAlignment = HorizontalAlignment.Center; line.TextAlignment = TextAlignment.Center;
            panel.Children.Add(line);
        }
        var fromItem = _detail.Content is ItemDetail;
        _detail.Content = SlimScroll.Wrap(new ScrollViewer { Content = panel });
        if (fromItem) Motion.Enter(_detail.Content as UIElement, Motion.SwapMs, 4);
        AutomationProperties.SetName(_detail, heading);
    }

    /// <summary>Raccourci cliquable : touches dans une capsule, puis leur action.</summary>
    private static Button Shortcut(string keys, string label, Action run)
    {
        var cap = new Border
        {
            Height = 26, Padding = new Thickness(10, 0, 10, 0), CornerRadius = Theme.RadiusSmall, Background = Theme.Tonal, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = keys, FontSize = Theme.Caption, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight },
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
}
