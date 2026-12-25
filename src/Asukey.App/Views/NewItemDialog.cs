using Asukey.Core.Model;
using Asukey.Core.Tools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Choix fait dans « Que souhaites-tu ajouter ? » : une catégorie, éventuellement un service connu (Netflix…).</summary>
internal sealed record NewItemChoice(string Category, CatalogEntry? Service = null, bool Import = false);

/// <summary>
/// Fenêtre « Que souhaites-tu ajouter ? » (épurée en 0.4.4) : recherche, les dix catégories sur deux colonnes avec leur
/// icône grise, puis le lien vers l'import depuis un autre gestionnaire.
/// </summary>
internal static class NewItemDialog
{
    private static readonly string[] All = [Categories.Login, Categories.Note, Categories.Card, Categories.Identity, Categories.ApiKey, Categories.Document,
        Categories.Password, Categories.Wifi, Categories.Bank, Categories.SshKey];

    /// <summary>Libellés de la grille (plus parlants que ceux de la liste).</summary>
    private static string Label(string c) => c switch
    {
        Categories.Login => T("Connexion"), Categories.Card => T("Carte de crédit"), Categories.ApiKey => T("Identifiants de l'API"),
        _ => Ui.CategoryLabel(c),
    };

    public static async Task<NewItemChoice?> PickAsync()
    {
        NewItemChoice? choice = null;
        var dialog = new ContentDialog { Padding = new Thickness(0) };
        dialog.Resources["ContentDialogMaxWidth"] = Theme.DialogMedium;
        dialog.Resources["ContentDialogPadding"] = new Thickness(24, 18, 24, 24);
        void Choose(NewItemChoice c) { choice = c; dialog.Hide(); }

        // En-tête : titre centré et ✕
        var head = new Grid();
        head.Children.Add(new TextBlock { Text = T("Que souhaites-tu ajouter ?"), FontSize = Theme.Subtitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontFamily = Theme.Display, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) });
        var close = Ui.IconButton("", T("Fermer"), () => dialog.Hide(), Theme.Ink2);
        close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Top;
        head.Children.Add(close);

        var search = new TextBox { PlaceholderText = T("Cherche un site web ou une catégorie"), Width = 420, Height = 40, Padding = new Thickness(34, 9, 10, 0), CornerRadius = Theme.RadiusControl, FontSize = Theme.Body };
        AutomationProperties.SetName(search, T("Cherche un site web ou une catégorie"));
        var searchIcon = Ui.Icon("", 14, Theme.Ink2);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left; searchIcon.VerticalAlignment = VerticalAlignment.Center; searchIcon.Margin = new Thickness(12, 0, 0, 0); searchIcon.IsHitTestVisible = false;
        var searchBox = new Grid { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 22), Children = { search, searchIcon } };

        // Catégories sur deux colonnes, dans l'ordre de lecture.
        var browse = new Grid { ColumnSpacing = 12, RowSpacing = 2 };
        browse.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        browse.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < All.Length; i++)
        {
            if (i % 2 == 0) browse.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var category = All[i];
            var row = CategoryRow(category, () => Choose(new NewItemChoice(category)));
            Grid.SetRow(row, i / 2); Grid.SetColumn(row, i % 2);
            browse.Children.Add(row);
        }

        // Résultats de recherche (catégories et services du catalogue)
        var results = new StackPanel { Spacing = 2, Visibility = Visibility.Collapsed, MinHeight = 200 };
        search.TextChanged += (_, _) =>
        {
            var q = search.Text.Trim();
            browse.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            results.Visibility = q.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            results.Children.Clear();
            if (q.Length == 0) return;
            foreach (var c in All.Where(c => Ui.Matches(Label(c), q) || Ui.Matches(Ui.CategoryLabel(c), q)))
            {
                var cat = c;
                results.Children.Add(ResultRow(Ui.QuietTile(c, "", 32), Label(c), T("Catégorie"), () => Choose(new NewItemChoice(cat))));
            }
            // Adresse tapée (« exemple.fr ») : connexion prête, titre et adresse remplis (0.1.9).
            if (ServiceCatalog.FromAddress(q) is { } addr)
            {
                var a = addr;
                results.Children.Add(ResultRow(ServiceIcon(a, 32), T("Nouvelle connexion « {0} »", a.Name), T("Connexion · {0}", a.Url), () => Choose(new NewItemChoice(Categories.Login, a))));
            }
            foreach (var e in ServiceCatalog.Search(q, 6))
            {
                var entry = e;
                results.Children.Add(ResultRow(ServiceIcon(e, 32), e.Name, T("Connexion · {0}", e.Url), () => Choose(new NewItemChoice(entry.Category, entry))));
            }
            if (results.Children.Count == 0)
            {
                var title = q;
                results.Children.Add(ResultRow(Ui.QuietTile(Categories.Login, q, 32), T("Nouvelle connexion « {0} »", q), T("Connexion"), () => Choose(new NewItemChoice(Categories.Login, new CatalogEntry(title, "", false, false)))));
            }
        };
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && results.Children.FirstOrDefault() is Button first) { e.Handled = true; ((Action)first.Tag)(); }
        };

        var migrate = new HyperlinkButton { HorizontalAlignment = HorizontalAlignment.Center, Foreground = Theme.AccentText, Margin = new Thickness(0, 10, 0, 6) };
        migrate.Content = Ui.H(8, Ui.Icon("", 14, Theme.AccentText), new TextBlock { Text = T("Importer tes données dans asukey"), FontSize = Theme.Body });
        migrate.Click += (_, _) => Choose(new NewItemChoice("", Import: true));

        dialog.Content = Ui.V(0, head, searchBox, browse, results,
            new Border { Height = 1, Background = Theme.Hairline, Margin = new Thickness(0, 16, 0, 6) }, migrate);
        dialog.Opened += (_, _) => search.Focus(FocusState.Programmatic);
        await Dialogs.ShowAsync(dialog);
        return choice;
    }

    private static Button CategoryRow(string category, Action click)
    {
        var name = new TextBlock { Text = Label(category), FontSize = Theme.Body, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis };
        var b = new Button
        {
            Content = Ui.H(14, Ui.QuietTile(category, "", 32), name), MinHeight = 48, Padding = new Thickness(10, 6, 10, 6), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, Label(category));
        return b;
    }

    /// <summary>Tuile du service, remplacée par le logo du site dès qu'il est chargé (si les logos sont activés).</summary>
    private static Grid ServiceIcon(CatalogEntry e, double size)
    {
        var g = new Grid { Width = size, Height = size };
        var tile = Ui.QuietTile(Categories.Login, e.Name, size);
        g.Children.Add(tile);
        if (Asukey.Core.Security.Watchtower.HostOf(e.Url) is { Length: > 0 } host)
        {
            var logo = new Border { Width = size, Height = size, CornerRadius = Theme.Tile(size), Visibility = Visibility.Collapsed };
            g.Children.Add(logo);
            Services.SiteLogos.Request(host, bmp =>
            {
                logo.Background = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill };
                logo.Visibility = Visibility.Visible; tile.Visibility = Visibility.Collapsed;
            });
        }
        return g;
    }

    private static Button ResultRow(FrameworkElement icon, string title, string sub, Action click)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var t = Ui.V(0, Ui.Text(title, 15, wrap: false), Ui.Text(sub, 12.5, muted: true, wrap: false));
        Grid.SetColumn(t, 1); g.Children.Add(t);
        var b = new Button { Content = g, Tag = click, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => click();
        return b;
    }
}
