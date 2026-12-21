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
/// Réglages › À propos (0.1.6, bandeau refait en 0.4.2) : bandeau aux couleurs du logo d'asukey, logo et version, carte des mises à jour,
/// puis les liens (conditions, confidentialité, journal des versions, guide) et le copyright.
/// </summary>
public sealed partial class SettingsView
{
    private const string SiteUrl = "https://sierrda-dev.github.io/asukey";

    private FrameworkElement AboutPage(AppSettings st)
    {
        var page = new StackPanel { Spacing = 18 }; // plus de largeur minimale : fenêtre étroite (0.4.1)

        /* ---------- Bandeau (refait en 0.4.2) : dégradé bleu → violet du logo, halos, ondes autour de la serrure ---------- */
        var band = new Grid { Height = 168 };
        static Windows.UI.Color Rgb(uint rgb, byte alpha = 0xFF) => Windows.UI.Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        var fond = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        fond.GradientStops.Add(new GradientStop { Color = Rgb(0x2A8BFF), Offset = 0 });
        fond.GradientStops.Add(new GradientStop { Color = Rgb(0x4C66F8), Offset = 0.55 });
        fond.GradientStops.Add(new GradientStop { Color = Rgb(0x6A45F5), Offset = 1 });
        band.Children.Add(new Border { Background = fond });
        void Glow(double cx, double cy, double radius, Windows.UI.Color color)
        {
            var g = new RadialGradientBrush { Center = new Windows.Foundation.Point(cx, cy), GradientOrigin = new Windows.Foundation.Point(cx, cy), RadiusX = radius, RadiusY = radius * 2.2 };
            g.GradientStops.Add(new GradientStop { Color = color, Offset = 0 });
            g.GradientStops.Add(new GradientStop { Color = Windows.UI.Color.FromArgb(0, color.R, color.G, color.B), Offset = 1 });
            band.Children.Add(new Border { Background = g, IsHitTestVisible = false });
        }
        Glow(0.18, 0.05, 0.45, Rgb(0xFFFFFF, 0x38)); // lumière en haut à gauche
        Glow(0.95, 1.0, 0.5, Rgb(0x2A1690, 0x66));  // profondeur en bas à droite

        // Emblème : la serrure du logo en blanc, dans une tuile de verre, entourée d'ondes concentriques.
        var emblem = new Grid { Width = 140, Height = 140, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (size, alpha) in new[] { (140.0, (byte)0x1F), (108.0, (byte)0x33), (80.0, (byte)0x4D) })
            emblem.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Width = size, Height = size, Stroke = new SolidColorBrush(Rgb(0xFFFFFF, alpha)), StrokeThickness = 1 });
        var lockArt = new Canvas { Width = 64, Height = 64 };
        var body = new PathFigure { StartPoint = new Windows.Foundation.Point(25, 33), IsClosed = true, IsFilled = true };
        body.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(39, 33) });
        body.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(43.6, 52.6) });
        body.Segments.Add(new QuadraticBezierSegment { Point1 = new Windows.Foundation.Point(44.1, 55.5), Point2 = new Windows.Foundation.Point(41.2, 55.5) });
        body.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(22.8, 55.5) });
        body.Segments.Add(new QuadraticBezierSegment { Point1 = new Windows.Foundation.Point(19.9, 55.5), Point2 = new Windows.Foundation.Point(20.4, 52.6) });
        lockArt.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Fill = new SolidColorBrush(Rgb(0xFFFFFF, 0xC8)), Data = new PathGeometry { Figures = { body } } });
        var head = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 30, Height = 30, Fill = new SolidColorBrush(Rgb(0xFFFFFF)) };
        Canvas.SetLeft(head, 17); Canvas.SetTop(head, 9);
        lockArt.Children.Add(head);
        emblem.Children.Add(new Border
        {
            Width = 60, Height = 60, CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Rgb(0xFFFFFF, 0x2E)), BorderBrush = new SolidColorBrush(Rgb(0xFFFFFF, 0x59)), BorderThickness = new Thickness(1),
            Child = new Viewbox { Width = 50, Height = 50, Child = lockArt },
        });

        // Promesse et repères, comme sur asukey.com.
        var headline = new TextBlock
        {
            Text = T("Tes mots de passe restent chez toi."), FontFamily = Theme.Display, FontSize = 22, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Rgb(0xFFFFFF)), TextWrapping = TextWrapping.Wrap, MaxWidth = 300,
        };
        var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var label in new[] { T("Chiffré sur ce PC"), T("Sans compte"), T("Logiciel libre") })
            chips.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(11), Padding = new Thickness(10, 3, 10, 4),
                Background = new SolidColorBrush(Rgb(0xFFFFFF, 0x24)), BorderBrush = new SolidColorBrush(Rgb(0xFFFFFF, 0x40)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = label, FontSize = Theme.Caption, Foreground = new SolidColorBrush(Rgb(0xFFFFFF)) },
            });
        var pitch = new StackPanel { Spacing = 12, VerticalAlignment = VerticalAlignment.Center, Children = { headline, chips } };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { emblem, pitch } };
        band.Children.Add(content);
        AutomationProperties.SetAccessibilityView(band, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        band.SizeChanged += (_, e) =>
        {
            band.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            // Fenêtre étroite : d'abord sans les repères, puis la serrure seule.
            chips.Visibility = e.NewSize.Width >= 560 ? Visibility.Visible : Visibility.Collapsed;
            pitch.Visibility = e.NewSize.Width >= 420 ? Visibility.Visible : Visibility.Collapsed;
        };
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
