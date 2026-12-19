using Asukey.App.Services;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Réglages › À propos (0.1.6) : bandeau illustré aux couleurs d'asukey, logo et version, carte des mises à jour,
/// puis les liens (conditions, confidentialité, journal des versions, guide) et le copyright.
/// </summary>
public sealed partial class SettingsView
{
    private const string SiteUrl = "https://sierrda-dev.github.io/asukey";

    private FrameworkElement AboutPage(AppSettings st)
    {
        var page = new StackPanel { Spacing = 18 }; // plus de largeur minimale : fenêtre étroite (0.4.1)

        /* ---------- Bandeau : dégradé bleu → violet, grands cercles clairs, tuiles des types d'éléments ---------- */
        var band = new Grid { Height = 150 };
        band.Children.Add(new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Theme.Accent.Color, Offset = 0 },
                    new GradientStop { Color = Windows.UI.Color.FromArgb(0xFF, 0x8B, 0x5C, 0xF6), Offset = 1 },
                },
            },
        });
        var white = Microsoft.UI.Colors.White;
        void Circle(double size, double x, double y, byte alpha) => band.Children.Add(new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(alpha, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(x, y, 0, 0), IsHitTestVisible = false,
        });
        Circle(260, -260, -40, 0x1A);
        Circle(200, 300, 90, 0x14);
        Circle(120, 120, -150, 0x10);
        var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 18) };
        FrameworkElement Tile(string glyph, uint color, double angle, double size, double lift)
        {
            var c = Windows.UI.Color.FromArgb(0xFF, (byte)(color >> 16), (byte)(color >> 8), (byte)color);
            var t = new Border
            {
                Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = new SolidColorBrush(white), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, lift), RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5), RenderTransform = new RotateTransform { Angle = angle },
                Child = Ui.Icon(glyph, size * 0.46, new SolidColorBrush(c)),
            };
            return t;
        }
        tiles.Children.Add(Tile(Ui.CategoryGlyph("card"), 0x0F8A6A, -10, 58, 4));
        tiles.Children.Add(Tile(Ui.CategoryGlyph("login"), 0x0A66F0, 6, 66, 14));
        tiles.Children.Add(Tile("", 0xC026D3, -4, 74, 22));
        tiles.Children.Add(Tile(Ui.CategoryGlyph("note"), 0xB7791F, 8, 62, 10));
        tiles.Children.Add(Tile(Ui.CategoryGlyph("wifi"), 0x0E7490, -8, 54, 2));
        band.Children.Add(tiles);
        AutomationProperties.SetAccessibilityView(band, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        band.SizeChanged += (_, e) => band.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        var bandCard = new Border { CornerRadius = Theme.RadiusCard, Child = band };
        page.Children.Add(bandCard);

        /* ---------- Logo, nom, version, canal ---------- */
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        var logoFile = Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-256.png");
        if (File.Exists(logoFile)) brand.Children.Add(new Image { Width = 48, Height = 48, Source = new BitmapImage(new Uri(logoFile)) { DecodePixelWidth = 96 }, VerticalAlignment = VerticalAlignment.Center });
        brand.Children.Add(new TextBlock { Text = "asukey", FontFamily = Theme.Display, FontSize = Theme.TitleLarge, FontWeight = FontWeights.Bold, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(brand, "asukey");
        var channel = Updates.IsStore ? T("Installé depuis le Microsoft Store")
            : Updates.IsPackaged ? T("Installé avec l'installateur · mises à jour par le site d'asukey")
            : T("Version sans installation");
        page.Children.Add(Ui.V(6,
            brand,
            Centered(Ui.Text(T("asukey pour Windows {0}", Updates.Version), 15)),
            Centered(Ui.Text(channel, 12.5, muted: true))));

        /* ---------- Carte des mises à jour ---------- */
        var updates = new Grid { ColumnSpacing = 16 };
        updates.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        updates.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var when = Updates.IsStore ? T("Les mises à jour sont installées par le Microsoft Store.")
            : st.LastUpdateCheck is { } last ? T("Dernière vérification des mises à jour le {0}", last.ToLocalTime().ToString(T("d MMMM yyyy 'à' HH:mm"), Culture))
            : T("Aucune vérification des mises à jour pour l'instant.");
        var whatsNew = new HyperlinkButton { Content = T("Nouveautés de cette version"), Padding = new Thickness(0), Foreground = Theme.AccentText, FontSize = Theme.Body };
        whatsNew.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(UpdateInfo.ChangelogUrl));
        var left = Ui.V(10, Ui.Text(when, 13, muted: true), whatsNew);
        left.VerticalAlignment = VerticalAlignment.Center;
        updates.Children.Add(left);
        var check = Ui.Button(Updates.IsStore ? T("Ouvrir le Microsoft Store") : T("Rechercher une mise à jour"), () => _ = CheckThenRefreshAsync());
        check.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(check, 1); updates.Children.Add(check);
        var rows = new StackPanel();
        rows.Children.Add(new Border { Padding = new Thickness(18, 16, 18, 16), Child = updates });
        if (!Updates.IsStore)
        {
            var auto = Ui.SettingRow(T("Vérifier chaque jour"), T("Seul le numéro de la dernière version est demandé au site d'asukey."), Ui.Toggle(st.UpdatesCheck, v => { st.UpdatesCheck = v; Save(); }), card: false);
            auto.BorderBrush = Theme.Line; auto.BorderThickness = new Thickness(0, 1, 0, 0);
            rows.Children.Add(auto);
        }
        page.Children.Add(Ui.Card(rows, 0));

        /* ---------- Détails techniques ---------- */
        var tech = Ui.Text(T("Chiffrement AES-256-GCM, Argon2id, X25519 et Ed25519, sur cet ordinateur. Coffre : {0}", S.FilePath), 12, muted: true);
        tech.TextAlignment = TextAlignment.Center; tech.IsTextSelectionEnabled = true;
        page.Children.Add(tech);

        /* ---------- Copyright et liens ---------- */
        var foot = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        foot.Children.Add(Centered(Ui.Text(T("© {0} sierrda-dev. Logiciel libre, licence GPLv3.", DateTime.Now.Year), 13, muted: true)));
        HyperlinkButton Link(string text, Action click)
        {
            var l = new HyperlinkButton { Content = text, FontSize = Theme.Caption, Foreground = Theme.AccentText, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(6, 3, 6, 3) };
            l.Click += (_, _) => click();
            return l;
        }
        void Open(string url) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        foot.Children.Add(Link(T("Conditions d'utilisation"), () => Open("https://github.com/sierrda-dev/asukey/blob/main/CONDITIONS.md")));
        foot.Children.Add(Link(T("Politique de confidentialité"), () => Open(SiteUrl + "/confidentialite.html")));
        foot.Children.Add(Link(T("Journal des versions"), () => Open(UpdateInfo.ChangelogUrl)));
        foot.Children.Add(Link(T("Guide de démarrage"), () => _ = GuideDialog.ShowAsync()));
        // Attribution demandée par la licence CC BY 4.0 de la liste des sites à clés d'accès (0.3.1).
        foot.Children.Add(Link(T("Sites à clés d'accès : liste de 2factorauth (CC BY 4.0)"), () => Open(Asukey.Core.Tools.PasskeyDirectory.SiteUrl)));
        // Icônes Lucide (0.3.1, licence ISC) : mention de la licence, aussi livrée dans Assets\Fonts\LICENSE-lucide.txt.
        foot.Children.Add(Link(T("Icônes : Lucide (licence ISC)"), () => Open("https://lucide.dev/license")));
        // Règles de mot de passe et pages de changement des sites (0.4.0) : licence MIT d'Apple, aussi dans tools/apple.
        foot.Children.Add(Link(T("Règles de mot de passe des sites : password-manager-resources d'Apple (licence MIT)"), () => Open(Asukey.Core.Security.PasswordRules.SourceUrl)));
        page.Children.Add(foot);
        return page;
    }

    private static FrameworkElement Centered(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Center; t.TextAlignment = TextAlignment.Center; return t; }

    /// <summary>Recherche une mise à jour, puis réaffiche la page (date de la dernière vérification).</summary>
    private async Task CheckThenRefreshAsync()
    {
        await Updates.CheckAsync(_host);
        if (_current == T("À propos")) Build();
    }
}
