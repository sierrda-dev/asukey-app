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

/// <summary>Barre latérale du coffre ouvert : les rubriques, les coffres, les tags, puis Archives, Corbeille et le profil en bas. Épurée en 1.0.0 : le reste est dans le menu du profil.</summary>
public sealed partial class ShellView
{
    /* ======================= Barre latérale ======================= */
    private static Button SideIconButton(string glyph, string name)
    {
        var b = new Button { Content = Ui.Icon(glyph, 15), Width = 30, Height = 30, Padding = new Thickness(0), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        Ui.Paint(b, Theme.Transparent, Theme.SideHover, Theme.SideIcon);
        AutomationProperties.SetName(b, name); ToolTipService.SetToolTip(b, name);
        return b;
    }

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

    private const int MaxSideTags = 8;
    private bool _allTags; // tous les tags affichés dans la barre latérale

    private void BuildSidebar()
    {
        _side.Children.Clear(); _sideBottom.Children.Clear();
        UpdateListTitle();
        var alerts = CurrentReport()?.Alerts ?? 0;

        // 0.1.6 (Fluent) : plus d'en-tête de compte en haut ; le profil est en bas de la barre (ProfileButton).
        Side(_side, T("Accueil"), "\uE80F", "home");
        Side(_side, T("Tous les éléments"), "", "all", count: S.Items.Count(i => i.IsActive));
        Side(_side, T("Favoris"), "", "fav", count: S.Items.Count(i => i.IsActive && i.Fav));
        Side(_side, T("Sentinelle"), "", "watchtower", alerts: alerts);
        MarkNarrowAlerts(alerts);

        // Tous les coffres dans un seul groupe (1.0.0), partagés compris (petite icône à droite).
        var addVault = SideIconButton("\uE710", T("Nouveau coffre…"));
        addVault.Width = 26; addVault.Height = 26;
        addVault.Click += (_, _) => _host.Run(VaultDialogs.CreateAsync(_host));
        SectionHeader(T("Coffres"), addVault);
        foreach (var v in S.Vaults.OrderBy(v => v.Shared)) VaultEntry(v);

        // Tags (1.0.0) : les premiers par ordre alphabétique, le reste à la demande. Le tag ouvert reste toujours visible.
        var tags = AllTags();
        if (tags.Count > 0)
        {
            SectionHeader(T("Tags"));
            var few = tags.Count > MaxSideTags + 1 && !_allTags;
            foreach (var t in few ? tags.Where((t, i) => i < MaxSideTags || _filter == "tag:" + t) : tags)
                Side(_side, t, "\uE8EC", "tag:" + t, count: S.Items.Count(i => i.IsActive && i.Tags.Contains(t, StringComparer.CurrentCultureIgnoreCase)));
            if (tags.Count > MaxSideTags + 1)
            {
                var more = Ui.Subtle(few ? T("Voir les {0} tags", tags.Count) : T("Voir moins de tags"), () => { _allTags = few; BuildSidebar(); });
                more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new Thickness(30, 0, 0, 0);
                more.Foreground = Theme.SideMuted;
                _side.Children.Add(more);
            }
        }

        // Bas de la barre : Archives et Corbeille, toujours visibles, puis le profil. Un trait les sépare de la partie qui défile.
        var rule = Ui.Rule(); rule.Margin = new Thickness(12, 0, 12, 4);
        _sideBottom.Children.Add(rule);
        Side(_sideBottom, T("Archives"), "\uE7B8", "archived", count: S.Items.Count(i => i.DeletedAt == null && i.Archived == true));
        Side(_sideBottom, T("Corbeille"), "\uE74D", "trash", count: S.Items.Count(i => i.DeletedAt != null));
        if (S.Data.Travel != null)
        {
            var travel = new Button
            {
                Content = Ui.H(10, Ui.Icon("", 15, Theme.Warn), new TextBlock { Text = T("Mode voyage activé"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.SideText }),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 8, 12, 8), CornerRadius = Theme.RadiusControl,
                BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6),
            };
            Ui.Paint(travel, Theme.Transparent, Theme.SideHover, Theme.SideText, border: Theme.Warn);
            ToolTipService.SetToolTip(travel, Plural(S.Data.Travel.Vaults.Count, "{0} coffre retiré de cet ordinateur. Clique pour le réintégrer.", "{0} coffres retirés de cet ordinateur. Clique pour les réintégrer."));
            travel.Click += (_, _) => ShowSettings(T("Mode voyage"));
            _sideBottom.Children.Add(travel);
        }
        _sideBottom.Children.Add(ProfileButton());
    }

    /// <summary>Un coffre dans la barre latérale : pilule de sa couleur, état du partage, menu contextuel.</summary>
    private void VaultEntry(VaultView v)
    {
        var problem = v.Status is "revoked" or "missing" or "invalid" or "waiting";
        var vid0 = v.Id;
        var b = Side(_side, v.Name, null, "vault:" + v.Id, vault: v, shared: v.Shared, warning: problem, count: S.Items.Count(i => i.IsActive && i.VaultId == vid0));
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
        var vid = v.Id; manage.Click += (_, _) => _host.Run(VaultDialogs.ManageAsync(_host, vid));
        ctx.Items.Add(manage);
        if (!v.Shared || v.Status == "ok")
        {
            var look = new MenuFlyoutItem { Text = T("Couleur et icône…"), Icon = Ui.Icon("\uE790") };
            look.Click += (_, _) => _host.Run(VaultDialogs.LookAsync(_host, vid));
            ctx.Items.Add(look);
        }
        if (S.Policy.AllowSharing && v.Shared && v.IsOwner && v.Status == "ok")
        {
            var invite = new MenuFlyoutItem { Text = T("Inviter…"), Icon = Ui.Icon("\uE8FA") };
            invite.Click += (_, _) => _host.Run(ShareFlows.InviteAsync(_host, vid));
            ctx.Items.Add(invite);
        }
        else if (S.Policy.AllowSharing && !v.Shared)
        {
            var share = new MenuFlyoutItem { Text = T("Partager ce coffre…"), Icon = Ui.Icon("\uE72D") };
            share.Click += (_, _) => _host.Run(ShareFlows.ShareExistingAsync(_host, this, vid));
            ctx.Items.Add(share);
        }
        // Exporter (un seul sous-menu) : copie chiffrée, KeePass, puis formats en clair si la stratégie l'autorise.
        ctx.Items.Add(new MenuFlyoutSeparator());
        var export = new MenuFlyoutSubItem { Text = T("Exporter…"), Icon = Ui.Icon("\uEDE1") };
        var enc = new MenuFlyoutItem { Text = T("Exporter une copie chiffrée…"), Icon = Ui.Icon("\uEDE1") };
        enc.Click += (_, _) => _host.Run(VaultExportFlow.EncryptedAsync(_host, vid));
        export.Items.Add(enc);
        var kdbx = new MenuFlyoutItem { Text = T("Exporter pour KeePass (.kdbx)…"), Icon = Ui.Icon("\uEDE1") };
        kdbx.Click += (_, _) => _host.Run(VaultExportFlow.KeePassAsync(_host, vid));
        export.Items.Add(kdbx);
        var cxfEnc = new MenuFlyoutItem { Text = T("Exporter au format CXF chiffré…"), Icon = Ui.Icon("\uEDE1") };
        cxfEnc.Click += (_, _) => _host.Run(VaultExportFlow.CxfEncryptedAsync(_host, vid));
        export.Items.Add(cxfEnc);
        if (S.Policy.AllowPlainExport)
        {
            var cxf = new MenuFlyoutItem { Text = T("Exporter au format CXF (non chiffré)…"), Icon = Ui.Icon("\uE9F9") };
            cxf.Click += (_, _) => _host.Run(VaultExportFlow.CxfAsync(_host, vid));
            export.Items.Add(cxf);
            var csv = new MenuFlyoutItem { Text = T("Exporter en CSV (non chiffré)…"), Icon = Ui.Icon("\uE9F9") };
            csv.Click += (_, _) => _host.Run(VaultExportFlow.CsvAsync(_host, vid));
            export.Items.Add(csv);
        }
        ctx.Items.Add(export);
        b.ContextFlyout = ctx;
    }

    private List<string> AllTags() => S.Items.Where(i => i.IsActive).SelectMany(i => i.Tags).Distinct(StringComparer.CurrentCultureIgnoreCase)
        .OrderBy(t => t, StringComparer.Create(Culture, true)).ToList();

    /// <summary>Reconstruit la barre latérale (après une modification du compte).</summary>
    public void RefreshSidebar() => BuildSidebar();

    private (string Path, bool Synced)? _desktopSync;

    /// <summary>
    /// Compte en bas de la barre latérale (0.1.6), sans cadre ni couleur pleine (1.0.1) : photo ronde, nom et état de
    /// la synchronisation, avec un point de couleur. Clic : menu du compte (<see cref="AppMenu"/>).
    /// </summary>
    private Button ProfileButton()
    {
        var p = S.Data.Profile;
        var name = p?.FullName is { Length: > 0 } fullName ? fullName : Environment.UserName;
        var inner = new Grid { ColumnSpacing = 12 };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = Ui.Avatar(name, p?.Photo, 36); avatar.VerticalAlignment = VerticalAlignment.Center;
        if (avatar is Border round) round.CornerRadius = Theme.Pill(36);
        inner.Children.Add(avatar);
        var label = new TextBlock { Text = name, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.SideText, TextTrimming = TextTrimming.CharacterEllipsis };
        var state = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.SideMuted, TextTrimming = TextTrimming.CharacterEllipsis };
        var dot = _accountDot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        var texts = Ui.V(0, label, Ui.H(6, dot, state)); texts.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(texts, 1); inner.Children.Add(texts);
        var chev = Ui.Icon("\uE70E", 12, Theme.SideMuted); chev.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(chev, 2); inner.Children.Add(chev);
        var profile = new Button
        {
            Content = inner, Height = Theme.DockHeight, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 0, 12, 0), Margin = new Thickness(0, 6, 0, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
        };
        Ui.Paint(profile, Theme.Transparent, Theme.SideHover, Theme.SideText);
        profile.Flyout = AppMenu(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft);
        ToolTipService.SetToolTip(profile, T("Compte, partage et réglages"));
        _account = profile; _accountName = name; _accountState = state;
        UpdateAccountState();
        return profile;
    }

    private Button? _account;
    private Microsoft.UI.Xaml.Shapes.Ellipse? _accountDot; // vert : à jour ; orange : à vérifier ; gris : pas de synchronisation
    private TextBlock? _accountState; // état de la synchronisation, sous le nom
    private string _accountName = "";

    /// <summary>
    /// « Synchronisé », « Synchro à vérifier » ou « Sur ce PC ». Le service n'est pas nommé : quelqu'un qui regarde l'écran
    /// n'apprend pas où se trouve le coffre.
    /// </summary>
    private void UpdateAccountState()
    {
        if (_account is not { } account || _accountState is not { } state || _host.Session is not { } s) return;
        var link = _host.Cloud.Link;
        if (link == null && _desktopSync?.Path != s.FilePath) _desktopSync = (s.FilePath, SyncFolders.ProviderOf(s.FilePath) != null);
        state.Text = link?.LastError != null ? T("Synchro à vérifier")
            : link is { LastSync: null } ? T("Pas encore synchronisé")
            : link != null || _desktopSync?.Synced == true ? T("Synchronisé") : T("Sur ce PC");
        if (_accountDot != null) _accountDot.Fill = link?.LastError != null ? Theme.Warn : link is { LastSync: null } || link == null && _desktopSync?.Synced != true ? Theme.SideMuted : Theme.StepPasskey;
        AutomationProperties.SetName(account, T("Compte : {0}", _accountName) + ", " + state.Text);
    }

    private void OnCloudStatus() => DispatcherQueue.TryEnqueue(UpdateAccountState);

    /// <summary>Titre de section : petit texte gris, avec un bouton facultatif à droite.</summary>
    private void SectionHeader(string text, Button? action = null)
    {
        var g = new Grid { Margin = new Thickness(0, 18, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock { Text = text, FontSize = Theme.Caption, Foreground = Theme.SideMuted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        g.Children.Add(title);
        if (action != null) { Grid.SetColumn(action, 1); action.Margin = new Thickness(0, 0, 4, 0); g.Children.Add(action); }
        _side.Children.Add(g);
    }

    private Button Side(StackPanel host, string label, string? glyph, string tag, int alerts = 0,
        VaultView? vault = null, bool shared = false, bool warning = false, int count = -1)
    {
        var on = _filter == tag;
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        FrameworkElement lead = vault != null
            ? new Grid { Width = 24, Margin = new Thickness(-3, 0, -3, 0), Children = { Ui.VaultPill(vault, 18) } }
            : Ui.Icon(glyph!, 16, Theme.SideGlyph(tag.StartsWith("tag:", StringComparison.Ordinal) ? Theme.FromText(tag[4..].ToLowerInvariant()) : Theme.Hue(tag), on));
        lead.VerticalAlignment = VerticalAlignment.Center; lead.HorizontalAlignment = HorizontalAlignment.Left;
        g.Children.Add(lead);
        var t = new TextBlock { Text = label, FontSize = Theme.NavText, Foreground = Theme.SideText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (on) t.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        Grid.SetColumn(t, 1); g.Children.Add(t);
        if (alerts > 0 || warning)
        {
            FrameworkElement badge = warning ? Ui.Icon("", 13, Theme.Warn)
                : AlertBadge(alerts);
            badge.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(badge, 2); g.Children.Add(badge);
        }
        else if (shared || (Theme.SideCounts && count >= 0))
        {
            var end = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (shared) end.Children.Add(Ui.Icon("\uE716", 12, Theme.SideMuted));
            if (Theme.SideCounts && count >= 0) end.Children.Add(new TextBlock { Text = count.ToString(Culture), FontSize = Theme.Caption, Foreground = Theme.SideMuted, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(end, 2); g.Children.Add(end);
        }
        UIElement content = g;
        if (on)
        {
            var indicator = new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Background = Theme.AccentFill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-9, 0, 0, 0) };
            content = new Grid { Children = { g, indicator } };
        }
        var b = new Button { Content = content, Height = Theme.NavItemHeight, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(12, 0, 10, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) };
        if (on) Ui.Paint(b, Theme.SideSelected, Theme.SideSelected, Theme.SideText);
        else Ui.Paint(b, Theme.Transparent, Theme.SideHover, Theme.SideText);
        b.Click += (_, _) => Navigate(tag);
        AutomationProperties.SetName(b, alerts > 0 ? T("{0}, {1} alertes", label, alerts) : shared ? T("{0}, coffre partagé", label) : label);
        host.Children.Add(b);
        return b;
    }
}
