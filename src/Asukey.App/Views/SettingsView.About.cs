using Asukey.App.Services;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Réglages › À propos (épuré en 1.0.0) : logo et version, mises à jour, liens (conditions, confidentialité, journal des
/// versions, guide), licences et détails techniques.
/// </summary>
public sealed partial class SettingsView
{
    private const string SiteUrl = "https://sierrda-dev.github.io/asukey";

    private FrameworkElement AboutPage(AppSettings st)
    {
        var page = new StackPanel(); // plus de largeur minimale : fenêtre étroite (0.4.1)

        /* ---------- Logo, nom, version, canal ---------- */
        var channel = Updates.IsStore ? T("Installé depuis le Microsoft Store")
            : Updates.IsPackaged ? T("Installé avec l'installateur · mises à jour par le site d'asukey")
            : T("Version sans installation");
        var name = Ui.V(2, Ui.PageTitle(T("asukey pour Windows {0}", Updates.Version), 20), Ui.Text(channel, 14, muted: true));
        name.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(name.Children[0], Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var brand = new Grid { ColumnSpacing = 20, Margin = new Thickness(0, 0, 0, 24) };
        brand.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        brand.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var logoFile = Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-256.png");
        if (File.Exists(logoFile)) brand.Children.Add(new Image { Width = 64, Height = 64, Source = new BitmapImage(new Uri(logoFile)) { DecodePixelWidth = 128 }, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(name, 1); brand.Children.Add(name);
        page.Children.Add(brand);

        /* ---------- Mises à jour ---------- */
        var when = Updates.IsStore ? T("Les mises à jour sont installées par le Microsoft Store.")
            : st.LastUpdateCheck is { } last ? T("Dernière vérification des mises à jour le {0}", last.ToLocalTime().ToString(T("d MMMM yyyy 'à' HH:mm"), Culture))
            : T("Aucune vérification des mises à jour pour l'instant.");
        var rows = Ui.Group(Ui.SettingRow(T("Mises à jour"), when, Ui.Button(Updates.IsStore ? T("Ouvrir le Microsoft Store") : T("Rechercher une mise à jour"), () => _host.Run(CheckThenRefreshAsync()))));
        if (!Updates.IsStore)
            rows.Children.Add(Ui.SettingRow(T("Vérifier chaque jour"), T("Seul le numéro de la dernière version est demandé au site d'asukey."), Ui.Toggle(st.UpdatesCheck, v => { st.UpdatesCheck = v; Save(); })));
        page.Children.Add(rows);

        /* ---------- Liens, licence, détails techniques ---------- */
        var foot = new StackPanel { Spacing = 2, Margin = new Thickness(0, 20, 0, 20) };
        HyperlinkButton Link(string text, Action click)
        {
            var l = new HyperlinkButton { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, FontSize = Theme.Caption, Foreground = Theme.AccentText, Padding = new Thickness(0, 4, 0, 4) };
            AutomationProperties.SetName(l, text);
            l.Click += (_, _) => click();
            return l;
        }
        void Open(string url) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        foot.Children.Add(Link(T("Conditions d'utilisation"), () => Open("https://github.com/sierrda-dev/asukey/blob/main/CONDITIONS.md")));
        foot.Children.Add(Link(T("Politique de confidentialité"), () => Open(SiteUrl + "/confidentialite.html")));
        foot.Children.Add(Link(T("Journal des versions"), () => Open(UpdateInfo.ChangelogUrl)));
        foot.Children.Add(Link(T("Guide de démarrage"), () => _ = GuideDialog.ShowAsync()));
        foot.Children.Add(Link(T("Raccourcis clavier"), () => _ = ShortcutsDialog.ShowAsync(_host)));
        // Attribution demandée par la licence CC BY 4.0 de la liste des sites à clés d'accès (0.3.1).
        foot.Children.Add(Link(T("Sites à clés d'accès : liste de 2factorauth (CC BY 4.0)"), () => Open(Asukey.Core.Tools.PasskeyDirectory.SiteUrl)));
        // Icônes Lucide (0.3.1, licence ISC) : mention de la licence, aussi livrée dans Assets\Fonts\LICENSE-lucide.txt.
        foot.Children.Add(Link(T("Icônes : Lucide (licence ISC)"), () => Open("https://lucide.dev/license")));
        // Lecture des QR codes 2FA (1.0.1) : Apache 2.0.
        foot.Children.Add(Link(T("Lecture des QR codes : ZXing.Net (licence Apache 2.0)"), () => Open("https://github.com/micjahn/ZXing.Net")));
        // Police des titres (1.0.1, SIL OFL 1.1) : licence livrée dans Assets\Fonts\LICENSE-unbounded.txt.
        foot.Children.Add(Link(T("Police des titres : Unbounded (licence SIL OFL)"), () => Open("https://github.com/googlefonts/unbounded")));
        // Règles de mot de passe et pages de changement des sites (0.4.0) : licence MIT d'Apple, aussi dans tools/apple.
        foot.Children.Add(Link(T("Règles de mot de passe des sites : password-manager-resources d'Apple (licence MIT)"), () => Open(Asukey.Core.Security.PasswordRules.SourceUrl)));
        page.Children.Add(foot);
        page.Children.Add(Ui.Text(T("© {0} sierrda-dev. Logiciel libre, licence GPLv3.", DateTime.Now.Year), 13, muted: true));
        page.Children.Add(Ui.Text(T("Chiffrement AES-256-GCM, Argon2id, X25519 et Ed25519, sur cet ordinateur. Coffre : {0}", S.FilePath), 12, muted: true, select: true));
        return page;
    }

    /// <summary>Recherche une mise à jour, puis réaffiche la page (date de la dernière vérification).</summary>
    private async Task CheckThenRefreshAsync()
    {
        await Updates.CheckAsync(_host);
        if (_current == T("À propos")) Build();
    }
}
