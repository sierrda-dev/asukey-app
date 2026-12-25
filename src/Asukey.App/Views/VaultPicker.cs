using Asukey.App.Services;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Choix du coffre de destination (0.3.1) : « Déplacer cet élément dans : », un champ « Rechercher un coffre » et la
/// liste des coffres. Le coffre actuel et les coffres en lecture seule restent visibles mais grisés, avec la raison.
/// Entrée choisit le premier coffre possible, Échap ferme. Sert à la fiche et aux actions groupées.
/// </summary>
internal static class VaultPicker
{
    /// <summary>Fenêtre de choix (actions groupées).</summary>
    public static async Task<VaultView?> ShowAsync(AppHost host, string title, string? currentVaultId)
    {
        VaultView? chosen = null;
        var dialog = new ContentDialog();
        dialog.Resources["ContentDialogMaxWidth"] = 460.0;
        dialog.Resources["ContentDialogMinWidth"] = 460.0;
        dialog.Resources["ContentDialogPadding"] = new Thickness(0);
        var (panel, search) = Panel(host, title, currentVaultId, v => { chosen = v; dialog.Hide(); }, () => dialog.Hide());
        panel.Padding = new Thickness(24, 18, 16, 24);
        dialog.Content = panel;
        dialog.Opened += (_, _) => search.Focus(FocusState.Programmatic);
        await Dialogs.ShowAsync(dialog);
        return chosen;
    }

    /// <summary>
    /// Le choix lui-même : titre et ✕, recherche, liste des coffres. Sert dans une fenêtre (actions groupées) ou
    /// directement dans le panneau « Emplacement » de la fiche (0.3.1 : ouvrir une boîte de dialogue depuis ce panneau
    /// échouait avec l'erreur 0x800F0902).
    /// </summary>
    public static (StackPanel Panel, TextBox Search) Panel(AppHost host, string title, string? currentVaultId, Action<VaultView> pick, Action close)
    {
        var s = host.Session!;
        var root = new StackPanel { Spacing = 14 };

        /* ---------- En-tête : titre ............ ✕ ---------- */
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heading = new TextBlock { Text = title, FontSize = Theme.Subtitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontFamily = Theme.Display, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(heading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        head.Children.Add(heading);
        var closeButton = Ui.IconButton("\uE711", T("Fermer"), close, Theme.Ink2);
        closeButton.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(closeButton, 1); head.Children.Add(closeButton);
        root.Children.Add(head);
        /* ---------- Recherche ---------- */
        var search = new TextBox { PlaceholderText = T("Rechercher un coffre"), Height = 36, Padding = new Thickness(34, 8, 10, 0), CornerRadius = Theme.RadiusControl, FontSize = Theme.Body, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(search, T("Rechercher un coffre"));
        var glass = Ui.Icon("", 14, Theme.Ink2);
        glass.HorizontalAlignment = HorizontalAlignment.Left; glass.VerticalAlignment = VerticalAlignment.Center; glass.Margin = new Thickness(12, 0, 0, 0); glass.IsHitTestVisible = false;
        root.Children.Add(new Grid { Children = { search, glass } });

        /* ---------- Coffres ---------- */
        var list = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 8, 0) };
        root.Children.Add(SlimScroll.Wrap(new ScrollViewer { Content = list, MaxHeight = 360 }));
        var picks = new List<(Button Button, VaultView Vault)>();

        void Render()
        {
            list.Children.Clear(); picks.Clear();
            var q = search.Text.Trim();
            var vaults = s.Vaults.Where(v => q.Length == 0 || Ui.Matches(v.Name, q)).ToList();
            if (vaults.Count == 0)
            {
                list.Children.Add(new TextBlock { Text = T("Aucun coffre ne correspond à « {0} ».", q), FontSize = Theme.Body, Foreground = Theme.Muted, Margin = new Thickness(10, 8, 10, 8), TextWrapping = TextWrapping.Wrap });
                return;
            }
            foreach (var v in vaults)
            {
                var vault = v;
                var current = v.Id == currentVaultId;
                var editable = s.CanEdit(v.Id);
                var reason = current ? T("Coffre actuel") : !editable ? T("Lecture seule") : v.Shared ? T("Coffre partagé") : null;
                var name = new TextBlock { Text = v.Name, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                var meta = Ui.V(0, name);
                if (reason != null) meta.Children.Add(new TextBlock { Text = reason, FontSize = Theme.Caption, Foreground = Theme.Muted });
                meta.VerticalAlignment = VerticalAlignment.Center;
                var tile = Ui.VaultTile(v, 32);
                var row = Ui.H(12, tile, meta);
                var enabled = !current && editable;
                if (!enabled) row.Opacity = 0.55;
                var b = new Button
                {
                    Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(10, 7, 10, 7), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), IsEnabled = enabled,
                };
                Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink); // grisé par l'opacité de la ligne, sans autre ressource
                AutomationProperties.SetName(b, reason != null ? $"{v.Name}, {reason}" : v.Name);
                b.Click += (_, _) => pick(vault);
                list.Children.Add(b);
                if (enabled) picks.Add((b, vault));
            }
        }

        search.TextChanged += (_, _) => Render();
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && picks.Count > 0) { e.Handled = true; pick(picks[0].Vault); }
        };
        Render();
        return (root, search);
    }
}
