using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Barre latérale du coffre ouvert : compte, rubriques, coffres, tags.</summary>
public sealed partial class ShellView
{
    /// <summary>« Toutes les catégories » (0.3.1) : pile de calques dans la couleur d'accent, à la place de la grille de quatre carrés.</summary>
    private static FrameworkElement AllCategoriesIcon() => Ui.Icon("\uE81E", 16, Theme.Accent);

    private static Grid AllCategoriesGrid()
    {
        var g = new Grid { Width = 15, Height = 15, RowSpacing = 2, ColumnSpacing = 2 };
        g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
        var colors = new[] { "#3f9cf0", "#56b0f5", "#56b0f5", "#3f9cf0" };
        for (var i = 0; i < 4; i++)
        {
            var b = new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Theme.Parse(colors[i])) };
            Grid.SetRow(b, i / 2); Grid.SetColumn(b, i % 2); g.Children.Add(b);
        }
        return g;
    }

    /* ======================= Barre latérale ======================= */
    private static Button SideIconButton(string glyph, string name)
    {
        var b = new Button { Content = Ui.Icon(glyph, 15), Width = 30, Height = 30, Padding = new Thickness(0), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        Ui.Paint(b, Theme.Transparent, Theme.SideHover, Theme.SideIcon);
        AutomationProperties.SetName(b, name); ToolTipService.SetToolTip(b, name);
        return b;
    }

    /// <summary>Logo de Coffre : anneau bleu et trou de serrure (tuile ronde du sélecteur de compte).</summary>
    private static Border Logo(double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), BorderThickness = new Thickness(size * 0.09), BorderBrush = Theme.Accent, Background = Theme.Surface,
        Child = new FontIcon { Glyph = "", FontFamily = Theme.Icons, FontSize = Math.Round(size * 0.42), Foreground = Theme.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>Pastille du nombre d'alertes : 20 px de haut, rouge foncé plein, chiffre blanc en gras (lisible en sombre comme en clair).</summary>
    private static Border AlertBadge(int alerts) => new()
    {
        MinWidth = 20, Height = 20, Padding = new Thickness(6, 0, 6, 0), CornerRadius = new CornerRadius(10), Background = Theme.BadFill,
        Child = new TextBlock
        {
            Text = alerts > 99 ? "99+" : alerts.ToString(Culture), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = Theme.HighContrast ? Theme.Surface : new SolidColorBrush(Microsoft.UI.Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight,
        },
    };

    private void BuildSidebar()
    {
        _side.Children.Clear(); _sideBottom.Children.Clear();
        UpdateListTitle(); // titre en haut de la liste quand la barre est masquée (0.3.1)

        // 0.1.6 (Fluent) : plus d'en-tête de compte en haut ; le profil est en bas de la barre (ProfileButton).
        Side(_side, T("Tous les éléments"), "", "all", count: S.Items.Count(i => i.IsActive));
        Side(_side, T("Favoris"), "", "fav", count: S.Items.Count(i => i.IsActive && i.Fav));
        Side(_side, T("Sentinelle"), "", "watchtower", alerts: CurrentReport()?.Alerts ?? 0);
        if (Expiring().Count > 0) Side(_side, T("Expire bientôt"), "", "expiring", alerts: Expiring().Count, iconColor: Theme.Warn);
        // Rubrique « Développeur » retirée de la barre latérale (0.1.5.1).

        // Trois groupes (0.4.2) : mes coffres, coffres partagés, épinglés ; chacun se replie.
        var addVault = SideIconButton("\uE710", T("Nouveau coffre…"));
        addVault.Width = 26; addVault.Height = 26;
        addVault.Click += (_, _) => _ = VaultDialogs.CreateAsync(_host);
        SectionHeader(T("Mes coffres"), _vaultsOpen, () => { _vaultsOpen = !_vaultsOpen; BuildSidebar(); }, addVault);
        if (_vaultsOpen)
            foreach (var v in S.Vaults.Where(v => !v.Shared)) VaultEntry(v);

        // Partagés : les coffres partagés (invitations en attente comprises) ; la page Partage s'ouvre depuis l'en-tête.
        var shared = S.Vaults.Where(v => v.Shared).ToList();
        if (S.Policy.AllowSharing || shared.Count > 0)
        {
            Button? manage = null;
            if (S.Policy.AllowSharing)
            {
                var waiting = shared.Count(v => v.Status is "missing" or "invalid" or "waiting");
                manage = SideIconButton("\uE716", waiting > 0 ? T("Partage · {0} à régler", waiting) : T("Partage"));
                manage.Width = 26; manage.Height = 26;
                if (waiting > 0) manage.Content = Ui.Icon("\uE716", 15, Theme.Warn);
                manage.Click += (_, _) => Navigate("sharing");
            }
            SectionHeader(T("Partagés"), _sharedOpen, () => { _sharedOpen = !_sharedOpen; BuildSidebar(); }, manage);
            if (_sharedOpen)
            {
                foreach (var v in shared) VaultEntry(v);
                if (shared.Count == 0) Side(_side, T("Partager un coffre…"), "\uE72D", "sharing");
            }
        }

        // Épinglés : tags et catégories choisis avec le +, à la place des sections Catégories et Tags.
        var pin = SideIconButton("\uE718", T("Épingler un tag ou une catégorie"));
        pin.Width = 26; pin.Height = 26;
        pin.Flyout = PinMenu();
        _pinButton = pin; // cible de l'astuce « Épinglés » (0.4.2)
        SectionHeader(T("Épinglés"), _pinsOpen, () => { _pinsOpen = !_pinsOpen; BuildSidebar(); }, pin);
        if (_pinsOpen)
        {
            var shown = 0;
            foreach (var key in Pins())
            {
                Button? b = null;
                if (key.StartsWith("tag:", StringComparison.Ordinal))
                {
                    var tag = key[4..];
                    var n = S.Items.Count(i => i.IsActive && i.Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase));
                    if (n > 0) b = Side(_side, tag, "\uE8EC", key, iconColor: Theme.Tag, count: n);
                }
                else if (key.StartsWith("cat:", StringComparison.Ordinal))
                {
                    var c = key[4..];
                    var n = S.Items.Count(i => i.IsActive && i.Category == c);
                    if (n > 0) b = Side(_side, Ui.CategoryLabel(c), Ui.CategoryGlyph(c), key, iconColor: new SolidColorBrush(Theme.CategoryColor(c)), count: n, tile: true);
                }
                if (b == null) continue;
                shown++;
                var unpin = new MenuFlyoutItem { Text = T("Retirer des épinglés"), Icon = Ui.Icon("\uE711") };
                var k = key; unpin.Click += (_, _) => TogglePin(k);
                b.ContextFlyout = new MenuFlyout { Items = { unpin } };
            }
            if (shown == 0)
                _side.Children.Add(new TextBlock
                {
                    Text = T("Épingle un tag ou une catégorie avec le bouton ci-dessus pour l'avoir à un clic."),
                    FontSize = Theme.Caption, Foreground = Theme.SideMuted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 2, 12, 4),
                });
        }

        // Bas de la barre
        if (S.Data.Travel != null)
        {
            var travel = new Button
            {
                Content = Ui.H(10, Ui.Icon("", 15, Theme.Warn), new TextBlock { Text = T("Mode voyage activé"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.SideText }),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 8, 12, 8), CornerRadius = Theme.RadiusControl,
                BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6),
            };
            Ui.Paint(travel, Theme.Transparent, Theme.SideHover, Theme.SideText, border: Theme.Warn);
            ToolTipService.SetToolTip(travel, T("{0} coffre(s) retiré(s) de cet ordinateur. Clique pour les réintégrer.", S.Data.Travel.Vaults.Count));
            travel.Click += (_, _) => ShowSettings(T("Mode voyage"));
            _sideBottom.Children.Add(travel);
        }
        Side(_sideBottom, T("Archives"), "", "archived", count: S.Items.Count(i => i.Archived == true && i.DeletedAt == null));
        Side(_sideBottom, T("Corbeille"), "", "trash", count: S.Items.Count(i => i.DeletedAt != null));
        _sideBottom.Children.Add(new Border { Height = 1, Background = Theme.Soft(Theme.SideText, 0x1A), Margin = new Thickness(4, 8, 4, 6) });
        _sideBottom.Children.Add(ProfileButton());
    }

    /// <summary>Un coffre dans la barre latérale : tuile de sa couleur, état du partage, menu contextuel.</summary>
    private void VaultEntry(VaultView v)
    {
        var problem = v.Status is "revoked" or "missing" or "invalid" or "waiting";
        var vid0 = v.Id;
        var b = Side(_side, v.Name, Ui.VaultGlyph(v.IconKey), "vault:" + v.Id, vaultColor: Theme.Parse(v.Color), shared: v.Shared, warning: problem, count: S.Items.Count(i => i.IsActive && i.VaultId == vid0));
        if (problem) ToolTipService.SetToolTip(b, v.Status switch
        {
            "revoked" => T("Accès retiré"),
            "waiting" => T("En attente de confirmation par {0}", v.OwnerName ?? "?"),
            "invalid" => T("Fichier partagé illisible ou modifié"),
            _ => T("Fichier partagé introuvable"),
        });
        else if (v.Shared) ToolTipService.SetToolTip(b, T("Coffre partagé · {0}", v.Role switch
        {
            "viewer" => T("Lecture seule"),
            "pending" => T("Lecture seule en attendant la confirmation"),
            _ => v.IsOwner ? T("Propriétaire") : T("Modification"),
        }));
        var ctx = new MenuFlyout();
        var manage = new MenuFlyoutItem { Text = T("Gérer le coffre…"), Icon = Ui.Icon("") };
        var vid = v.Id; manage.Click += (_, _) => _ = VaultDialogs.ManageAsync(_host, vid);
        ctx.Items.Add(manage);
        if (!v.Shared || v.Status == "ok")
        {
            var look = new MenuFlyoutItem { Text = T("Couleur et icône…"), Icon = Ui.Icon("\uE790") };
            look.Click += (_, _) => _ = VaultDialogs.LookAsync(_host, vid);
            ctx.Items.Add(look);
        }
        if (S.Policy.AllowSharing && v.Shared && v.IsOwner && v.Status == "ok")
        {
            var invite = new MenuFlyoutItem { Text = T("Inviter…"), Icon = Ui.Icon("\uE8FA") };
            invite.Click += (_, _) => _ = ShareFlows.InviteAsync(_host, vid);
            ctx.Items.Add(invite);
        }
        else if (S.Policy.AllowSharing && !v.Shared)
        {
            var share = new MenuFlyoutItem { Text = T("Partager ce coffre…"), Icon = Ui.Icon("\uE72D") };
            share.Click += (_, _) => _ = ShareFlows.ShareExistingAsync(_host, this, vid);
            ctx.Items.Add(share);
        }
        // Exporter (un seul sous-menu) : copie chiffrée, KeePass, puis formats en clair si la stratégie l'autorise.
        ctx.Items.Add(new MenuFlyoutSeparator());
        var export = new MenuFlyoutSubItem { Text = T("Exporter…"), Icon = Ui.Icon("\uEDE1") };
        var enc = new MenuFlyoutItem { Text = T("Exporter une copie chiffrée…"), Icon = Ui.Icon("\uEDE1") };
        enc.Click += (_, _) => _ = VaultExportFlow.EncryptedAsync(_host, vid);
        export.Items.Add(enc);
        var kdbx = new MenuFlyoutItem { Text = T("Exporter pour KeePass (.kdbx)…"), Icon = Ui.Icon("\uEDE1") };
        kdbx.Click += (_, _) => _ = VaultExportFlow.KeePassAsync(_host, vid);
        export.Items.Add(kdbx);
        if (S.Policy.AllowPlainExport)
        {
            var cxf = new MenuFlyoutItem { Text = T("Exporter au format CXF (non chiffré)…"), Icon = Ui.Icon("\uE9F9") };
            cxf.Click += (_, _) => _ = VaultExportFlow.CxfAsync(_host, vid);
            export.Items.Add(cxf);
            var csv = new MenuFlyoutItem { Text = T("Exporter en CSV (non chiffré)…"), Icon = Ui.Icon("\uE9F9") };
            csv.Click += (_, _) => _ = VaultExportFlow.CsvAsync(_host, vid);
            export.Items.Add(csv);
        }
        ctx.Items.Add(export);
        b.ContextFlyout = ctx;
    }

    /// <summary>Épinglés (0.4.2), semés une fois depuis les anciennes options « Catégories » et « Tags ».</summary>
    private List<string> Pins()
    {
        var st = _host.Settings;
        if (st.SidebarPins == null)
        {
            var seed = new List<string>();
            if (st.SidebarCategories)
                seed.AddRange(Categories.All.Where(c => S.Items.Any(i => i.IsActive && i.Category == c)).Select(c => "cat:" + c));
            if (st.SidebarTags)
                seed.AddRange(AllTags().Select(t => "tag:" + t));
            st.SidebarPins = seed;
            _host.SaveSettings();
        }
        return st.SidebarPins;
    }

    private List<string> AllTags() => S.Items.Where(i => i.IsActive).SelectMany(i => i.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase)
        .OrderBy(t => t, StringComparer.Create(Culture, true)).ToList();

    private void TogglePin(string key)
    {
        var pins = Pins();
        var at = pins.FindIndex(p => string.Equals(p, key, StringComparison.CurrentCultureIgnoreCase));
        if (at >= 0) pins.RemoveAt(at); else pins.Add(key);
        _host.SaveSettings();
        BuildSidebar();
    }

    /// <summary>Menu du bouton d'épinglage : catégories présentes puis tags, cochés s'ils sont épinglés ; recalculé à chaque ouverture.</summary>
    private MenuFlyout PinMenu()
    {
        var m = new MenuFlyout();
        void Fill()
        {
            m.Items.Clear();
            var pins = Pins();
            bool Pinned(string k) => pins.Contains(k, StringComparer.CurrentCultureIgnoreCase);
            ToggleMenuFlyoutItem Toggle(string text, string key, IconElement icon)
            {
                var mi = new ToggleMenuFlyoutItem { Text = text, Icon = icon, IsChecked = Pinned(key) };
                mi.Click += (_, _) => TogglePin(key);
                return mi;
            }
            var cats = Categories.All.Where(c => S.Items.Any(i => i.IsActive && i.Category == c)).ToList();
            foreach (var c in cats)
                m.Items.Add(Toggle(Ui.CategoryLabel(c), "cat:" + c, Ui.Icon(Ui.CategoryGlyph(c), 16, new SolidColorBrush(Theme.CategoryColor(c)))));
            var tags = AllTags();
            if (cats.Count > 0 && tags.Count > 0) m.Items.Add(new MenuFlyoutSeparator());
            foreach (var t in tags) m.Items.Add(Toggle(t, "tag:" + t, Ui.Icon("\uE8EC", 16, Theme.Tag)));
            if (m.Items.Count == 0) m.Items.Add(new MenuFlyoutItem { Text = T("Rien à épingler pour l'instant"), IsEnabled = false });
        }
        Fill(); // un menu vide ne s'ouvrirait pas
        m.Opening += (_, _) => Fill();
        return m;
    }

    /// <summary>Reconstruit la barre latérale (après une modification du compte).</summary>
    public void RefreshSidebar() => BuildSidebar();

    /// <summary>
    /// Compte en bas de la barre latérale (0.1.6) : photo et nom du compte ouvert, avec un chevron ; clic : menu du
    /// compte (gérer les comptes, configurer un autre appareil, nouveau coffre, réglages, verrouiller, quitter).
    /// </summary>
    private Button ProfileButton()
    {
        var p = S.Data.Profile;
        var name = p?.FullName is { Length: > 0 } fullName ? fullName : Environment.UserName;
        var inner = new Grid { ColumnSpacing = 12 };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = Ui.Avatar(name, p?.Photo, 32); avatar.VerticalAlignment = VerticalAlignment.Center;
        inner.Children.Add(avatar);
        var label = new TextBlock { Text = name, FontSize = Theme.Body, Foreground = Theme.SideText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1); inner.Children.Add(label);
        var chev = Ui.Icon("\uE70E", 11, Theme.SideIcon); chev.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chev, 2); inner.Children.Add(chev);
        var profile = new Button { Content = inner, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        Ui.Paint(profile, Theme.Transparent, Theme.SideHover, Theme.SideText, pressed: Theme.SideSelected);

        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
        void M(string text, string glyph, Action a, string? keys = null)
        {
            var mi = new MenuFlyoutItem { Text = text, Icon = Ui.Icon(glyph) };
            if (keys != null) mi.KeyboardAcceleratorTextOverride = keys;
            mi.Click += (_, _) => a(); menu.Items.Add(mi);
        }
        // Menu du compte (réorganisé en 0.1.8) : ce qui concerne la personne et ses appareils. Coffres, partage,
        // réglages et « Quitter » sont dans le menu ⋯ du haut.
        M(T("Gérer le compte…"), "\uE77B", () => _ = AccountDialogs.ManageAsync(_host, this));
        M(T("Infos de remplissage (identité, carte)…"), "\uE8D4", () => Navigate("profile"));
        menu.Items.Add(new MenuFlyoutSeparator());
        M(T("Configurer un autre appareil…"), "\uE8EA", () => _ = AccountDialogs.OtherDeviceAsync(_host));
        M(T("Changer de compte…"), "\uE716", () => _ = AccountDialogs.AccountsAsync(_host, this));
        menu.Items.Add(new MenuFlyoutSeparator());
        // Thème clair ou sombre directement depuis le compte (0.1.8).
        var theme = new MenuFlyoutSubItem { Text = T("Thème"), Icon = Ui.Icon("\uE790") };
        foreach (var (value, themeLabel) in new[] { ("system", T("Comme Windows")), ("light", T("Clair")), ("dark", T("Sombre")) })
        {
            var v = value;
            var item = new RadioMenuFlyoutItem { Text = themeLabel, GroupName = "asukey-theme", IsChecked = _host.Settings.Theme == v };
            item.Click += (_, _) =>
            {
                if (_host.Settings.Theme == v) return;
                _host.Settings.Theme = v; _host.SaveSettings();
                // Après la fermeture du menu : la fenêtre est reconstruite avec le nouveau thème.
                DispatcherQueue.TryEnqueue(() => _window.ReloadAppearance(null));
            };
            theme.Items.Add(item);
        }
        menu.Items.Add(theme);
        var present = new ToggleMenuFlyoutItem { Text = T("Mode présentation"), Icon = Ui.Icon("\uE7F4"), IsChecked = _host.Presenting, KeyboardAcceleratorTextOverride = "Ctrl+Maj+P" };
        present.Click += (_, _) => _host.SetPresenting(present.IsChecked);
        ToolTipService.SetToolTip(present, T("Masque les secrets et rend asukey visible dans les partages d'écran."));
        menu.Items.Add(present);
        menu.Items.Add(new MenuFlyoutSeparator());
        M(T("Verrouiller"), "\uE72E", () => _host.Lock(), "Ctrl+L");
        profile.Flyout = menu;
        AutomationProperties.SetName(profile, T("Compte : {0}", name));
        ToolTipService.SetToolTip(profile, T("Compte, autres comptes et réglages"));
        return profile;
    }

    /// <summary>Titre de section (0.1.6, Fluent) : « Coffres », « Catégories »… en petit gris ; clic : replier ou déplier.</summary>
    private void SectionHeader(string text, bool open, Action toggle, Button? action = null)
    {
        var g = new Grid { Margin = new Thickness(0, 18, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var inner = new Grid();
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inner.Children.Add(new TextBlock { Text = text, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.SideMuted, TextTrimming = TextTrimming.CharacterEllipsis });
        var chev = Ui.Icon(open ? "" : "", 9, Theme.SideMuted); chev.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chev, 1); inner.Children.Add(chev);
        var h = new Button
        {
            Content = inner, Padding = new Thickness(12, 4, 12, 4), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Paint(h, Theme.Transparent, Theme.SideHover, Theme.SideMuted);
        h.Click += (_, _) => toggle();
        AutomationProperties.SetName(h, text);
        AutomationProperties.SetItemStatus(h, open ? T("Déplié") : T("Replié"));
        g.Children.Add(h);
        if (action != null) { Grid.SetColumn(action, 1); action.Margin = new Thickness(0, 0, 4, 0); g.Children.Add(action); }
        _side.Children.Add(g);
    }

    private Button Side(StackPanel host, string label, string? glyph, string tag, int alerts = 0, SolidColorBrush? iconColor = null,
        Windows.UI.Color? vaultColor = null, bool shared = false, bool warning = false, int count = -1, bool tile = false)
    {
        var on = _filter == tag;
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        UIElement lead;
        if (vaultColor is { } vc) // coffre (0.2.0) : tuile de sa couleur avec l'icône choisie
            lead = new Border { Width = 18, Height = 18, CornerRadius = Theme.Tile(18), Background = new SolidColorBrush(vc), Child = Ui.Icon(glyph!, 10, Theme.White) };
        else if (tile) // catégories (0.1.6) : petite tuile de la couleur de la catégorie, icône blanche
            lead = new Border { Width = 18, Height = 18, CornerRadius = Theme.Tile(18), Background = iconColor ?? Theme.Accent, Child = Ui.Icon(glyph!, 10, Theme.White) };
        else lead = Ui.Icon(glyph!, 16, on ? Theme.Accent : iconColor ?? Theme.SideIcon);
        if (lead is FrameworkElement lf) { lf.VerticalAlignment = VerticalAlignment.Center; lf.HorizontalAlignment = HorizontalAlignment.Left; } // alignées à gauche : icônes, tuiles et photo commencent au même endroit
        g.Children.Add(lead);
        // Rubrique active (0.1.6, comme le volet de navigation de Windows 11) : petite barre de la couleur d'accent à gauche.
        // Coffre sélectionné (0.2.0) : barre et fond de la couleur du coffre, pour savoir d'un coup d'œil où l'on est.
        var pill = vaultColor is { } pc && !Theme.HighContrast ? new SolidColorBrush(pc) : Theme.Accent;
        if (on)
            g.Children.Add(new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Background = pill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-12, 0, 0, 0) });
        var t = new TextBlock { Text = label, FontSize = Theme.NavText, Foreground = Theme.SideText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (on) t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        Grid.SetColumn(t, 1); g.Children.Add(t);
        if (alerts > 0 || warning)
        {
            FrameworkElement badge = warning ? Ui.Icon("", 13, Theme.Warn)
                : AlertBadge(alerts); // pastille d'alertes (0.3.1) : rouge foncé, chiffre blanc en gras, plus grande que celle de WinUI
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 2); g.Children.Add(badge);
        }
        else if (Theme.SideCounts && count >= 0)
        {
            // Nombre d'éléments (0.1.5.1, option de Réglages › Apparence).
            var n = new TextBlock { Text = count.ToString(Culture), FontSize = Theme.Caption, Foreground = Theme.SideMuted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(n, 2); g.Children.Add(n);
        }
        var b = new Button { Content = g, Height = Theme.NavItemHeight, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 0, 12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        if (on && vaultColor is { } tc && !Theme.HighContrast) { var tint = Theme.Soft(new SolidColorBrush(tc), Theme.Dark ? (byte)0x40 : (byte)0x26); Ui.Paint(b, tint, tint, Theme.SideText); }
        else if (on) Ui.Paint(b, Theme.SideSelected, Theme.SideSelected, Theme.SideText);
        else Ui.Paint(b, Theme.Transparent, Theme.SideHover, Theme.SideText);
        b.Click += (_, _) => Navigate(tag);
        AutomationProperties.SetName(b, alerts > 0 ? T("{0}, {1} alertes", label, alerts) : label);
        host.Children.Add(b);
        return b;
    }

    /* ======================= Navigation et historique ======================= */
}
