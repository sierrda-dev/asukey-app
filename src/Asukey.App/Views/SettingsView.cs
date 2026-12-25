using System.Text;
using Asukey.App.Services;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Sharing;
using Asukey.Core.Ssh;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Réglages, organisés comme ceux de Windows 11 : une colonne de cartes par thème.</summary>
public sealed partial class SettingsView : UserControl // ScrollViewer est scellé dans WinUI 3
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly ShellView _shell;
    // Mise en page de l'application Paramètres de Windows 11 (0.1.9) : marges 40 / 28, largeur de lecture 1000 px.
    private readonly StackPanel _root = new() { Spacing = 4, Padding = new Thickness(40, 28, 40, 48), MaxWidth = 1000, HorizontalAlignment = HorizontalAlignment.Stretch };
    // Mêmes rubriques que la barre latérale (0.1.9) : hauteur, espacement, marges, icône et barre d'accent identiques.
    private readonly StackPanel _nav = new() { Spacing = Theme.NavSpacing, Padding = new Thickness(10, 20, 10, 16) };
    private readonly List<string> _sections = [];
    // Rubriques déjà affichées (0.1.5) : revenir sur une rubrique la réaffiche sans tout reconstruire.
    private readonly Dictionary<string, List<UIElement>> _pages = [];
    private string? _current;
    private bool _active;
    private StackPanel? _group;
    private VaultSession S => _host.Session!;

    public SettingsView(AppHost host, MainWindow window, ShellView shell, string? section = null)
    {
        _host = host; _window = window; _shell = shell; _current = section;
        // Réglages en deux colonnes : rubriques avec leurs tuiles de couleur | contenu.
        var g = new Grid { Background = Theme.Glass ? Theme.Transparent : Theme.Surface }; // sur Mica : la couche de contenu de la fenêtre
        var navCol = new ColumnDefinition { Width = new GridLength(250) };
        g.ColumnDefinitions.Add(navCol);
        // Fenêtre étroite (0.4.1) : rubriques plus étroites et marges réduites, le contenu garde la place.
        g.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 760;
            navCol.Width = new GridLength(narrow ? 190 : 250);
            _root.Padding = narrow ? new Thickness(20, 20, 20, 40) : new Thickness(40, 28, 40, 48);
        };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var navScroll = new ScrollViewer { Content = _nav, Background = Theme.SideBg, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 1, 0) };
        g.Children.Add(SlimScroll.Wrap(navScroll));
        var content = new ScrollViewer { Content = _root };
        Grid.SetColumn(content, 1); g.Children.Add(SlimScroll.Wrap(content));
        Content = g;
        // Plus d'entrée en cascade des cartes (0.4.2) : elle se rejouait à chaque action (bouton, interrupteur) qui
        // reconstruit la rubrique, et tout le contenu sautait. Seul le changement de rubrique fait un fondu (ShowSection).
        Build();
    }

    private void Save()
    {
        _host.SaveSettings();
        // Autres rubriques en cache : invalider (un réglage d'une page peut en affecter une autre).
        foreach (var k in _pages.Keys.Where(k => k != _current).ToList()) _pages.Remove(k);
    }
    private void Section(string title, bool heading = true)
    {
        _sections.Add(title);
        _current ??= title;
        _active = title == _current;
        _group = null;
        if (_active && heading) { var h = Ui.Heading(title, Theme.TitleSize); h.Margin = new Thickness(0, 0, 0, 12); _root.Children.Add(h); }
    }

    private void Row(string title, string? desc, FrameworkElement control)
    {
        if (!_active) return;
        if (_group == null) NewGroup();
        _group!.Children.Add(Ui.SettingRow(title, desc, control, RowGlyph(title)));
    }

    /// <summary>Icône de chaque carte de réglage (0.2.0), comme dans Paramètres de Windows : on repère une ligne sans la lire.</summary>
    private static string? RowGlyph(string title)
    {
        _rowGlyphs ??= new Dictionary<string, string>
        {
            [T("Verrouillage automatique")] = "\uE823", [T("Verrouiller quand Windows est verrouillé")] = "\uE72E",
            [T("Verrouiller quand la fenêtre est réduite")] = "\uE7C4", [T("Photo sur l'écran de verrouillage")] = "\uE77B",
            [T("Effacer le presse-papiers")] = "\uE77F", [T("Masquer asukey des captures d'écran")] = "\uED1A",
            [T("Windows Hello")] = "\uE928", [T("Clés de sécurité (FIDO2)")] = "\uE8D7", [T("Service d'alias e-mail")] = "\uE715", [T("Mot de passe maître")] = "\uE8D7", [T("Kit d'urgence")] = "\uE8A5",
            [T("Clé secrète")] = "\uEA18", [T("Langue")] = "\uF2B7", [T("Raccourci de la recherche rapide")] = "\uE765",
            [T("Notifications d'échéance")] = "\uEA8F", [T("Vérifier les fuites de mots de passe")] = "\uE7BA",
            [T("Proposer le remplissage")] = "\uE70F", [T("Proposer d'enregistrer les nouveaux identifiants")] = "\uE74E",
            [T("Associer un navigateur")] = "\uE71B", [T("Extension du navigateur")] = "\uEA86", [T("Installer l'extension")] = "\uEA86",
            [T("Choisir asukey dans Windows")] = "\uE8D7", [T("Gestionnaire de passkeys de Windows")] = "\uE8D7",
            [T("Demander l'autorisation à chaque utilisation")] = "\uE8FB", [T("Agent SSH")] = "\uE756", [T("Clés")] = "\uE8D7",
            [T("Sauvegarde automatique")] = "\uE895", [T("Sauvegarder maintenant")] = "\uE74E", [T("Nombre de sauvegardes conservées")] = "\uE81C",
            [T("Dossier")] = "\uE8B7", [T("Autre dossier")] = "\uE8B7", [T("Sur ce PC")] = "\uE7F8",
            [T("Importer")] = "\uE896", [T("Exporter en CSV")] = "\uE898",
            [T("Mode voyage")] = "\uE709", [T("Mode voyage activé")] = "\uE709", [T("Coffres conservés")] = "\uE8FB", [T("Coffres retirés")] = "\uE711",
            [T("Contact de confiance")] = "\uE77B", [T("Ouvrir un accès d'urgence reçu")] = "\uE8E5",
            [T("Mon code de partage")] = "\uE72D", [T("Rejoindre un coffre partagé")] = "\uE716",
            [T("Logos des sites")] = "\uE8B9", [T("Mises à jour")] = "\uE895", [T("Synchronisation")] = "\uE753",
            [T("Extension de navigateur")] = "\uEA86", [T("Analyses de la Sentinelle")] = "\uEA18", [T("Statistiques et rapports d'erreur")] = "\uE9D9",
            [T("Mots de passe")] = "\uE8D7", [T("Noms d'utilisateur")] = "\uE77B", [T("Adresse de base des alias")] = "\uE715",
        };
        return _rowGlyphs.TryGetValue(title, out var g) ? g : null;
    }

    private static Dictionary<string, string>? _rowGlyphs; // recréé si la langue change : voir Build()

    /// <summary>
    /// Code d'association (0.2.1) : « Générer un code », puis le code dans une pastille à copier d'un clic
    /// (police à chasse fixe, bien espacée), avec le temps restant et « Nouveau code ». Expiré : retour au bouton.
    /// </summary>
    private FrameworkElement PairingCode()
    {
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        DispatcherTimerSlim? timer = null;
        void Start()
        {
            timer?.Stop();
            var (code, expires) = _host.Bridge.NewPairingCode();
            var text = new TextBlock { Text = code, FontFamily = Theme.Mono, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 120, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center };
            var copyIcon = Ui.Icon("\uE8C8", 14, Theme.Muted);
            var pill = new Button
            {
                Content = Ui.H(12, text, copyIcon), Padding = new Thickness(14, 7, 12, 8), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(1),
            };
            Ui.Paint(pill, Theme.Surface2, Theme.Hover, Theme.Ink, Theme.Line2);
            pill.Click += (_, _) => _host.CopyPublic(code, T("Code copié"));
            ToolTipService.SetToolTip(pill, T("Copier le code"));
            AutomationProperties.SetName(pill, T("Code d'association {0}. Copier", code));
            var left = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
            var again = new HyperlinkButton { Content = T("Nouveau code"), FontSize = Theme.Caption, Padding = new Thickness(4, 0, 4, 0) };
            again.Click += (_, _) => Start();
            var under = Ui.H(6, left, again); under.HorizontalAlignment = HorizontalAlignment.Right;
            void Tick()
            {
                var rest = expires - DateTime.UtcNow;
                if (rest <= TimeSpan.Zero) { timer?.Stop(); host.Content = Generate(); return; }
                left.Text = T("Expire dans {0}", $"{(int)rest.TotalMinutes}:{rest.Seconds:00}");
            }
            Tick();
            timer = new DispatcherTimerSlim(DispatcherQueue, TimeSpan.FromSeconds(1), Tick);
            host.Content = Ui.V(4, pill, under);
            host.Unloaded += (_, _) => timer?.Stop();
        }
        Button Generate() => Ui.Button(T("Générer un code"), Start, accent: true);
        host.Content = Generate();
        return host;
    }

    /// <summary>Nouveau groupe de cartes de réglages (0.1.9 : une carte par réglage, espacées de 4 px).</summary>
    private void NewGroup()
    {
        _group = new StackPanel { Spacing = 4 };
        _root.Children.Add(_group);
    }

    /// <summary>Après construction : séparateurs et menu des rubriques.</summary>
    private void Finish()
    {
        if (_current != null) _pages[_current] = [.. _root.Children];
        BuildNav();
    }

    private void BuildNav()
    {
        _nav.Children.Clear();
        // Rubriques regroupées sous des intertitres : Protection, Données, Application, Avancé, puis « À propos ».
        // Une rubrique inconnue des groupes va dans Application.
        string? lastGroup = null;
        foreach (var name in _sections.OrderBy(NavOrder))
        {
            var group = NavGroup(name);
            if (group != lastGroup)
            {
                if (group.Length == 0) _nav.Children.Add(new Border { Height = 1, Background = Theme.Line2, Margin = new Thickness(12, 8, 12, 6) });
                else _nav.Children.Add(new TextBlock { Text = group, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.SideMuted, Margin = new Thickness(12, lastGroup == null ? 0 : 14, 0, 4) });
                lastGroup = group;
            }
            var on = name == _current;
            var (glyph, color) = NavIcon(name);
            // Comme la navigation de Paramètres de Windows 11 (0.1.9) : icône colorée, nom, rubrique ouverte en fond
            // discret avec une petite barre de la couleur d'accent à gauche.
            var icon = Ui.Icon(glyph, 16, Theme.HighContrast ? Theme.Ink : new SolidColorBrush(color));
            icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center;
            var label = new TextBlock { Text = name, FontSize = Theme.NavText, Foreground = Theme.SideText, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            if (on) label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            var inner = new Grid { ColumnSpacing = 12 };
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.Children.Add(icon);
            if (on) inner.Children.Add(new Border { Width = 3, Height = 16, CornerRadius = new CornerRadius(1.5), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-12, 0, 0, 0) });
            Grid.SetColumn(label, 1); inner.Children.Add(label);
            var b = new Button
            {
                Content = inner, Height = Theme.NavItemHeight, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12, 0, 12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            };
            if (on) Ui.Paint(b, Theme.SideSelected, Theme.SideSelected, Theme.SideText); else Ui.Paint(b, Theme.Transparent, Theme.SideHover, Theme.SideText);
            AutomationProperties.SetName(b, name);
            var target = name;
            b.Click += (_, _) => ShowSection(target);
            _nav.Children.Add(b);
        }
    }

    // Groupes (revue UX) : Protection → Données → Application → Avancé (SSH, journal).
    private static readonly string[][] NavGroups =
    [
        ["Sécurité", "Confidentialité", "Accès d'urgence"],
        ["Synchronisation", "Sauvegardes", "Importer et exporter", "Mode voyage", "Partage"],
        ["Navigateur", "Clés d'accès", "Générateur", "Apparence"],
        ["Clés SSH", "Journal d'activité"],
    ];

    private static int NavOrder(string section)
    {
        if (section == T("À propos")) return 1000;
        for (var g = 0; g < NavGroups.Length; g++)
        {
            var i = Array.FindIndex(NavGroups[g], n => T(n) == section);
            if (i >= 0) return g * 100 + i;
        }
        return 290; // fin du groupe Application
    }

    private static string NavGroup(string section) => NavOrder(section) switch
    {
        < 100 => T("Protection"),
        < 200 => T("Données"),
        < 300 => T("Application"),
        < 1000 => T("Avancé"),
        _ => "",
    };

    /// <summary>Icône et couleur de chaque rubrique (tuiles pastel de la colonne de gauche).</summary>
    internal static (string Glyph, Windows.UI.Color Color) NavIcon(string section)
    {
        static Windows.UI.Color C(uint rgb) => Windows.UI.Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        foreach (var (name, glyph, rgb) in Sections()) if (name == section) return (glyph, C(rgb));
        return ("\uE713", C(0x6B7280));
    }

    /// <summary>Rubriques des réglages (nom, icône, couleur) ; aussi proposées par la recherche du haut (0.1.9).</summary>
    internal static (string Name, string Glyph, uint Rgb)[] Sections()
    {
        return new (string Name, string Glyph, uint Rgb)[]
        {
            (T("Sécurité"), "\uE72E", 0xD9822B), (T("Clés d'accès"), "\uE8D7", 0x0A66F0), (T("Confidentialité"), "\uE72E", 0x0D9488), (T("Navigateur"), "\uE774", 0x6B7280),
            (T("Mode voyage"), "\uE709", 0x0EA5E9), (T("Synchronisation"), "\uE895", 0x0D9488), (T("Sauvegardes"), "\uE74E", 0x4F46E5),
            (T("Importer et exporter"), "\uE896", 0x16A34A), (T("Partage"), "\uE72D", 0x9333EA), (T("Accès d'urgence"), "\uEA18", 0xDC2626),
            (T("Clés SSH"), "\uE8D7", 0xCA8A04), (T("Journal d'activité"), "\uE81C", 0x475569),
            (T("Générateur"), "\uE72C", 0xDB2777), (T("Apparence"), "\uE790", 0xC026D3), (T("À propos"), "\uE946", 0x2563EB),
        };
    }

    /// <summary>Ouvre une rubrique : depuis la mémoire si elle a déjà été affichée, sinon en la construisant.</summary>
    private void ShowSection(string name)
    {
        var changed = _current != name;
        _current = name;
        if (_pages.TryGetValue(name, out var page))
        {
            _root.Children.Clear();
            foreach (var e in page) _root.Children.Add(e);
            BuildNav();
        }
        else Build();
        if (changed) Motion.Enter(_root, Motion.SwapMs, 4);
    }

    /// <summary>Reconstruit la rubrique ouverte (après une action qui change son contenu).</summary>
    private void Build()
    {
        if (_current != null) _pages.Remove(_current);
        _root.Children.Clear(); _sections.Clear(); _rowGlyphs = null;
        var st = _host.Settings;
        if (_host.Policy.Source != null)
            _root.Children.Add(new InfoBar { Margin = new Thickness(0, 0, 0, 8), IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational, Title = T("Géré par {0}", _host.Policy.Organization ?? T("ton organisation")), Message = T("Certains réglages sont imposés par la stratégie {0}.", _host.Policy.Source) });

        // Profil (nom, photo, e-mail) : déplacé dans « Gérer le compte » (0.1.6, menu du compte en bas de la barre latérale).

        /* ---------- Sécurité ---------- */
        Section(T("Sécurité"));
        Row(T("Verrouillage automatique"), T("Après une période d'inactivité sur l'ordinateur."),
            Ui.Combo(new[] { (1, T("1 minute")), (5, T("5 minutes")), (10, T("10 minutes")), (30, T("30 minutes")), (60, T("1 heure")), (0, T("Jamais")) }
                .Where(o => _host.Policy.MaxAutoLockMinutes is not { } m || (o.Item1 > 0 && o.Item1 <= m)), st.AutoLockMinutes, v => { st.AutoLockMinutes = v; Save(); }));
        Row(T("Verrouiller quand Windows est verrouillé"), T("Win+L, mise en veille, changement d'utilisateur."), Ui.Toggle(st.LockOnSessionLock, v => { st.LockOnSessionLock = v; Save(); }));
        Row(T("Verrouiller quand la fenêtre est réduite"), null, Ui.Toggle(st.LockOnMinimize, v => { st.LockOnMinimize = v; Save(); }));
        Row(T("Photo sur l'écran de verrouillage"), T("Affiche ta photo de profil avant le déverrouillage. Une copie est stockée hors du coffre, sur cet ordinateur."),
            Ui.Toggle(st.LockShowPhoto, v => { st.LockShowPhoto = v; Save(); _host.RememberLockPhoto(); }));
        Row(T("Effacer le presse-papiers"), T("Exclut les copies de l'historique Windows (Win+V) et du presse-papiers cloud."),
            Ui.Combo(new[] { (15, T("15 secondes")), (30, T("30 secondes")), (60, T("1 minute")), (120, T("2 minutes")), (0, T("Jamais")) }
                .Where(o => _host.Policy.MaxClipboardSeconds is not { } m || (o.Item1 > 0 && o.Item1 <= m)), st.ClipboardSeconds, v => { st.ClipboardSeconds = v; Save(); }));
        Row(T("Masquer asukey des captures d'écran"), T("La fenêtre apparaît noire dans les captures, partages d'écran et enregistrements."), Ui.Toggle(st.HideFromCapture, v => { st.HideFromCapture = v; Save(); _window.ApplyCaptureProtection(); }));

        var hello = Ui.Toggle(st.HelloBlob != null, _ => { });
        hello.IsEnabled = false;
        hello.Loaded += async (_, _) => hello.IsEnabled = await WindowsHello.IsAvailableAsync();
        hello.Toggled += async (_, _) =>
        {
            if (hello.IsOn == (st.HelloBlob != null)) return;
            try
            {
                if (hello.IsOn)
                {
                    var pw = await Dialogs.PromptAsync(T("Activer Windows Hello"), T("Confirme ton mot de passe maître"), secret: true, action: "Continuer");
                    if (pw == null || !await S.VerifyPasswordAsync(pw)) { hello.IsOn = false; if (pw != null) await Dialogs.ErrorAsync(T("Mot de passe incorrect.")); return; }
                    await _host.EnableHelloAsync();
                    _host.Notify(T("Windows Hello est activé."));
                }
                else if (_host.Policy.RequireWindowsHello) { hello.IsOn = true; await Dialogs.InfoAsync(T("Windows Hello"), T("Ton organisation exige Windows Hello.")); }
                else await _host.DisableHelloAsync();
            }
            catch (Exception e) when (e is OperationCanceledException or NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            { hello.IsOn = st.HelloBlob != null; await Dialogs.ErrorAsync(T("Windows Hello n'est pas disponible : {0}", e.Message)); }
        };
        Row(T("Windows Hello"), T("Visage, empreinte ou code PIN. Mot de passe maître demandé tous les {0} jours.", _host.Policy.HelloPasswordMaxAgeDays ?? 14), hello);
        BuildSecurityKeys();
        Row(T("Mot de passe maître"), S.MustChangePassword ? T("Un nouveau mot de passe est requis.") : T("La clé de récupération et Windows Hello restent valables."),
            Ui.Button(T("Changer…"), () => _ = ChangePasswordAsync()));
        Row(T("Kit d'urgence"), S.HasRecovery ? T("Créer une nouvelle clé de récupération désactive l'ancienne.") : T("Aucune clé de récupération. Crée ton kit d'urgence."),
            Ui.Button(S.HasRecovery ? T("Nouveau kit…") : T("Créer le kit…"), () => _ = KitAsync(), accent: !S.HasRecovery));
        var sk = Ui.Toggle(S.SecretKeyId != null, _ => { });
        sk.Toggled += async (_, _) => { if (sk.IsOn != (S.SecretKeyId != null)) { await SecretKeyAsync(sk.IsOn); sk.IsOn = S.SecretKeyId != null; } };
        Row(T("Clé secrète"), S.SecretKeyId != null
                ? (S.HasSecretKey ? T("Activée. Un nouvel appareil demande le mot de passe et la clé secrète de ton kit d'urgence.") : T("Activée, mais la clé n'est pas sur cet appareil. Déverrouille avec ton mot de passe pour la saisir."))
                : T("Ajoute une clé aléatoire de 128 bits au mot de passe maître. Une copie volée du coffre devient impossible à attaquer."), sk);
        Row(T("Notifications d'échéance"), T("Notification une fois par jour pour les cartes, pièces d'identité, documents et clés d'API qui expirent dans les 30 jours."),
            Ui.Toggle(st.ExpiryNotifications, v => { st.ExpiryNotifications = v; Save(); }));

        /* ---------- Confidentialité (0.2.0) : tout ce qui peut passer par Internet, au même endroit ---------- */
        Section(T("Confidentialité"));
        BuildPrivacy(st);

        /* ---------- Passkeys de Windows (0.1.8) ---------- */
        Section(T("Clés d'accès"));
        if (!PasskeyProvider.Supported)
            Row(T("Gestionnaire de passkeys de Windows"), T("Nécessite Windows 11 avec la mise à jour de novembre 2025 ou plus récente."), Ui.Text(T("Non disponible"), 13, muted: true));
        else
        {
            Row(T("Gestionnaire de passkeys de Windows"),
                T("Enregistre et utilise les passkeys des sites et des applications dans asukey, avec Windows Hello, sans l'extension."),
                Ui.Toggle(st.PasskeyProvider, async v =>
                {
                    st.PasskeyProvider = v; Save();
                    if (v)
                    {
                        _host.Passkeys.Stop(unregister: false); _host.Passkeys.Start(register: false);
                        // Enregistrement attendu ici : en cas de refus de Windows, on le dit au lieu d'ouvrir les Paramètres pour rien.
                        if (await PasskeyProvider.RegisterAsync() is { } error)
                        {
                            st.PasskeyProvider = false; Save(); _host.Passkeys.Stop(unregister: false);
                            await Dialogs.ErrorAsync(T("Windows a refusé asukey comme gestionnaire de passkeys : {0}", error));
                        }
                        else PasskeyProvider.OpenWindowsSettings();
                    }
                    else _host.Passkeys.Stop(unregister: true);
                    Build();
                }));
            if (st.PasskeyProvider)
                Row(T("Choisir asukey dans Windows"),
                    PasskeyProvider.EnabledInWindows() ? T("asukey est activé dans les Paramètres de Windows.") : T("Active asukey dans Paramètres › Comptes › Passkeys › Options avancées."),
                    Ui.Button(T("Ouvrir les Paramètres"), PasskeyProvider.OpenWindowsSettings));
        }

        /* ---------- Navigateur ---------- */
        Section(T("Navigateur"));
        Row(T("Installer l'extension"), T("Remplissage automatique dans Chrome, Edge, Brave et Firefox."),
            Ui.Button(T("Installer…"), () => _ = ExtensionsDialog.ShowAsync(_host), accent: true));
        Row(T("Extension du navigateur"), _host.Bridge.Listening ? T("Connexion locale active (127.0.0.1:{0}).", _host.Bridge.Port) : (_host.Bridge.Error == "PORT_IN_USE" ? T("Inactive : une autre copie d'asukey (par exemple la version installée) utilise déjà la connexion. Quitte-la : asukey reprend la main tout seul.") : T("Inactive : {0}", _host.Bridge.Error ?? T("désactivée"))),
            Ui.Toggle(st.BrowserBridge, v => { st.BrowserBridge = v; Save(); if (v) _host.Bridge.Start(); else _host.Bridge.Stop(); Build(); }));
        Row(T("Proposer le remplissage"), T("Icône asukey dans les champs de connexion."), Ui.Toggle(st.AutofillOffer, v => { st.AutofillOffer = v; Save(); }));
        Row(T("Liste sous le champ"), T("Tes identifiants s'affichent dès que tu cliques dans un champ de connexion. Sinon, clique sur l'icône."), Ui.Toggle(st.AutofillInlineMenu, v => { st.AutofillInlineMenu = v; Save(); }));
        Row(T("Proposer d'enregistrer les nouveaux identifiants"), null, Ui.Toggle(st.AutofillSavePrompt, v => { st.AutofillSavePrompt = v; Save(); }));
        if (st.AutofillNeverSave.Count > 0)
            Row(T("Sites exclus de l'enregistrement"), T("{0} sites : « Jamais pour ce site ». {1}", st.AutofillNeverSave.Count, string.Join(", ", st.AutofillNeverSave.TakeLast(3))),
                Ui.Button(T("Tout réautoriser"), () => { st.AutofillNeverSave.Clear(); Save(); Build(); }));
        Row(T("Associer un navigateur"), T("Le plus simple : clique sur « Connecter à asukey » dans l'extension, puis autorise ici. Sinon, saisis ce code dans l'extension (valable 5 minutes)."), PairingCode());
        foreach (var b in st.Browsers.ToList())
            Row(b.Name, T("Associé le {0} · utilisé le {1}", Ui.Date(b.Created), Ui.Date(b.LastUsed)), Ui.Button(T("Dissocier"), () => { _host.Bridge.Revoke(b.Id); Build(); }));

        /* ---------- Mode voyage (0.0.7) ---------- */
        Section(T("Mode voyage"));
        if (S.Data.Travel is { } trip)
        {
            Row(T("Mode voyage activé"), T("Depuis le {0}, {1} coffre(s) et {2} élément(s) sont hors de cet ordinateur. Sauvegardes automatiques suspendues.", Ui.Date(trip.Since), trip.Vaults.Count, trip.Items),
                Ui.Button(T("Désactiver…"), () => _ = TravelOffAsync(), accent: true));
        }
        else
        {
            var plan = Travel.Preview(S);
            Row(T("Mode voyage"), T("Retire de cet ordinateur les coffres qui ne sont pas « sûrs pour le voyage ». Ils sont placés dans une archive chiffrée que tu gardes ailleurs, puis réintégrés au retour."),
                Ui.Button(T("Activer…"), () => _ = TravelOnAsync()));
            Row(T("Coffres conservés"), plan.Keeping.Count > 0 ? string.Join(", ", plan.Keeping) : T("Aucun. Active « Sûr pour le voyage » dans un coffre (clic droit › Gérer le coffre…)."), new Border());
            Row(T("Coffres retirés"), plan.Leaving.Count > 0 ? T("{0} · {1} élément(s), {2} pièce(s) jointe(s)", string.Join(", ", plan.Leaving.Select(v => v.Name)), plan.Items, plan.Attachments) : T("Aucun"), new Border());
        }

        /* ---------- Sauvegardes ---------- */
        Section(T("Synchronisation"));
        BuildSync();
        Section(T("Sauvegardes"));
        Row(T("Sauvegarde automatique"), T("Copie chiffrée du coffre et des pièces jointes. Dernière : {0}", st.LastBackup?.ToString("g", Culture) ?? T("jamais")),
            Ui.Combo(new[] { ("hourly", T("Toutes les heures")), ("daily", T("Chaque jour")), ("weekly", T("Chaque semaine")), ("off", T("Désactivée")) }, st.BackupFrequency, v => { st.BackupFrequency = v; Save(); }));
        Row(T("Dossier"), st.BackupDirectoryFor(S.FilePath), Ui.Button(T("Changer…"), async () => { var d = await Ui.PickFolderAsync(); if (d != null) { st.BackupDirectory = d; Save(); Build(); } }));
        var keep = new NumberBox { Value = st.BackupKeep, Minimum = 1, Maximum = 365, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        keep.ValueChanged += (_, _) => { if (!double.IsNaN(keep.Value)) { st.BackupKeep = (int)keep.Value; Save(); } };
        Row(T("Nombre de sauvegardes conservées"), null, keep);
        Row(T("Sauvegarder maintenant"), null, Ui.H(8,
            Ui.Button(T("Sauvegarder"), async () => { var r = await _host.BackupIfDueAsync(force: true); if (r != null) { _host.Notify(T("Sauvegarde vérifiée : {0}", Path.GetFileName(r.Path))); Build(); } }),
            Ui.Button(T("Restaurer…"), () => _ = RestoreAsync())));

        /* ---------- Importer et exporter ---------- */
        Section(T("Importer et exporter"));
        var importMenu = ImportFlow.Menu(() => _host.Session);
        Row(T("Importer"), T("Depuis un autre gestionnaire de mots de passe ou un navigateur."), new DropDownButton { Content = T("Importer depuis…"), Flyout = importMenu });
        if (S.Policy.AllowPlainExport) Row(T("Exporter en CSV"), T("Fichier NON chiffré, à supprimer après usage."), Ui.Button(T("Exporter…"), () => _ = ExportAsync()));

        /* ---------- Partage ---------- */
        if (S.Policy.AllowSharing)
        {
            Section(T("Partage"));
            var me = S.Data.Identity!;
            Row(T("Mon code de partage"), T("Pour être invité dans un coffre partagé. Empreinte : {0}", ShareCrypto.FingerprintDisplay(me.Spub, me.Xpub)), Ui.Button(T("Afficher…"), () => _ = VaultDialogs.ShowMyCodeAsync(_host)));
            Row(T("Rejoindre un coffre partagé"), T("Ouvre le fichier .coffre-partage reçu."), Ui.Button(T("Ouvrir…"), () => _ = VaultDialogs.JoinAsync(_host)));
        }

        /* ---------- Accès d'urgence (0.1.1) ---------- */
        if (S.Policy.AllowSharing)
        {
            Section(T("Accès d'urgence"));
            Row(T("Contact de confiance"), T("Crée un fichier d'accès d'urgence pour un proche. Lui seul pourra ouvrir une copie de ton coffre, avec son propre asukey. Il reste valable tant que tu ne recrées pas ton coffre."),
                Ui.Button(T("Ajouter…"), () => _ = EmergencyGrantAsync()));
            foreach (var c in S.EmergencyContacts)
            {
                var id = c.Id;
                Row(c.Name, T("Depuis le {0} · empreinte {1}", Ui.Date(c.Created), c.Fingerprint), Ui.Button(T("Retirer de la liste"), async () =>
                {
                    if (!await Dialogs.ConfirmAsync(null, T("Retirer de la liste ?"), T("Le fichier déjà remis reste utilisable. Récupère-le et détruis-le. Pour l'invalider, crée un nouveau coffre et importe-y tes éléments."), T("Retirer"), true)) return;
                    await _host.VaultAsync(() => S.ForgetEmergencyContact(id)); Build();
                }));
            }
            Row(T("Ouvrir un accès d'urgence reçu"), T("Ouvre le fichier .coffre-secours d'un proche. asukey crée une copie de son coffre, protégée par un mot de passe que tu choisis."),
                Ui.Button(T("Ouvrir…"), () => _ = EmergencyOpenAsync()));
        }

        /* ---------- SSH ---------- */
        Section(T("Clés SSH"));
        Row(T("Agent SSH"), T("Remplace l'agent OpenSSH de Windows. git et ssh utilisent les clés du coffre, sans fichier sur le disque."),
            Ui.Toggle(st.SshAgent, v => { st.SshAgent = v; Save(); _host.StartSsh(); }));
        Row(T("Demander l'autorisation à chaque utilisation"), null, Ui.Toggle(st.SshConfirmEachUse, v => { st.SshConfirmEachUse = v; Save(); }));
        Row(T("Clés"), T("{0} clé(s) dans le coffre.", _host.SshKeys().Count), Ui.H(8,
            Ui.Button(T("Nouvelle clé"), () => _ = _shell.NewItemAsync(Categories.SshKey)),
            Ui.Button(T("Importer une clé…"), async () =>
            {
                var f = await Ui.PickOpenAsync();
                if (f == null) return;
                try
                {
                    var k = SshKey.Parse(await File.ReadAllTextAsync(f));
                    var it = S.NewItem(Categories.SshKey); it.Title = k.Comment.Length > 0 ? k.Comment : Path.GetFileName(f); k.Comment = it.Title;
                    it.Fields["privateKey"] = k.ToOpenSsh(); it.Fields["publicKey"] = k.PublicKeyLine; it.Fields["fingerprint"] = k.Fingerprint; it.Fields["keyType"] = k.Label;
                    await _host.VaultAsync(() => S.Upsert(it));
                    _host.Notify(T("Clé importée. Tu peux supprimer le fichier d'origine."));
                    Build();
                }
                catch (Exception e) when (e is SshException or IOException) { await Dialogs.ErrorAsync(e.Message); }
            })));

        /* ---------- Journal ---------- */
        Section(T("Journal d'activité"));
        var audit = Ui.V(0);
        foreach (var a in S.Data.Audit.TakeLast(60).Reverse())
            audit.Children.Add(new Grid
            {
                Padding = new Thickness(12, 4, 12, 4),
                Children = { Ui.Text($"{Ui.Date(a.T)} · {AuditLabel(a.A)}{(a.Title != null ? " · " + a.Title : "")}{(a.D != null ? " · " + a.D : "")} · {a.Dev}", 12, wrap: false) },
            });
        if (_active) _root.Children.Add(new Expander { Header = T("{0} événements enregistrés (5 000 au maximum)", S.Data.Audit.Count), Content = Ui.V(8, audit, Ui.Button(T("Exporter le journal (CSV)…"), () => _ = ExportAuditAsync())), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });

        /* ---------- Apparence ---------- */
        /* ---------- Générateur (0.0.6) ---------- */
        Section(T("Générateur"));
        Row(T("Mots de passe"), T("Réglage utilisé par le bouton Générer et par l'extension."), Ui.Button(T("Personnaliser…"), async () =>
        {
            if (await Dialogs.GeneratorAsync(st.Generator, o => { st.Generator = o; Save(); }) != null) _host.Notify(T("Préférences du générateur enregistrées."));
        }));
        Row(T("Noms d'utilisateur"), T("Proposés à la création d'un compte."),
            Ui.Combo(new[] { ("words", T("Deux mots et un nombre")), ("random", T("Caractères aléatoires")), ("alias", T("Alias de mon e-mail")), ("service", T("Alias du service d'e-mail")) }, st.UsernameMode, v => { st.UsernameMode = v; Save(); }));
        var alias = new TextBox { Text = st.AliasEmail, PlaceholderText = "prenom@exemple.fr", Width = 260 };
        alias.LostFocus += (_, _) => { st.AliasEmail = alias.Text.Trim(); Save(); };
        Row(T("Adresse de base des alias"), T("Crée des adresses « prenom+site@exemple.fr ». Les messages arrivent dans ta boîte et tu sais quel site a divulgué ton adresse."), alias);
        BuildAliasSettings(st);

        Section(T("Apparence"));
        BuildAppearance(st);
        Row(T("Langue"), T("Appliquée au prochain démarrage."), Ui.Combo(Languages.Select(l => (l.Code, l.Name)), Language, v => { st.Language = v; Save(); _host.Notify(T("Redémarre asukey pour changer de langue.")); }));
        var hotkey = new TextBox { Text = st.QuickAccessHotKey, Width = 200 };
        hotkey.LostFocus += (_, _) => { if (Native.ParseHotKey(hotkey.Text) != null) { st.QuickAccessHotKey = hotkey.Text; Save(); _window.RegisterHotKey(); } else hotkey.Text = st.QuickAccessHotKey; };
        Row(T("Raccourci de la recherche rapide"), T("Cherche un élément depuis n'importe quelle application et copie son mot de passe avec Entrée."), hotkey);

        /* ---------- À propos (0.1.6) : bandeau illustré, version, mises à jour, liens ---------- */
        Section(T("À propos"), heading: false);
        if (_active) _root.Children.Add(AboutPage(st));
        Finish();
    }

    private static string AuditLabel(string a) => a switch
    {
        "unlock" => T("Déverrouillage"), "unlock_recovery" => T("Déverrouillage par clé de récupération"), "create" => T("Création"), "update" => T("Modification"),
        "delete" => T("Mise à la corbeille"), "restore" => T("Restauration"), "purge" => T("Suppression définitive"), "copy" => T("Copie"), "reveal" => T("Affichage"),
        "autofill" => T("Remplissage navigateur"), "passkey" => T("Connexion par clé d'accès"), "password_change" => T("Changement du mot de passe maître"),
        "recovery_setup" => T("Nouvelle clé de récupération"), "export" => T("Export"), "import" => T("Import"), "backup" => T("Sauvegarde"), "send" => T("Envoi sécurisé"),
        "ssh_sign" => T("Signature SSH"), "ssh_refused" => T("Signature SSH refusée"), "hello_enable" => T("Windows Hello activé"), "hello_disable" => T("Windows Hello désactivé"),
        "security_key_add" => T("Clé de sécurité ajoutée"), "security_key_remove" => T("Clé de sécurité retirée"), "alias_create" => T("Alias e-mail créé"), "unlock_hello" => T("Déverrouillage par Windows Hello"), "unlock_security_key" => T("Déverrouillage par clé de sécurité"),
        "share_join" => T("Coffre partagé rejoint"), "share_leave" => T("Coffre partagé quitté"),
        "share_invite_cancel" => T("Invitation annulée"), "share_join_accepted" => T("Invitation acceptée"),
        "secret_key_enable" => T("Clé secrète activée"), "secret_key_disable" => T("Clé secrète désactivée"), "travel_on" => T("Mode voyage activé"), "travel_off" => T("Mode voyage désactivé"),
        "travel_safe" => T("Coffre sûr pour le voyage"), "cli_read" => T("Lu par la ligne de commande"), "cli_refused" => T("Ligne de commande refusée"),
        "autotype" => T("Saisie automatique"), "large_type" => T("Affiché en grand"), "alert_ignore" => T("Alerte Sentinelle ignorée"), "alert_restore" => T("Alerte Sentinelle rétablie"),
        "pw_change_start" => T("Changement de mot de passe commencé"), "pw_change_cancel" => T("Changement de mot de passe abandonné"), _ => a,
    };

    private async Task RestoreAsync()
    {
        var zip = await Ui.PickOpenAsync(".zip");
        if (zip == null) return;
        try { Backups.Verify(zip); }
        catch (Exception e) when (e is VaultException or IOException or InvalidDataException) { await Dialogs.ErrorAsync(T("Sauvegarde illisible : {0}", e.Message)); return; }
        if (!await Dialogs.ConfirmAsync(null, T("Restaurer cette sauvegarde ?"), T("Le coffre actuel est conservé (.avant-restauration) et asukey se verrouille. Déverrouille avec le mot de passe en vigueur lors de la sauvegarde."), T("Restaurer"), true)) return;
        var path = S.FilePath;
        _host.ForgetSeen(S); // sauvegarde plus ancienne, restaurée volontairement : pas d'alerte au déverrouillage (0.1.5)
        _host.Lock();
        Backups.Restore(zip, path);
    }

    private async Task ExportAsync()
    {
        var pw = await Dialogs.PromptAsync(T("Exporter en clair"), T("Confirme ton mot de passe maître"), secret: true, action: "Continuer");
        if (pw == null || !await S.VerifyPasswordAsync(pw)) { if (pw != null) await Dialogs.ErrorAsync(T("Mot de passe incorrect.")); return; }
        var f = await Ui.PickSaveAsync("asukey-export", "CSV", ".csv");
        if (f == null) return;
        var items = S.Items.Where(i => i.IsActive).ToList();
        await File.WriteAllTextAsync(f, Importers.ToCsv(items), new UTF8Encoding(true));
        S.Log("export", null, $"csv : {items.Count}"); await S.SaveAsync();
        await Dialogs.InfoAsync(T("Export terminé"), T("{0} éléments exportés en clair. Supprime le fichier après usage.", items.Count));
    }

    private async Task ExportAuditAsync()
    {
        var f = await Ui.PickSaveAsync("asukey-journal", "CSV", ".csv");
        if (f == null) return;
        var sb = new StringBuilder("date;action;element;detail;appareil\n");
        static string Q(string? v) => "\"" + (v ?? "").Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        foreach (var a in S.Data.Audit) sb.Append(Q(DateTimeOffset.FromUnixTimeMilliseconds(a.T).ToString("o"))).Append(';').Append(Q(a.A)).Append(';').Append(Q(a.Title)).Append(';').Append(Q(a.D)).Append(';').Append(Q(a.Dev)).Append('\n');
        await File.WriteAllTextAsync(f, sb.ToString(), new UTF8Encoding(true));
    }
}
