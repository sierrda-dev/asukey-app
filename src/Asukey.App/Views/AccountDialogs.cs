using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Sync;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Comptes (0.1.6) : chaque coffre ouvert sur cet ordinateur est un compte. « Comptes » les liste (le compte ouvert
/// en tête) ; on bascule de l'un à l'autre (asukey se verrouille puis demande le mot de passe de l'autre coffre),
/// on en ajoute un (coffre existant ou nouveau) ; « Gérer le compte » modifie la photo, le nom, l'adresse e-mail et
/// le téléphone, et réunit connexion, récupération et appareils.
/// </summary>
internal static class AccountDialogs
{
    /* ======================= Comptes ======================= */

    public static async Task AccountsAsync(AppHost host, ShellView shell)
    {
        if (host.Session is not { } s) return;
        var list = new StackPanel { Spacing = 2, MinWidth = 460 };
        var d = new ContentDialog
        {
            Title = T("Comptes"),
            PrimaryButtonText = T("Ajouter un compte"),
            SecondaryButtonText = T("Configurer un autre appareil"),
            CloseButtonText = T("Fermer"),
        };
        string? next = null; // action choisie : "manage", "switch:<chemin>"

        // Compte ouvert : photo, nom, adresse ; clic : « Gérer le compte ».
        var p = s.Data.Profile;
        var name = p?.FullName is { Length: > 0 } n ? n : Environment.UserName;
        list.Children.Add(Row(Ui.Avatar(name, p?.Photo, 40), name, p?.Email is { Length: > 0 } e ? e : Path.GetFileName(s.FilePath), T("Ouvert"), () => { next = "manage"; d.Hide(); }));

        // Autres comptes de cet ordinateur : clic pour basculer ; clic droit pour retirer de la liste.
        foreach (var a in host.Settings.Accounts.Where(a => !string.Equals(a.Path, s.FilePath, StringComparison.OrdinalIgnoreCase)))
        {
            var exists = File.Exists(a.Path);
            var label = a.Name.Length > 0 ? a.Name : Path.GetFileNameWithoutExtension(a.Path);
            var sub = !exists ? T("Fichier introuvable : {0}", a.Path) : a.Email.Length > 0 ? a.Email : a.Path;
            var path = a.Path;
            var row = Row(Ui.Avatar(label, null, 40), label, sub, null, () => { if (exists) { next = "switch:" + path; d.Hide(); } });
            var menu = new MenuFlyout();
            var forget = new MenuFlyoutItem { Text = T("Retirer de cette liste"), Icon = Ui.Icon("") };
            forget.Click += (_, _) => { host.Settings.ForgetAccount(path); host.SaveSettings(); list.Children.Remove(row); };
            menu.Items.Add(forget);
            row.ContextFlyout = menu;
            if (!exists) row.Opacity = 0.6;
            list.Children.Add(row);
        }
        list.Children.Add(Ui.Text(T("Chaque compte a son propre coffre et son propre mot de passe maître. Changer de compte verrouille asukey."), 12, muted: true));
        d.Content = list;

        var result = await Dialogs.ShowAsync(d);
        if (result == ContentDialogResult.Primary) await AddAccountAsync(host);
        else if (result == ContentDialogResult.Secondary) await OtherDeviceAsync(host);
        else if (next == "manage") await ManageAsync(host, shell);
        else if (next?.StartsWith("switch:", StringComparison.Ordinal) == true) SwitchTo(host, next["switch:".Length..]);
    }

    private static Button Row(FrameworkElement avatar, string title, string subtitle, string? badge, Action click)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        avatar.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(avatar);
        var texts = Ui.V(1, Ui.Text(title, 14.5, bold: true, wrap: false), Ui.Text(subtitle, 12.5, muted: true, wrap: false));
        texts.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(texts, 1); g.Children.Add(texts);
        if (badge != null) { var chip = Ui.Chip(badge, Theme.AccentText, Theme.AccentSoft); Grid.SetColumn(chip, 2); g.Children.Add(chip); }
        var chev = Ui.Icon("", 12, Theme.Muted); chev.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chev, 3); g.Children.Add(chev);
        var b = new Button { Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 10, 12, 10), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        b.Click += (_, _) => click();
        AutomationProperties.SetName(b, $"{title}, {subtitle}");
        return b;
    }

    /// <summary>Verrouille puis ouvre l'écran de déverrouillage de l'autre coffre.</summary>
    private static void SwitchTo(AppHost host, string path)
    {
        host.Settings.VaultPath = path;
        host.SaveSettings();
        host.Lock();
        App.Window.ShowLockScreen();
    }

    /// <summary>« Ajouter un compte » : ouvrir un coffre existant (.vault) ou en créer un nouveau.</summary>
    private static async Task AddAccountAsync(AppHost host)
    {
        var d = new ContentDialog
        {
            Title = T("Ajouter un compte"),
            Content = Ui.Text(T("Ouvre un coffre existant ou crée-en un nouveau, avec son propre mot de passe maître. asukey se verrouille et ouvre le compte choisi.")),
            PrimaryButtonText = T("Ouvrir un coffre existant…"),
            SecondaryButtonText = T("Créer un nouveau coffre"),
            CloseButtonText = T("Annuler"),
        };
        var r = await Dialogs.ShowAsync(d);
        if (r == ContentDialogResult.Primary)
        {
            var f = await Ui.PickOpenAsync(".vault");
            if (f != null) SwitchTo(host, f);
        }
        else if (r == ContentDialogResult.Secondary)
        {
            host.Lock();
            App.Window.ShowOnboarding();
        }
    }

    /* ======================= Configurer un autre appareil ======================= */

    public static async Task OtherDeviceAsync(AppHost host)
    {
        if (host.Session is not { } s) return;
        var link = host.Settings.Cloud;
        var desktop = SyncFolders.ProviderOf(s.FilePath);
        var synced = link != null || desktop != null;
        var steps = new StackPanel { Spacing = 10, MaxWidth = 480 };
        void Step(int n, string text)
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Theme.Accent, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = n.ToString(Culture), Foreground = Theme.White, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            var t = Ui.Text(text, 13.5); Grid.SetColumn(t, 1); g.Children.Add(t);
            steps.Children.Add(g);
        }
        if (synced)
        {
            steps.Children.Add(Ui.Banner(link != null ? T("Ton coffre est synchronisé avec {0}.", CloudApps.Name(link.Provider)) : T("Ton coffre est synchronisé par l'application {0}.", desktop!), "info"));
            Step(1, Updates.IsStore ? T("Sur l'autre ordinateur, installe asukey depuis le Microsoft Store.") : T("Sur l'autre ordinateur, installe asukey avec l'installateur du site d'asukey."));
            Step(2, link != null ? T("Au premier lancement, choisis « J'utilise déjà asukey sur un autre appareil », puis connecte {0} avec le même compte.", CloudApps.Name(link.Provider))
                                 : T("Installe et connecte {0} sur cet ordinateur, puis lance asukey et choisis « J'utilise déjà asukey sur un autre appareil ».", desktop!));
            Step(3, s.SecretKeyId != null ? T("Déverrouille avec ton mot de passe maître et la clé secrète de ton kit d'urgence.") : T("Déverrouille avec ton mot de passe maître."));
        }
        else
        {
            steps.Children.Add(Ui.Banner(T("Ton coffre n'est pas synchronisé. Il n'existe que sur cet ordinateur."), "warn"));
            Step(1, T("Synchronise d'abord ton coffre dans Réglages › Synchronisation."));
            Step(2, T("Installe ensuite asukey sur l'autre appareil et choisis « J'utilise déjà asukey sur un autre appareil »."));
        }
        var d = new ContentDialog { Title = T("Configurer un autre appareil"), Content = steps, CloseButtonText = T("Fermer") };
        if (!synced) d.PrimaryButtonText = T("Ouvrir Synchronisation");
        if (await Dialogs.ShowAsync(d) == ContentDialogResult.Primary) App.Window.Shell?.ShowSettings(T("Synchronisation"));
    }

    /* ======================= Gérer le compte ======================= */

    public static async Task ManageAsync(AppHost host, ShellView shell)
    {
        if (host.Session is not { } s) return;
        var p = s.Data.Profile ?? new Profile();
        var photo = p.Photo;
        var first = new TextBox { Header = T("Prénom"), Text = p.FirstName };
        var last = new TextBox { Header = T("Nom"), Text = p.LastName };
        var email = new TextBox { Header = T("Adresse e-mail"), Text = p.Email, InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.EmailSmtpAddress) } } };
        var phone = new TextBox { Header = T("Téléphone"), Text = p.Phone, InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.TelephoneNumber) } } };
        string FullName() => string.Join(' ', new[] { first.Text.Trim(), last.Text.Trim() }.Where(x => x.Length > 0));

        var d = new ContentDialog { Title = T("Gérer le compte"), PrimaryButtonText = T("Enregistrer"), CloseButtonText = T("Fermer") };
        d.Resources["ContentDialogMaxWidth"] = Theme.DialogLarge;
        d.Resources["ContentDialogMinWidth"] = 720.0;

        /* ---------- Colonne de gauche : rubriques ---------- */
        var nav = new StackPanel { Spacing = 4, Width = 230, Padding = new Thickness(0, 0, 16, 0) };
        var pane = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
        var sections = new List<(string Name, string Glyph, uint Color, Func<FrameworkElement> Build)>();
        var current = 0;
        void ShowSection(int i)
        {
            current = i;
            nav.Children.Clear();
            for (var k = 0; k < sections.Count; k++)
            {
                var (name, glyph, rgb, _) = sections[k];
                var on = k == current;
                var c = Windows.UI.Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                FrameworkElement lead = k == 0
                    ? Ui.Avatar(FullName().Length > 0 ? FullName() : Environment.UserName, photo, 28)
                    : new Border { Width = 28, Height = 28, CornerRadius = Theme.Tile(28), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x38, c.R, c.G, c.B)), Child = Ui.Icon(glyph, 14, new SolidColorBrush(c)) };
                var label = Ui.Text(name, 14, wrap: false); label.VerticalAlignment = VerticalAlignment.Center;
                if (on) label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                var b = new Button { Content = Ui.H(12, lead, label), Height = 44, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 0, 10, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
                Ui.Paint(b, on ? Theme.RowSelected : Theme.Transparent, on ? Theme.RowSelected : Theme.Hover, Theme.Ink);
                var idx = k; b.Click += (_, _) => ShowSection(idx);
                AutomationProperties.SetName(b, name);
                nav.Children.Add(b);
            }
            pane.Content = sections[i].Build();
        }

        // Vos détails : photo, nom, coordonnées.
        sections.Add((T("Vos détails"), "", 0, () =>
        {
            var avatarHost = new ContentControl { Content = Ui.Avatar(FullName().Length > 0 ? FullName() : Environment.UserName, photo, 88), HorizontalAlignment = HorizontalAlignment.Center };
            void RefreshAvatar() => avatarHost.Content = Ui.Avatar(FullName().Length > 0 ? FullName() : Environment.UserName, photo, 88);
            var change = Ui.Button(T("Changer la photo"), async () =>
            {
                var f = await Ui.PickOpenAsync(".jpg", ".jpeg", ".png");
                if (f == null) return;
                photo = await PhotoTools.ToDataUrlAsync(f) ?? photo; RefreshAvatar();
            }, glyph: "");
            var remove = Ui.Subtle(T("Retirer"), () => { photo = null; RefreshAvatar(); });
            var heading = Ui.Heading(FullName().Length > 0 ? FullName() : T("Ton nom"), 26);
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            first.TextChanged += (_, _) => heading.Text = FullName().Length > 0 ? FullName() : T("Ton nom");
            last.TextChanged += (_, _) => heading.Text = FullName().Length > 0 ? FullName() : T("Ton nom");
            var buttons = Ui.H(6, change, remove); buttons.HorizontalAlignment = HorizontalAlignment.Center;
            var names = new Grid { ColumnSpacing = 12 };
            names.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            names.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Detach(first); Detach(last); Detach(email); Detach(phone);
            names.Children.Add(first); Grid.SetColumn(last, 1); names.Children.Add(last);
            var fields = Ui.V(12, names, email, phone);
            return Ui.V(14, avatarHost, heading, buttons,
                Ui.Subtitle(T("Vos détails")),
                Ui.Card(fields, 16),
                Ui.Text(T("Stocké dans ton coffre chiffré. Ton nom est visible par les membres de tes coffres partagés."), 12, muted: true));
        }));

        // Connexion et récupération : mot de passe maître, Windows Hello, clé secrète, kit d'urgence.
        sections.Add((T("Connexion et récupération"), "", 0xDB2777, () =>
        {
            var hello = host.Settings.HelloBlob != null;
            var keys = host.SecurityKeysForVault.Count;
            return Ui.V(12,
                Ui.Heading(T("Connexion et récupération"), 20),
                Ui.Group(
                    Ui.SettingRow(T("Mot de passe maître"), T("asukey ne connaît pas ton mot de passe maître et ne peut pas le récupérer."), Ui.Button(T("Changer…"), () => { d.Hide(); shell.ShowSettings(T("Sécurité")); })),
                    Ui.SettingRow(T("Windows Hello"), hello ? T("Activé : visage, empreinte ou code PIN de Windows.") : T("Désactivé."), Ui.Chip(hello ? T("Activé") : T("Désactivé"), hello ? Theme.Good : Theme.Muted)),
                    Ui.SettingRow(T("Clés de sécurité (FIDO2)"), keys > 0 ? T("{0} clé(s) enregistrée(s) : YubiKey ou autre clé FIDO2, avec son code PIN.", keys) : T("Aucune clé enregistrée."), Ui.Chip(keys > 0 ? T("Activé") : T("Désactivé"), keys > 0 ? Theme.Good : Theme.Muted)),
                    Ui.SettingRow(T("Clé secrète"), s.SecretKeyId != null ? T("Activée : un nouvel appareil demande aussi la clé secrète de ton kit d'urgence.") : T("Désactivée."), Ui.Chip(s.SecretKeyId != null ? T("Activée") : T("Désactivée"), s.SecretKeyId != null ? Theme.Good : Theme.Muted)),
                    Ui.SettingRow(T("Kit d'urgence"), s.HasRecovery ? T("Une clé de récupération existe.") : T("Aucune clé de récupération : crée ton kit d'urgence."), Ui.Chip(s.HasRecovery ? T("Prêt") : T("À créer"), s.HasRecovery ? Theme.Good : Theme.Bad))),
                Ui.Button(T("Ouvrir Réglages › Sécurité"), () => { d.Hide(); shell.ShowSettings(T("Sécurité")); }, glyph: ""));
        }));

        // Appareils : synchronisation et fichier du coffre.
        sections.Add((T("Appareils et synchronisation"), "", 0x0D9488, () =>
        {
            var link = host.Settings.Cloud;
            var desktop = SyncFolders.ProviderOf(s.FilePath);
            var state = link != null ? T("Synchronisé avec {0}", CloudApps.Name(link.Provider))
                : desktop != null ? T("Synchronisé par l'application {0}", desktop) : T("Seulement sur cet ordinateur");
            var file = Ui.Text(s.FilePath, 12.5, muted: true); file.IsTextSelectionEnabled = true;
            return Ui.V(12,
                Ui.Heading(T("Appareils et synchronisation"), 20),
                Ui.Group(
                    Ui.SettingRow(T("Synchronisation"), state, Ui.Button(T("Réglages…"), () => { d.Hide(); shell.ShowSettings(T("Synchronisation")); })),
                    Ui.SettingRow(T("Autre appareil"), T("Installe asukey ailleurs et ouvre ce même coffre."), Ui.Button(T("Configurer…"), () => { d.Hide(); _ = OtherDeviceAsync(host); }))),
                Ui.Subtitle(T("Fichier du coffre")), file);
        }));

        var body = new Grid { MinHeight = 440 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = nav });
        var right = new ScrollViewer { Content = new Border { Padding = new Thickness(20, 0, 16, 0), Child = pane }, MaxHeight = 520 };
        Grid.SetColumn(right, 1); body.Children.Add(SlimScroll.Wrap(right)); // barre fine, hors du contenu (0.4.2)
        d.Content = body;
        ShowSection(0);

        if (await Dialogs.ShowAsync(d) != ContentDialogResult.Primary) return;
        var updated = new Profile
        {
            FirstName = first.Text, LastName = last.Text, Email = email.Text, Phone = phone.Text, Photo = photo,
            Created = p.Created, DefaultIdentity = p.DefaultIdentity, DefaultCard = p.DefaultCard, Extra = p.Extra,
        };
        await host.VaultAsync(() => s.UpdateProfile(updated));
        host.RememberLockPhoto();
        host.Settings.RememberAccount(s.FilePath, updated.FullName, updated.Email);
        host.SaveSettings();
        host.Notify(T("Compte enregistré."));
        shell.RefreshSidebar();
    }

    private static void Detach(FrameworkElement e)
    {
        if (e.Parent is Panel panel) panel.Children.Remove(e);
    }
}
