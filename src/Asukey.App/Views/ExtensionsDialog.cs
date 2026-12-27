using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// « Installer l'extension de navigateur » (0.1.5.1) : choix du navigateur, puis Coffre prépare les fichiers, copie le
/// chemin du dossier, ouvre la page des extensions et affiche les étapes restantes avec le code d'association.
/// </summary>
internal static class ExtensionsDialog
{
    public static async Task ShowAsync(AppHost host)
    {
        var d = new ContentDialog { Title = T("Extension de navigateur"), CloseButtonText = T("Fermer") };
        d.Content = Chooser(host, d);
        await Dialogs.ShowAsync(d);
    }

    /// <summary>
    /// Installe l'extension dans ce navigateur, sans passer par la liste (premier démarrage, 1.0.0) : sa boutique s'ouvre
    /// dans ce navigateur-là, ou, sans boutique, la marche à suivre s'affiche.
    /// </summary>
    public static async Task InstallAsync(AppHost host, BrowserTarget b)
    {
        if (Asukey.Core.Tools.ExtensionStores.For(b.Id) is not { } store)
        {
            var d = new ContentDialog { Title = T("Extension de navigateur"), CloseButtonText = T("Fermer") };
            d.Content = Steps(host, d, b);
            await Dialogs.ShowAsync(d);
            return;
        }
        // Le pont local doit écouter pour que l'extension, une fois installée, puisse s'associer.
        if (!host.Settings.BrowserBridge) { host.Settings.BrowserBridge = true; host.SaveSettings(); }
        if (!host.Bridge.Listening) host.Bridge.Start();
        if (!BrowserExtensions.OpenPage(b, store.AbsoluteUri)) await Windows.System.Launcher.LaunchUriAsync(store);
    }

    private static UIElement Chooser(AppHost host, ContentDialog d)
    {
        var list = Ui.V(0,
            Ui.Text(T("Remplis tes identifiants et utilise tes clés d'accès dans le navigateur."), 13.5, muted: true));
        if (!BrowserExtensions.Available)
        {
            list.Children.Add(Ui.Text((Updates.IsStore ? T("Fichiers de l'extension introuvables. Réinstalle asukey depuis le Microsoft Store.") : T("Fichiers de l'extension introuvables. Réinstalle asukey avec l'installateur.")), 13.5));
            return list;
        }
        foreach (var b in BrowserExtensions.Browsers)
        {
            var installed = BrowserExtensions.ExePath(b) != null;
            var prepared = BrowserExtensions.PreparedVersion(b.Firefox);
            var status = !installed ? T("Navigateur non détecté sur ce PC")
                : prepared != null ? T("Extension {0} prête dans {1}", prepared, Path.GetDirectoryName(BrowserExtensions.FolderFor(b.Firefox)) ?? "") : T("Détecté");
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 12, 0, 12), BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 0, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = new Border { Width = 34, Height = 34, CornerRadius = Theme.Tile(34), Background = Theme.QuietTile, Child = Ui.Icon("", 16, Theme.Ink2) };
            row.Children.Add(tile);
            var text = Ui.V(0, Ui.Text(b.Name, 14.5, bold: true), Ui.Text(status, 12.5, muted: true)); text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(text, 1); row.Children.Add(text);
            var target = b;
            // Extension publiée dans la boutique du navigateur (0.1.6.1) : on l'y envoie plutôt qu'en mode développeur.
            var store = Asukey.Core.Tools.ExtensionStores.For(b.Id);
            // La boutique se déduit de l'adresse : Edge a sa propre boutique depuis la 0.2.1.
            if (store != null && installed) ((TextBlock)text.Children[1]).Text = store.Host switch
            {
                "addons.mozilla.org" => T("Disponible sur Firefox Add-ons"),
                "microsoftedge.microsoft.com" => T("Disponible sur Edge Add-ons"),
                _ => T("Disponible sur le Chrome Web Store"),
            };
            var go = store != null
                ? Ui.Button(T("Ouvrir la boutique"), () =>
                {
                    // Le pont local doit écouter pour que l'extension, une fois installée, puisse s'associer.
                    if (!host.Settings.BrowserBridge) { host.Settings.BrowserBridge = true; host.SaveSettings(); }
                    if (!host.Bridge.Listening) host.Bridge.Start();
                    _ = Windows.System.Launcher.LaunchUriAsync(store);
                })
                : Ui.Button(prepared != null ? T("Réinstaller") : T("Installer"), () => d.Content = Steps(host, d, target), accent: installed && prepared == null);
            go.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(go, 2); row.Children.Add(go);
            list.Children.Add(row);
        }
        list.Children.Add(new Border { Height = 12 });
        list.Children.Add(Ui.Text(T("Opera, Vivaldi et autres navigateurs Chromium : utilise l'extension Chrome."), 12, muted: true));
        return Ui.DialogScroll(list, 520, 460);
    }

    private static UIElement Steps(AppHost host, ContentDialog d, BrowserTarget b)
    {
        string folder;
        try { folder = BrowserExtensions.Prepare(b.Firefox); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Ui.V(10, Ui.Text(T("Impossible de préparer l'extension : {0}", e.Message), 13.5), Ui.Button(T("Retour"), () => d.Content = Chooser(host, d)));
        }
        // Bridge local actif (sans lui, l'extension ne peut pas joindre Coffre).
        if (!host.Settings.BrowserBridge) { host.Settings.BrowserBridge = true; host.SaveSettings(); }
        if (!host.Bridge.Listening) host.Bridge.Start();

        var path = new TextBox { Text = b.Firefox ? Path.Combine(folder, "manifest.json") : folder, IsReadOnly = true, FontFamily = Theme.Mono, FontSize = Theme.Caption, MinWidth = 380 };
        var copy = Ui.Button(T("Copier"), () => host.CopyPublic(path.Text, T("Chemin copié : colle-le avec Ctrl+V.")));
        var opened = BrowserExtensions.OpenExtensionsPage(b);
        if (opened) host.CopyPublic(path.Text, T("Chemin copié : colle-le avec Ctrl+V."));

        var code = Ui.Text("", 22, bold: true);
        code.FontFamily = Theme.Mono;
        var newCode = Ui.Button(T("Générer le code d'association"), () => { var (c, _) = host.Bridge.NewPairingCode(); code.Text = c; }, accent: true);

        static UIElement Step(int n, string text, UIElement? extra = null)
        {
            var body = Ui.V(8, Ui.Text(text, 13.5));
            if (extra != null) body.Children.Add(extra);
            return Ui.Step(n, body);
        }

        var open = Ui.Button(T("Ouvrir {0}", b.ExtensionsPage), () =>
        {
            if (!BrowserExtensions.OpenExtensionsPage(b)) host.CopyPublic(b.ExtensionsPage, T("Adresse copiée. Colle-la dans la barre d'adresse."));
        });
        var devSwitch = b.Id == "edge" ? T("dans le volet de gauche") : T("en haut à droite");
        var steps = b.Firefox
            ? Ui.V(16,
                Step(1, opened ? T("Si Firefox n'affiche pas la page « Ce Firefox », saisis cette adresse :") : T("Dans Firefox, saisis cette adresse :"), Ui.H(8, Ui.Text(b.ExtensionsPage, 13, select: true), open)),
                Step(2, T("Clique sur « Charger un module complémentaire temporaire… », colle ce chemin dans le nom de fichier, puis clique sur « Ouvrir » :"), Ui.H(8, path, copy)),
                Step(3, T("Clique sur l'icône asukey dans le menu des extensions de Firefox, puis saisis ce code :"), Ui.H(12, newCode, code)),
                Ui.Text(T("Firefox retire les modules temporaires à sa fermeture. Pour une installation permanente, passe par Firefox Add-ons."), 12, muted: true))
            : Ui.V(16,
                Step(1, opened ? T("Dans la page des extensions de {0}, active « Mode développeur » ({1}).", b.Name, devSwitch) : T("Dans {0}, saisis l'adresse ci-dessous, puis active « Mode développeur » ({1}).", b.Name, devSwitch), opened ? null : Ui.H(8, Ui.Text(b.ExtensionsPage, 13, select: true), open)),
                Step(2, T("Clique sur « Charger l'extension non empaquetée », colle ce chemin, puis clique sur « Sélectionner un dossier » :"), Ui.H(8, path, copy)),
                Step(3, T("Clique sur l'icône asukey dans le menu des extensions, puis saisis ce code :"), Ui.H(12, newCode, code)),
                Ui.Text(T("Ne supprime pas le dossier {0} : le navigateur y lit l'extension.", Path.GetDirectoryName(BrowserExtensions.FolderFor(b.Firefox)) ?? ""), 12, muted: true));
        var back = Ui.Subtle(T("Choisir un autre navigateur"), () => d.Content = Chooser(host, d), "");
        back.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.DialogScroll(Ui.V(14, Ui.Text(T("Installer dans {0}", b.Name), 16, bold: true), steps, back), 560, 480);
    }
}
