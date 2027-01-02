using Asukey.App.Services;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Ssh;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

public enum EditorResult { Cancelled, Saved, Back }

/// <summary>
/// Création et modification d'un élément, dans une fenêtre modale :
/// ← titre ✕ ; icône et titre ; champs, sites web, « + ajouter plus », remarques et tags les uns sous les autres, séparés
/// par des traits fins (sans cartes ni fonds gris depuis 1.0.0) ; pied avec le coffre ▾ et « Enregistrer ».
/// </summary>
internal static class ItemEditor
{
    public static async Task<bool> EditAsync(AppHost host, VaultItem it, bool isNew) => await ShowAsync(host, it, isNew, false) == EditorResult.Saved;

    public static async Task<EditorResult> ShowAsync(AppHost host, VaultItem it, bool isNew, bool canGoBack)
    {
        while (true)
        {
            var (result, switchTo) = await ShowOnceAsync(host, it, isNew, canGoBack);
            if (switchTo == null) return result;
            // Changement de catégorie (menu ▾ de l'icône) : on garde le titre, les sites, les remarques et les tags.
            var keep = FieldDefs.For(switchTo).Select(d => d.Key).Append("url").ToHashSet();
            foreach (var k in it.Fields.Keys.Where(k => !keep.Contains(k)).ToList()) it.Fields.Remove(k);
            it.Category = switchTo;
        }
    }

    /* ---------------- Saisie sans cadre ---------------- */
    /// <summary>Texte saisi, avec des retours à la ligne « \n » : la zone de saisie de Windows rend des « \r ».</summary>
    private static string Typed(TextBox box) => box.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    private static T Bare<T>(T c) where T : Control
    {
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled",
                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "TextControlBorderBrushDisabled" })
            c.Resources[key] = Theme.Transparent;
        c.Resources["TextControlThemePadding"] = new Thickness(0);
        c.Background = Theme.Transparent; c.BorderThickness = new Thickness(0); c.Padding = new Thickness(0, 1, 0, 1); c.MinHeight = 0; c.FontSize = Theme.Body;
        return c;
    }

    private static TextBlock Label(string text) => new() { Text = text.Length > 0 ? char.ToUpper(text[0], Culture) + text[1..] : text, FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(0, 0, 0, 1) };

    /// <summary>Champ : trait fin, libellé au-dessus, saisie dessous, actions à droite. Le libellé passe en bleu pendant la saisie.</summary>
    private static Grid FieldRow(FrameworkElement label, FrameworkElement input, params FrameworkElement[] right)
    {
        var g = new Grid { Padding = new Thickness(0, 9, 0, 9), ColumnSpacing = 6, MinHeight = 58, BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 1, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Ui.V(0, label, input));
        if (right.Length > 0) { var r = Ui.H(4, right); r.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(r, 1); g.Children.Add(r); }
        if (label is TextBlock t)
        {
            input.GotFocus += (_, _) => t.Foreground = Theme.AccentText;
            input.LostFocus += (_, _) => t.Foreground = Theme.Muted;
        }
        return g;
    }

    /// <summary>« Exemple, lea@exemple.fr » : à qui appartient le QR code lu, pour vérifier d'un coup d'œil.</summary>
    private static string OtpOwner(string uri)
    {
        var c = Totp.Parse(uri);
        return string.Join(", ", new[] { c.Issuer, c.Account }.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Bloc précédé d'un trait fin.</summary>
    private static Border Block(UIElement child) => new() { Child = child, BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 1, 0, 0) };

    /// <summary>
    /// « Comportement du remplissage automatique » d'une adresse (0.1.4) : tout le site (par défaut), cet hôte
    /// seulement, ou jamais ; avec une phrase qui dit où l'élément sera proposé.
    /// </summary>
    private static Flyout AutofillFlyout(TextBox box, Func<string?> get, Action<string?> set)
    {
        var panel = new StackPanel { Width = 320, Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = T("COMPORTEMENT DU REMPLISSAGE AUTOMATIQUE"), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 30, Foreground = Theme.Muted, Margin = new Thickness(0, 0, 0, 6) });
        var info = new TextBlock { FontSize = Theme.Body, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Ink };
        var group = "autofill-" + Enc.Id();
        var radios = new List<(RadioButton Radio, string? Mode)>();
        var updating = false;
        void Explain()
        {
            var mode = get();
            var host = Asukey.Core.Bridge.AutofillRules.Normalize(Watchtower.HostOf(box.Text.Trim()));
            if (host.Length == 0) host = box.Text.Trim().Length > 0 ? box.Text.Trim() : T("ce site");
            var (before, strong, after) = mode switch
            {
                "never" => (T("Cet élément ne sera jamais proposé sur "), host, "."),
                "host" => (T("Cet élément se remplira uniquement sur "), host, "."),
                _ => (T("Cet élément se remplira sur "), Asukey.Core.Bridge.AutofillRules.SiteOf(host), T(" et quelques sites web connexes.")),
            };
            info.Inlines.Clear();
            info.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = before });
            info.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = strong, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            info.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = after });
        }
        void Option(string label, string? mode, bool isDefault)
        {
            var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center };
            UIElement content = text;
            if (isDefault)
            {
                var g = new Grid { ColumnSpacing = 8 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(text);
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Background = Theme.Muted, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0),
                    Child = new TextBlock { Text = T("Par défaut"), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.White },
                };
                Grid.SetColumn(badge, 1); g.Children.Add(badge);
                content = g;
            }
            var rb = new RadioButton { Content = content, GroupName = group, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 4, 0, 4) };
            rb.Checked += (_, _) => { if (updating) return; set(mode); Explain(); };
            radios.Add((rb, mode));
            panel.Children.Add(rb);
        }
        Option(T("Remplir n'importe où sur ce site web"), null, true);
        Option(T("Remplir uniquement sur cet hôte précis"), "host", false);
        Option(T("Ne jamais remplir sur ce site web"), "never", false);
        panel.Children.Add(new Border { Background = Theme.Soft(Theme.Accent, 0x18), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 8, 0, 0), Child = info });
        var flyout = new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        flyout.Opening += (_, _) =>
        {
            var cur = get();
            updating = true;
            foreach (var (r, m) in radios) r.IsChecked = m == cur;
            updating = false;
            Explain();
        };
        return flyout;
    }

    private static Button AddLink(string text, Action click, bool chevron = false)
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.Children.Add(Ui.H(6, Ui.Icon("", 11, Theme.AccentText), new TextBlock { Text = text, FontSize = Theme.Body, Foreground = Theme.AccentText }));
        if (chevron) { var c = Ui.Icon("", 11, Theme.Ink2); Grid.SetColumn(c, 1); content.Children.Add(c); }
        var b = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 46, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(-12, 0, -12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.AccentText);
        b.Click += (_, _) => click();
        return b;
    }

    private static Button MinusButton(string name, Action click) => Ui.IconButton("\uE711", name, click);

    /// <summary>Alias e-mail (0.4.1) : le champ attend pendant la création chez le service ; l'erreur s'affiche en bas.</summary>
    private static async Task FillAliasAsync(AppHost host, TextBox box, string site)
    {
        var before = box.PlaceholderText;
        box.IsEnabled = false; box.PlaceholderText = T("Création de l'alias…");
        try { box.Text = await host.CreateEmailAliasAsync(site); }
        catch (AliasException e) { host.NotifyError(e.Message); }
        finally { box.IsEnabled = true; box.PlaceholderText = before; }
    }

    private static async Task<(EditorResult Result, string? SwitchTo)> ShowOnceAsync(AppHost host, VaultItem it, bool isNew, bool canGoBack)
    {
        var s = host.Session!;
        var result = EditorResult.Cancelled;
        string? switchTo = null;
        var dialog = new ContentDialog();
        dialog.Resources["ContentDialogMaxWidth"] = Theme.DialogMedium;
        dialog.Resources["ContentDialogPadding"] = new Thickness(0);
        var inputs = new Dictionary<string, Func<string>>();
        var textBoxes = new Dictionary<string, TextBox>();
        var body = new StackPanel { Padding = new Thickness(32, 6, 32, 24), Width = 600 };

        /* ---------- En-tête : ← Nouvel élément ✕ ---------- */
        var head = new Grid { Height = 56, Padding = new Thickness(12, 0, 12, 0) };
        if (canGoBack)
        {
            var back = Ui.IconButton("", T("Retour"), () => { result = EditorResult.Back; dialog.Hide(); }, Theme.Ink2);
            back.HorizontalAlignment = HorizontalAlignment.Left; back.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(back);
        }
        head.Children.Add(new TextBlock { Text = isNew ? T("Nouvel élément") : T("Modifier l'élément"), FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontFamily = Theme.Display, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var close = Ui.IconButton("", T("Fermer"), () => dialog.Hide(), Theme.Ink2);
        close.HorizontalAlignment = HorizontalAlignment.Right; close.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(close);

        /* ---------- Icône (▾ = changer de catégorie) et titre ---------- */
        var title = new AutoSuggestBox
        {
            Text = it.Title, PlaceholderText = T("Entrer un titre"), FontSize = 20, VerticalAlignment = VerticalAlignment.Center,
        };
        title.Resources["TextControlThemePadding"] = new Thickness(12, 9, 8, 9);
        AutomationProperties.SetName(title, T("Titre"));
        if (it.Category is Categories.Login or Categories.Password)
        {
            title.TextChanged += (sender, e) =>
            {
                if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
                title.ItemsSource = ServiceCatalog.Search(title.Text).Select(c => c.Name).ToList();
            };
            title.SuggestionChosen += (sender, e) =>
            {
                if (ServiceCatalog.All.FirstOrDefault(c => c.Name == (e.SelectedItem as string)) is not { } entry) return;
                title.Text = entry.Name;
                if (textBoxes.TryGetValue("url", out var urlBox) && urlBox.Text.Trim().Length == 0) urlBox.Text = entry.Url;
            };
        }
        var iconGrid = new Grid { Width = 64, Height = 64 };
        var tile = Ui.QuietTile(it.Category, it.Title, 60);
        iconGrid.Children.Add(tile);
        var catButton = new Button
        {
            Content = Ui.Icon("", 9, Theme.Ink2), Width = 20, Height = 20, Padding = new Thickness(0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        };
        Ui.Paint(catButton, Theme.Surface, Theme.Surface2, Theme.Ink2, Theme.Line2);
        AutomationProperties.SetName(catButton, T("Changer de catégorie"));
        ToolTipService.SetToolTip(catButton, T("Changer de catégorie"));
        if (isNew)
        {
            var cats = new MenuFlyout();
            foreach (var c in Categories.All.Where(c => c != it.Category))
            {
                var mi = new MenuFlyoutItem { Text = Ui.CategoryLabel(c), Icon = Ui.Icon(Ui.CategoryGlyph(c), 16) };
                var cat = c;
                mi.Click += (_, _) => { switchTo = cat; dialog.Hide(); }; // le titre, les sites, les remarques et les tags sont repris après la fermeture
                cats.Items.Add(mi);
            }
            catButton.Flyout = cats;
        }
        else catButton.Visibility = Visibility.Collapsed;
        iconGrid.Children.Add(catButton);
        if (it.Category is Categories.Login or Categories.Password)
            title.TextChanged += (_, _) => iconGrid.Children[0] = Ui.QuietTile(it.Category, title.Text, 60);
        var heroRow = new Grid { ColumnSpacing = 16, Margin = new Thickness(0, 4, 0, 22) };
        heroRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heroRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heroRow.Children.Add(iconGrid);
        Grid.SetColumn(title, 1); heroRow.Children.Add(title);
        body.Children.Add(heroRow);

        /* ---------- Champs ---------- */
        var fields = new StackPanel();
        var optional = it.Category == Categories.Login ? new HashSet<string> { "signin", "email", "totp" } : [];
        var defs = FieldDefs.For(it.Category).Where(d => d.Kind != FieldKind.Url).ToList();
        void AddField(FieldDef d)
        {
            var value = it.Field(d.Key);
            switch (d.Kind)
            {
                case FieldKind.Generated:
                    {
                        var pw = Bare(new PasswordBox { Password = value, PasswordRevealMode = PasswordRevealMode.Peek, PlaceholderText = "••••••••••" });
                        AutomationProperties.SetName(pw, d.Label);
                        var strength = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
                        void Rate() { var st = Strength.Evaluate(pw.Password); strength.Text = pw.Password.Length == 0 ? "" : T(st.Label); ToolTipService.SetToolTip(strength, $"{st.Bits} bits"); }
                        pw.PasswordChanged += (_, _) => Rate(); Rate();
                        // Au clic : mot de passe en clair et proposition « Créer un nouveau mot de passe » (0.1.4).
                        PasswordGenerator.Attach(pw, host);
                        var gen = Ui.IconButton("\uE8D7", T("Créer un nouveau mot de passe"), () => PasswordGenerator.Open(pw, host));
                        fields.Children.Add(FieldRow(Label(d.Label), pw, strength, gen));
                        inputs[d.Key] = () => pw.Password;
                        break;
                    }
                case FieldKind.Secret when d.Key != "privateKey":
                    {
                        var pw = Bare(new PasswordBox { Password = value, PasswordRevealMode = PasswordRevealMode.Peek });
                        AutomationProperties.SetName(pw, d.Label);
                        fields.Children.Add(FieldRow(Label(d.Label), pw));
                        inputs[d.Key] = () => pw.Password;
                        break;
                    }
                case FieldKind.SignIn:
                    {
                        // Service de connexion (0.2.0) : liste des plus courants, ou saisie libre.
                        var cb = new ComboBox { IsEditable = true, Text = value, PlaceholderText = T("Google, Apple, Microsoft…"), MinWidth = 220, BorderThickness = new Thickness(0), Background = Theme.Transparent };
                        foreach (var name in FieldDefs.SignInProviders) cb.Items.Add(name);
                        if (Array.IndexOf(FieldDefs.SignInProviders, value) is var idx and >= 0) cb.SelectedIndex = idx;
                        AutomationProperties.SetName(cb, d.Label);
                        fields.Children.Add(FieldRow(Label(d.Label), cb));
                        inputs[d.Key] = () => (cb.SelectedItem as string ?? cb.Text ?? "").Trim();
                        break;
                    }
                case FieldKind.Totp:
                    {
                        // Masquée comme un mot de passe : cette clé suffit à fabriquer tous les codes à venir.
                        var tb = Bare(new PasswordBox { Password = value, PasswordRevealMode = PasswordRevealMode.Hidden, PlaceholderText = T("Clé secrète ou lien otpauth://") });
                        AutomationProperties.SetName(tb, d.Label);
                        var see = Ui.IconButton("\uE7B3", T("Afficher ou masquer la clé"),
                            () => tb.PasswordRevealMode = tb.PasswordRevealMode == PasswordRevealMode.Hidden ? PasswordRevealMode.Visible : PasswordRevealMode.Hidden);
                        var info = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, FontFamily = Theme.Mono };
                        void Show()
                        {
                            if (tb.Password.Trim().Length == 0) { info.Text = ""; return; }
                            try { info.Text = Totp.Generate(tb.Password.Trim()).Code; }
                            catch (FormatException) { info.Text = T("Clé non reconnue"); }
                        }
                        tb.PasswordChanged += (_, _) => Show(); Show();
                        // Le code change toutes les 30 secondes : celui affiché reste bon à recopier sur le site (1.0.1).
                        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                        tick.Tick += (_, _) => Show();
                        tb.Loaded += (_, _) => tick.Start();
                        tb.Unloaded += (_, _) => tick.Stop();
                        // Lire le QR code du site (1.0.1), au lieu de chercher la clé écrite en toutes lettres. Le résultat se dit
                        // sous le champ : une autre fenêtre attendrait la fermeture de l'éditeur.
                        var said = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
                        AutomationProperties.SetLiveSetting(said, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
                        string? copied = null;
                        Button scan = null!, use = null!;
                        use = Ui.LinkButton(T("Utiliser ce QR code"), () =>
                        {
                            if (copied is not { } uri) return;
                            tb.Password = uri; copied = null; use.Visibility = Visibility.Collapsed;
                            said.Text = OtpOwner(uri) is { Length: > 0 } who ? T("QR code lu : {0}. Enregistre pour le garder.", who) : T("QR code lu. Enregistre pour le garder.");
                            said.Foreground = Theme.Good;
                            scan.Focus(FocusState.Programmatic);
                        });
                        use.Visibility = Visibility.Collapsed; use.HorizontalAlignment = HorizontalAlignment.Left; use.Margin = new Thickness(-8, 2, 0, 0);
                        scan = Ui.IconButton("\uE021", T("Lire le QR code affiché à l'écran"), () => host.Run(ScanAsync()), Theme.AccentText);
                        async Task ScanAsync()
                        {
                            scan.IsEnabled = false;
                            try
                            {
                                use.Visibility = Visibility.Collapsed; copied = null;
                                var (result, uri, fromCopy) = await OtpScan.FindAsync(host, App.Window);
                                // Une image copiée peut dater et venir d'un autre compte : rien n'est rempli sans un clic de plus.
                                if (fromCopy && uri != null) { copied = uri; use.Visibility = Visibility.Visible; }
                                else if (uri != null) tb.Password = uri;
                                said.Text = result switch
                                {
                                    OtpQrResult.Found when fromCopy => OtpOwner(uri!) is { Length: > 0 } other ? T("Rien à l'écran. L'image copiée contient un QR code 2FA : {0}.", other) : T("Rien à l'écran. L'image copiée contient un QR code 2FA, sans nom de compte."),
                                    OtpQrResult.Several when fromCopy => T("L'image copiée contient plusieurs QR codes 2FA. Copie seulement celui de ce compte, puis réessaie."),
                                    OtpQrResult.Found => OtpOwner(uri!) is { Length: > 0 } who ? T("QR code lu : {0}. Enregistre pour le garder.", who) : T("QR code lu. Enregistre pour le garder."),
                                    OtpQrResult.Several => T("Plusieurs QR codes 2FA sont à l'écran. Garde seulement celui de ce compte, puis réessaie."),
                                    OtpQrResult.Export => T("Ce QR code est un export de Google Authenticator. Affiche plutôt celui du site, dans ses réglages de sécurité."),
                                    _ => T("Aucun QR code 2FA trouvé. Affiche celui du site en entier à l'écran, puis réessaie."),
                                };
                                said.Foreground = result == OtpQrResult.Found && !fromCopy ? Theme.Good : Theme.Warn;
                                said.Visibility = Visibility.Visible;
                                Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(said)?.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
                            }
                            finally { scan.IsEnabled = true; }
                        }
                        fields.Children.Add(FieldRow(Label(d.Label), Ui.V(0, tb, said, use), info, scan, see));
                        inputs[d.Key] = () => tb.Password.Trim();
                        break;
                    }
                default:
                    {
                        var multi = d.Kind == FieldKind.Multiline || d.Key is "privateKey" or "publicKey";
                        var tb = Bare(new TextBox { AcceptsReturn = multi, TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap, Text = value });
                        AutomationProperties.SetName(tb, d.Label);
                        if (multi) tb.MinHeight = 44;
                        if (d.Key is "privateKey" or "publicKey") { tb.FontFamily = Theme.Mono; tb.FontSize = Theme.Caption; tb.IsReadOnly = it.Category == Categories.SshKey && d.Key != "privateKey"; }
                        if (d.Kind == FieldKind.Email) tb.InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.EmailSmtpAddress) } };
                        textBoxes[d.Key] = tb;
                        inputs[d.Key] = () => d.Key == "privateKey" ? Typed(tb) : Typed(tb).Trim();
                        var right = new List<FrameworkElement>();
                        if (d.Key == "username")
                        {
                            var gen = Ui.IconButton("", T("Générer un nom d'utilisateur"), () => { });
                            var menu = new MenuFlyout();
                            void Opt(string label, Func<string> make) { var mi = new MenuFlyoutItem { Text = label }; mi.Click += (_, _) => { try { tb.Text = make(); } catch (FormatException ex) { host.NotifyError(ex.Message); } }; menu.Items.Add(mi); } // pas de fenêtre par-dessus l'éditeur : elle attendrait sa fermeture
                            Opt(T("Deux mots et un nombre (tortue-agile42)"), () => UsernameGenerator.Generate(UsernameGenerator.Words));
                            Opt(T("Caractères aléatoires"), () => UsernameGenerator.Generate(UsernameGenerator.RandomChars));
                            Opt(T("Alias de mon e-mail (moi+site@…)"), () => UsernameGenerator.Generate(UsernameGenerator.EmailAlias,
                                email: host.Settings.AliasEmail.Length > 0 ? host.Settings.AliasEmail : throw new FormatException(T("Indique ton adresse de base dans Réglages › Générateur.")),
                                site: textBoxes.TryGetValue("url", out var ub) && ub.Text.Trim().Length > 0 ? ub.Text : title.Text));
                            if (host.Settings.AliasService.Length > 0)
                            {
                                // Alias e-mail du service (0.4.1) : créé tout de suite chez le service, pour ce site.
                                menu.Items.Add(new MenuFlyoutSeparator());
                                var aliasItem = new MenuFlyoutItem { Text = T("Nouvel alias {0}", EmailAliases.Label(host.Settings.AliasService)), Icon = Ui.Icon("\uE715") };
                                aliasItem.Click += (_, _) => host.Run(FillAliasAsync(host, tb, AliasSite()));
                                menu.Items.Add(aliasItem);
                            }
                            gen.Flyout = menu;
                            right.Add(gen);
                            // Nouvel identifiant : l'adresse e-mail la plus utilisée est proposée.
                            if (isNew && value.Length == 0 && s.Items.Where(i => i.IsActive && i.Category == Categories.Login).Select(i => i.Field("username")).Where(u => u.Contains('@', StringComparison.Ordinal))
                                    .GroupBy(u => u, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key is { } mail)
                            { tb.Text = mail; tb.SelectAll(); }
                        }
                        if (d.Kind == FieldKind.Email && host.Settings.AliasService.Length > 0)
                            right.Add(Ui.IconButton("\uE715", T("Créer un alias {0} pour ce site", EmailAliases.Label(host.Settings.AliasService)), () => host.Run(FillAliasAsync(host, tb, AliasSite()))));
                        fields.Children.Add(FieldRow(Label(d.Label), tb, right.ToArray()));
                        if (d.Key == "privateKey" && it.Category == Categories.SshKey)
                        {
                            var genKey = AddLink(T("Générer une clé Ed25519"), () => tb.Text = SshKey.Generate("ed25519", title.Text.Trim()).ToOpenSsh());
                            fields.Children.Add(genKey);
                        }
                        break;
                    }
            }
        }
        string AliasSite() => textBoxes.TryGetValue("url", out var ab) && ab.Text.Trim().Length > 0 ? ab.Text.Trim() : title.Text.Trim();
        foreach (var d in defs.Where(d => !optional.Contains(d.Key) || it.Field(d.Key).Length > 0)) AddField(d);
        body.Children.Add(fields);
        /* ---------- Sites web ---------- */
        var hasUrl = FieldDefs.For(it.Category).Any(d => d.Key == "url");
        var siteRows = new StackPanel();
        var sites = new List<(CustomField? Field, TextBox Box)>();
        var siteModes = new Dictionary<TextBox, string?>(); // comportement du remplissage par adresse (0.1.4)
        void AddSite(string value, CustomField? field)
        {
            var box = Bare(new TextBox { Text = value, PlaceholderText = "https://example.com" });
            AutomationProperties.SetName(box, T("site web"));
            if (field == null)
            {
                textBoxes["url"] = box;
                // Adresse saisie, titre encore vide : titre proposé d'après le site (0.1.9).
                box.LostFocus += (_, _) =>
                {
                    if (title.Text.Trim().Length == 0 && box.Text.Trim().Length > 0 && ServiceCatalog.TitleFor(box.Text.Trim()) is { Length: > 0 } t) title.Text = t;
                };
            }
            var entry = (field, box);
            Grid row = null!;
            var minus = MinusButton(T("Retirer ce site web"), () => { if (sites.Count > 1 || field != null) { siteRows.Children.Remove(row); sites.Remove(entry); } else box.Text = ""; });
            siteModes[box] = field == null ? it.UrlMatch : field.Match;
            var autofill = Ui.IconButton("\uE9E9", T("Comportement du remplissage automatique"), () => { }, Theme.Ink2);
            autofill.Flyout = AutofillFlyout(box, () => siteModes[box], m => { siteModes[box] = m; Ui.Paint(autofill, Theme.Transparent, Theme.Hover, m == null ? Theme.Ink2 : Theme.Accent); });
            if (siteModes[box] != null) Ui.Paint(autofill, Theme.Transparent, Theme.Hover, Theme.Accent);
            row = FieldRow(Label(field?.Label is { Length: > 0 } l ? l : T("site web")), box, autofill, minus);
            sites.Add(entry);
            siteRows.Children.Add(row);
        }
        if (hasUrl)
        {
            AddSite(it.Field("url"), null);
            foreach (var c in it.Custom.Where(c => c.Type == "url")) AddSite(c.Value, c);
            body.Children.Add(siteRows);
            body.Children.Add(Block(AddLink(T("Ajouter un autre site web"), () => AddSite("", new CustomField { Id = Enc.Id(), Type = "url" }))));
        }

        /* ---------- Champs personnalisés et « + ajouter plus » ---------- */
        var customPanel = new StackPanel();
        var customRows = new List<(CustomField Field, TextBox Label, Control Value)>();
        void AddCustom(CustomField f)
        {
            var label = Bare(new TextBox { PlaceholderText = f.Type == "question" ? T("Question (ex. nom de ton premier animal)") : it.Category == Categories.Environment ? T("NOM_DE_VARIABLE") : T("libellé"), Text = f.Label, FontSize = Theme.Caption });
            label.Foreground = Theme.Muted;
            Control val = f.Type is "secret" or "question" ? Bare(new PasswordBox { Password = f.Value, PasswordRevealMode = PasswordRevealMode.Peek }) : (Control)Bare(new TextBox { AcceptsReturn = f.Value.Contains('\n') || f.Value.Contains('\r'), Text = f.Value, PlaceholderText = T("valeur") });
            AutomationProperties.SetName(label, T("Libellé du champ"));
            AutomationProperties.SetName(val, T("Valeur du champ"));
            Grid row = null!;
            var entry = (f, label, val);
            var acts = new List<FrameworkElement>();
            if (val is PasswordBox secretBox)
            {
                // Réponse générée : une vraie réponse se devine ou se trouve sur les réseaux sociaux.
                acts.Add(Ui.IconButton("", f.Type == "question" ? T("Générer une réponse") : T("Générer un mot de passe"),
                    () => { secretBox.Password = f.Type == "question" ? UsernameGenerator.SecurityAnswer() : Generator.Generate(host.Settings.Generator); secretBox.PasswordRevealMode = PasswordRevealMode.Visible; }));
                if (f.Type == "question" && f.Value.Length == 0) secretBox.Password = UsernameGenerator.SecurityAnswer();
            }
            acts.Add(MinusButton(T("Retirer le champ"), () => { customPanel.Children.Remove(row); customRows.Remove(entry); }));
            row = FieldRow(label, val, [.. acts]);
            customRows.Add(entry);
            customPanel.Children.Add(row);
        }
        foreach (var c in it.Custom.Where(c => c.Type != "url" || !hasUrl)) AddCustom(c);
        body.Children.Add(customPanel);
        if (it.Category == Categories.Environment)
        {
            // Environnement (éléments créés avant la 0.2.0) : une variable par champ.
            if (customRows.Count == 0) AddCustom(new CustomField { Id = Enc.Id(), Type = "secret" });
            body.Children.Add(Block(AddLink(T("Ajouter une variable"), () => AddCustom(new CustomField { Id = Enc.Id(), Type = "secret" }))));
        }

        var addMenu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        void RefreshAddMenu()
        {
            addMenu.Items.Clear();
            foreach (var d in defs.Where(d => optional.Contains(d.Key) && !inputs.ContainsKey(d.Key)))
            {
                var mi = new MenuFlyoutItem { Text = d.Label, Icon = Ui.Icon(d.Kind == FieldKind.SignIn ? "\uE77B" : d.Kind == FieldKind.Totp ? "" : "") };
                var def = d; mi.Click += (_, _) => AddField(def);
                addMenu.Items.Add(mi);
            }
            if (addMenu.Items.Count > 0) addMenu.Items.Add(new MenuFlyoutSeparator());
            foreach (var (type, label, glyph) in new[] { ("text", T("Texte"), ""), ("secret", T("Mot de passe (masqué)"), ""), ("url", T("Adresse web"), ""), ("email", T("E-mail"), ""), ("totp", T("Code 2FA"), ""), ("question", T("Question de sécurité"), "") })
            {
                var mi = new MenuFlyoutItem { Text = label, Icon = Ui.Icon(glyph) };
                var ty = type; mi.Click += (_, _) => AddCustom(new CustomField { Id = Enc.Id(), Type = ty });
                addMenu.Items.Add(mi);
            }
        }
        addMenu.Opening += (_, _) => RefreshAddMenu();
        var addMore = AddLink(T("Ajouter un champ"), () => { }, chevron: true);
        addMore.Flyout = addMenu;
        RefreshAddMenu();
        body.Children.Add(Block(addMore));

        /* ---------- Remarques ---------- */
        // AcceptsReturn AVANT Text, ici comme pour les champs à plusieurs lignes : sinon Windows ne garde que la première
        // ligne, et enregistrer perdait le reste de la note (ou de la clé SSH).
        var notes = Bare(new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = it.Notes, MinHeight = 40, PlaceholderText = T("Ajoute une note sur cet élément.") });
        AutomationProperties.SetName(notes, T("Notes"));
        body.Children.Add(Block(new StackPanel { Padding = new Thickness(0, 9, 0, 12), Children = { Label(T("Notes")), notes } }));

        /* ---------- Tags ---------- */
        var tagList = it.Tags.ToList();
        var tagPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var tagWrap = new ScrollViewer { HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollMode = ScrollMode.Disabled, Content = tagPanel };
        var tagInput = new TextBox { PlaceholderText = T("Nouveau tag"), Width = 160, Visibility = Visibility.Collapsed, FontSize = Theme.Caption, CornerRadius = Theme.RadiusControl, MinHeight = 30, Padding = new Thickness(10, 4, 10, 0) };
        Button addTag = null!;
        void RenderTags()
        {
            tagPanel.Children.Clear();
            foreach (var t in tagList)
            {
                var tag = t;
                var chip = new Button
                {
                    Content = Ui.H(6, Ui.Icon("", 11, Theme.Tag), new TextBlock { Text = t, FontSize = Theme.Caption, VerticalAlignment = VerticalAlignment.Center }, Ui.Icon("", 9, Theme.Ink2)),
                    Height = 28, MinHeight = 28, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
                };
                Ui.Paint(chip, Theme.Tonal, Theme.TonalHover, Theme.Ink);
                AutomationProperties.SetName(chip, T("Retirer le tag {0}", t));
                chip.Click += (_, _) => { tagList.Remove(tag); RenderTags(); };
                tagPanel.Children.Add(chip);
            }
            tagPanel.Children.Add(tagInput);
            tagPanel.Children.Add(addTag);
        }
        addTag = new Button { Content = Ui.H(6, Ui.Icon("", 11, Theme.AccentText), new TextBlock { Text = T("Ajouter un tag"), FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center }), Height = 32, MinHeight = 32, Padding = new Thickness(12, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(addTag, Theme.Tonal, Theme.TonalHover, Theme.AccentText);
        addTag.Click += (_, _) => { tagInput.Visibility = Visibility.Visible; addTag.Visibility = Visibility.Collapsed; tagInput.Focus(FocusState.Programmatic); };
        void CommitTag()
        {
            foreach (var t in tagInput.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!tagList.Contains(t, StringComparer.CurrentCultureIgnoreCase)) tagList.Add(t);
            tagInput.Text = ""; tagInput.Visibility = Visibility.Collapsed; addTag.Visibility = Visibility.Visible;
            RenderTags();
        }
        tagInput.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; CommitTag(); } else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; tagInput.Text = ""; CommitTag(); } };
        tagInput.LostFocus += (_, _) => CommitTag();
        RenderTags();
        body.Children.Add(Block(new StackPanel { Spacing = 6, Padding = new Thickness(0, 9, 0, 12), Children = { Label(T("tags")), tagWrap } }));

        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        body.Children.Add(error);

        /* ---------- Pied : coffre ▾   [Enregistrer] ---------- */
        var vaults = s.Vaults.Where(v => s.CanEdit(v.Id)).ToList();
        var vaultButton = new Button { Padding = new Thickness(10, 0, 10, 0), Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(vaultButton, Theme.Transparent, Theme.Hover, Theme.Ink);
        void RenderVault()
        {
            var v = vaults.FirstOrDefault(x => x.Id == it.VaultId) ?? vaults.FirstOrDefault();
            if (v != null) it.VaultId = v.Id;
            var dot = Ui.VaultPill(v, 18); dot.VerticalAlignment = VerticalAlignment.Center; // même repère que dans la fiche
            vaultButton.Content = Ui.H(8, dot, new TextBlock { Text = v?.Name ?? "", FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center }, Ui.Icon("", 10, Theme.Ink2));
            AutomationProperties.SetName(vaultButton, T("Coffre : {0}", v?.Name ?? ""));
        }
        var vaultMenu = new MenuFlyout();
        foreach (var v in vaults)
        {
            var mi = new RadioMenuFlyoutItem { Text = v.Name, GroupName = "coffre", IsChecked = v.Id == it.VaultId, Icon = new FontIcon { Glyph = Asukey.Core.Vault.VaultLook.IsIcon(v.IconKey) ? Ui.VaultGlyph(v.IconKey) : v.Initial, FontSize = 14, FontFamily = Asukey.Core.Vault.VaultLook.IsIcon(v.IconKey) ? Theme.Icons : Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = new SolidColorBrush(Theme.Parse(v.Color)) } };
            var id = v.Id; mi.Click += (_, _) => { it.VaultId = id; RenderVault(); };
            vaultMenu.Items.Add(mi);
        }
        vaultButton.Flyout = vaultMenu;
        RenderVault();
        var save = Ui.Button(T("Enregistrer"), () => { }, accent: true);
        var foot = new Grid { Padding = new Thickness(24, 12, 32, 12), BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 1, 0, 0) };
        var footRight = Ui.H(10, vaultButton, save); footRight.HorizontalAlignment = HorizontalAlignment.Right;
        foot.Children.Add(footRight);

        // Confirmation avant d'abandonner une saisie (0.4.1) : le pied devient « Abandonner ? » au lieu de fermer.
        // Une seule fenêtre de dialogue à la fois dans WinUI : la question reste donc dans l'éditeur.
        var discardBar = new Grid { ColumnSpacing = 12, Visibility = Visibility.Collapsed };
        discardBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        discardBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var discardText = Ui.V(0,
            new TextBlock { Text = isNew ? T("Abandonner ce nouvel élément ?") : T("Abandonner tes modifications ?"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = T("Ce que tu as saisi n'est pas enregistré."), FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap });
        discardText.VerticalAlignment = VerticalAlignment.Center;
        discardBar.Children.Add(discardText);
        var discardButton = Ui.Button(T("Abandonner"), () => { }, danger: true);
        var keepEditing = Ui.Button(T("Continuer la saisie"), () => { });
        var saveInstead = Ui.Button(T("Enregistrer"), () => { }, accent: true);
        var discardButtons = Ui.H(8, discardButton, keepEditing, saveInstead);
        discardButtons.HorizontalAlignment = HorizontalAlignment.Right; discardButtons.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(discardButtons, 1); discardBar.Children.Add(discardButtons);
        foot.Children.Add(discardBar);
        AutomationProperties.SetLiveSetting(discardText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        void ShowDiscard(bool on)
        {
            discardBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            footRight.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (on) keepEditing.Focus(FocusState.Programmatic);
            Fit();
        }

        var layout = new Grid { Width = 600 };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(head);
        var scroll = new ScrollViewer { Content = body, MaxHeight = 520 };
        SlimScroll.EndAbovePartialLine(scroll);
        Grid.SetRow(scroll, 1); layout.Children.Add(SlimScroll.Wrap(scroll));
        Grid.SetRow(foot, 2); layout.Children.Add(foot);
        dialog.Content = layout;

        // Titre, sites, remarques et tags : conservés si l'on change de catégorie.
        void CaptureCommon()
        {
            it.Title = title.Text.Trim();
            if (textBoxes.TryGetValue("url", out var u)) { if (u.Text.Trim().Length > 0) it.Fields["url"] = u.Text.Trim(); else it.Fields.Remove("url"); }
            it.Notes = Typed(notes);
            it.Tags = tagList.ToList();
        }

        // Applique la saisie à l'élément ; validate = false pour un brouillon.
        string? Apply(bool validate, VaultItem? into = null)
        {
            var target = into ?? it;
            return ApplyTo(target, validate, commitTag: into == null);
        }
        string? ApplyTo(VaultItem target, bool validate, bool commitTag)
        {
            if (commitTag && tagInput.Text.Trim().Length > 0) CommitTag();
            target.Title = title.Text.Trim();
            foreach (var (k, get) in inputs) { var v = get(); if (v.Length > 0) target.Fields[k] = v; else target.Fields.Remove(k); }
            var urls = sites.Select(x => (x.Field, Value: x.Box.Text.Trim())).ToList();
            if (hasUrl)
            {
                var main = urls.FirstOrDefault(x => x.Field == null).Value ?? "";
                var mainMode = sites.FirstOrDefault(x => x.Field == null).Box is { } mb ? siteModes.GetValueOrDefault(mb) : null;
                if (main.Length == 0 && urls.FirstOrDefault(x => x.Value.Length > 0) is { Value.Length: > 0 } promoted)
                {
                    main = promoted.Value; urls.Remove(promoted);
                    mainMode = sites.FirstOrDefault(x => x.Field == promoted.Field).Box is { } pb ? siteModes.GetValueOrDefault(pb) : null;
                }
                if (main.Length > 0) target.Fields["url"] = main; else target.Fields.Remove("url");
                target.UrlMatch = main.Length > 0 ? mainMode : null;
            }
            target.Custom = urls.Where(x => x.Field != null && x.Value.Length > 0).Select(x => new CustomField
                {
                    Id = x.Field!.Id, Type = "url", Label = x.Field.Label, Value = x.Value,
                    Match = sites.FirstOrDefault(sx => sx.Field == x.Field).Box is { } sb ? siteModes.GetValueOrDefault(sb) : null,
                })
                .Concat(customRows.Select(r => new CustomField
                {
                    Id = r.Field.Id.Length > 0 ? r.Field.Id : Enc.Id(), Type = r.Field.Type == "question" ? "secret" : r.Field.Type, Label = r.Label.Text.Trim(),
                    Value = r.Value is PasswordBox p ? p.Password : Typed((TextBox)r.Value).Trim(),
                }).Where(c => c.Label.Length > 0 || c.Value.Length > 0)).ToList();
            target.Tags = tagList.Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
            target.Notes = Typed(notes);
            if (!validate) return null;
            // Titre vide : nom du service ou du site d'après l'adresse (0.1.9, « compte.exemple.fr » → « Exemple »).
            if (target.Title.Length == 0) target.Title = target.Field("url") is { Length: > 0 } url ? ServiceCatalog.TitleFor(url) is { Length: > 0 } h ? h : url : Ui.CategoryLabel(target.Category);
            if (target.Category == Categories.SshKey && target.Field("privateKey").Length > 0)
            {
                try
                {
                    var key = SshKey.Parse(target.Field("privateKey"));
                    key.Comment = target.Title;
                    target.Fields["privateKey"] = key.ToOpenSsh(); target.Fields["publicKey"] = key.PublicKeyLine; target.Fields["fingerprint"] = key.Fingerprint; target.Fields["keyType"] = key.Label;
                }
                catch (Exception ex) when (ex is SshException or FormatException) { return ex.Message; }
            }
            if (target.Field("totp") is { Length: > 0 } otp)
            {
                try { Totp.Parse(otp); }
                catch (FormatException) { return T("La clé 2FA n'est pas valide."); }
            }
            return null;
        }

        var warnedNoUser = false;
        var saving = false; // un double clic ou Ctrl+S répété n'enregistre qu'une fois (1.0.1)
        async void Save()
        {
            if (saving || result == EditorResult.Saved) return;
            if (Apply(validate: true) is { } problem) { error.Severity = InfoBarSeverity.Error; error.Message = problem; error.IsOpen = true; error.StartBringIntoView(); return; }
            // Mot de passe sans identifiant (0.1.9) : souvent un oubli ; on le signale une fois, « Enregistrer » à nouveau confirme.
            if (!warnedNoUser && it.Category == Categories.Login && it.Field("password").Length > 0 && it.Field("username").Length == 0 && it.Field("email").Length == 0 && it.Field("signin").Length == 0)
            {
                warnedNoUser = true;
                error.Severity = InfoBarSeverity.Warning;
                error.Message = T("Aucun identifiant ni e-mail : le remplissage automatique ne fonctionnera pas. Clique à nouveau sur Enregistrer pour continuer.");
                error.IsOpen = true;
                error.StartBringIntoView();
                return;
            }
            error.Severity = InfoBarSeverity.Error;
            saving = true; save.IsEnabled = false;
            try { await host.VaultAsync(() => s.Upsert(it)); result = EditorResult.Saved; dialog.Hide(); }
            catch (Exception ex)
            {
                // La fenêtre reste ouverte : la saisie n'est pas perdue.
                Diagnostics.Log("Éditeur : " + ex.Message);
                error.Message = ex is VaultException || SaveErrors.IsFileProblem(ex) ? SaveErrors.Explain(ex) : T("L'action n'a pas abouti. Réessaie.");
                error.IsOpen = true;
                error.StartBringIntoView();
            }
            finally { saving = false; save.IsEnabled = true; }
        }
        save.Click += (_, _) => Save();
        saveInstead.Click += (_, _) => { ShowDiscard(false); Save(); };
        var ctrlS = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.S, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        ctrlS.Invoked += (_, e) => { e.Handled = true; Save(); };
        layout.KeyboardAccelerators.Add(ctrlS);
        layout.KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;

        // Brouillon : si Coffre se verrouille pendant la saisie, rien n'est perdu.
        var draftSaved = false;
        var leaving = false; // fermeture voulue : verrouillage (brouillon gardé) ou « Abandonner »
        void OnLocking()
        {
            try { Apply(validate: false); s.KeepDraft(it); draftSaved = true; }
            catch (Exception ex) when (ex is VaultException or IOException or ObjectDisposedException) { Diagnostics.Log("Brouillon : " + ex.Message); }
            leaving = true;
            dialog.Hide();
        }
        host.Locking += OnLocking;
        dialog.Closed += (_, _) => host.Locking -= OnLocking;

        // Saisie modifiée ? Empreinte de ce que l'éditeur enregistrerait, comparée à celle de l'ouverture. Un brouillon
        // rouvert compte toujours comme non enregistré (fermer sans enregistrer l'effacerait).
        var reopenedDraft = s.Drafts.Any(dr => dr.Id == it.Id);
        string Fingerprint()
        {
            var c = it.Clone();
            ApplyTo(c, validate: false, commitTag: false);
            foreach (var f in c.Custom) f.Id = "";
            return System.Text.Json.JsonSerializer.Serialize(c, Asukey.Core.Json.Canon.Options) + "\u0000" + tagInput.Text.Trim();
        }
        string? baseline = null;
        bool Dirty()
        {
            if (reopenedDraft) return true;
            try { return baseline != null && Fingerprint() != baseline; }
            catch (Exception ex) when (ex is InvalidOperationException or System.Text.Json.JsonException) { return true; }
        }
        // Fenêtre étroite (0.4.1) : l'éditeur suit la largeur et la hauteur disponibles au lieu de déborder.
        void Fit()
        {
            if (dialog.XamlRoot is not { } root) return;
            var w = Math.Clamp(root.Size.Width - 48, 300, 600);
            layout.Width = w; body.Width = w;
            body.Padding = w < 480 ? new Thickness(16, 14, 16, 20) : new Thickness(32, 18, 32, 24);
            // Pied hors du défilement : la zone s'arrête au-dessus, sans passer sous « Enregistrer ».
            var room = Math.Clamp(root.Size.Height - 48, 280, 720);
            layout.MaxHeight = room;
            var headH = head.ActualHeight > 0 ? head.ActualHeight : 56;
            var footH = Math.Max(56, foot.ActualHeight > 0 ? foot.ActualHeight : 58);
            scroll.MaxHeight = Math.Max(160, room - headH - footH);
            var stacked = w < 520;
            Grid.SetColumn(discardButtons, stacked ? 0 : 1); Grid.SetRow(discardButtons, stacked ? 1 : 0);
            discardButtons.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            discardButtons.Margin = new Thickness(0, stacked ? 10 : 0, 0, 0);
        }
        void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs e) => Fit();
        discardBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        discardBar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        dialog.Opened += (_, _) =>
        {
            Fit();
            if (dialog.XamlRoot is { } xr) { xr.Changed += OnRootChanged; dialog.Closed += (_, _) => xr.Changed -= OnRootChanged; }
            try { baseline = Fingerprint(); } catch (Exception ex) when (ex is InvalidOperationException or System.Text.Json.JsonException) { baseline = null; }
            title.Focus(FocusState.Programmatic);
        };
        dialog.Closing += (_, e) =>
        {
            if (leaving || result == EditorResult.Saved || switchTo != null || host.Session == null || !Dirty()) return;
            e.Cancel = true; // ✕, Échap ou ← : on demande d'abord
            ShowDiscard(true);
        };
        discardButton.Click += (_, _) => { leaving = true; dialog.Hide(); };
        keepEditing.Click += (_, _) => { result = EditorResult.Cancelled; ShowDiscard(false); title.Focus(FocusState.Programmatic); };
        await Dialogs.ShowAsync(dialog);
        if (switchTo != null) CaptureCommon();
        if (result != EditorResult.Saved && switchTo == null && !draftSaved && host.Session != null && s.Drafts.Any(d => d.Id == it.Id)) await host.VaultAsync(() => s.DiscardDraft(it.Id));
        return (result, switchTo);
    }
}
