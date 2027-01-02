using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Pickers;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Constructeurs d'interface au style de Coffre (tuiles colorées, cartes arrondies, boutons sobres).</summary>
internal static class Ui
{
    public static Style Style(string key) => (Style)Application.Current.Resources[key];
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private static readonly System.Globalization.CompareInfo Compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
    private const System.Globalization.CompareOptions Loose = System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace | System.Globalization.CompareOptions.IgnoreWidth;

    /// <summary>Recherche sans tenir compte des majuscules ni des accents (0.3.1) : « ecole » trouve « École ».</summary>
    public static bool Matches(string? text, string query) => query.Length == 0 || (text != null && Compare.IndexOf(text, query, Loose) >= 0);

    /// <summary>Le texte commence par la recherche, sans tenir compte des majuscules ni des accents (0.3.1).</summary>
    public static bool StartsLike(string? text, string query) => text != null && Compare.IsPrefix(text, query, Loose);

    public static TextBlock Text(string text, double size = 14, bool bold = false, bool muted = false, bool wrap = true, bool select = false)
    {
        var t = new TextBlock
        {
            // Tailles alignées sur l'échelle de Fluent (0.1.9) : 12 légende, 14 corps, 18, 20 sous-titre, 28 titre.
            Text = text, FontSize = Theme.Ramp(size), FontFamily = Theme.Ramp(size) >= Theme.Subtitle ? Theme.Display : Theme.Text, Foreground = muted ? Theme.Muted : Theme.Ink,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = select,
        };
        if (bold) t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        return t;
    }

    /// <summary>
    /// Texte dans un style de Fluent 2 (0.3.0) : taille, graisse et optique (Text ou Display) choisies ensemble.
    /// À préférer aux TextBlock écrits à la main, pour que toute l'app garde la même échelle.
    /// </summary>
    public static TextBlock Styled(string text, TextKind kind = TextKind.Body, Brush? color = null, bool wrap = true, bool select = false)
    {
        var (size, weight, family) = Theme.Style(kind);
        return new TextBlock
        {
            Text = text, FontSize = size, FontWeight = weight, FontFamily = family, Foreground = color ?? Theme.Ink,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            IsTextSelectionEnabled = select,
        };
    }

    /// <summary>Applique un style de Fluent 2 à un TextBlock existant (lignes de liste réutilisées, toast).</summary>
    public static TextBlock Apply(TextBlock t, TextKind kind)
    {
        var (size, weight, family) = Theme.Style(kind);
        t.FontSize = size; t.FontWeight = weight; t.FontFamily = family;
        return t;
    }

    public static TextBlock Heading(string text, double size = Theme.TitleSize) => new()
    {
        Text = text, FontSize = Theme.Ramp(size), FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Title(string text) => Heading(text, Theme.TitleSize);

    /// <summary>Titre de section (1.0.0 : corps en gras, comme dans la fiche et la Sentinelle).</summary>
    public static TextBlock Subtitle(string text) => new()
    {
        Text = text, FontSize = Theme.Body, FontFamily = Theme.Text, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, Margin = new Thickness(0, 14, 0, 2),
    };

    /// <summary>Glyphe d'une icône de coffre (0.2.0, clés de VaultLook.Icons ; police faite par tools/icons).</summary>
    public static string VaultGlyph(string key) => key switch
    {
        "lock" => "\uE72E", "key" => "\uE8D7", "shield" => "\uEA18", "star" => "\uE734", "heart" => "\uEB51", "flag" => "\uE000",
        "bookmark" => "\uE001", "tag" => "\uE8EC", "bell" => "\uEA8F", "bolt" => "\uE945", "flame" => "\uE002", "crown" => "\uE003",
        "home" => "\uE80F", "person" => "\uE77B", "people" => "\uE716", "group" => "\uE004", "pet" => "\uE005", "bed" => "\uE006",
        "food" => "\uE007", "cup" => "\uE008", "leaf" => "\uE009", "light" => "\uE00A", "tools" => "\uE00B", "gift" => "\uE00C",
        "briefcase" => "\uE821", "building" => "\uE00D", "card" => "\uE8C7", "bank" => "\uE825", "cash" => "\uE00E", "chart" => "\uE00F",
        "cart" => "\uE010", "bag" => "\uE011", "folder" => "\uE8B7", "document" => "\uE8A5", "mail" => "\uE715", "phone" => "\uE012",
        "school" => "\uE7BE", "book" => "\uE013", "pencil" => "\uE70F", "globe" => "\uE774", "code" => "\uE943", "terminal" => "\uE756",
        "computer" => "\uE014", "laptop" => "\uE7F8", "server" => "\uE015", "cloud" => "\uE753", "wifi" => "\uE701", "chip" => "\uE016",
        "game" => "\uE7FC", "music" => "\uE017", "tv" => "\uE018", "film" => "\uE019", "camera" => "\uE722", "paint" => "\uE01A",
        "ticket" => "\uE01B", "plane" => "\uE709", "map" => "\uE01C", "car" => "\uE01D", "bike" => "\uE01E", "health" => "\uE01F",
        _ => "\uE72E",
    };

    /// <summary>Un coffre : tuile carrée arrondie de sa couleur, avec son icône ou sa première lettre centrée.</summary>
    public static Border VaultPill(Asukey.Core.Vault.VaultView? v, double height)
    {
        var icon = v != null && Asukey.Core.Vault.VaultLook.IsIcon(v.IconKey);
        var pill = new Border
        {
            Width = height, Height = height, CornerRadius = Theme.Tile(height), Background = new SolidColorBrush(Theme.Parse(v?.Color ?? "#0570eb")),
            Child = icon ? new FontIcon { Glyph = VaultGlyph(v!.IconKey), FontSize = Math.Round(height * 0.56), FontFamily = Theme.Icons, Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock
                {
                    Text = v is { Initial.Length: > 0 } ? v.Initial : "•", FontSize = Math.Round(height * 0.58), FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = Theme.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsTextScaleFactorEnabled = false,
                    TextLineBounds = TextLineBounds.Tight,
                },
        };
        AutomationProperties.SetAccessibilityView(pill, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw); // le nom est à côté
        return pill;
    }

    /// <summary>
    /// Tailles d'icônes nettes (0.3.1) : les icônes (tracés sur une grille de 24) sont ramenées à une taille paire de la
    /// série 10, 12, 14, 16, 20, 24, 28, 32, 40, 48 ; une taille impaire ou fractionnaire (13, 15, 18…) les rendait floues.
    /// </summary>
    internal static double Crisp(double size)
    {
        double[] steps = [10, 12, 14, 16, 20, 24, 28, 32, 40, 48];
        if (size < 10 || size >= 48) return Math.Round(size); // petites icônes de tuile : seulement arrondies
        foreach (var s in steps) if (size <= s) return s;
        return 48;
    }

    public static FontIcon Icon(string glyph, double size = 16, Brush? color = null)
    {
        var i = new FontIcon { Glyph = glyph, FontSize = Crisp(size), FontFamily = Theme.Icons };
        if (color != null) i.Foreground = color;
        return i;
    }

    /// <summary>Applique des couleurs à un bouton, y compris au survol et à l'appui (style « léger » de WinUI).</summary>
    public static T Paint<T>(T b, Brush bg, Brush hover, Brush fg, Brush? border = null, Brush? pressed = null) where T : Control
    {
        var p = pressed ?? hover;
        var r = b.Resources;
        // Retirer avant de poser (0.3.1) : remplacer une entrée déjà présente peut lever 0x800F0902 dans WinUI.
        void Set(string key, Brush value) { if (r.ContainsKey(key)) r.Remove(key); r[key] = value; }
        foreach (var prefix in new[] { "Button", "ToggleButton", "DropDownButton", "SplitButton" })
        {
            Set(prefix + "Background", bg); Set(prefix + "BackgroundPointerOver", hover); Set(prefix + "BackgroundPressed", p);
            Set(prefix + "Foreground", fg); Set(prefix + "ForegroundPointerOver", fg); Set(prefix + "ForegroundPressed", fg);
            Set(prefix + "BorderBrush", border ?? bg); Set(prefix + "BorderBrushPointerOver", border ?? hover); Set(prefix + "BorderBrushPressed", border ?? p);
            // Désactivé (0.1.8) : même fond que l'état normal (sinon WinUI dessine un carré gris, ex. flèches ← → en thème clair).
            Set(prefix + "BackgroundDisabled", bg); Set(prefix + "BorderBrushDisabled", border ?? bg); Set(prefix + "ForegroundDisabled", Theme.Disabled);
        }
        b.Background = bg; b.Foreground = fg; b.BorderBrush = border ?? bg;
        return b;
    }

    /// <summary>
    /// Couleurs des boutons principaux : couleur d'accent d'asukey (#0570EB par défaut, ou celle choisie dans Apparence)
    /// appliquée uniformément à toute l'application.
    /// </summary>
    public static void AccentResources(FrameworkElement fe, bool blue = true)
    {
        if (Theme.HighContrast) return;
        var a = blue ? Theme.AccentBase : Theme.PillFill.Color;
        var ink = blue ? new SolidColorBrush(Microsoft.UI.Colors.White) : Theme.PillInk;
        var fill = new SolidColorBrush(a);
        var hover = new SolidColorBrush(Theme.Mix(a, blue ? Microsoft.UI.Colors.White : ink.Color, blue ? 0.10 : 0.18));
        var press = new SolidColorBrush(Theme.Mix(a, blue ? Microsoft.UI.Colors.Black : ink.Color, blue ? 0.12 : 0.28));
        var inkPressed = new SolidColorBrush(Windows.UI.Color.FromArgb(0xD9, ink.Color.R, ink.Color.G, ink.Color.B));
        var r = fe.Resources;
        // Entrée déjà présente (couleur changée dans Apparence) : retirée puis remise, jamais remplacée sur place.
        void Set(string key, Brush value) { if (r.ContainsKey(key)) r.Remove(key); r[key] = value; }
        Set("AccentButtonBackground", fill); Set("AccentButtonBackgroundPointerOver", hover); Set("AccentButtonBackgroundPressed", press);
        Set("AccentButtonBorderBrush", fill); Set("AccentButtonBorderBrushPointerOver", hover); Set("AccentButtonBorderBrushPressed", press);
        Set("AccentButtonForeground", ink); Set("AccentButtonForegroundPointerOver", ink); Set("AccentButtonForegroundPressed", inkPressed);
    }

    private static object Label(string label, string? glyph, double iconSize = 14)
        => glyph == null ? new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center } : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, VerticalAlignment = VerticalAlignment.Center, Children = { Icon(glyph, iconSize), new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center } } };

    /// <summary>
    /// Bouton standard Fluent 2 : hauteur 32 px, rayon 8 px, marges horizontales et verticales symétriques.
    /// </summary>
    public static Button Button(string label, Action click, bool accent = false, string? glyph = null, bool danger = false)
    {
        var b = new Button { Content = Label(label, glyph), MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        if (accent) { b.Style = Style("AccentButtonStyle"); AccentResources(b); }
        else if (danger)
            foreach (var k in new[] { "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed" }) b.Resources[k] = Theme.Bad;
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Bouton discret (sans cadre), pour les barres d'outils.</summary>
    public static Button Subtle(string label, Action click, string? glyph = null)
    {
        var b = new Button { Content = Label(label, glyph), MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), FontSize = Theme.Body };
        Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink2);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Bouton texte dans la couleur des liens, sans fond : action secondaire d'une barre.</summary>
    public static Button LinkButton(string label, Action click)
    {
        var b = new Button { Content = new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center }, MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        Paint(b, Theme.Transparent, Theme.Hover, Theme.AccentText);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Bouton tonal bordé, texte accentué : « Changer », « Reprendre » en bout de ligne.</summary>
    public static Button Tonal(string label, Action click)
    {
        var b = new Button { Content = new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center }, MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(1), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        Paint(b, Theme.Tonal, Theme.TonalHover, Theme.AccentText, Theme.HighContrast ? Theme.Ink : Theme.LayerStroke);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Bouton icône seul (32 × 32, rayon 6 px), avec nom accessible et infobulle.</summary>
    public static Button IconButton(string glyph, string name, Action click, Brush? color = null)
    {
        var b = new Button { Content = Icon(glyph, 15), Width = 32, Height = 32, Padding = new Thickness(0), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0) };
        Paint(b, Theme.Transparent, Theme.Hover, color ?? Theme.Muted);
        AutomationProperties.SetName(b, name);
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    public static StackPanel V(double spacing, params UIElement[] children)
    {
        var s = new StackPanel { Spacing = spacing };
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    public static StackPanel H(double spacing, params UIElement[] children)
    {
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children) { if (c is FrameworkElement fe && fe.VerticalAlignment == VerticalAlignment.Stretch) fe.VerticalAlignment = VerticalAlignment.Center; s.Children.Add(c); }
        return s;
    }

    /// <summary>Carte Fluent : blanc translucide sur la couche Mica, contour fin.</summary>
    /// <summary>
    /// Contenu défilant d'une boîte de dialogue (0.4.2) : la barre fine d'asukey (SlimScroll) au lieu de l'indicateur
    /// de Windows, qui traçait une longue ligne grise par-dessus les champs, et une marge à droite pour qu'elle ne
    /// recouvre jamais le contenu.
    /// </summary>
    public static Grid DialogScroll(UIElement content, double maxHeight = 560, double minWidth = 0)
    {
        var sv = new ScrollViewer { Content = new Border { Padding = new Thickness(0, 0, 16, 0), Child = content }, MaxHeight = maxHeight };
        if (minWidth > 0) sv.MinWidth = minWidth;
        var host = SlimScroll.Wrap(sv);
        SlimScroll.EndAbovePartialLine(sv);
        // La zone qui défile s'arrête au-dessus du pied « Fermer » : trop haute, la dernière ligne passait dessous.
        // Le plafond suit la fenêtre ; le recalage sur une ligne entière peut ensuite seulement le baisser.
        var budget = double.NaN;
        void Fit()
        {
            if (host.XamlRoot is not { } root) return;
            var room = Math.Clamp(root.Size.Height - 220, 160, maxHeight);
            if (!double.IsNaN(budget) && Math.Abs(budget - room) < 0.5) return;
            budget = room;
            sv.MaxHeight = room;
            host.MaxHeight = room;
        }
        host.Loaded += (_, _) => Fit();
        host.SizeChanged += (_, _) => Fit();
        return host;
    }

    public static Border Card(UIElement child, double padding = 16) => new()
    {
        Child = child, Padding = new Thickness(padding), CornerRadius = Theme.RadiusCard,
        Background = Theme.CardBg, BorderBrush = Theme.Glass ? Theme.LayerStroke : Theme.Line2, BorderThickness = new Thickness(1),
    };

    /// <summary>Trait fin entre deux lignes ou deux sections (1.0.0).</summary>
    public static Border Rule() => new() { Height = 1, Background = Theme.Hairline };

    /// <summary>Numéro d'étape dans un cercle gris clair (1.0.0).</summary>
    public static Border StepNumber(int n) => new()
    {
        Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = Theme.Tonal, VerticalAlignment = VerticalAlignment.Top,
        Child = new TextBlock { Text = n.ToString(Culture), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>Étape numérotée d'une marche à suivre : le numéro, puis le contenu.</summary>
    public static Grid Step(int n, UIElement content)
    {
        var g = new Grid { ColumnSpacing = 14 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(StepNumber(n));
        var body = new Border { Child = content, Padding = new Thickness(0, 2, 0, 0) };
        Grid.SetColumn(body, 1); g.Children.Add(body);
        return g;
    }

    /// <summary>
    /// Ligne de réglage (1.0.0 : sans carte, un trait fin dessous) : icône facultative, titre, description en texte
    /// secondaire, contrôle à droite.
    /// </summary>
    public static Grid SettingRow(string title, string? description, FrameworkElement control, string? glyph = null)
    {
        var g = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 13, 0, 13), MinHeight = 60, BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 0, 0, 1) };
        var first = glyph != null ? 1 : 0; // colonne du texte
        if (glyph != null)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = Icon(glyph, 20, Theme.Ink2); icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
        }
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = V(1, Text(title, Theme.Body));
        if (!string.IsNullOrEmpty(description)) left.Children.Add(Text(description, Theme.Caption, muted: true));
        left.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(left, first); g.Children.Add(left);
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is not TextBlock) AutomationProperties.SetName(control, title);
        // Le gabarit de l'interrupteur garde 12 px vides après lui, pour un texte qu'asukey n'affiche pas : sans ce retrait,
        // il s'arrête avant le bord où finissent les boutons et les traits.
        if (control is ToggleSwitch) control.Margin = new Thickness(0, 0, -12, 0);
        Grid.SetColumn(control, first + 1); g.Children.Add(control);
        // Ligne étroite (0.4.1) : le contrôle passe sous le texte au lieu de l'écraser (sauf les interrupteurs, petits).
        // Contrôle large (nuancier) : dès qu'il laisse moins de 200 px au texte.
        if (control is not ToggleSwitch)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var alignment = control.HorizontalAlignment;
            var margin = control.Margin;
            var stacked = false;
            g.SizeChanged += (_, e) =>
            {
                var narrow = e.NewSize.Width < Math.Max(430, control.DesiredSize.Width + 200);
                if (narrow == stacked) return;
                stacked = narrow;
                Grid.SetRow(control, narrow ? 1 : 0); Grid.SetColumn(control, narrow ? first : first + 1);
                control.HorizontalAlignment = narrow ? HorizontalAlignment.Left : alignment;
                control.Margin = narrow ? new Thickness(0, 10, 0, 0) : margin;
            };
        }
        return g;
    }

    /// <summary>Groupe de lignes de réglages : un trait au-dessus de la première, un sous chacune (1.0.0).</summary>
    public static StackPanel Group(params Grid[] rows)
    {
        var s = new StackPanel { Children = { Rule() } };
        foreach (var r in rows) s.Children.Add(r);
        return s;
    }

    public static ToggleSwitch Toggle(bool value, Action<bool> changed)
    {
        var t = new ToggleSwitch { IsOn = value, OnContent = "", OffContent = "", MinWidth = 0 };
        if (!Theme.HighContrast)
            foreach (var state in new[] { "", "PointerOver", "Pressed" }) // couleurs des pilules (1.0.0)
            {
                t.Resources["ToggleSwitchFillOn" + state] = Theme.PillFill; t.Resources["ToggleSwitchStrokeOn" + state] = Theme.PillFill;
                t.Resources["ToggleSwitchKnobFillOn" + state] = Theme.PillInk;
            }
        t.Toggled += (_, _) => changed(t.IsOn);
        return t;
    }

    /// <summary>
    /// Choix entre deux à quatre valeurs : contrôle segmenté Fluent 2 (8 px, pastille active 6 px), marges symétriques.
    /// </summary>
    public static Border Segments<TValue>(IEnumerable<(TValue Value, string Label)> options, TValue current, Action<TValue> changed)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, XYFocusKeyboardNavigation = Microsoft.UI.Xaml.Input.XYFocusKeyboardNavigationMode.Enabled };
        var buttons = new List<(Button Button, TValue Value, string Label)>();
        void Paint(TValue on)
        {
            foreach (var (b, value, label) in buttons)
            {
                var chosen = EqualityComparer<TValue>.Default.Equals(value, on);
                b.FontWeight = chosen ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
                Ui.Paint(b, Theme.Transparent, chosen ? Theme.Transparent : Theme.Hover, chosen ? Theme.Ink : Theme.Muted);
                AutomationProperties.SetName(b, chosen ? T("{0} (choisi)", label) : label);
            }
        }
        var thumb = new Border { Background = Theme.CardBg, BorderBrush = Theme.HighContrast ? Theme.Ink : Theme.LayerStroke, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusSmall, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
        var key = string.Join('|', options.Select(o => o.Label));
        void Place(TValue? from)
        {
            Button? Of(TValue? v) => buttons.FirstOrDefault(o => EqualityComparer<TValue?>.Default.Equals(o.Value, v)).Button;
            if (Of(current) is not { ActualWidth: > 0 } to) return;
            thumb.Width = to.ActualWidth; thumb.Margin = new Thickness(to.ActualOffset.X, 0, 0, 0);
            if (Of(from) is { } old && old != to) Motion.Move(thumb, new System.Numerics.Vector3(old.ActualOffset.X - to.ActualOffset.X, 0, 0));
        }
        row.SizeChanged += (_, _) => Place(_slid is { } s && s.Key == key && s.From is TValue was && Environment.TickCount64 - s.At < 1500 ? was : current);
        foreach (var (value, label) in options)
        {
            var b = new Button { Content = label, Height = 28, MinHeight = 28, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0), FontSize = Theme.Caption };
            var chosen = value;
            b.Click += (_, _) =>
            {
                if (EqualityComparer<TValue>.Default.Equals(chosen, current)) return;
                var from = current;
                _slid = (key, from, Environment.TickCount64);
                current = chosen; Paint(chosen); Place(from); changed(chosen);
            };
            buttons.Add((b, value, label)); row.Children.Add(b);
        }
        Paint(current);
        return Capsule(new Grid { Children = { thumb, row } });
    }

    private static (string Key, object? From, long At)? _slid; // dernier choix fait dans une capsule

    /// <summary>Conteneur tonal bordé qui réunit de petits contrôles.</summary>
    public static Border Capsule(UIElement content) => new()
    {
        Child = content, Padding = new Thickness(3), CornerRadius = Theme.RadiusControl, Background = Theme.Tonal,
        BorderBrush = Theme.HighContrast ? Theme.Ink : Theme.LayerStroke, BorderThickness = new Thickness(1),
    };

    public static ComboBox Combo<TValue>(IEnumerable<(TValue Value, string Label)> options, TValue current, Action<TValue> changed)
    {
        var c = new ComboBox { MinWidth = 180 };
        var list = options.ToList();
        foreach (var (_, label) in list) c.Items.Add(label);
        c.SelectedIndex = Math.Max(0, list.FindIndex(o => EqualityComparer<TValue>.Default.Equals(o.Value, current)));
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) changed(list[c.SelectedIndex].Value); };
        return c;
    }

    /// <summary>
    /// Tuile d'un élément : pour un identifiant, deux lettres sur fond pastel (« me », « Ed ») ou la couleur
    /// de marque d'un service connu ; pour les autres catégories, l'icône de la catégorie sur sa couleur.
    /// </summary>
    public static Border Tile(string category, string title, double size = 34)
    {
        var t = title.Trim();
        if (category is "login" or "password" && t.Length > 0)
        {
            // Monogramme (0.2.0) : deux lettres foncées sur un fond pastel de la couleur propre au nom, plus lisible et plus
            // doux que l'initiale blanche sur couleur vive ; toujours la même couleur pour un même site.
            var name = t.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? t[4..] : t;
            var letters = new string(name.Where(char.IsLetterOrDigit).Take(2).ToArray());
            if (letters.Length == 0) letters = name[..1];
            var text = char.ToUpper(letters[0], Culture) + letters[1..];
            var hue = Theme.FromText(name.ToLowerInvariant());
            static byte Mix(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);
            var bg = Theme.HighContrast ? hue : Windows.UI.Color.FromArgb(0xFF, Mix(hue.R, 0xFF, 0.72), Mix(hue.G, 0xFF, 0.72), Mix(hue.B, 0xFF, 0.72));
            var fg = Theme.HighContrast ? Microsoft.UI.Colors.White : Windows.UI.Color.FromArgb(0xFF, Mix(hue.R, 0, 0.5), Mix(hue.G, 0, 0.5), Mix(hue.B, 0, 0.5));
            return new Border
            {
                Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = new SolidColorBrush(bg),
                Child = new TextBlock { Text = text, FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = size * (text.Length > 1 ? 0.38 : 0.44), Foreground = new SolidColorBrush(fg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        }
        var icon = Icon(CategoryGlyph(category), size * 0.5, Theme.White);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = new SolidColorBrush(Theme.CategoryColor(category)), Child = icon };
    }

    /// <summary>Couleur d'un élément sans logo : la sienne pour un site, celle de sa catégorie sinon.</summary>
    public static Windows.UI.Color TileHue(string category, string title)
    {
        var name = title.Trim().ToLowerInvariant();
        if (name.StartsWith("www.", StringComparison.Ordinal)) name = name[4..];
        return category is "login" or "password" && name.Length > 0 ? Theme.FromText(name) : Theme.CategoryColor(category);
    }

    /// <summary>
    /// Tuile neutre des listes (1.0.0) : fond gris très clair ; initiales dans la couleur propre au nom (blanches en
    /// sombre), ou icône de la catégorie. Les logos des sites restent ainsi la seule couleur forte de la liste.
    /// </summary>
    public static Border QuietTile(string category, string title, double size = 36)
    {
        if (Theme.HighContrast) return Tile(category, title, size);
        var hue = TileHue(category, title);
        var ink = new SolidColorBrush(Theme.Dark ? Theme.Mix(hue, Microsoft.UI.Colors.White, 0.6) : Theme.Mix(hue, Microsoft.UI.Colors.Black, 0.35));
        var tile = new Border { Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = new SolidColorBrush(Theme.Dark ? Theme.Mix(Theme.QuietTile.Color, hue, 0.35) : Theme.Mix(Microsoft.UI.Colors.White, hue, 0.17)) };
        var name = title.Trim();
        if (name.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) name = name[4..];
        if (category is "login" or "password" && name.Length > 0)
        {
            var letters = new string(name.Where(char.IsLetterOrDigit).Take(2).ToArray());
            if (letters.Length == 0) letters = name[..1];
            tile.Child = new TextBlock
            {
                Text = char.ToUpper(letters[0], Culture) + letters[1..], FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = size * (letters.Length > 1 ? 0.38 : 0.44), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = ink,
            };
            return tile;
        }
        var icon = Icon(CategoryGlyph(category), size * 0.5, ink);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        tile.Child = icon;
        return tile;
    }

    /// <summary>
    /// Avatar en carré arrondi (même forme que les tuiles des éléments, 0.1.4) : photo du profil recadrée,
    /// ou initiales blanches sur une couleur propre au nom (lisible sur fond clair comme sombre).
    /// </summary>
    public static FrameworkElement Avatar(string name, string? photoDataUrl, double size)
    {
        if (photoDataUrl != null)
        {
            try
            {
                var bytes = Convert.FromBase64String(photoDataUrl[(photoDataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
                var bmp = new BitmapImage { DecodePixelWidth = (int)Math.Ceiling(size * 2) };
                bmp.SetSource(new MemoryStream(bytes).AsRandomAccessStream()); // le flux reste ouvert : décodage différé
                var pic = new Border { Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill } };
                if (name.Length > 0) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(pic, name);
                return pic;
            }
            catch (FormatException) { }
        }
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var initials = (parts.Length switch { 0 => "?", 1 => parts[0][..1], _ => parts[0][..1] + parts[^1][..1] }).ToUpper(Culture);
        var tile = new Border
        {
            Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = new SolidColorBrush(Theme.FromText(name.ToLowerInvariant())),
            Child = new TextBlock { Text = initials, FontSize = size * 0.4, FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile, name);
        return tile;
    }

    /// <summary>Pastille (« chip ») : tag, état, sévérité, texte centré.</summary>
    public static Border Chip(string text, Brush? fg = null, Brush? bg = null, string? glyph = null)
    {
        var label = Text(text, 12, bold: true);
        label.Foreground = fg ?? Theme.Ink2;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextAlignment = TextAlignment.Center;
        label.TextLineBounds = TextLineBounds.Tight;
        UIElement content = glyph == null ? label : H(5, Icon(glyph, 12, fg ?? Theme.Ink2), label);
        if (content is StackPanel sp) { sp.HorizontalAlignment = HorizontalAlignment.Center; sp.VerticalAlignment = VerticalAlignment.Center; }
        return new Border { Child = content, CornerRadius = Theme.Pill(24), Padding = new Thickness(10, 4, 10, 4), Background = bg ?? Theme.Surface2, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>
    /// Bandeau d'information (0.3.0 : InfoBar de WinUI, comme dans Paramètres) : kind = info, good, warn ou bad.
    /// Un bouton passé en <paramref name="action"/> se place à droite du message ; tout autre contenu (plusieurs boutons)
    /// se place dessous.
    /// </summary>
    public static InfoBar Banner(string text, string kind, UIElement? action = null)
    {
        var bar = new InfoBar
        {
            IsOpen = true, IsClosable = false, Message = text, CornerRadius = Theme.RadiusControl,
            Severity = kind switch { "bad" => InfoBarSeverity.Error, "warn" => InfoBarSeverity.Warning, "good" => InfoBarSeverity.Success, _ => InfoBarSeverity.Informational },
        };
        if (action is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase button) bar.ActionButton = button;
        else if (action != null) bar.Content = action;
        return bar;
    }

    public static string VaultCount(int n) => Plural(n, "{0} coffre", "{0} coffres");
    public static string ItemCount(int n) => Plural(n, "{0} élément", "{0} éléments");
    public static string AttachmentCount(int n) => Plural(n, "{0} pièce jointe", "{0} pièces jointes");

    public static string CategoryLabel(string c) => c switch
    {
        "login" => T("Identifiant"), "password" => T("Mot de passe"), "card" => T("Carte bancaire"), "note" => T("Note sécurisée"),
        "identity" => T("Identité"), "wifi" => T("Wi-Fi"), "bank" => T("Compte bancaire"), "apikey" => T("Clé d'API"),
        "sshkey" => T("Clé SSH"), "document" => T("Document"), "environment" => T("Environnement"), _ => c,
    };

    public static string CategoryGlyph(string c) => c switch
    {
        "login" => "", "password" => "", "card" => "", "note" => "", "identity" => "",
        "wifi" => "", "bank" => "", "apikey" => "", "sshkey" => "", "environment" => "\uE756", "document" => "", _ => "",
    };

    /* ---------- Sélecteurs de fichiers (WinUI 3 : il faut lier la fenêtre) ---------- */
    public static async Task<string?> PickOpenAsync(params string[] extensions)
    {
        var p = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        foreach (var e in extensions.Length == 0 ? new[] { "*" } : extensions) p.FileTypeFilter.Add(e);
        WinRT.Interop.InitializeWithWindow.Initialize(p, App.Window.Hwnd);
        var f = await p.PickSingleFileAsync();
        return f?.Path;
    }

    public static async Task<string?> PickSaveAsync(string suggestedName, string typeLabel, string extension)
    {
        var p = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = suggestedName };
        p.FileTypeChoices.Add(typeLabel, [extension]);
        WinRT.Interop.InitializeWithWindow.Initialize(p, App.Window.Hwnd);
        var f = await p.PickSaveFileAsync();
        return f?.Path;
    }

    public static async Task<string?> PickFolderAsync()
    {
        var p = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        p.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(p, App.Window.Hwnd);
        var f = await p.PickSingleFolderAsync();
        return f?.Path;
    }

    public static string Date(long unixMs) => unixMs <= 0 ? "—" : DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("d MMM yyyy, HH:mm", Culture);
}
