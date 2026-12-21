using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Page « Profil » (0.0.9) : ta photo et ton nom, puis deux cartes pour remplir
/// les formulaires plus vite : l'identité (adresse, téléphone, e-mail) et la carte de paiement par défaut.
/// Le nom et la photo se modifient dans Réglages (« Gérer le profil ») ; ce n'est plus une page de réglages.
/// </summary>
public sealed class ProfileView : UserControl // ScrollViewer est scellé dans WinUI 3
{
    private readonly AppHost _host;
    private readonly ShellView _shell;
    private VaultSession S => _host.Session!;

    public ProfileView(AppHost host, ShellView shell)
    {
        _host = host; _shell = shell;
        Build();
        void Refresh() => DispatcherQueue.TryEnqueue(Build);
        Loaded += (_, _) => _host.DataChanged += Refresh;
        Unloaded += (_, _) => _host.DataChanged -= Refresh;
    }

    private void Build()
    {
        if (_host.Session == null) return;
        var p = S.Data.Profile;
        var name = p?.FullName is { Length: > 0 } n ? n : Environment.UserName;
        var root = new StackPanel { Spacing = 22, MaxWidth = 780, Padding = new Thickness(24, 22, 24, 48) };

        /* ---------- En-tête : photo, nom, « Gérer le profil » ---------- */
        var head = new Grid { ColumnSpacing = 16 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = Ui.Avatar(name, p?.Photo, 48);
        avatar.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(avatar);
        var title = Ui.Heading(name, 28); title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 1); head.Children.Add(title);
        var manage = Ui.Button(T("Gérer le compte"), () => _ = AccountDialogs.ManageAsync(_host, _shell), glyph: "\uE77B");
        manage.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(manage, 2); head.Children.Add(manage);
        root.Children.Add(head);

        /* ---------- Bandeau ---------- */
        var banner = new Grid { Padding = new Thickness(22, 20, 12, 20), ColumnSpacing = 12, MinHeight = 170 };
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        banner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
        var text = Ui.V(10,
            new TextBlock { Text = T("Remplis les formulaires plus vite"), FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontFamily = Theme.Display, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Ink, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left },
            new TextBlock { Text = T("L'extension utilise ton identité et ta carte par défaut pour remplir les formulaires de coordonnées et de paiement."), FontSize = Theme.Body, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Ink2, MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left });
        text.VerticalAlignment = VerticalAlignment.Center;
        banner.Children.Add(text);
        var art = new Viewbox { Height = 140, HorizontalAlignment = HorizontalAlignment.Right, Child = BannerArt() };
        Grid.SetColumn(art, 1); banner.Children.Add(art);
        root.Children.Add(new Border { CornerRadius = Theme.RadiusCard, Background = new SolidColorBrush(Theme.Dark ? Windows.UI.Color.FromArgb(0xFF, 0x1E, 0x26, 0x3A) : Windows.UI.Color.FromArgb(0xFF, 0xEA, 0xF1, 0xFD)), Child = banner });

        /* ---------- Identité et carte ---------- */
        var cards = new Grid { ColumnSpacing = 14 };
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var identity = IdentityCard(name, p);
        cards.Children.Add(identity);
        var payment = PaymentCard();
        Grid.SetColumn(payment, 1); cards.Children.Add(payment);
        root.Children.Add(cards);

        Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
    }

    /* ---------------- Cartes ---------------- */

    /// <summary>Carte blanche avec un liseré de couleur en haut, un corps et un pied séparé par un trait.</summary>
    private static Border Card(Windows.UI.Color accent, UIElement body, UIElement foot)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.Children.Add(new Border { Height = 4, Background = new SolidColorBrush(accent), CornerRadius = new CornerRadius(8, 8, 0, 0) });
        var b = new Border { Child = body, Padding = new Thickness(18, 16, 18, 16) };
        Grid.SetRow(b, 1); g.Children.Add(b);
        var f = new Border { Child = foot, Padding = new Thickness(18, 12, 12, 12), BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        Grid.SetRow(f, 2); g.Children.Add(f);
        return new Border { CornerRadius = Theme.RadiusCard, Background = Theme.CardBg, BorderBrush = Theme.Glass ? Theme.LayerStroke : Theme.Line2, BorderThickness = new Thickness(1), Child = g, VerticalAlignment = VerticalAlignment.Top };
    }

    private static StackPanel Field(string label, string value, string empty)
        => Ui.V(1, new TextBlock { Text = label, FontSize = Theme.Caption, Foreground = Theme.FieldLabel },
            new TextBlock { Text = value.Length > 0 ? value : empty, FontSize = Theme.Body, Foreground = value.Length > 0 ? Theme.Ink : Theme.Muted, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });

    private static Button LinkButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(0), FontSize = Theme.Body };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.AccentText);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Pied : icône et nom de l'élément choisi, puis l'action (« Mettre à jour… », « Sélectionner »…).</summary>
    private static Grid Foot(FrameworkElement icon, string label, bool muted, FrameworkElement action)
    {
        var g = new Grid { ColumnSpacing = 10 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var t = new TextBlock { Text = label, FontSize = Theme.Body, FontWeight = muted ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.SemiBold, Foreground = muted ? Theme.Ink2 : Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(t, 1); g.Children.Add(t);
        action.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(action, 2); g.Children.Add(action);
        return g;
    }

    /// <summary>Menu de choix parmi les identités ou les cartes, plus « Ajouter… ».</summary>
    private MenuFlyout ChooseMenu(string category, string addLabel, Action add)
    {
        var m = new MenuFlyout();
        var current = S.DefaultFill(category)?.Id;
        foreach (var it in S.Items.Where(i => i.IsActive && i.Category == category).OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            var sub = category == Categories.Card && it.Field("number").Length >= 4 ? " · •••• " + it.Field("number")[^4..] : "";
            var mi = new ToggleMenuFlyoutItem { Text = it.Title + sub, IsChecked = it.Id == current };
            var id = it.Id;
            mi.Click += (_, _) => _ = SetDefaultAsync(category, id);
            m.Items.Add(mi);
        }
        if (m.Items.Count > 0) m.Items.Add(new MenuFlyoutSeparator());
        var addItem = new MenuFlyoutItem { Text = addLabel, Icon = Ui.Icon("") };
        addItem.Click += (_, _) => add();
        m.Items.Add(addItem);
        return m;
    }

    private async Task AddIdentityAsync(string name, Profile? p)
    {
        var it = S.NewItem(Categories.Identity);
        it.Title = name;
        if (p != null) { it.Fields["firstName"] = p.FirstName; it.Fields["lastName"] = p.LastName; if (p.Phone.Length > 0) it.Fields["phone"] = p.Phone; }
        if (await ItemEditor.EditAsync(_host, it, isNew: true)) { await _host.VaultAsync(() => S.SetDefaultFill(Categories.Identity, it.Id)); Build(); }
    }

    private async Task AddCardAsync()
    {
        var it = S.NewItem(Categories.Card);
        if (await ItemEditor.EditAsync(_host, it, isNew: true)) { await _host.VaultAsync(() => S.SetDefaultFill(Categories.Card, it.Id)); Build(); }
    }

    private Border IdentityCard(string name, Profile? p)
    {
        var green = Windows.UI.Color.FromArgb(0xFF, 0x1F, 0x9D, 0x55);
        var it = S.DefaultFill(Categories.Identity);
        var count = S.Items.Count(i => i.IsActive && i.Category == Categories.Identity);
        if (it == null)
        {
            var body0 = Ui.V(8, new TextBlock { Text = T("Définir ton identité"), FontSize = Theme.BodyLarge, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink },
                Ui.Text(T("Nom, adresse, téléphone et e-mail, pour les formulaires d'inscription et de livraison."), 14, muted: true));
            return Card(green, body0, Foot(Ui.Tile(Categories.Identity, "", 30), T("Aucune identité"), true, LinkButton(T("Créer une identité"), () => _ = AddIdentityAsync(name, p))));
        }
        // Titre cliquable (ouvre l'élément), comme « Camille Martin › ».
        var titleRow = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(0) };
        var tg = new Grid();
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fullName = $"{it.Field("firstName")} {it.Field("lastName")}".Trim();
        tg.Children.Add(new TextBlock { Text = fullName.Length > 0 ? fullName : it.Title, FontSize = Theme.BodyLarge, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis });
        var chev = Ui.Icon("", 13, Theme.Ink); Grid.SetColumn(chev, 1); tg.Children.Add(chev);
        titleRow.Content = tg;
        Ui.Paint(titleRow, Theme.Transparent, Theme.Transparent, Theme.Ink);
        titleRow.Click += (_, _) => _shell.OpenItem(it.Id);
        AutomationProperties.SetName(titleRow, T("Ouvrir l'identité {0}", it.Title));
        var body = Ui.V(10, titleRow,
            Field(T("adresse"), it.Field("address").Replace("\r\n", ", ", StringComparison.Ordinal).Replace("\n", ", ", StringComparison.Ordinal), T("Aucune adresse indiquée")),
            Field(T("téléphone"), it.Field("phone"), T("Aucun téléphone indiqué")),
            Field(T("e-mail"), it.Field("email"), T("Aucun e-mail indiqué")));
        var action = LinkButton(T("Mettre à jour l'identité"), () => _ = _shell.EditAsync(it));
        // Plusieurs identités (perso, travail…) : « Changer » choisit celle par défaut ; « Ajouter » en crée une autre.
        var change = LinkButton(count > 1 ? T("Changer") : T("Ajouter"), () => { });
        change.Flyout = ChooseMenu(Categories.Identity, T("Nouvelle identité…"), () => _ = AddIdentityAsync(name, p));
        return Card(green, body, Foot(Ui.Tile(Categories.Identity, it.Title, 30), it.Title, false, Ui.H(0, action, change)));
    }

    private Border PaymentCard()
    {
        var blue = Windows.UI.Color.FromArgb(0xFF, 0x0B, 0x6C, 0xF2);
        var it = S.DefaultFill(Categories.Card);
        var choose = LinkButton(it == null ? T("Sélectionner") : T("Changer"), () => { });
        choose.Flyout = ChooseMenu(Categories.Card, T("Ajouter une carte…"), () => _ = AddCardAsync());
        var cardIcon = new Border
        {
            Width = 34, Height = 24, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x58, 0xB4, 0xF4)),
            Child = new Border { Height = 4, Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x1E, 0x2B, 0x45)), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) },
        };
        if (it == null)
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(Ui.V(8, new TextBlock { Text = T("Définir ton moyen de paiement"), FontSize = Theme.BodyLarge, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, TextWrapping = TextWrapping.Wrap },
                Ui.Text(T("Proposée en premier sur les pages de paiement."), 14, muted: true)));
            var wallet = new Border { Width = 56, Height = 42, CornerRadius = Theme.Tile(42), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0xCF, 0xE6, 0xFB)), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 0, 0),
                Child = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x9C, 0xC8, 0xF2)), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) } };
            Grid.SetColumn(wallet, 1); g.Children.Add(wallet);
            return Card(blue, g, Foot(cardIcon, T("Carte de paiement par défaut"), true, choose));
        }
        var number = it.Field("number");
        var body = Ui.V(10,
            new TextBlock { Text = it.Title, FontSize = Theme.BodyLarge, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis },
            Field(T("titulaire"), it.Field("holder"), T("Aucun titulaire indiqué")),
            Field(T("numéro"), number.Length >= 4 ? "•••• •••• •••• " + number[^4..] : "", T("Aucun numéro indiqué")),
            Field(T("expiration"), it.Field("expiry"), T("Aucune date indiquée")));
        var open = new Button { Content = body, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), BorderThickness = new Thickness(0) };
        Ui.Paint(open, Theme.Transparent, Theme.Transparent, Theme.Ink);
        open.Click += (_, _) => _shell.OpenItem(it.Id);
        return Card(blue, open, Foot(cardIcon, T("Carte de paiement par défaut"), true, choose));
    }

    /* ---------------- Illustration du bandeau (formes simples, dessin propre à Coffre) ---------------- */
    private static Canvas BannerArt()
    {
        var c = new Canvas { Width = 240, Height = 150 };
        void Put(FrameworkElement e, double x, double y, double angle)
        {
            Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
            e.RenderTransform = new RotateTransform { Angle = angle, CenterX = e.Width / 2, CenterY = e.Height / 2 };
            c.Children.Add(e);
        }
        SolidColorBrush B(byte r, byte g, byte b) => new(Windows.UI.Color.FromArgb(0xFF, r, g, b));
        // Anneau du porte-clés
        c.Children.Add(new Ellipse { Width = 90, Height = 46, Stroke = B(0xB8, 0xC2, 0xD3), StrokeThickness = 5 });
        Canvas.SetLeft(c.Children[^1], 88); Canvas.SetTop(c.Children[^1], 2);
        // Étiquette rose
        Put(new Rectangle { Width = 44, Height = 44, RadiusX = 6, RadiusY = 6, Fill = B(0xE8, 0x93, 0xC0) }, 20, 30, 45);
        // Carte d'identité jaune
        var id = new Grid { Width = 70, Height = 100 };
        id.Children.Add(new Rectangle { RadiusX = 8, RadiusY = 8, Fill = B(0xF4, 0xC4, 0x62), Stroke = B(0xE0, 0xA8, 0x3C), StrokeThickness = 2 });
        id.Children.Add(new Rectangle { Width = 44, Height = 60, RadiusX = 4, RadiusY = 4, Fill = B(0xFB, 0xE6, 0xB4) });
        Put(id, 60, 40, -16);
        // Carte bancaire bleue
        var card = new Grid { Width = 66, Height = 104 };
        card.Children.Add(new Rectangle { RadiusX = 8, RadiusY = 8, Fill = B(0x6F, 0x8F, 0xE8) });
        card.Children.Add(new Rectangle { Width = 14, Height = 104, Fill = B(0x2C, 0x3E, 0x7A), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 0, 0, 0) });
        Put(card, 110, 36, 6);
        // Étiquette turquoise
        var tag = new Grid { Width = 76, Height = 86 };
        tag.Children.Add(new Rectangle { RadiusX = 30, RadiusY = 30, Fill = B(0x3C, 0xB4, 0xC6), Stroke = B(0x2A, 0x93, 0xA4), StrokeThickness = 2, StrokeDashArray = [3, 2] });
        tag.Children.Add(new Ellipse { Width = 30, Height = 30, Fill = B(0xE4, 0xF6, 0xF8) });
        Put(tag, 158, 50, 14);
        return c;
    }

    private async Task SetDefaultAsync(string category, string id)
    {
        await _host.VaultAsync(() => S.SetDefaultFill(category, id));
        Build();
    }
}
