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

/// <summary>Réglages : rubriques à gauche, lignes séparées par des traits fins à droite (sans cartes depuis 1.0.0).</summary>
public sealed partial class SettingsView : UserControl // ScrollViewer est scellé dans WinUI 3
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly ShellView _shell;
    // Mise en page de l'application Paramètres de Windows 11 (0.1.9) : marges 40 / 28.
    private readonly StackPanel _root = new() { Spacing = 4, Padding = new Thickness(40, 28, 40, 88), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch };
    // Rubriques comme dans la barre latérale : icône, espacement et capsule identiques.
    private readonly StackPanel _nav = new() { Spacing = Theme.NavSpacing, Padding = new Thickness(10, 20, 10, 16) };
    // L'indicateur de la rubrique ouverte : même géométrie Fluent 2 que la barre latérale.
    private readonly Border _mark = new() { Background = Theme.SideSelected, CornerRadius = Theme.RadiusControl, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, (Button Button, TextBlock Label, FontIcon Icon)> _links = [];
    private readonly ScrollViewer _scroll;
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
        // Réglages en deux colonnes : rubriques | contenu.
        var g = new Grid { Background = Theme.Glass ? Theme.Transparent : Theme.Surface }; // sur Mica : la couche de contenu de la fenêtre
        var navCol = new ColumnDefinition { Width = new GridLength(232) };
        g.ColumnDefinitions.Add(navCol);
        // Fenêtre étroite (0.4.1) : rubriques plus étroites et marges réduites, le contenu garde la place.
        g.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 760;
            navCol.Width = new GridLength(narrow ? 190 : 232);
            _root.Padding = narrow ? new Thickness(20, 20, 20, 88) : new Thickness(40, 28, 40, 88);
        };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _nav.SizeChanged += (_, _) => MarkSection(glide: false);
        var back = new Button
        {
            Content = Ui.H(8, Ui.Icon("\uE72B", 14, Theme.AccentText), new TextBlock { Text = T("Retour au coffre"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.AccentText, VerticalAlignment = VerticalAlignment.Center }),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
            Height = 34, MinHeight = 34, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(10, 12, 10, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
        };
        Ui.Paint(back, Theme.Transparent, Theme.Hover, Theme.AccentText);
        AutomationProperties.SetName(back, T("Retour au coffre"));
        back.Click += (_, _) => _shell.LeaveSettings();
        var navHost = new Grid();
        navHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        navHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        navHost.Children.Add(back);
        var navInner = new Grid { Children = { _mark, _nav } };
        Grid.SetRow(navInner, 1); navHost.Children.Add(navInner);
        var navScroll = new ScrollViewer { Content = navHost, BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 0, 1, 0) };
        g.Children.Add(SlimScroll.Wrap(navScroll));
        var content = _scroll = new ScrollViewer { Content = new Grid { Children = { _root } } }; // la grille garde la page centrée dans une fenêtre large
        Grid.SetColumn(content, 1); g.Children.Add(SlimScroll.Wrap(content));
        Content = g;
        // Plus d'entrée en cascade des cartes (0.4.2) : elle se rejouait à chaque action (bouton, interrupteur) qui
        // reconstruit la rubrique, et tout le contenu sautait. Seul le changement de rubrique fait un fondu (ShowSection).
        Build();
        WatchSyncFolders();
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
        if (_active && heading) { var h = Ui.Heading(title); h.Margin = new Thickness(0, 0, 0, 14); _root.Children.Add(h); }
    }

    private void Row(string title, string? desc, FrameworkElement control)
    {
        if (!_active) return;
        if (_group == null) NewGroup();
        _group!.Children.Add(Ui.SettingRow(title, desc, control));
    }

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
                Content = Ui.H(12, text, copyIcon), MinHeight = 32, Padding = new Thickness(14, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(1),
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

    /// <summary>Nouveau groupe de lignes, précédé d'un trait fin.</summary>
    private void NewGroup()
    {
        _group = Ui.Group();
        _root.Children.Add(_group);
    }

    /// <summary>Après construction : séparateurs et menu des rubriques.</summary>
    private void Finish()
    {
        if (_current != null) _pages[_current] = [.. _root.Children];
        BuildNav();
    }

    /// <summary>Rubrique ouverte : son nom en gras, icône accentuée et surbrillance Fluent 2.</summary>
    private void MarkSection(bool glide)
    {
        foreach (var (name, (_, label, icon)) in _links)
        {
            var selected = name == _current;
            label.FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            icon.Foreground = selected ? Theme.AccentText : Theme.Muted;
        }
        if (_current == null || !_links.TryGetValue(_current, out var on) || on.Button.ActualHeight == 0) return;
        var (from, to) = (_mark.Margin.Top, (double)on.Button.ActualOffset.Y);
        var moves = glide && _mark.Visibility == Visibility.Visible && from != to;
        _mark.Margin = new Thickness(10, to, 10, 0); _mark.Height = on.Button.ActualHeight; _mark.Visibility = Visibility.Visible;
        if (moves) Motion.Move(_mark, new System.Numerics.Vector3(0, (float)(from - to), 0));
        else if (from != to) Motion.Put(_mark, default);
    }

    private void BuildNav()
    {
        // Mêmes rubriques : seule la capsule bouge, et le clavier garde sa place.
        if (_links.Count == _sections.Count && _sections.All(_links.ContainsKey)) { MarkSection(glide: true); return; }
        _nav.Children.Clear(); _links.Clear();
        string? lastGroup = null;
        foreach (var name in _sections.OrderBy(NavOrder))
        {
            var group = NavGroup(name);
            if (group != lastGroup)
            {
                if (group.Length == 0) _nav.Children.Add(new Border { Height = 1, Background = Theme.Hairline, Margin = new Thickness(12, 8, 12, 6) });
                else _nav.Children.Add(new TextBlock { Text = group, FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(12, lastGroup == null ? 0 : 14, 0, 4) });
                lastGroup = group;
            }
            var icon = Ui.Icon(NavIcon(name), 16, name == _current ? Theme.AccentText : Theme.Muted);
            icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center;
            var label = new TextBlock { Text = name, FontSize = Theme.NavText, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var inner = new Grid { ColumnSpacing = 12 };
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.Children.Add(icon);
            Grid.SetColumn(label, 1); inner.Children.Add(label);
            var b = new Button
            {
                Content = inner, Height = Theme.NavItemHeight, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(12, 0, 10, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            };
            Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
            AutomationProperties.SetName(b, name);
            var target = name;
            b.Click += (_, _) => ShowSection(target);
            _nav.Children.Add(b); _links[name] = (b, label, icon);
        }
        MarkSection(glide: false);
    }

    // Quotidien d'abord : Sécurité, Navigateur, Données, Préférences. Mode voyage, clés SSH et journal plus bas.
    private static readonly string[][] NavGroups =
    [
        ["Sécurité", "Confidentialité", "Accès d'urgence"],
        ["Navigateur", "Clés d'accès"],
        ["Synchronisation", "Sauvegardes", "Importer et exporter"],
        ["Générateur", "Apparence", "À propos"],
        ["Mode voyage", "Clés SSH", "Journal d'activité"],
    ];

    private static int NavOrder(string section)
    {
        for (var g = 0; g < NavGroups.Length; g++)
        {
            var i = Array.FindIndex(NavGroups[g], n => T(n) == section);
            if (i >= 0) return g * 100 + i;
        }
        return 390;
    }

    private static string NavGroup(string section) => NavOrder(section) switch
    {
        < 100 => T("Sécurité"),
        < 200 => T("Navigateur"),
        < 300 => T("Données"),
        < 400 => T("Préférences"),
        _ => T("Avancé"),
    };

    /// <summary>Icône d'une rubrique.</summary>
    internal static string NavIcon(string section) => Sections().FirstOrDefault(s => s.Name == section).Glyph ?? "\uE713";

    /// <summary>Rubriques des réglages (nom et icône) ; aussi proposées par la recherche du haut (0.1.9).</summary>
    internal static (string Name, string Glyph)[] Sections()
    {
        return new (string Name, string Glyph)[]
        {
            (T("Sécurité"), "\uE72E"), (T("Clés d'accès"), "\uE8D7"), (T("Confidentialité"), "\uED1A"), (T("Navigateur"), "\uE774"),
            (T("Mode voyage"), "\uE709"), (T("Synchronisation"), "\uE895"), (T("Sauvegardes"), "\uE74E"),
            (T("Importer et exporter"), "\uE896"), (T("Accès d'urgence"), "\uEA18"),
            (T("Clés SSH"), "\uE756"), (T("Journal d'activité"), "\uE81C"),
            (T("Générateur"), "\uE72C"), (T("Apparence"), "\uE790"), (T("À propos"), "\uE946"),
        };
    }

    /// <summary>Ouvre une rubrique : depuis la mémoire si elle a déjà été affichée, sinon en la construisant.</summary>
    private void ShowSection(string name)
    {
        var changed = _current != name;
        var down = _current == null || NavOrder(name) >= NavOrder(_current);
        _current = name;
        if (_pages.TryGetValue(name, out var page))
        {
            _root.Children.Clear();
            foreach (var e in page) _root.Children.Add(e);
            BuildNav();
        }
        else Build();
        if (!changed) return;
        _scroll.ChangeView(null, 0, null, true);
        // Les lignes arrivent l'une après l'autre (1.0.1), du côté où va la capsule.
        var at = 0;
        foreach (var line in _root.Children.SelectMany(e => e is StackPanel { Children.Count: > 1 } group ? group.Children : Enumerable.Repeat(e, 1)))
            if (line.Opacity == 1) Motion.Enter(line, 260, down ? 16 : -16, Math.Min(at++, 9) * 24);
    }

    /// <summary>Reconstruit la rubrique ouverte (après une action qui change son contenu).</summary>
    private void Build()
    {
        if (_current != null) _pages.Remove(_current);
        _root.Children.Clear(); _sections.Clear();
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
            Ui.Button(T("Changer…"), () => _host.Run(ChangePasswordAsync())));
        Row(T("Kit d'urgence"), S.HasRecovery ? T("Créer une nouvelle clé de récupération désactive l'ancienne.") : T("Aucune clé de récupération. Crée ton kit d'urgence."),
            Ui.Button(S.HasRecovery ? T("Nouveau kit…") : T("Créer le kit…"), () => _host.Run(KitAsync()), accent: !S.HasRecovery));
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
            Row(T("Gestionnaire de clés d'accès de Windows"), T("Nécessite Windows 11 avec la mise à jour de novembre 2025 ou plus récente."), Ui.Text(T("Non disponible"), 13, muted: true));
        else if (!Updates.IsPackaged)
            Row(T("Gestionnaire de clés d'accès de Windows"), T("Windows le réserve à asukey installé, depuis le Microsoft Store ou avec l'installateur."), Ui.Text(T("Non disponible"), 13, muted: true));
        else
        {
            Row(T("Gestionnaire de clés d'accès de Windows"),
                T("Enregistre et utilise les clés d'accès des sites et des applications dans asukey, avec Windows Hello, sans l'extension."),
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
                            await Dialogs.ErrorAsync(T("Windows a refusé asukey comme gestionnaire de clés d'accès : {0}", error));
                        }
                        else PasskeyProvider.OpenWindowsSettings();
                    }
                    else _host.Passkeys.Stop(unregister: true);
                    Build();
                }));
            if (st.PasskeyProvider)
                Row(T("Choisir asukey dans Windows"),
                    PasskeyProvider.EnabledInWindows() ? T("asukey est activé dans les Paramètres de Windows.") : T("Active asukey dans Paramètres › Comptes › Clés d'accès › Options avancées."),
                    Ui.Button(T("Ouvrir les Paramètres"), PasskeyProvider.OpenWindowsSettings));
        }

        /* ---------- Navigateur ---------- */
        Section(T("Navigateur"));
        Row(T("Installer l'extension"), T("Remplissage automatique dans Chrome, Edge, Brave et Firefox."),
            Ui.Button(T("Installer…"), () => _host.Run(ExtensionsDialog.ShowAsync(_host)), accent: true));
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
            Row(T("Mode voyage activé"), T("Depuis le {0}, {1} et {2} sont hors de cet ordinateur. Sauvegardes automatiques suspendues.", Ui.Date(trip.Since), Ui.VaultCount(trip.Vaults.Count), Ui.ItemCount(trip.Items)),
                Ui.Button(T("Désactiver…"), () => _host.Run(TravelOffAsync()), accent: true));
        }
        else
        {
            var plan = Travel.Preview(S);
            Row(T("Mode voyage"), T("Retire de cet ordinateur les coffres qui ne sont pas « sûrs pour le voyage ». Ils sont placés dans une archive chiffrée que tu gardes ailleurs, puis réintégrés au retour."),
                Ui.Button(T("Activer…"), () => _host.Run(TravelOnAsync())));
            Row(T("Coffres conservés"), plan.Keeping.Count > 0 ? string.Join(", ", plan.Keeping) : T("Aucun. Active « Sûr pour le voyage » dans un coffre (clic droit › Gérer le coffre…)."), new Border());
            Row(T("Coffres retirés"), plan.Leaving.Count > 0 ? $"{string.Join(", ", plan.Leaving.Select(v => v.Name))} · {Ui.ItemCount(plan.Items)}, {Ui.AttachmentCount(plan.Attachments)}" : T("Aucun"), new Border());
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
            Ui.Button(T("Restaurer…"), () => _host.Run(RestoreAsync()))));

        /* ---------- Importer et exporter ---------- */
        Section(T("Importer et exporter"));
        var importMenu = ImportFlow.Menu(() => _host.Session);
        Row(T("Importer"), T("Depuis un autre gestionnaire de mots de passe ou un navigateur."), new DropDownButton { Content = T("Importer depuis…"), Flyout = importMenu });
        if (S.Policy.AllowPlainExport) Row(T("Exporter en CSV"), T("Fichier NON chiffré, à supprimer après usage."), Ui.Button(T("Exporter…"), () => _host.Run(ExportAsync())));

        /* ---------- Accès d'urgence (0.1.1) ---------- */
        if (S.Policy.AllowSharing)
        {
            Section(T("Accès d'urgence"));
            Row(T("Contact de confiance"), T("Crée un fichier d'accès d'urgence pour un proche. Lui seul pourra ouvrir une copie de ton coffre, avec son propre asukey. Il reste valable tant que tu ne recrées pas ton coffre."),
                Ui.Button(T("Ajouter…"), () => _host.Run(EmergencyGrantAsync())));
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
                Ui.Button(T("Ouvrir…"), () => _host.Run(EmergencyOpenAsync())));
        }

        /* ---------- SSH ---------- */
        Section(T("Clés SSH"));
        Row(T("Agent SSH"), T("Remplace l'agent OpenSSH de Windows. git et ssh utilisent les clés du coffre, sans fichier sur le disque."),
            Ui.Toggle(st.SshAgent, v => { st.SshAgent = v; Save(); _host.StartSsh(); }));
        Row(T("Demander l'autorisation à chaque utilisation"), null, Ui.Toggle(st.SshConfirmEachUse, v => { st.SshConfirmEachUse = v; Save(); }));
        Row(T("Clés"), Plural(_host.SshKeys().Count, "{0} clé dans le coffre.", "{0} clés dans le coffre."), Ui.H(8,
            Ui.Button(T("Nouvelle clé"), () => _host.Run(_shell.NewItemAsync(Categories.SshKey))),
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
                Padding = new Thickness(0, 7, 0, 7), BorderBrush = Theme.Hairline, BorderThickness = new Thickness(0, 1, 0, 0),
                Children = { Ui.Text($"{Ui.Date(a.T)} · {AuditLabel(a.A)}{(a.Title != null ? " · " + a.Title : "")}{(a.D != null ? " · " + a.D : "")} · {a.Dev}", 12, wrap: false) },
            });
        if (_active)
        {
            _root.Children.Add(Ui.V(12, Ui.Text(T("{0} événements enregistrés (5 000 au maximum)", S.Data.Audit.Count), 14, muted: true),
                Ui.Button(T("Exporter le journal (CSV)…"), () => _host.Run(ExportAuditAsync()))));
            audit.Margin = new Thickness(0, 16, 0, 0);
            _root.Children.Add(audit);
        }

        /* ---------- Apparence ---------- */
        /* ---------- Générateur (0.0.6) ---------- */
        Section(T("Générateur"));
        Row(T("Mots de passe"), T("Réglage utilisé par le bouton Générer et par l'extension."), Ui.Button(T("Personnaliser…"), async () =>
        {
            if (await Dialogs.GeneratorAsync(st.Generator, o => { st.Generator = o; Save(); }) != null) _host.Notify(T("Préférences du générateur enregistrées."));
        }));
        Row(T("Noms d'utilisateur"), T("Proposés à la création d'un compte."),
            Ui.Combo(new[] { ("words", T("Deux mots et un nombre")), ("random", T("Caractères aléatoires")), ("alias", T("Alias de mon e-mail")), ("service", T("Alias du service d'e-mail")) }, st.UsernameMode, v => { st.UsernameMode = v; Save(); }));
        var alias = new TextBox { Text = st.AliasEmail, PlaceholderText = T("prenom@exemple.fr"), Width = 260 };
        alias.LostFocus += (_, _) => { st.AliasEmail = alias.Text.Trim(); Save(); };
        Row(T("Adresse de base des alias"), T("Crée des adresses « prenom+site@exemple.fr ». Les messages arrivent dans ta boîte et tu sais quel site a divulgué ton adresse."), alias);
        BuildAliasSettings(st);

        Section(T("Apparence"));
        BuildAppearance(st);
        Row(T("Langue"), T("Appliquée au prochain démarrage."), Ui.Combo(Languages.Select(l => (l.Code, l.Name)), Language, v => { st.Language = v; Save(); _host.Notify(T("Redémarre asukey pour changer de langue.")); }));
        var hotkey = new TextBox { Text = TrayIcon.Shortcut(st.QuickAccessHotKey), Width = 200 };
        AutomationProperties.SetName(hotkey, T("Raccourci de la recherche rapide"));
        hotkey.LostFocus += (_, _) =>
        {
            if (Asukey.Core.Tools.HotKeyText.Normalize(hotkey.Text) is { } keys) { st.QuickAccessHotKey = keys; Save(); _window.RegisterHotKey(); _window.RefreshTray(); }
            hotkey.Text = TrayIcon.Shortcut(st.QuickAccessHotKey);
        };
        var suki = st.HasSuki;
        Row(suki ? T("Raccourci pour appeler Suki") : T("Raccourci de la recherche rapide"), T("Depuis n'importe quelle application : un mot de passe, un code, une fiche à ajouter."), hotkey);
        Row(T("Icône près de l'heure"), T("Fermer la fenêtre laisse alors asukey ouverte, et le verrouillage automatique continue."), Ui.Toggle(st.TrayIcon, v => { st.TrayIcon = v; Save(); _window.RefreshTray(); }));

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
        "pw_change_start" => T("Changement de mot de passe commencé"), "pw_change_cancel" => T("Changement de mot de passe abandonné"), "conflict_resolve" => T("Conflit de synchronisation réglé"), _ => a,
    };

    private async Task RestoreAsync()
    {
        var zip = await Ui.PickOpenAsync(".zip");
        if (zip == null) return;
        try { Backups.Verify(zip); }
        catch (Exception e) when (e is VaultException or IOException or InvalidDataException) { await Dialogs.ErrorAsync(T("Sauvegarde illisible : {0}", e.Message)); return; }
        if (!await Dialogs.ConfirmAsync(null, T("Restaurer cette sauvegarde ?"), T("Le coffre actuel est conservé (.avant-restauration) et asukey se verrouille. Déverrouille avec le mot de passe en vigueur lors de la sauvegarde."), T("Restaurer"), true)) return;
        var session = S;
        var path = session.FilePath;
        _host.Lock();
        // Le dernier enregistrement d'abord (1.0.1) : écrit après la restauration, il y remettait le coffre d'avant.
        await _host.WhenLockFinished;
        _host.ForgetSeen(session); // sauvegarde plus ancienne, restaurée volontairement : pas d'alerte au déverrouillage (0.1.5)
        try { Backups.Restore(zip, path); }
        catch (Exception e) when (e is VaultException or IOException or UnauthorizedAccessException or InvalidDataException) { await Dialogs.ErrorAsync(T("La sauvegarde n'a pas pu être restaurée. {0}", SaveErrors.Explain(e))); }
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
