using System.Text;
using Asukey.App.Services;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Sharing;
using Asukey.Core.Ssh;
using Asukey.Core.Sync;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Actions des réglages qui ouvrent des fenêtres (mot de passe, kit, partage, accès d'urgence, développeurs, voyage).</summary>
public sealed partial class SettingsView : UserControl
{
    /* ---------- Synchronisation (0.1.5.1) ----------
     * Connexion directe (OneDrive, Google Drive) : Coffre envoie lui-même le coffre chiffré, rien à installer.
     * Via l'application du service (OneDrive, Dropbox, Google Drive, iCloud, pCloud) : le coffre est placé dans un
     * dossier que l'application synchronise. */
    private static readonly (string Name, string Install)[] CloudServices =
    [
        ("OneDrive", "https://www.microsoft.com/microsoft-365/onedrive/download"),
        ("Dropbox", "https://www.dropbox.com/install"),
        ("Google Drive", "https://www.google.com/drive/download/"),
        ("iCloud Drive", "https://apps.microsoft.com/search?query=iCloud"),
        ("pCloud", "https://www.pcloud.com/download-free-online-cloud-file-storage.html"),
        ("WebDAV", ""),
    ];
    private static readonly string[] DirectServices = ["onedrive", "gdrive", "dropbox", "webdav"];

    /// <summary>Services proposés (0.1.9 ; Dropbox et WebDAV en 0.3.1) ; les autres restent affichés s'ils sont déjà utilisés.</summary>
    private static readonly string[] OfferedServices = ["OneDrive", "Google Drive", "Dropbox", "WebDAV"];

    /// <summary>Ligne avec la tuile du service à la place du titre seul.</summary>
    private void ServiceRow(string name, string desc, FrameworkElement action, string glyph = "\uE753")
    {
        if (!_active) return;
        if (_group == null) NewGroup();
        var row = Ui.SettingRow(name, desc, action);
        // Logo dans sa propre colonne : le nom et la description restent alignés (1.0.0).
        if (row.Children.OfType<StackPanel>().FirstOrDefault() is { } texts)
        {
            row.Children.Remove(texts);
            var tile = ServiceLogo.Tile(name, 32, glyph);
            var lead = new Grid { ColumnSpacing = 12 };
            lead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            lead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var column = Grid.GetColumn(texts); Grid.SetColumn(texts, 1);
            lead.Children.Add(tile); lead.Children.Add(texts);
            Grid.SetColumn(lead, column); row.Children.Add(lead);
        }
        AutomationProperties.SetName(action, name);
        _group!.Children.Add(row);
    }

    private void SubTitle(string text)
    {
        if (!_active) return;
        SubHeading(text);
        _group = null;
    }

    private void BuildSync()
    {
        var link = _host.Cloud.Link;
        var desktop = SyncFolders.ProviderOf(S.FilePath);
        // Bandeau d'état (0.1.9) : service utilisé, compte, dernière synchronisation, puis la marche à suivre.
        if (_active)
        {
            var current = link != null ? CloudApps.Name(link.Provider) : desktop;
            var hero = new Grid { ColumnSpacing = 16 };
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tile = current != null ? ServiceLogo.Tile(current, 44) : ServiceLogo.Tile("", 44, "\uE895");
            tile.VerticalAlignment = VerticalAlignment.Top;
            hero.Children.Add(tile);
            var when = link?.LastSync is { } t ? t.ToLocalTime().ToString("d MMM, HH:mm", Culture) : null;
            var title = current == null ? T("Pas encore synchronisé")
                : link != null ? T("Synchronisé avec {0}", current) : T("Synchronisé par l'application {0}", current);
            // Par sécurité (0.2.1), l'adresse e-mail du compte cloud n'est jamais affichée : quelqu'un qui regarde l'écran
            // n'apprend pas où se trouve le coffre.
            var detail = link != null ? (when != null ? T("Dernière synchronisation : {0}", when) : T("Pas encore synchronisé"))
                : desktop != null ? (Path.GetDirectoryName(S.FilePath) ?? "")
                : T("Le service ne reçoit que ton coffre chiffré, jamais ton mot de passe maître.");
            var texts = Ui.V(4, Ui.Text(title, 17, bold: true), Ui.Text(detail, 13, muted: true));
            if (link?.LastError is { } err) { var e = Ui.Text(err, 12.5); e.Foreground = Theme.Bad; texts.Children.Add(e); }
            // Actions visibles (0.1.9) : synchroniser, et se déconnecter sans passer par le menu ⋯.
            if (link != null)
            {
                var actions = Ui.H(8,
                    Ui.Button(T("Synchroniser maintenant"), async () => { await _host.Cloud.SyncNowAsync(); Build(); }, accent: true),
                    Ui.Button(T("Se déconnecter de {0}", current!), () => _host.Run(DisconnectCloudAsync(current!))));
                actions.Margin = new Thickness(0, 8, 0, 0);
                texts.Children.Add(actions);
            }
            else if (desktop != null)
            {
                var local = Path.GetDirectoryName(AppSettings.DefaultVaultPath)!;
                var stop = Ui.Button(T("Arrêter la synchronisation…"), () => _host.Run(MoveVaultAsync(local)));
                stop.Margin = new Thickness(0, 8, 0, 0); stop.HorizontalAlignment = HorizontalAlignment.Left;
                texts.Children.Add(stop);
            }
            Grid.SetColumn(texts, 1); hero.Children.Add(texts);
            if (current != null)
            {
                var chip = Ui.Chip(T("Synchronisé"), glyph: "\uE73E"); chip.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(chip, 2); hero.Children.Add(chip);
            }
            hero.Margin = new Thickness(0, 6, 0, 4);
            _root.Children.Add(hero);
        }

        // Un seul bloc, une ligne par service (0.1.8) : connexion directe quand asukey la propose, sinon l'application
        // du service installée sur ce PC ; le reste dans le menu ⋯ de la ligne.
        SubTitle(T("Services"));
        if (!_active) return;
        var roots = SyncFolders.Roots().ToList();
        _syncSeen = SyncFolders.Snapshot(roots);
        string? DirectId(string name) => DirectServices.FirstOrDefault(id => CloudApps.Name(id) == name);
        foreach (var (name, install) in CloudServices)
        {
            // Pour l'instant : OneDrive et Google Drive ; un autre service reste affiché s'il est déjà utilisé.
            if (!OfferedServices.Contains(name) && desktop != name && (link == null || CloudApps.Name(link.Provider) != name)) continue;
            var id = DirectId(name);
            var direct = id != null && CloudApps.Configured(id);
            var root = roots.FirstOrDefault(r => r.Name == name).Path;
            // Dossier « Coffre » d'avant le renommage s'il existe déjà, sinon « asukey ».
            var target = root == null ? null : Directory.Exists(Path.Combine(root, "Coffre")) ? Path.Combine(root, "Coffre") : Path.Combine(root, "asukey");
            var svc = name;
            var more = new MenuFlyout();
            void MoreItem(string text, Action a) { var mi = new MenuFlyoutItem { Text = text }; mi.Click += (_, _) => a(); more.Items.Add(mi); }
            FrameworkElement WithMore(FrameworkElement main) => more.Items.Count == 0 ? main : Ui.H(6, main,
                new Button { Content = Ui.Icon("\uE712", 14), Flyout = more, MinHeight = 32, MinWidth = 36, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl });

            if (id != null && link?.Provider == id)
            {
                var when = link.LastSync is { } t ? t.ToLocalTime().ToString("d MMM, HH:mm", Culture) : T("jamais");
                var desc = T("Dossier « {0} » · synchronisé : {1}", link.FolderPath, when) + (link.LastError is { } err ? "\n" + err : "");
                MoreItem(T("Changer de dossier…"), () => _host.Run(ChangeCloudFolderAsync(id)));
                ServiceRow(name, desc, WithMore(Ui.Button(T("Se déconnecter"), () => _host.Run(DisconnectCloudAsync(name)))));
                continue;
            }
            if (desktop == name)
            {
                ServiceRow(name, T("Synchronisé par l'application {0} : {1}", name, Path.GetDirectoryName(S.FilePath) ?? root ?? ""),
                    Ui.Button(T("Afficher le dossier"), () => _ = Windows.System.Launcher.LaunchFolderPathAsync(Path.GetDirectoryName(S.FilePath)!)));
                continue;
            }

            var free = link == null && desktop == null; // aucun service encore choisi : bouton principal en couleur
            FrameworkElement action;
            string text;
            if (direct)
            {
                text = id == "webdav" ? T("Nextcloud, kDrive, pCloud, Koofr, NAS Synology ou QNAP : avec l'adresse WebDAV de ton service.")
                    : T("Connexion directe, sans application à installer.");
                action = Ui.Button(T("Se connecter…"), async () =>
                {
                    if (link != null && !await Dialogs.ConfirmAsync(null, T("Remplacer {0} ?", CloudApps.Name(link.Provider)), T("Ton coffre ne sera plus synchronisé avec {0}.", CloudApps.Name(link.Provider)), T("Continuer"))) return;
                    await CloudDialogs.ConnectAsync(_host, id!, newDevice: false);
                    Build();
                }, accent: free);
                if (root != null)
                {
                    MoreItem(T("Utiliser plutôt l'application {0}", name), () => _host.Run(MoveVaultAsync(target, svc)));
                    MoreItem(T("Choisir le dossier…"), () => _host.Run(PickDesktopFolderAsync(svc, root)));
                }
            }
            else if (root != null)
            {
                text = File.Exists(Path.Combine(target!, Path.GetFileName(S.FilePath)))
                    ? T("Avec l'application {0} de ce PC. Coffre trouvé : {1}", name, target!)
                    : T("Par l'application {0} de ce PC, dans {1}", name, target!);
                action = Ui.Button(T("Synchroniser"), () => _host.Run(MoveVaultAsync(target, svc)), accent: free);
                MoreItem(T("Choisir le dossier…"), () => _host.Run(PickDesktopFolderAsync(svc, root)));
            }
            else if (name == "Google Drive" && SyncFolders.GoogleDriveExe is { } exe)
            {
                // Installée, mais « Mon Drive » reste introuvable (1.0.1) : pas encore connectée, ou fermée.
                text = T("{0} est installé, mais son dossier est introuvable. Ouvre {0} et connecte-toi : asukey le trouvera tout seul.", name);
                action = Ui.Button(T("Ouvrir {0}", name), () => _host.Run(OpenProgramAsync(exe)), accent: free);
                MoreItem(T("Choisir le dossier…"), () => _host.Run(MoveVaultAsync(null, svc)));
            }
            else
            {
                text = name == "iCloud Drive"
                    ? T("Nécessite iCloud pour Windows.")
                    : id != null
                        ? T("Nécessite l'application {0}.", name)
                        : T("Installe l'application {0}, puis reviens ici.", name);
                action = Ui.Button(T("Installer l'application…"), () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(install)));
            }
            ServiceRow(name, text, WithMore(action), name == "WebDAV" ? "\uE774" : "\uE753");
        }
        Row(T("Autre dossier"), T("Syncthing, NAS ou tout autre dossier synchronisé sur ce PC."),
            Ui.Button(T("Choisir un dossier…"), () => _host.Run(MoveVaultAsync())));
        // Sans cloud (1.0.2) : en plus ou à la place d'un service.
        SubTitle(T("Directement entre tes appareils"));
        var direct = _host.Settings.DirectSync;
        Row(T("Synchroniser par le réseau local"), T("Tes appareils s'envoient le coffre chiffré en direct, sans cloud ni serveur. Ils doivent être sur le même réseau, avec asukey ouvert et déverrouillé."),
            Ui.Toggle(direct, on => { _host.SetDirectSync(on); Build(); }));
        if (direct)
        {
            Row(T("Nouvel appareil"), T("Il reçoit une copie de ton coffre avec un code à usage unique."),
                Ui.Button(T("Ajouter un appareil…"), () => _host.Run(PairDialog.ShowAsync(_host))));
            var seen = _host.Direct?.Devices.OrderBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase).ToList() ?? [];
            foreach (var (name, at) in seen)
                Row(name.Length > 0 ? name : T("Appareil sans nom"), T("À jour à {0}", at.ToLocalTime().ToString("t", Culture)), new Border());
            if (seen.Count == 0) Row(T("Appareils synchronisés"), T("Aucun pour l'instant depuis l'ouverture du coffre."), new Border());
            if (_host.DirectError is { } why) Row(T("Dernier essai"), why, new Border());
        }
        SubTitle(T("Fichier du coffre"));
        Row(T("Sur ce PC"), S.FilePath + (S.MergedConflicts > 0 ? " · " + Plural(S.MergedConflicts, "{0} copie en conflit fusionnée", "{0} copies en conflit fusionnées") : ""), new Border());
    }

    private string? _syncSeen;
    private bool _syncChecking;

    /// <summary>
    /// Tant que la rubrique Synchronisation est affichée, un service installé ou connecté entre-temps apparaît tout seul (1.0.1).
    /// La recherche se fait hors de l'interface : un lecteur réseau peut mettre du temps à répondre.
    /// </summary>
    private void WatchSyncFolders()
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(3);
        timer.Tick += async (_, _) =>
        {
            if (_syncChecking || _current != T("Synchronisation") || _host.Session == null) return;
            _syncChecking = true;
            try
            {
                var now = await Task.Run(() => SyncFolders.Snapshot(SyncFolders.Roots()));
                if (timer.IsRunning && now != _syncSeen && _current == T("Synchronisation") && _host.Session != null) Build();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // lecteur débranché pendant la recherche
            finally { _syncChecking = false; }
        };
        // Une seule reconstruction quand la liste change vraiment : pas de sursaut à chaque échange.
        string Shown() => string.Join('|', _host.Direct?.Devices.Keys.Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>()) + _host.DirectError;
        var shown = "";
        void Direct() { if (Shown() is var now && now != shown && _current == T("Synchronisation") && _host.Session != null) { shown = now; Build(); } }
        Loaded += (_, _) => { timer.Start(); shown = Shown(); _host.DirectChanged += Direct; };
        Unloaded += (_, _) => { timer.Stop(); _host.DirectChanged -= Direct; };
    }

    private static async Task OpenProgramAsync(string exe)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { await Dialogs.ErrorAsync(e.Message); }
    }

    /// <summary>Déconnexion du service (0.1.9) : jetons oubliés, coffre gardé sur ce PC et dans le cloud.</summary>
    private async Task DisconnectCloudAsync(string name)
    {
        if (!await Dialogs.ConfirmAsync(null, T("Déconnecter {0} ?", name), T("Ton coffre reste sur ce PC et sur {0}, mais n'est plus synchronisé. Les autres appareils gardent la version du cloud.", name), T("Déconnecter"))) return;
        _host.Cloud.SetLink(null);
        Diagnostics.Log($"Cloud : déconnecté de {name}");
        Build();
    }

    /// <summary>Choix d'un sous-dossier dans le dossier synchronisé de l'application (OneDrive, pCloud Drive…).</summary>
    private async Task PickDesktopFolderAsync(string service, string root)
    {
        static Task<IReadOnlyList<Asukey.Core.Sync.CloudItem>> ListDir(string? dir) => Task.Run<IReadOnlyList<Asukey.Core.Sync.CloudItem>>(() =>
        // Liste concrète (0.3.1) : une expression de collection vers IReadOnlyList déclenchait l'avertissement CsWinRT1032.
        new List<Asukey.Core.Sync.CloudItem>(
            new DirectoryInfo(dir!).EnumerateDirectories().Where(d => !d.Attributes.HasFlag(FileAttributes.Hidden)).Select(d => new Asukey.Core.Sync.CloudItem(d.FullName, d.Name, true, "", d.LastWriteTimeUtc, 0))
            .Concat(new DirectoryInfo(dir!).EnumerateFiles("*.vault").Select(f => new Asukey.Core.Sync.CloudItem(f.FullName, f.Name, false, "", f.LastWriteTimeUtc, f.Length)))));
        static Task<Asukey.Core.Sync.CloudItem> CreateDir(string? dir, string name)
        {
            var d = Directory.CreateDirectory(Path.Combine(dir!, name));
            return Task.FromResult(new Asukey.Core.Sync.CloudItem(d.FullName, d.Name, true, "", DateTime.UtcNow, 0));
        }
        var browser = new FolderBrowser(service, root, Path.GetFileName(S.FilePath), ListDir, CreateDir);
        var d = new ContentDialog { Title = T("Dossier de synchronisation ({0})", service), Content = browser, PrimaryButtonText = T("Choisir ce dossier"), CloseButtonText = T("Annuler") };
        if (await Dialogs.ShowAsync(d) != ContentDialogResult.Primary) return;
        await MoveVaultAsync(browser.CurrentId, service);
    }

    private async Task ChangeCloudFolderAsync(string provider)
    {
        // Nouveau dossier : reconnexion (le jeton du compte est réutilisé par le service s'il est encore ouvert dans le navigateur).
        _host.Cloud.SetLink(null);
        await CloudDialogs.ConnectAsync(_host, provider, newDevice: false);
        Build();
    }

    private async Task MoveVaultAsync(string? folder = null, string? service = null)
    {
        folder ??= await Ui.PickFolderAsync();
        if (folder == null) return;
        var existing = Path.Combine(folder, Path.GetFileName(S.FilePath));
        if (File.Exists(existing))
        {
            // Coffre déjà synchronisé depuis un autre appareil : on l'ouvre plutôt que de le remplacer.
            var d = new ContentDialog
            {
                Title = T("Un coffre existe déjà ici"),
                Content = Ui.Text(T("« {0} » (modifié le {1}) vient sans doute de ton autre appareil. Ouvre-le à la place du coffre de ce PC, qui reste dans {2}.",
                    existing, File.GetLastWriteTime(existing).ToString("d MMMM yyyy, HH:mm", Culture), S.FilePath)),
                PrimaryButtonText = T("Ouvrir ce coffre"), CloseButtonText = T("Annuler"),
            };
            if (await Dialogs.ShowAsync(d) != ContentDialogResult.Primary) return;
            _host.Settings.VaultPath = existing; _host.SaveSettings();
            _host.Lock();
            return;
        }
        if (_host.Cloud.Link is { } direct && !await Dialogs.ConfirmAsync(null, T("Arrêter la connexion directe ?"), T("Ton coffre est synchronisé avec {0}. Le déplacer dans un dossier synchronisé arrête cette connexion.", Asukey.Core.Sync.CloudApps.Name(direct.Provider)), T("Continuer"))) return;
        if (!await Dialogs.ConfirmAsync(null, service != null ? T("Synchroniser avec {0}", service) : T("Déplacer le coffre"),
            T("asukey va se verrouiller et copier le coffre et ses pièces jointes dans « {0} ». L'ancien fichier est renommé en « .deplace » : supprime-le quand tout fonctionne. Sur tes autres appareils, choisis « Ouvrir un autre coffre… » sur l'écran de verrouillage.", folder),
            service != null ? T("Synchroniser") : T("Déplacer"))) return;
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Dialogs.ErrorAsync(e.Message); return; }
        _host.Cloud.SetLink(null);
        var current = S.FilePath;
        _host.Lock();
        try
        {
            await _host.WhenLockFinished; // le dernier enregistrement d'abord : sinon il recrée le fichier qu'on déplace (1.0.1)
            _host.Settings.VaultPath = VaultSession.MoveVaultTo(current, folder);
            _host.SaveSettings();
            _host.Notify(T("Coffre déplacé dans {0}", folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException)
        {
            _host.NotifyError(e.Message);
        }
    }

    private async Task ChangePasswordAsync()
    {
        var cur = new PasswordBox { Header = T("Mot de passe actuel"), Visibility = S.MustChangePassword ? Visibility.Collapsed : Visibility.Visible };
        var n1 = new PasswordBox { Header = T("Nouveau mot de passe") };
        var n2 = new PasswordBox { Header = T("Confirme le nouveau mot de passe") };
        var err = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var d = new ContentDialog { Title = T("Changer le mot de passe maître"), Content = Ui.V(10, cur, n1, n2, err), PrimaryButtonText = T("Changer"), CloseButtonText = T("Annuler") };
        d.PrimaryButtonClick += async (sender, e) =>
        {
            var def = e.GetDeferral();
            try
            {
                if (n1.Password != n2.Password) { err.Message = T("Les deux mots de passe ne correspondent pas."); err.IsOpen = true; e.Cancel = true; return; }
                await S.ChangePasswordAsync(cur.Password, n1.Password);
                _host.Settings.HelloPasswordCheckedAt = Asukey.Core.Model.Clock.Now(); _host.SaveSettings();
            }
            catch (VaultException ex) { err.Message = ex.Code == "PASSWORD" ? T("Mot de passe actuel incorrect.") : ex.Message; err.IsOpen = true; e.Cancel = true; }
            catch (Exception ex) when (SaveErrors.IsFileProblem(ex)) { err.Message = SaveErrors.Explain(ex); err.IsOpen = true; e.Cancel = true; }
            finally { def.Complete(); }
        };
        if (await Dialogs.ShowAsync(d) == ContentDialogResult.Primary) { _host.Notify(T("Mot de passe maître changé.")); Build(); }
    }

    private async Task<bool> ConfirmPasswordAsync(string title)
    {
        var pw = await Dialogs.PromptAsync(title, T("Confirme ton mot de passe maître"), secret: true, action: "Continuer");
        if (pw == null) return false;
        if (_host.Session is not { } session) return false;
        try { if (await session.VerifyPasswordAsync(pw)) return true; await Dialogs.ErrorAsync(T("Mot de passe incorrect.")); }
        catch (VaultException e) { await Dialogs.ErrorAsync(e.Message); }
        catch (ObjectDisposedException) { return false; }
        return false;
    }

    private async Task KitAsync(bool confirmed = false)
    {
        if (!confirmed && !await ConfirmPasswordAsync(T("Kit d'urgence"))) return;
        var file = await Ui.PickSaveAsync("asukey-kit-urgence", "PDF", ".pdf");
        if (file == null) return;
        if (_host.Session is not { } session) return;
        var code = await _host.VaultAsync(() => session.SetupRecovery());
        await File.WriteAllBytesAsync(file, EmergencyKit.Pdf(session.Data.Profile?.FullName ?? "", session.FilePath, code, DateTime.Now, session.SecretKeyForKit));
        await Dialogs.InfoAsync(T("Kit d'urgence créé"), T("Imprime le PDF, range-le en lieu sûr, puis supprime le fichier. L'ancienne clé de récupération ne fonctionne plus."));
        Build();
    }

    /* ---------- Accès d'urgence (0.1.1) ---------- */
    private async Task EmergencyGrantAsync()
    {
        var code = await Dialogs.PromptAsync(T("Contact de confiance"), T("Colle le code de partage de ton contact. Il le trouve dans Coffres partagés (menu du profil) › Mon code de partage."), action: "Continuer");
        if (string.IsNullOrWhiteSpace(code)) return;
        SharePerson who;
        try { who = ShareCrypto.ParseShareCode(code); }
        catch (ShareException) { await Dialogs.ErrorAsync(T("Code de partage non valide. Il doit commencer par COFFRE1-.")); return; }
        if (!await Dialogs.ConfirmAsync(null, T("Donner un accès d'urgence à {0} ?", who.Name),
            T("Vérifie avec {0}, de vive voix ou par téléphone, que son empreinte est : {1}. Le fichier contiendra une copie chiffrée de ton coffre actuel, sans les pièces jointes, que seul ce contact pourra ouvrir.", who.Name, who.Fingerprint), T("Créer le fichier"))) return;
        var note = await Dialogs.PromptAsync(T("Message pour {0}", who.Name), T("Facultatif : quand et comment utiliser cet accès."), action: "Continuer") ?? "";
        var path = await Ui.PickSaveAsync(T("Accès d'urgence pour {0}", who.Name), T("Accès d'urgence asukey"), ".coffre-secours");
        if (path == null) return;
        try
        {
            var emergency = await _host.VaultAsync(() => S.CreateEmergencyAccess(code, note));
            await File.WriteAllTextAsync(path, emergency);
            Build();
            await Dialogs.InfoAsync(T("Accès d'urgence créé"), T("Remets « {0} » à {1}. Le fichier est chiffré pour {1} seul. Pour l'utiliser : Réglages › Accès d'urgence › Ouvrir un accès d'urgence reçu.", Path.GetFileName(path), who.Name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException) { await Dialogs.ErrorAsync(e.Message); }
    }

    private async Task EmergencyOpenAsync()
    {
        var file = await Ui.PickOpenAsync(".coffre-secours");
        if (file == null) return;
        try
        {
            var text = await File.ReadAllTextAsync(file);
            var info = VaultSession.PeekEmergency(text);
            if (!await Dialogs.ConfirmAsync(null, T("Ouvrir le coffre de {0} ?", info.Owner),
                T("Accès créé le {0}. Empreinte du propriétaire : {1}.", Ui.Date(info.Created), info.OwnerFingerprint) + (info.Note.Length > 0 ? "\n\n« " + info.Note + " »" : "") + "\n\n" + T("asukey va créer une copie de ce coffre protégée par un nouveau mot de passe. Ton coffre reste accessible avec « Ouvrir un autre coffre… »."), T("Continuer"))) return;
            var dest = await Ui.PickSaveAsync(T("Coffre de {0}", info.Owner), T("Coffre"), ".vault");
            if (dest == null) return;
            if (File.Exists(dest)) File.Move(dest, dest + ".avant-secours", overwrite: true);
            var identity = S.Data.Identity!;
            var copy = await Task.Run(() => VaultSession.OpenEmergency(text, identity, dest, null, _host.Policy));
            while (true)
            {
                var next = await Dialogs.PromptAsync(T("Nouveau mot de passe"), T("Choisis le mot de passe qui protégera cette copie (au moins {0} caractères).", _host.Policy.MinMasterPasswordLength), secret: true, action: "Enregistrer");
                if (next == null) { copy.Dispose(); await Dialogs.InfoAsync(T("Copie non protégée"), T("Sans nouveau mot de passe, la copie s'ouvre uniquement avec celui du propriétaire. Supprime « {0} » si tu ne t'en sers pas.", dest)); return; }
                try { await copy.ChangePasswordAsync(null, next); break; }
                catch (VaultException e) { await Dialogs.ErrorAsync(e.Message); }
                catch (Exception e) when (SaveErrors.IsFileProblem(e)) { await Dialogs.ErrorAsync(SaveErrors.Explain(e)); }
            }
            _host.Lock();
            await _host.WhenLockFinished;
            _host.Settings.VaultPath = dest; _host.SaveSettings();
            _host.Opened(copy, viaPassword: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException) { await Dialogs.ErrorAsync(e.Message); }
    }

    /* ---------- Clé secrète (0.0.7) ---------- */
    private async Task SecretKeyAsync(bool enable)
    {
        var pw = await Dialogs.PromptAsync(enable ? T("Activer la clé secrète") : T("Désactiver la clé secrète"),
            enable ? T("Confirme ton mot de passe maître. La clé secrète créée sera demandée sur tout nouvel appareil : garde-la dans ton kit d'urgence.")
                   : T("Confirme ton mot de passe maître. Le coffre sera protégé uniquement par ce mot de passe."), secret: true, action: "Continuer");
        if (pw == null) return;
        try
        {
            if (!enable)
            {
                await S.DisableSecretKeyAsync(pw);
                _host.Notify(T("Clé secrète désactivée."));
                Build();
                return;
            }
            var key = await S.EnableSecretKeyAsync(pw);
            var text = new TextBlock { Text = key, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono,Consolas"), FontSize = 18, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap };
            var d = new ContentDialog
            {
                Title = T("Ta clé secrète"),
                Content = Ui.V(12,
                    Ui.Text(T("Mémorisée sur cet ordinateur, protégée par ton compte Windows. Elle sera demandée sur un nouvel appareil ou après une réinstallation de Windows.")),
                    text,
                    Ui.Text(T("Sans elle ni clé de récupération, le coffre ne pourra pas être ouvert ailleurs. Crée un nouveau kit d'urgence qui la contient."), 12, muted: true)),
                PrimaryButtonText = T("Créer le kit d'urgence…"), SecondaryButtonText = T("Copier"), CloseButtonText = T("Plus tard"),
            };
            var r = await Dialogs.ShowAsync(d);
            if (r == ContentDialogResult.Secondary) _host.Copy(key);
            if (r == ContentDialogResult.Primary) await KitAsync(confirmed: true);
            Build();
        }
        catch (VaultException e) { await Dialogs.ErrorAsync(e.Code == "PASSWORD" ? T("Mot de passe incorrect.") : e.Message); }
        catch (Exception e) when (SaveErrors.IsFileProblem(e)) { await Dialogs.ErrorAsync(SaveErrors.Explain(e)); }
    }

    /* ---------- Mode voyage (0.0.7) ---------- */
    private async Task TravelOnAsync()
    {
        var plan = Travel.Preview(S);
        if (plan.Keeping.Count == 0) { await Dialogs.InfoAsync(T("Mode voyage"), T("Marque d'abord un coffre comme « sûr pour le voyage » (clic droit sur le coffre › Gérer).")); return; }
        if (plan.Leaving.Count == 0) { await Dialogs.InfoAsync(T("Mode voyage"), T("Tous les coffres sont sûrs pour le voyage. Rien à retirer.")); return; }
        var backups = Backups.List(_host.Settings.BackupDirectoryFor(S.FilePath));
        var wipe = new CheckBox { Content = Plural(backups.Count, "Supprimer aussi la sauvegarde locale (elle contient tous les coffres)", "Supprimer aussi les {0} sauvegardes locales (elles contiennent tous les coffres)"), IsChecked = true, Visibility = backups.Count > 0 ? Visibility.Visible : Visibility.Collapsed };
        var ok = new ContentDialog
        {
            Title = T("Activer le Mode voyage ?"),
            Content = Ui.V(12,
                Ui.Text(T("Seront retirés de cet ordinateur : {0} ({1}, {2}).", string.Join(", ", plan.Leaving.Select(v => v.Name)), Ui.ItemCount(plan.Items), Ui.AttachmentCount(plan.Attachments))),
                Ui.Text(T("Restent disponibles : {0}.", string.Join(", ", plan.Keeping))),
                Ui.Text(T("Enregistre l'archive en dehors de cet ordinateur, par exemple sur une clé USB que tu laisses chez toi. Sans elle, les coffres retirés ne pourront pas être réintégrés. L'archive est chiffrée."), 12, muted: true),
                wipe),
            PrimaryButtonText = T("Choisir l'emplacement…"), CloseButtonText = T("Annuler"),
        };
        if (await Dialogs.ShowAsync(ok) != ContentDialogResult.Primary) return;
        if (!await ConfirmPasswordAsync(T("Mode voyage"))) return;
        var file = await Ui.PickSaveAsync("asukey-voyage-" + DateTime.Now.ToString("yyyy-MM-dd", Culture), T("Archive de voyage"), Travel.Extension);
        if (file == null) return;
        try
        {
            var st = await _host.VaultAsync(() => Travel.Enable(S, file));
            var wiped = 0;
            if (wipe.IsChecked == true)
                foreach (var b in backups) { try { File.Delete(b.Path); wiped++; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Log("Mode voyage : " + e.Message); } }
            await Dialogs.InfoAsync(T("Mode voyage activé"), T("{0} et {1} sont dans l'archive {2}.{3}\n\nDébranche maintenant le support de l'archive. Au retour : Réglages › Mode voyage › Désactiver.",
                Ui.VaultCount(st.Vaults.Count), Ui.ItemCount(st.Items), Path.GetFileName(file), wiped > 0 ? " " + Plural(wiped, "{0} sauvegarde locale supprimée.", "{0} sauvegardes locales supprimées.") : ""));
        }
        catch (Exception e) when (e is VaultException or IOException or UnauthorizedAccessException) { await Dialogs.ErrorAsync(e.Message); }
        Build();
    }

    private async Task TravelOffAsync()
    {
        var file = await Ui.PickOpenAsync(Travel.Extension);
        if (file == null) return;
        try
        {
            var n = await _host.VaultAsync(() => Travel.Disable(S, file));
            _host.Notify(Plural(n, "Mode voyage désactivé : {0} élément réintégré.", "Mode voyage désactivé : {0} éléments réintégrés."));
            _ = _host.BackupIfDueAsync(force: true);
        }
        catch (VaultException e)
        {
            await Dialogs.ErrorAsync(e.Code switch
            {
                "TRAVEL_FOREIGN" => T("Cette archive n'a pas été créée par ce coffre."),
                "TRAVEL_OTHER" => T("Ce n'est pas l'archive de ce voyage. Une archive plus récente existe."),
                "TRAVEL_VERIFY" or "FORMAT" => T("Archive illisible ou modifiée."),
                _ => e.Message,
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { await Dialogs.ErrorAsync(e.Message); }
        Build();
    }
}
