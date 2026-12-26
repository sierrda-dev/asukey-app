using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Page « Profil » : ta photo et ton nom, puis l'identité (adresse, téléphone, e-mail) et la carte proposées par défaut
/// dans les formulaires. Épurée en 1.0.0 : des lignes séparées par des traits fins, ni bandeau ni cartes.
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
        var root = new StackPanel { MaxWidth = 684, Padding = new Thickness(32, 40, 32, 88), HorizontalAlignment = HorizontalAlignment.Stretch };

        /* ---------- En-tête : photo, nom, « Gérer le profil » ---------- */
        var head = new Grid { ColumnSpacing = 16 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = Ui.Avatar(name, p?.Photo, 56);
        avatar.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(avatar);
        var title = Ui.Heading(name, 28); title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 1); head.Children.Add(title);
        var manage = Ui.Button(T("Gérer le compte"), () => _host.Run(AccountDialogs.ManageAsync(_host, _shell)), glyph: "\uE77B");
        manage.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(manage, 2); head.Children.Add(manage);
        root.Children.Add(head);

        var intro = Ui.Text(T("L'extension utilise ton identité et ta carte par défaut pour remplir les formulaires de coordonnées et de paiement."), 14, muted: true);
        intro.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(intro);

        AddIdentity(root, name, p);
        AddPayment(root);

        Content = SlimScroll.Wrap(new ScrollViewer { Content = new Grid { Children = { root } } });
    }

    /* ---------------- Sections ---------------- */

    /// <summary>Titre de section, actions à droite, puis un trait fin.</summary>
    private static void Section(StackPanel root, string title, params UIElement[] actions)
    {
        var g = new Grid { Margin = new Thickness(0, 34, 0, 6), MinHeight = 32 };
        var t = Ui.Text(title, 15, bold: true); t.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        g.Children.Add(t);
        var right = Ui.H(0, actions); right.HorizontalAlignment = HorizontalAlignment.Right; right.Margin = new Thickness(0, 0, -12, 0);
        g.Children.Add(right);
        root.Children.Add(g);
        root.Children.Add(Ui.Rule());
    }

    private static void Field(StackPanel root, string label, string value, string empty)
    {
        var f = Ui.V(1, new TextBlock { Text = label, FontSize = Theme.Caption, Foreground = Theme.Muted },
            new TextBlock { Text = value.Length > 0 ? value : empty, FontSize = Theme.Body, Foreground = value.Length > 0 ? Theme.Ink : Theme.Muted, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        f.Margin = new Thickness(0, 10, 0, 10);
        root.Children.Add(f);
        root.Children.Add(Ui.Rule());
    }

    /// <summary>Première ligne d'une section : l'élément choisi ; un clic ouvre sa fiche.</summary>
    private void ItemRow(StackPanel root, VaultItem it, string title)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.QuietTile(it.Category, it.Title, 36));
        var t = Ui.Text(title, 14, bold: true, wrap: false); t.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(t, 1); g.Children.Add(t);
        var chevron = Ui.Icon("\uE76C", 14, Theme.Muted); chevron.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chevron, 2); g.Children.Add(chevron);
        var b = new Button { Content = g, MinHeight = 60, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(-12, 0, -12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => _shell.OpenItem(it.Id);
        AutomationProperties.SetName(b, title);
        root.Children.Add(b);
        root.Children.Add(Ui.Rule());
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
            mi.Click += (_, _) => _host.Run(SetDefaultAsync(category, id));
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

    private void AddIdentity(StackPanel root, string name, Profile? p)
    {
        var it = S.DefaultFill(Categories.Identity);
        if (it == null)
        {
            Section(root, T("Identité"), Ui.LinkButton(T("Créer une identité"), () => _host.Run(AddIdentityAsync(name, p))));
            Empty(root, T("Nom, adresse, téléphone et e-mail, pour les formulaires d'inscription et de livraison."));
            return;
        }
        // Plusieurs identités (perso, travail…) : « Changer » choisit celle par défaut ; « Ajouter » en crée une autre.
        var count = S.Items.Count(i => i.IsActive && i.Category == Categories.Identity);
        var change = Ui.LinkButton(count > 1 ? T("Changer") : T("Ajouter"), () => { });
        change.Flyout = ChooseMenu(Categories.Identity, T("Nouvelle identité…"), () => _host.Run(AddIdentityAsync(name, p)));
        Section(root, T("Identité"), change, Ui.LinkButton(T("Modifier"), () => _host.Run(_shell.EditAsync(it))));
        var fullName = $"{it.Field("firstName")} {it.Field("lastName")}".Trim();
        ItemRow(root, it, fullName.Length > 0 ? fullName : it.Title);
        Field(root, T("Adresse"), it.Field("address").Replace("\r\n", ", ", StringComparison.Ordinal).Replace("\n", ", ", StringComparison.Ordinal), T("Aucune adresse indiquée"));
        Field(root, T("Téléphone"), it.Field("phone"), T("Aucun téléphone indiqué"));
        Field(root, T("E-mail"), it.Field("email"), T("Aucun e-mail indiqué"));
    }

    private void AddPayment(StackPanel root)
    {
        var it = S.DefaultFill(Categories.Card);
        var choose = Ui.LinkButton(it == null ? T("Sélectionner") : T("Changer"), () => { });
        choose.Flyout = ChooseMenu(Categories.Card, T("Ajouter une carte…"), () => _host.Run(AddCardAsync()));
        Section(root, T("Carte de paiement par défaut"), choose);
        if (it == null) { Empty(root, T("Proposée en premier sur les pages de paiement.")); return; }
        ItemRow(root, it, it.Title);
        var number = it.Field("number");
        Field(root, T("Titulaire"), it.Field("holder"), T("Aucun titulaire indiqué"));
        Field(root, T("Numéro"), number.Length >= 4 ? "•••• •••• •••• " + number[^4..] : "", T("Aucun numéro indiqué"));
        Field(root, T("Expiration"), it.Field("expiry"), T("Aucune date indiquée"));
    }

    private static void Empty(StackPanel root, string text)
    {
        var t = Ui.Text(text, 14, muted: true); t.Margin = new Thickness(0, 14, 0, 14);
        root.Children.Add(t);
        root.Children.Add(Ui.Rule());
    }

    private async Task SetDefaultAsync(string category, string id)
    {
        await _host.VaultAsync(() => S.SetDefaultFill(category, id));
        Build();
    }
}
