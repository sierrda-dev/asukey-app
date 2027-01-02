using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Asukey.App.Views;

/// <summary>
/// Palette de Coffre (identique à la maquette d'origine) : fond gris très clair,
/// surface blanche unique pour la liste et la fiche, bleu d'action, couleurs sémantiques pour Watchtower.
/// </summary>
internal static class Theme
{
    /* ---------- Formes (1.0.0) : tout est arrondi. Un contrôle de 32 px est une capsule, les lignes ont 16 px ----------
       Même valeur dans App.xaml (ControlCornerRadius) pour les contrôles de WinUI. */
    /// <summary>Petits boutons d'icône (30 à 32 px) : ronds.</summary>
    public static readonly CornerRadius RadiusSmall = new(16);
    /// <summary>Boutons, champs de saisie, listes déroulantes, lignes cliquables.</summary>
    public static readonly CornerRadius RadiusControl = new(16);
    /// <summary>Rubriques de navigation (barre latérale et Réglages, 0.1.9) : même hauteur et même espacement partout.</summary>
    public static double NavItemHeight => Compact ? 34 : 42;
    public const double NavSpacing = 4;
    /// <summary>Texte des rubriques : même taille que l'en-tête de la liste (« Toutes les catégories »), 15 px.</summary>
    public static double NavText => Compact ? 15 : 16; // 0.3.1 : +1, comme le reste du texte
    /// <summary>Hauteur commune des en-têtes de la liste et de la fiche, pour que leurs contenus soient alignés (0.1.5).</summary>
    public const double HeaderHeight = 56;
    /// <summary>Largeurs des fenêtres de dialogue élargies (0.3.0) : deux tailles au lieu de quatre (620, 640, 720, 820).</summary>
    public const double DialogMedium = 640, DialogLarge = 820;
    /// <summary>Cartes, blocs, bandeaux, bulles et panneaux.</summary>
    public static readonly CornerRadius RadiusCard = new(16);
    /// <summary>Couche de contenu posée sur le fond Mica : seul le coin en haut à gauche est arrondi (comme les apps de Windows 11).</summary>
    public static readonly CornerRadius RadiusLayer = new(16, 0, 0, 0);
    /// <summary>Tuiles carrées (icônes d'éléments, photos de profil, icônes de coffre) : carré arrondi proportionnel.</summary>
    public static CornerRadius Tile(double size) => new(Math.Round(size * 0.28));
    /// <summary>Pilules posées en bas de la fenêtre (compte à gauche, Suki à droite) : même hauteur et même distance au bord.</summary>
    public const double DockHeight = 56, DockBottom = 12;
    /// <summary>Pastilles, puces et cercles (0.3.0) : rayon égal à la moitié de la hauteur.</summary>
    public static CornerRadius Pill(double height) => new(height / 2);

    /* ---------- Personnalisation (0.1.5.1) : Réglages › Apparence ---------- */
    private static string _mode = "system";
    private static Color? _side, _accent;
    /// <summary>Densité « Compact » : lignes de liste et rubriques de la barre latérale plus serrées.</summary>
    public static bool Compact { get; private set; }
    /// <summary>Taille de l'interface (1 = 100 %).</summary>
    public static double Zoom { get; private set; } = 1;
    /// <summary>Nombre d'éléments à côté des rubriques de la barre latérale.</summary>
    public static bool SideCounts { get; private set; }
    /// <summary>
    /// Fond translucide de Windows 11 (0.1.6) : Acrylique (on voit le bureau flouté derrière la fenêtre) ou Mica (teinte
    /// du fond d'écran). Faux : fonds unis.
    /// </summary>
    public static bool Glass => Backdrop != "none" && !HighContrast;

    /// <summary>
    /// Contraste élevé de Windows (0.1.9, accessibilité) : couleurs du thème de contraste choisi par l'utilisateur,
    /// sans transparence. Les contrôles natifs (champs, interrupteurs, listes) le suivent déjà d'eux-mêmes.
    /// </summary>
    public static bool HighContrast { get; } = DetectHighContrast();
    private static bool DetectHighContrast()
    {
        try { return new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException) { return false; }
    }
    private static readonly Windows.UI.ViewManagement.UISettings HcSettings = new();
    private static SolidColorBrush Sys(Windows.UI.ViewManagement.UIElementType t) => new(HcSettings.UIElementColor(t));
    private static SolidColorBrush Hc(Windows.UI.ViewManagement.UIElementType t, SolidColorBrush normal) => HighContrast ? Sys(t) : normal;
    private const Windows.UI.ViewManagement.UIElementType HcWindow = Windows.UI.ViewManagement.UIElementType.Window,
        HcText = Windows.UI.ViewManagement.UIElementType.WindowText, HcGray = Windows.UI.ViewManagement.UIElementType.GrayText,
        HcHighlight = Windows.UI.ViewManagement.UIElementType.Highlight, HcLink = Windows.UI.ViewManagement.UIElementType.Hotlight;
    /// <summary>mica | none (0.3.0 : Mica, le fond des fenêtres principales de Windows 11).</summary>
    public static string Backdrop { get; private set; } = "mica";

    /// <summary>
    /// Thème clair ou sombre de Windows. Relu à chaque changement (0.3.0) : avant, il était lu une seule fois au
    /// lancement et asukey ne suivait pas un passage au sombre fait pendant qu'elle était ouverte.
    /// </summary>
    private static bool? _systemDark;
    private static bool SystemDark => _systemDark ??= ReadSystemDark();
    private static bool ReadSystemDark()
    {
        try { return new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background).R < 128; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException) { return Application.Current.RequestedTheme == ApplicationTheme.Dark; }
    }

    /// <summary>L'apparence suit le thème de Windows (choix « Comme Windows »).</summary>
    public static bool FollowsSystem => _mode is not ("light" or "dark");

    /// <summary>Relit le thème de Windows ; vrai s'il a changé depuis la dernière lecture.</summary>
    public static bool RefreshSystemTheme()
    {
        var was = SystemDark;
        _systemDark = ReadSystemDark();
        return _systemDark != was;
    }

    public static void Configure(Asukey.Core.Settings.AppSettings st)
    {
        _mode = st.Theme;
        _side = TryParse(st.SidebarColor);
        _accent = TryParse(st.AccentColor);
        Compact = st.Density == "compact";
        Zoom = Math.Clamp(st.Zoom, 80, 150) / 100.0;
        SideCounts = st.SidebarCounts;
        Backdrop = st.Backdrop;
    }

    /// <summary>Fond translucide impossible sur cet ordinateur : fonds unis jusqu'au prochain lancement.</summary>
    public static void NoGlass() => Backdrop = "none";

    /// <summary>Thème en vigueur : choisi dans les réglages, ou celui de Windows. Change sans redémarrer (0.1.5.1).</summary>
    public static bool Dark => _mode switch { "light" => false, "dark" => true, _ => SystemDark };

    public static Color? TryParse(string? hex) =>
        hex is { Length: 7 } && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v) ? C(0xFF000000 | v) : null;
    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    /// <summary>Luminance relative (0 noir, 1 blanc) : choisit un texte clair ou foncé sur une couleur.</summary>
    public static double Luminance(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
    /// <summary>Mélange de deux couleurs (t = 0 : a, t = 1 : b).</summary>
    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    private static readonly Color WhiteC = C(0xFFFFFFFF), BlackC = C(0xFF000000);

    private static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static SolidColorBrush B(uint light, uint dark) => new(C(Dark ? dark : light));

    /// <summary>Fond de la fenêtre : transparent sur Mica, gris très clair sinon.</summary>
    public static SolidColorBrush Bg => Hc(HcWindow, Glass ? Transparent : B(0xFFF5F5F6, 0xFF111113));
    /// <summary>
    /// Couche de contenu (liste, fiche, pages) sur Mica. 0.3.1 : presque opaque (blanc cassé à 94 % en clair, gris à 70 %
    /// en sombre) au lieu de 50 % / 30 % : la teinte du fond d'écran ne colore plus que la barre latérale et la barre du
    /// haut ; la liste et la fiche restent blanches et nettes. Blanc sinon.
    /// </summary>
    public static SolidColorBrush Layer => Hc(HcWindow, Glass ? B(0xF0FBFBFB, 0xB3272727) : Surface);
    /// <summary>Contour fin de la couche et des cartes (CardStrokeColorDefault).</summary>
    public static SolidColorBrush LayerStroke => Hc(HcText, B(0x14000000, 0x19000000));
    /// <summary>Carte posée sur la couche : blanc pur en clair (0.3.1, se détache du blanc cassé de la couche), voile clair en sombre.</summary>
    public static SolidColorBrush CardBg => Hc(HcWindow, Glass ? B(0xFFFFFFFF, 0x0FFFFFFF) : Surface);
    /// <summary>Couleur d'une rubrique (1.0.1) : barre latérale, réglages et cartes de l'accueil parlent des mêmes choses avec les mêmes couleurs.</summary>
    public static Color Hue(string what) => C(what switch
    {
        "home" or "pinned" => 0xFF0570EB, "all" or "recent" => 0xFF6A45F5, "fav" or "favorites" => 0xFFE08600, "watchtower" or "frequent" => 0xFF12924A,
        "archived" => 0xFFB4581B, "trash" => 0xFFD92D3A, _ => 0xFF0A8AA6,
    });
    private static readonly uint[] Hues = [0xFF0570EB, 0xFF6A45F5, 0xFF12924A, 0xFFE08600, 0xFFD6336C, 0xFF0A8AA6, 0xFFB4581B];
    public static Color Hue(int i) => C(Hues[i % Hues.Length]);
    /// <summary>Icône colorée, plus claire en sombre pour rester lisible.</summary>
    public static SolidColorBrush Glyph(Color hue) => HighContrast ? Ink : new(Dark ? Mix(hue, WhiteC, 0.35) : hue);
    public static SolidColorBrush Solid(Color hue) => Hc(HcHighlight, new(hue));
    /// <summary>Teinte légère posée sur Mica : le fond d'une carte, puis son contour.</summary>
    public static SolidColorBrush Wash(Color hue, double strength = 1) => Hc(HcWindow, new(Color.FromArgb((byte)((Dark ? 0x22 : 0x10) * strength), hue.R, hue.G, hue.B)));
    public static SolidColorBrush WashLine(Color hue) => Hc(HcText, new(Color.FromArgb((byte)(Dark ? 0x40 : 0x30), hue.R, hue.G, hue.B)));
    /// <summary>Icônes de la barre latérale : en couleur, sauf si sa couleur de fond a été choisie.</summary>
    public static SolidColorBrush SideGlyph(Color hue, bool on) => _side is null ? Glyph(hue) : on ? SideText : SideIcon;
    /// <summary>
    /// Pilule de sélection : bleu profond tiré de l'accent (1.0.1). Le noir et le
    /// blanc restent à Suki : un menu ouvert près d'elle ne se confond plus avec elle.
    /// </summary>
    public static SolidColorBrush MenuFill => Hc(HcWindow, new(Mix(AccentBase, BlackC, 0.38)));
    /// <summary>Champs épinglés de l'accueil : la couleur forte de la page, et son éclat jaune (temps restant, copié, favoris).</summary>
    public static SolidColorBrush PinFill => Hc(HcWindow, new(Mix(AccentBase, BlackC, 0.08)));
    public static SolidColorBrush PinHover => Hc(HcGray, new(Mix(AccentBase, BlackC, 0.24)));
    public static SolidColorBrush PinInk => Hc(HcText, new(WhiteC));
    public static SolidColorBrush Spark => Hc(HcText, new(C(0xFFFFD21F)));
    public static SolidColorBrush OnSpark => Hc(HcWindow, new(C(0xFF1A1B1F)));
    public static Color AccentHue => AccentBase;
    /// <summary>Menus en liste (1.0.1) : opaques, posés au-dessus de la page.</summary>
    public static SolidColorBrush MenuPlate => Hc(HcWindow, B(0xFFFFFFFF, 0xFF2C2D31));
    public static SolidColorBrush MenuLine => Hc(HcText, B(0xFFD9DDE6, 0xFF45474E));
    public static SolidColorBrush MenuInk => Hc(HcText, new(WhiteC));
    public static SolidColorBrush MenuHover => Hc(HcGray, new(C(0x2EFFFFFF)));
    public static SolidColorBrush MenuOn => Hc(HcGray, new(C(0x42FFFFFF)));
    public static SolidColorBrush MenuRule => Hc(HcText, new(C(0x4DFFFFFF)));
    public static SolidColorBrush Surface => Hc(HcWindow, B(0xFFFFFFFF, 0xFF19191C));
    public static SolidColorBrush Surface2 => Hc(HcWindow, B(0xFFF4F4F6, 0xFF212125));
    /// <summary>Tuile neutre des éléments sans logo (1.0.0).</summary>
    public static SolidColorBrush QuietTile => B(0xFFEFF1F5, 0xFF35373E);
    /// <summary>Fond gris clair des boutons secondaires en bout de ligne (1.0.0).</summary>
    public static SolidColorBrush Tonal => B(0x12141E3C, 0x17FFFFFF);
    public static SolidColorBrush TonalHover => B(0x1C141E3C, 0x22FFFFFF);
    public static SolidColorBrush Hover => B(0x0A000000, 0x0FFFFFFF);
    public static SolidColorBrush Selected => AccentSoft;
    /// <summary>Ligne de liste sélectionnée (0.1.6, Fluent) : fond discret, l'accent est porté par la petite barre à gauche.</summary>
    /// <summary>Pilule (1.0.0) : options de la fiche, menu du compte et messages du bas. Noire en clair, blanche en sombre.</summary>
    public static SolidColorBrush PillFill => Hc(HcWindow, B(0xFF000000, 0xFFFFFFFF));
    public static SolidColorBrush PillInk => Hc(HcText, B(0xFFFFFFFF, 0xFF1A1B1F));
    public static SolidColorBrush PillLine => Hc(HcText, B(0x00FFFFFF, 0x00FFFFFF));
    public static SolidColorBrush PillRule => Hc(HcText, B(0x33FFFFFF, 0x29141E3C));
    /// <summary>Texte secondaire sur la pilule de Suki, au-dessus de 7:1.</summary>
    public static SolidColorBrush PillQuiet => Hc(HcText, B(0xFFC4C7CE, 0xFF54585F));
    public static SolidColorBrush PillHover => Hc(HcGray, B(0x26FFFFFF, 0x17141E3C));
    public static SolidColorBrush PillOn => Hc(HcGray, B(0x38FFFFFF, 0x1F141E3C)); // choix en vigueur
    public static SolidColorBrush PillDanger => Hc(HcText, B(0xFFFF9A90, 0xFFB3261A));
    public static SolidColorBrush PillLink => Hc(HcLink, B(0xFF8CC0FF, 0xFF0560CC));
    /// <summary>
    /// Pilule violette (1.0.0), au violet exact du logo (#6A45F5), en clair comme en sombre : ce qui t'identifie, soit le compte et la sécurité de connexion
    /// d'un élément. Le noir et le blanc restent à Suki et aux menus. Mêmes couleurs aux deux endroits, même quand la
    /// couleur de la barre latérale est choisie.
    /// </summary>
    public static SolidColorBrush IdFill => Hc(HcWindow, new(C(0xFF6A45F5)));
    public static SolidColorBrush IdHover => Hc(HcGray, new(C(0xFF5B3BEF)));
    public static SolidColorBrush IdInk => Hc(HcText, new(C(0xFFFFFFFF)));
    public static SolidColorBrush IdMuted => Hc(HcText, new(C(0xFFF0ECFF)));
    public static SolidColorBrush IdAction => Hc(HcLink, new(C(0xFFFFFFFF)));
    public static SolidColorBrush IdRule => Hc(HcText, new(C(0x66FFFFFF)));
    public static SolidColorBrush IdLine => HighContrast ? Sys(HcText) : Transparent;
    public static SolidColorBrush RowSelected => HighContrast ? Transparent : B(0x0F000000, 0x14FFFFFF);
    /// <summary>Texte principal (TextFillColorPrimary de WinUI).</summary>
    public static SolidColorBrush Ink => Hc(HcText, B(0xE4000000, 0xFFFFFFFF));
    public static SolidColorBrush Ink2 => Hc(HcText, B(0xC2000000, 0xE0FFFFFF));
    /// <summary>Texte secondaire : descriptions, libellés (TextFillColorSecondary).</summary>
    public static SolidColorBrush Muted => Hc(HcGray, B(0x9E000000, 0xC5FFFFFF));
    /// <summary>Texte ou icône d'un bouton désactivé (0.1.8).</summary>
    public static SolidColorBrush Disabled => Hc(HcGray, B(0x5C000000, 0x5DFFFFFF));
    public static SolidColorBrush Line => Hc(HcText, B(0xFFECECEF, 0xFF26262B));
    /// <summary>Trait fin entre les lignes de la fiche et de la Sentinelle (1.0.0) : visible aussi en sombre.</summary>
    public static SolidColorBrush Hairline => Hc(HcText, B(0xFFE4E6EB, 0xFF3D3F45));
    /// <summary>Contour de la recherche du haut (1.0.0) : au moins 3:1 sur la fenêtre, en clair comme en sombre.</summary>
    public static SolidColorBrush SearchLine => Hc(HcText, B(0xFF82868F, 0xFF7C808A));
    /// <summary>Séparation nette entre la liste et la fiche (0.3.1) : trait presque noir en sombre, gris en clair.</summary>
    public static SolidColorBrush Divider => Hc(HcText, B(0xFFD6D6DC, 0xFF0C0C0E));
    public static SolidColorBrush Line2 => Hc(HcText, B(0xFFDEDEE3, 0xFF34343B));
    /// <summary>Trait inactif d'une jauge ou d'une étape : visible sur la carte, mais plus discret qu'un trait en place. L'état est aussi écrit à côté.</summary>
    public static SolidColorBrush IdleBar => Hc(HcGray, B(0xFFB4B8C0, 0xFF5E626B));
    /// <summary>Bloc restant de la Sentinelle : distinct du fond, plus discret que les blocs pleins.</summary>
    public static SolidColorBrush BlockIdle => Hc(HcGray, B(0xFF6E727A, 0xFF868A92));
    /// <summary>Bleu d'asukey (0.3.1 : #0570EB, à la place de #0B6CF2), quand aucune couleur n'est choisie dans Apparence.</summary>
    public const uint DefaultAccent = 0xFF0570EB;
    public const string DefaultAccentHex = "#0570EB";
    // Couleur d'accent : bleu d'asukey, ou celle choisie dans Réglages › Apparence (0.1.5.1).
    public static SolidColorBrush Accent => Hc(HcHighlight, new(Dark ? Mix(AccentBase, WhiteC, 0.12) : AccentBase));
    /// <summary>
    /// Couleur pleine des boutons d'accent (« Nouvel élément », « Modifier ») et de l'élément sélectionné (0.3.1) : la
    /// couleur d'accent telle quelle, en clair comme en sombre (#0570EB par défaut). Suit la couleur choisie dans Apparence.
    /// </summary>
    public static SolidColorBrush AccentFill => Hc(HcHighlight, new(AccentBase));
    /// <summary>Texte sur <see cref="AccentFill"/> : blanc, comme sur les boutons d'accent.</summary>
    public static SolidColorBrush OnAccentFill => Hc(Windows.UI.ViewManagement.UIElementType.HighlightText, new(WhiteC));
    public static Color AccentBase => _accent ?? C(DefaultAccent);
    public static SolidColorBrush AccentSoft => new(Dark ? Mix(C(0xFF19191C), AccentBase, 0.22) : Mix(WhiteC, AccentBase, 0.11));
    public static SolidColorBrush AccentText => Hc(HcLink, new(Dark ? Mix(AccentBase, WhiteC, 0.45) : Mix(AccentBase, BlackC, 0.12)));
    /// <summary>Couleurs d'état de Fluent (SystemFillColorSuccess / Caution / Critical).</summary>
    public static SolidColorBrush Good => Hc(HcText, B(0xFF0F7B0F, 0xFF6CCB5F));
    public static SolidColorBrush Warn => Hc(HcText, B(0xFF9D5D00, 0xFFFCE100));
    public static SolidColorBrush Bad => Hc(HcText, B(0xFFC42B1C, 0xFFFF99A4));
    // Couleurs pleines (0.3.1) pour les pastilles et jauges : plus foncées et bien visibles en sombre comme en clair
    // (les couleurs ci-dessus sont faites pour du texte et pâlissent en thème sombre). Texte blanc dessus.
    public static SolidColorBrush GoodFill => Hc(HcText, B(0xFF0F7B0F, 0xFF16A34A));
    public static SolidColorBrush WarnFill => Hc(HcText, B(0xFF9D5D00, 0xFFE07B00));
    public static SolidColorBrush BadFill => Hc(HcText, B(0xFFC42B1C, 0xFFD13438));
    // Surfaces et bordures sémantiques douces (alertes de fiche, pastilles de liste, en-tête Sentinelle).
    public static SolidColorBrush AlertBg => Hc(HcWindow, B(0x14C42B1C, 0x24DC444C));
    public static SolidColorBrush AlertLine => Hc(HcText, B(0x42C42B1C, 0x4DFF99A4));
    public static SolidColorBrush AlertBadgeBg => Hc(HcWindow, B(0x22C42B1C, 0x2EFF99A4));
    public static SolidColorBrush WarnBg => Hc(HcWindow, B(0x1AE08600, 0x1FF7C948));
    public static SolidColorBrush WarnLine => Hc(HcText, B(0x47E08600, 0x4DF7C948));
    public static SolidColorBrush WarnBadgeBg => Hc(HcWindow, B(0x29E08600, 0x2EF7C948));
    public static SolidColorBrush GoodBg => Hc(HcWindow, B(0x1A0F7B0F, 0x226CCB5F));
    public static SolidColorBrush GoodLine => Hc(HcText, B(0x3D0F7B0F, 0x4D6CCB5F));
    public static SolidColorBrush HeroBg => Hc(HcWindow, B(0xFFF3F6FD, 0xFF272B35));
    public static SolidColorBrush HeroLine => Hc(HcText, B(0x1A141E3C, 0x1AFFFFFF));
    public static SolidColorBrush BlockIdleSoft => Hc(HcGray, B(0xFFD5D9E2, 0xFF3A3E48));
    // Étapes de la sécurité de connexion (0.4.1), une fois configurées : mot de passe orange, 2FA jaune, clé d'accès verte.
    // 1.0.0 : disques pleins, mêmes couleurs en clair et en sombre, coche foncée dessus.
    /// <summary>Clé d'accès sur une fiche (1.0.1) : le violet du logo, et un dégradé qui part de rien, passe par le rose et finit en violet pâle.</summary>
    public static SolidColorBrush PasskeyInk => Hc(HcLink, B(0xFF6A45F5, 0xFFB3A2FF));
    public static Brush PasskeyGlow
    {
        get
        {
            if (HighContrast) return Transparent;
            var g = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5) };
            foreach (var (at, light, dark) in new[] { (0.30, 0x00FFE3ECu, 0x00FF8FB4u), (0.62, 0xFFFFEDF3u, 0x24FF8FB4u), (1.0, 0xFFE4DEFFu, 0x5C6A45F5u) })
                g.GradientStops.Add(new GradientStop { Offset = at, Color = C(Dark ? dark : light) });
            return g;
        }
    }

    public static SolidColorBrush StepPassword => Hc(HcText, new(C(0xFFF08C1A)));
    public static SolidColorBrush StepTwoFactor => Hc(HcText, new(C(0xFFF2C230)));
    public static SolidColorBrush StepPasskey => Hc(HcText, new(C(0xFF3CB867)));
    public static SolidColorBrush Star => new(C(0xFFF59E0B));

    // Barre latérale claire (gris très léger), dans l'esprit de Windows 11 ; ou couleur choisie (0.1.5.1), avec un
    // texte clair ou foncé selon qu'elle est sombre ou claire.
    private static bool SideIsDark => _side is { } c ? Luminance(c) < 0.5 : Dark;
    private static SolidColorBrush S(uint light, uint dark) => new(C(SideIsDark ? dark : light));
    // Couleur choisie sur fond translucide (0.1.6) : simple teinte, le bureau reste visible à travers.
    public static SolidColorBrush SideBg => Hc(HcWindow, _side is { } c ? new(Glass ? Color.FromArgb(0x8C, c.R, c.G, c.B) : c) : Glass ? Transparent : B(0xFFF3F3F3, 0xFF1C1C1F));
    public static SolidColorBrush SideHover => S(0x0A000000, 0x0FFFFFFF);
    public static SolidColorBrush SideSelected => _side is null ? (Glass ? B(0x0F000000, 0x14FFFFFF) : B(0xFFE1E1E3, 0xFF2E2E33)) : S(0x1A000000, 0x29FFFFFF);
    public static SolidColorBrush SideText => Hc(HcText, S(0xFF1F1F23, 0xFFF0F0F3));
    public static SolidColorBrush SideMuted => Hc(HcGray, S(0xFF66666E, 0xA8FFFFFF));
    public static SolidColorBrush SideIcon => Hc(HcText, S(0xFF55555E, 0xC8FFFFFF));
    public static SolidColorBrush SideLine => _side is null ? (Glass ? Transparent : B(0xFFE3E3E6, 0xFF2C2C31)) : S(0x17000000, 0x22FFFFFF);

    public static SolidColorBrush Tag => B(0xFF2FA866, 0xFF46C27F);
    public static SolidColorBrush White => new(Colors.White);
    public static SolidColorBrush Black => new(Colors.Black);
    public static SolidColorBrush Transparent => new(Colors.Transparent);

    public static SolidColorBrush Soft(SolidColorBrush b, byte alpha = 0x22) => new(Color.FromArgb(alpha, b.Color.R, b.Color.G, b.Color.B));

    // Police de Windows 11 (0.1.9) : « Segoe UI Variable » choisit seule l'optique (Text, Display) selon la taille.
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI Variable, Segoe UI");
    public static readonly FontFamily Text = new("Segoe UI Variable Text, Segoe UI Variable, Segoe UI");

    /* ---------- Échelle typographique de Fluent 2 (0.1.9) ---------- */
    // 0.3.1 : texte un peu plus grand partout (légende 13 au lieu de 12, corps 15 au lieu de 14) ; titres inchangés.
    public const double Caption = 13, Body = 15, BodyLarge = 18, Subtitle = 20, TitleSize = 28, TitleLarge = 40, DisplaySize = 68;

    /// <summary>Taille, graisse et optique de chaque style de texte de Fluent 2 (0.3.0, utilisé par Ui.Styled).</summary>
    public static (double Size, Windows.UI.Text.FontWeight Weight, FontFamily Family) Style(TextKind k) => k switch
    {
        TextKind.Caption => (Caption, Microsoft.UI.Text.FontWeights.Normal, Text),
        TextKind.CaptionStrong => (Caption, Microsoft.UI.Text.FontWeights.SemiBold, Text),
        TextKind.Body => (Body, Microsoft.UI.Text.FontWeights.Normal, Text),
        TextKind.BodyStrong => (Body, Microsoft.UI.Text.FontWeights.SemiBold, Text),
        TextKind.BodyLarge => (BodyLarge, Microsoft.UI.Text.FontWeights.SemiBold, Text),
        TextKind.Subtitle => (Subtitle, Microsoft.UI.Text.FontWeights.SemiBold, Display),
        TextKind.Title => (TitleSize, Microsoft.UI.Text.FontWeights.SemiBold, Display),
        TextKind.TitleLarge => (TitleLarge, Microsoft.UI.Text.FontWeights.SemiBold, Display),
        _ => (DisplaySize, Microsoft.UI.Text.FontWeights.SemiBold, Display),
    };
    /// <summary>Ramène une taille quelconque à la marche la plus proche de l'échelle de Fluent (12, 14, 18, 20, 28, 40).</summary>
    public static double Ramp(double size) => size switch
    {
        < 13 => Caption,
        < 16 => Body,
        < 19 => BodyLarge,
        < 24 => Subtitle,
        < 34 => TitleSize,
        _ => TitleLarge,
    };
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    /// <summary>
    /// Icônes (0.3.1) : jeu Lucide (licence ISC), réduit aux icônes d'asukey et placé sur les mêmes codes que Segoe Fluent
    /// Icons (Assets/Fonts/asukey-icons.ttf, refait par tools/icons/build.py). Le code garde donc ses glyphes "\uE72E"… ;
    /// une icône absente de la police, ou la police introuvable, retombe sur Segoe Fluent Icons.
    /// </summary>
    public static readonly FontFamily Icons = new("ms-appx:///Assets/Fonts/asukey-icons.ttf#asukey icons, Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Couleur de la tuile de chaque catégorie.</summary>
    public static Color CategoryColor(string c) => C(c switch
    {
        "login" => 0xFF0A66F0, "password" => 0xFF5B5BD6, "card" => 0xFF0F8A6A, "identity" => 0xFFC2410C, "wifi" => 0xFF0E7490,
        "bank" => 0xFF7C3AED, "apikey" => 0xFF475569, "sshkey" => 0xFF334155, "environment" => 0xFF0F766E, "document" => 0xFF2563EB, "note" => 0xFFB7791F, _ => 0xFF52525B,
    });

    /// <summary>Couleur stable dérivée d'un texte (initiales des identifiants, avatars).</summary>
    public static Color FromText(string s)
    {
        var h = 0;
        foreach (var ch in s) h = unchecked(h * 31 + ch);
        var hue = Math.Abs(h % 360);
        return Hsl(hue, 0.55, 0.48);
    }

    public static Color Hsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch { < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x), < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x) };
        return Color.FromArgb(255, (byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    public static Color Parse(string hex)
    {
        if (hex.Length == 7 && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v)) return C(0xFF000000 | v);
        return C(0xFF1A6EF5);
    }
}

/// <summary>Styles de texte de Fluent 2 (0.3.0) : la seule façon de choisir une taille de texte dans les vues.</summary>
internal enum TextKind { Caption, CaptionStrong, Body, BodyStrong, BodyLarge, Subtitle, Title, TitleLarge, Display }
