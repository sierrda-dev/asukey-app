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
/// Fenêtre « Que souhaites-tu ajouter ? » (refaite en 0.3.1) : fond légèrement teinté de la couleur d'accent en haut,
/// recherche centrée, six grandes catégories en cartes (survol encadré d'accent), bande « Plus de catégories » avec ses
/// tuiles en éventail coupées par le bord, puis lien vers l'import depuis un autre gestionnaire.
/// </summary>
internal static class NewItemDialog
{
    private static readonly string[] Main = [Categories.Login, Categories.Note, Categories.Card, Categories.Identity, Categories.ApiKey, Categories.Document];
    private static readonly string[] More = [Categories.Password, Categories.Wifi, Categories.Bank, Categories.SshKey];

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
        // Fond (0.3.1) : la couleur d'accent affleure en haut et se fond dans la surface, comme un halo discret.
        if (!Theme.HighContrast)
        {
            var surface = Theme.Surface.Color;
            dialog.Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0.2, 0), EndPoint = new Windows.Foundation.Point(0.5, 0.55),
                GradientStops =
                {
                    new GradientStop { Color = Theme.Mix(surface, Theme.Accent.Color, Theme.Dark ? 0.14 : 0.07), Offset = 0 },
                    new GradientStop { Color = surface, Offset = 1 },
                },
            };
        }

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

        // Grille 3 × 2 de catégories
        var grid = new Grid { ColumnSpacing = 10, RowSpacing = 10 };
        for (var i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition());
        for (var i = 0; i < Main.Length; i++)
        {
            var card = CategoryCard(Main[i], Choose);
            Grid.SetRow(card, i / 3); Grid.SetColumn(card, i % 3);
            grid.Children.Add(card);
        }

        // « Plus de catégories » : déplie les autres catégories
        var moreGrid = new Grid { ColumnSpacing = 10, RowSpacing = 10, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
        for (var i = 0; i < 3; i++) moreGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < More.Length; i++)
        {
            if (i % 3 == 0) moreGrid.RowDefinitions.Add(new RowDefinition());
            var card = CategoryCard(More[i], Choose);
            Grid.SetRow(card, i / 3); Grid.SetColumn(card, i % 3);
            moreGrid.Children.Add(card);
        }
        var moreContent = new Grid();
        moreContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        moreContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        moreContent.Children.Add(new TextBlock { Text = T("Plus de catégories"), FontSize = Theme.Body, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center });
        // Tuiles des autres catégories en éventail, légèrement penchées et coupées par le bas de la carte (0.3.1).
        var fan = new Canvas { Width = 150, Height = 54, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        fan.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, 150, 54) };
        var spots = new (double X, double Y, double Angle, double Size)[] { (6, 26, -14, 28), (36, 12, 8, 30), (70, 22, -6, 30), (104, 8, 12, 32) };
        for (var i = 0; i < More.Length && i < spots.Length; i++)
        {
            var (x, y, angle, size) = spots[i];
            var t = MiniTile(More[i], size);
            t.RenderTransform = new RotateTransform { Angle = angle, CenterX = size / 2, CenterY = size / 2 };
            Canvas.SetLeft(t, x); Canvas.SetTop(t, y);
            fan.Children.Add(t);
        }
        Grid.SetColumn(fan, 1); moreContent.Children.Add(fan);
        var moreButton = CardButton(moreContent, () => { });
        moreButton.Height = 56; moreButton.Padding = new Thickness(14, 0, 0, 0); moreButton.Margin = new Thickness(0, 10, 0, 0);
        AutomationProperties.SetName(moreButton, T("Plus de catégories"));
        moreButton.Click += (_, _) => { moreGrid.Visibility = moreGrid.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; };

        // Résultats de recherche (catégories et services du catalogue)
        var results = new StackPanel { Spacing = 2, Visibility = Visibility.Collapsed, MinHeight = 200 };
        var browse = Ui.V(0, grid, moreButton, moreGrid);
        search.TextChanged += (_, _) =>
        {
            var q = search.Text.Trim();
            browse.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            results.Visibility = q.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            results.Children.Clear();
            if (q.Length == 0) return;
            foreach (var c in Main.Concat(More).Where(c => Ui.Matches(Label(c), q) || Ui.Matches(Ui.CategoryLabel(c), q)))
            {
                var cat = c;
                results.Children.Add(ResultRow(MiniTile(c, 30), Label(c), T("Catégorie"), () => Choose(new NewItemChoice(cat))));
            }
            // Adresse tapée (« exemple.fr ») : connexion prête, titre et adresse remplis (0.1.9).
            if (ServiceCatalog.FromAddress(q) is { } addr)
            {
                var a = addr;
                results.Children.Add(ResultRow(ServiceIcon(a, 30), T("Nouvelle connexion « {0} »", a.Name), T("Connexion · {0}", a.Url), () => Choose(new NewItemChoice(Categories.Login, a))));
            }
            foreach (var e in ServiceCatalog.Search(q, 6))
            {
                var entry = e;
                results.Children.Add(ResultRow(ServiceIcon(e, 30), e.Name, T("Connexion · {0}", e.Url), () => Choose(new NewItemChoice(entry.Category, entry))));
            }
            if (results.Children.Count == 0)
            {
                var title = q;
                results.Children.Add(ResultRow(Ui.Tile(Categories.Login, q, 30), T("Nouvelle connexion « {0} »", q), T("Connexion"), () => Choose(new NewItemChoice(Categories.Login, new CatalogEntry(title, "", false, false)))));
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
            new Border { Height = 1, Background = Theme.Line2, Margin = new Thickness(0, 18, 0, 6) }, migrate);
        dialog.Opened += (_, _) => search.Focus(FocusState.Programmatic);
        await Dialogs.ShowAsync(dialog);
        return choice;
    }

    /// <summary>Carte de catégorie : grande icône colorée en haut à gauche, libellé en bas.</summary>
    private static Button CategoryCard(string category, Action<NewItemChoice> choose)
    {
        var content = new Grid { Height = 70 };
        var tile = MiniTile(category, 32);
        tile.HorizontalAlignment = HorizontalAlignment.Left; tile.VerticalAlignment = VerticalAlignment.Top;
        content.Children.Add(tile);
        content.Children.Add(new TextBlock { Text = Label(category), FontSize = Theme.Body, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis });
        var b = CardButton(content, () => choose(new NewItemChoice(category)));
        AutomationProperties.SetName(b, Label(category));
        return b;
    }

    /// <summary>Carte : contour fin au repos, encadré d'accent au survol (0.3.1), coins de 8 px.</summary>
    private static Button CardButton(UIElement content, Action click)
    {
        var b = new Button
        {
            Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
            Padding = new Thickness(14, 14, 14, 12), CornerRadius = Theme.RadiusCard, BorderThickness = new Thickness(1),
        };
        Ui.AccentHover(b, Theme.Soft(Theme.Surface, 0x99), Theme.Line2);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Petite tuile de catégorie (fond de couleur, icône blanche), avec un léger relief.</summary>
    private static Border MiniTile(string category, double size)
    {
        var color = Theme.CategoryColor(category);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.22),
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops = { new GradientStop { Color = Theme.Hsl(Hue(color), 0.75, 0.62), Offset = 0 }, new GradientStop { Color = color, Offset = 1 } },
            },
            BorderBrush = Theme.Surface, BorderThickness = new Thickness(size > 28 ? 0 : 1.5),
            Child = new FontIcon { Glyph = Ui.CategoryGlyph(category), FontFamily = Theme.Icons, FontSize = Math.Round(size * 0.5), Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    private static double Hue(Windows.UI.Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d == 0) return 0;
        var h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60 + 360) % 360;
    }

    /// <summary>Tuile du service, remplacée par le logo du site dès qu'il est chargé (si les logos sont activés).</summary>
    private static Grid ServiceIcon(CatalogEntry e, double size)
    {
        var g = new Grid { Width = size, Height = size };
        var tile = Ui.Tile(Categories.Login, e.Name, size);
        g.Children.Add(tile);
        if (Asukey.Core.Security.Watchtower.HostOf(e.Url) is { Length: > 0 } host)
        {
            var logo = new Border { Width = size, Height = size, CornerRadius = Theme.Tile(size), Visibility = Visibility.Collapsed };
            g.Children.Add(logo);
            Services.SiteLogos.Request(host, bmp =>
            {
                logo.Background = new Microsoft.UI.Xaml.Media.ImageBrush { ImageSource = bmp, Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill };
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
        var b = new Button { Content = g, Tag = click, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8), CornerRadius = Theme.RadiusCard, BorderThickness = new Thickness(1) };
        Ui.AccentHover(b);
        b.Click += (_, _) => click();
        return b;
    }
}
