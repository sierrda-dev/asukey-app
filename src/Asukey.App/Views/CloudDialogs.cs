using Asukey.App.Services;
using Asukey.Core.Sync;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Explorateur de dossiers (0.1.5.1), commun au cloud (OneDrive, Google Drive) et aux dossiers synchronisés de
/// l'ordinateur : fil d'Ariane, sous-dossiers, « Nouveau dossier ». Le dossier affiché est le dossier choisi.
/// </summary>
internal sealed class FolderBrowser : StackPanel
{
    private readonly Func<string?, Task<IReadOnlyList<CloudItem>>> _list;
    private readonly Func<string?, string, Task<CloudItem>> _create;
    private readonly List<(string? Id, string Name)> _path;
    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly StackPanel _rows = new() { Spacing = 2 };
    private readonly TextBlock _hint = Ui.Text("", 12.5, muted: true);
    private readonly string _fileName;
    private readonly bool _anyVault;
    public string? CurrentId => _path[^1].Id;
    public string CurrentPath => string.Join("/", _path.Select(p => p.Name));
    /// <summary>Coffre déjà présent dans le dossier affiché (même nom de fichier ; n'importe quel .vault si anyVault).</summary>
    public CloudItem? ExistingVault { get; private set; }

    public FolderBrowser(string rootName, string? rootId, string fileName, Func<string?, Task<IReadOnlyList<CloudItem>>> list, Func<string?, string, Task<CloudItem>> create, bool anyVault = false)
    {
        _list = list; _create = create; _fileName = fileName; _anyVault = anyVault;
        _path = [(rootId, rootName)];
        Spacing = 10; MinWidth = 460;
        var newName = new TextBox { PlaceholderText = T("Nom du nouveau dossier"), Width = 240 };
        var add = Ui.Button(T("Créer"), async () =>
        {
            var n = newName.Text.Trim();
            if (n.Length == 0 || n.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0) return;
            try { var f = await _create(CurrentId, n); newName.Text = ""; _path.Add((f.Id, f.Name)); await ShowAsync(); }
            catch (Exception e) when (e is CloudException or HttpRequestException or IOException or UnauthorizedAccessException) { _hint.Text = e.Message; }
        });
        Children.Add(new ScrollViewer { Content = _crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Children.Add(Ui.Card(new ScrollViewer { Content = _rows, Height = 230 }, 4));
        Children.Add(Ui.H(8, Ui.Icon("", 14, Theme.Ink2), newName, add));
        Children.Add(_hint);
        Loaded += async (_, _) => await ShowAsync();
    }

    private async Task ShowAsync()
    {
        _crumbs.Children.Clear();
        for (var i = 0; i < _path.Count; i++)
        {
            if (i > 0) _crumbs.Children.Add(new TextBlock { Text = "›", Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center });
            var depth = i;
            var b = new HyperlinkButton { Content = _path[i].Name, Padding = new Thickness(4, 2, 4, 2) };
            b.Click += async (_, _) => { _path.RemoveRange(depth + 1, _path.Count - depth - 1); await ShowAsync(); };
            _crumbs.Children.Add(b);
        }
        _rows.Children.Clear();
        _rows.Children.Add(new ProgressRing { IsActive = true, Width = 24, Height = 24, Margin = new Thickness(12) });
        IReadOnlyList<CloudItem> items;
        try { items = await _list(CurrentId); }
        catch (Exception e) when (e is CloudException or HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            _rows.Children.Clear(); _rows.Children.Add(Ui.Text(e.Message, 13, muted: true)); return;
        }
        _rows.Children.Clear();
        var vaults = items.Where(i => !i.IsFolder && i.Name.EndsWith(".vault", StringComparison.OrdinalIgnoreCase)).ToList();
        // Nouvel appareil : asukey.vault, sinon Coffre.vault (avant le renommage), sinon le premier .vault du dossier.
        ExistingVault = vaults.FirstOrDefault(i => string.Equals(i.Name, _fileName, StringComparison.OrdinalIgnoreCase))
            ?? (_anyVault ? vaults.FirstOrDefault(i => string.Equals(i.Name, "Coffre.vault", StringComparison.OrdinalIgnoreCase)) ?? vaults.FirstOrDefault() : null);
        foreach (var f in items.Where(i => i.IsFolder).OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var b = new Button
            {
                Content = Ui.H(10, Ui.Icon("", 16, new Microsoft.UI.Xaml.Media.SolidColorBrush(Theme.Parse("#E8A33D"))), Ui.Text(f.Name, 14, wrap: false)),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6, 10, 6), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0),
            };
            Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
            var target = f; b.Click += async (_, _) => { _path.Add((target.Id, target.Name)); await ShowAsync(); };
            _rows.Children.Add(b);
        }
        foreach (var v in items.Where(i => !i.IsFolder && i.Name.EndsWith(".vault", StringComparison.OrdinalIgnoreCase)))
            _rows.Children.Add(Ui.H(10, Ui.Icon("", 15, Theme.AccentText), Ui.Text(T("{0} · modifié le {1}", v.Name, v.Modified.ToLocalTime().ToString("d MMM yyyy, HH:mm", Culture)), 13.5, wrap: false)));
        if (_rows.Children.Count == 0) _rows.Children.Add(Ui.Text(T("Dossier vide."), 13, muted: true));
        foreach (var r in _rows.Children.OfType<StackPanel>()) r.Margin = new Thickness(10, 6, 10, 6);
        _hint.Text = ExistingVault != null
            ? T("Ce dossier contient déjà « {0} ».", ExistingVault.Name)
            : T("Le coffre sera enregistré ici : {0}/{1}", CurrentPath, _fileName);
    }
}

/// <summary>Connexion directe à OneDrive, Google Drive, Dropbox ou WebDAV, puis choix du dossier (0.1.5.1, 0.3.1).</summary>
internal static class CloudDialogs
{
    /// <summary>
    /// <paramref name="newDevice"/> : appareil sans coffre (premier lancement) — le coffre du dossier est téléchargé.
    /// Sinon : le coffre ouvert est relié au dossier (envoyé, ou fusionné avec celui qui s'y trouve déjà).
    /// </summary>
    public static async Task ConnectAsync(AppHost host, string provider, bool newDevice)
    {
        if (!CloudApps.UsesBrowser(provider)) { await ConnectWebDavAsync(host, newDevice); return; }
        var name = CloudApps.Name(provider);
        var cts = new CancellationTokenSource();
        var d = new ContentDialog { Title = T("Synchroniser avec {0}", name), CloseButtonText = T("Annuler") };
        d.Closed += (_, _) => cts.Cancel();
        // Anneau + texte sur deux colonnes : le texte revient à la ligne au lieu d'être coupé (0.1.9).
        var waiting = new Grid { ColumnSpacing = 12 };
        waiting.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        waiting.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ring = new ProgressRing { IsActive = true, Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Top };
        var info = Ui.Text(T("Connecte-toi à {0} dans ton navigateur, puis autorise asukey.", name), 14);
        info.TextWrapping = TextWrapping.WrapWholeWords;
        Grid.SetColumn(info, 1);
        waiting.Children.Add(ring); waiting.Children.Add(info);
        d.Content = Ui.V(12,
            waiting,
            Ui.Text(T("asukey n'accède qu'à ses propres fichiers et n'enregistre que ton coffre chiffré."), 12.5, muted: true));
        d.Opened += async (_, _) =>
        {
            try
            {
                var (store, token) = await CloudService.ConnectAsync(provider, cts.Token);
                info.Text = T("Connecté à {0} : lecture du compte…", name);
                var account = await store.AccountAsync(cts.Token);
                Diagnostics.Log($"Cloud {provider} : compte {account}");
                ShowFolders(host, d, store, token, provider, account, newDevice);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (OperationCanceledException e)
            {
                // Délai d'un appel au service (60 s) ou du retour du navigateur (5 min).
                Diagnostics.Log($"Cloud {provider} : délai dépassé : {e}");
                var msg = Ui.Text(T("{0} ne répond pas. Vérifie ta connexion à Internet, puis réessaie.", name), 14);
                msg.TextWrapping = TextWrapping.WrapWholeWords;
                d.Content = msg;
            }
            catch (Exception e)
            {
                // Toute erreur est affichée (0.1.9) : avant, une erreur inattendue laissait la fenêtre en attente.
                Diagnostics.Log($"Cloud {provider} : échec : {e}");
                var msg = Ui.Text(T("Connexion impossible : {0}", e.Message), 14);
                msg.TextWrapping = TextWrapping.WrapWholeWords;
                d.Content = msg;
            }
        };
        await Dialogs.ShowAsync(d);
    }

    /// <summary>
    /// Serveur WebDAV (0.3.1) : adresse, identifiant et mot de passe d'application, vérifiés en lisant le dossier de
    /// départ ; puis le même choix de dossier que pour les autres services. Le mot de passe est chiffré par Windows.
    /// </summary>
    private static async Task ConnectWebDavAsync(AppHost host, bool newDevice)
    {
        var cts = new CancellationTokenSource();
        var d = new ContentDialog { Title = T("Synchroniser avec un serveur WebDAV"), CloseButtonText = T("Annuler") };
        d.Closed += (_, _) => cts.Cancel();
        var url = new TextBox { Header = T("Adresse du serveur"), PlaceholderText = "https://", InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Url) } } };
        var user = new TextBox { Header = T("Identifiant") };
        var pass = new PasswordBox { Header = T("Mot de passe d'application") };
        var hint = Ui.Text(T("Exemples : Nextcloud https://ton-serveur/remote.php/dav/files/identifiant/, Koofr https://app.koofr.net/dav/Koofr, pCloud https://ewebdav.pcloud.com. Crée de préférence un mot de passe d'application dans les réglages de sécurité de ton service."), 12.5, muted: true);
        hint.TextWrapping = TextWrapping.WrapWholeWords;
        var error = Ui.Text("", 13); error.Foreground = Theme.Bad; error.TextWrapping = TextWrapping.WrapWholeWords;
        Button go = null!;
        go = Ui.Button(T("Se connecter"), async () =>
        {
            error.Text = "";
            switch (WebDavStore.Check(url.Text))
            {
                case "address": error.Text = T("Adresse invalide : elle commence par https://"); return;
                case "http": error.Text = T("Utilise une adresse en https:// : en http, ton mot de passe circulerait en clair. Le http n'est accepté que sur le réseau local."); return;
            }
            if (user.Text.Trim().Length == 0 || pass.Password.Length == 0) { error.Text = T("Saisis ton identifiant et ton mot de passe."); return; }
            go.IsEnabled = false;
            try
            {
                var token = new CloudToken { Server = WebDavStore.Normalize(url.Text), User = user.Text.Trim(), Access = pass.Password };
                var store = CloudService.StoreFor("webdav", token);
                var account = await store.AccountAsync(cts.Token);
                Diagnostics.Log("Cloud webdav : connecté à " + new Uri(token.Server).Host);
                ShowFolders(host, d, store, token, "webdav", account, newDevice);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception e) when (e is CloudException or HttpRequestException or TaskCanceledException or UriFormatException)
            {
                Diagnostics.Log("Cloud webdav : échec : " + e.Message);
                error.Text = e is CloudException { Reconnect: true } ? T("Identifiant ou mot de passe refusé par le serveur.")
                    : e is HttpRequestException or TaskCanceledException ? T("Serveur injoignable. Vérifie l'adresse et ta connexion à Internet.")
                    : T("Connexion impossible : {0}", e.Message);
            }
            finally { go.IsEnabled = true; }
        }, accent: true);
        d.Content = Ui.V(12, url, user, pass, hint, error, go);
        await Dialogs.ShowAsync(d);
    }

    private static void ShowFolders(AppHost host, ContentDialog d, ICloudStore store, CloudToken token, string provider, string account, bool newDevice)
    {
        var fileName = newDevice ? "asukey.vault" : Path.GetFileName(host.Session?.FilePath ?? "asukey.vault");
        var browser = new FolderBrowser(CloudApps.Name(provider), null, fileName, id => store.ListAsync(id), (id, n) => store.CreateFolderAsync(id, n), anyVault: newDevice);
        var error = Ui.Text("", 13); error.Foreground = Theme.Bad;
        Button go = null!;
        go = Ui.Button(newDevice ? T("Ouvrir le coffre de ce dossier") : T("Synchroniser dans ce dossier"), async () =>
        {
            go.IsEnabled = false; error.Text = "";
            try
            {
                var link = new CloudLink { Provider = provider, Account = account, FolderId = browser.CurrentId, FolderPath = browser.CurrentPath, FileName = fileName, Token = CloudService.Protect(token) };
                var sync = new CloudSync(store, link);
                var existing = browser.ExistingVault ?? await sync.FindExistingAsync();
                if (newDevice)
                {
                    if (existing == null) { error.Text = T("Aucun coffre dans ce dossier. Choisis celui où ton autre appareil synchronise asukey."); return; }
                    var local = host.Settings.VaultPath;
                    if (File.Exists(local)) local = Path.Combine(Path.GetDirectoryName(local)!, $"asukey ({CloudApps.Name(provider)}).vault");
                    await sync.DownloadToAsync(existing, local);
                    host.Settings.VaultPath = local;
                    host.Cloud.SetLink(link, local);
                    d.Hide();
                    App.Window.ShowLockScreen();
                    return;
                }
                if (existing != null)
                {
                    ShowExisting(host, d, sync, existing);
                    return;
                }
                host.Cloud.SetLink(link);
                var msg = await host.Cloud.SyncNowAsync();
                if (msg != null) { error.Text = msg; host.Cloud.SetLink(null, link.VaultPath); return; }
                d.Hide();
                host.Notify(T("Ton coffre est maintenant synchronisé avec {0} ({1})", CloudApps.Name(provider), link.FolderPath));
            }
            catch (Exception e) when (e is CloudException or HttpRequestException or VaultException or IOException)
            {
                error.Text = e.Message;
            }
            finally { go.IsEnabled = true; }
        }, accent: true);
        d.Content = Ui.V(10,
            Ui.Text(T("Connecté : {0}", account), 13.5, bold: true),
            Ui.Text(newDevice ? T("Choisis le dossier où ton autre appareil synchronise asukey.") : T("Choisis le dossier de synchronisation."), 13, muted: true),
            browser, error, go);
    }

    /// <summary>Le dossier contient déjà un coffre : fusionner (même coffre) ou l'ouvrir à la place.</summary>
    private static void ShowExisting(AppHost host, ContentDialog d, CloudSync sync, CloudItem existing)
    {
        var name = CloudApps.Name(sync.Link.Provider);
        var error = Ui.Text("", 13); error.Foreground = Theme.Bad;
        var merge = Ui.Button(T("Fusionner avec mon coffre"), async () =>
        {
            sync.Link.FileId = existing.Id; sync.Link.Rev = null; // téléchargé puis fusionné à la synchronisation
            host.Cloud.SetLink(sync.Link);
            var msg = await host.Cloud.SyncNowAsync();
            if (msg != null) { error.Text = msg; host.Cloud.SetLink(null, sync.Link.VaultPath); return; }
            d.Hide();
            host.Notify(T("Ton coffre est maintenant synchronisé avec {0} ({1})", name, sync.Link.FolderPath));
        }, accent: true);
        var instead = Ui.Button(T("Ouvrir ce coffre à la place"), async () =>
        {
            var local = Path.Combine(Path.GetDirectoryName(host.Settings.VaultPath)!, $"asukey ({name}).vault");
            host.Lock();
            try
            {
                await host.WhenLockFinished;
                await sync.DownloadToAsync(existing, local);
                host.Settings.VaultPath = local;
                host.Cloud.SetLink(sync.Link, local);
                d.Hide();
                App.Window.ShowLockScreen();
            }
            catch (Exception e) when (e is CloudException or HttpRequestException or VaultException or IOException) { error.Text = e.Message; }
        });
        d.Content = Ui.V(12,
            Ui.Text(T("Ce dossier contient déjà « {0} » (modifié le {1}).", existing.Name, existing.Modified.ToLocalTime().ToString("d MMMM yyyy, HH:mm", Culture)), 14),
            Ui.Text(T("S'il s'agit du même coffre, fusionne-les : chaque élément garde sa version la plus récente. Sinon, ouvre-le à la place du coffre de ce PC, qui reste en place."), 13, muted: true),
            Ui.H(8, merge, instead), error);
    }
}
