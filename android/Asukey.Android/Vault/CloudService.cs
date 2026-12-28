using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Browser.CustomTabs;
using Asukey.Core.Sync;
using Asukey.Core.Vault;
using Asukey.Droid.Security;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.Vault;

/// <summary>Fichier « .vault » trouvé sur le compte cloud.</summary>
sealed record CloudCandidate(CloudItem Item, string? FolderId, string FolderPath);

/// <summary>
/// Synchronisation avec OneDrive, Google Drive, Dropbox ou un serveur WebDAV, comme sur Windows (CloudService) :
/// même lien (AppSettings.Cloud), même fusion, même contrôle de version. Les jetons sont chiffrés par le Keystore.
/// Synchro à l'ouverture, quelques secondes après chaque modification, toutes les minutes coffre ouvert et au verrouillage.
/// </summary>
sealed class CloudService
{
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Handler main = new(Looper.MainLooper!);
    Java.Lang.Runnable? pending;
    DateTime lastRun = DateTime.MinValue;

    public CloudLink? Link => App.Settings.Cloud;
    public bool Busy { get; private set; }
    public event Action? StatusChanged;
    /// <summary>Session à qui la question du Mode voyage a déjà été posée.</summary>
    public VaultSession? ConflictAsked { get; set; }
    /// <summary>Vrai quand la dernière synchro automatique a buté sur un changement de Mode voyage.</summary>
    public bool ConflictPending { get; private set; }

    public ICloudStore StoreFor(CloudLink link)
    {
        var json = DeviceProtector.Unprotect(link.Token) ?? throw new CloudException(T("Reconnecte ton compte {0} (Réglages › Synchronisation).", CloudApps.Name(link.Provider)), reconnect: true);
        return StoreFor(link.Provider, CloudToken.FromJson(json), t => { link.Token = DeviceProtector.Protect(t.ToJson()); App.SaveSettings(); });
    }

    public static ICloudStore StoreFor(string provider, CloudToken token, Action<CloudToken>? changed = null)
    {
        CloudStoreBase s = provider switch
        {
            "onedrive" => new OneDriveStore(App.Http, token),
            "gdrive" => new GoogleDriveStore(App.Http, token),
            "dropbox" => new DropboxStore(App.Http, token),
            "webdav" => new WebDavStore(App.Http, token),
            _ => throw new ArgumentException("Service inconnu", nameof(provider)),
        };
        if (changed != null) s.TokenChanged += changed;
        return s;
    }

    /// <summary>
    /// Connexion par le navigateur (OAuth 2.0 + PKCE), même retour local que Windows (http://localhost:47921) :
    /// le petit serveur d'Asukey.Core écoute avant l'ouverture de l'onglet Chrome, qui se referme ensuite.
    /// </summary>
    public static async Task<(ICloudStore Store, CloudToken Token)> ConnectOAuthAsync(string provider, Activity activity, CancellationToken ct)
    {
        var p = CloudOAuth.Begin(provider);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var waiting = CloudOAuth.CompleteAsync(p, App.Http, timeout.Token);
        new CustomTabsIntent.Builder().SetShowTitle(true)!.Build()!.LaunchUrl(activity, Android.Net.Uri.Parse(p.Url)!);
        CloudToken token;
        try { token = await waiting; }
        finally
        {
            var back = new Intent(activity, activity.GetType());
            back.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
            activity.StartActivity(back);
        }
        return (StoreFor(provider, token), token);
    }

    /// <summary>WebDAV (Nextcloud, NAS…) : adresse, identifiant et mot de passe d'application.</summary>
    public static async Task<(ICloudStore Store, CloudToken Token)> ConnectWebDavAsync(string url, string user, string password, CancellationToken ct)
    {
        if (WebDavStore.Check(url) is { } problem) throw new CloudException(problem);
        var token = new CloudToken { Server = WebDavStore.Normalize(url), User = user.Trim(), Access = password };
        var store = StoreFor("webdav", token);
        await store.AccountAsync(ct);
        return (store, token);
    }

    /// <summary>Cherche les fichiers « .vault » jusqu'à trois niveaux de dossiers (« asukey.vault » d'abord).</summary>
    public static async Task<List<CloudCandidate>> FindVaultsAsync(ICloudStore store, CancellationToken ct)
    {
        var result = new List<CloudCandidate>();
        var queue = new Queue<(string? Id, string Path, int Depth)>();
        queue.Enqueue((null, "", 0));
        var listed = 0;
        while (queue.Count > 0 && listed < 80)
        {
            var (folderId, path, depth) = queue.Dequeue();
            listed++;
            foreach (var i in await store.ListAsync(folderId, ct))
            {
                if (i.IsFolder)
                {
                    if (depth < 3 && !i.Name.EndsWith(".pj", StringComparison.OrdinalIgnoreCase))
                        queue.Enqueue((i.Id, path.Length == 0 ? i.Name : path + "/" + i.Name, depth + 1));
                }
                else if (i.Name.EndsWith(".vault", StringComparison.OrdinalIgnoreCase))
                    result.Add(new(i, folderId, path.Length == 0 ? "/" : path));
            }
        }
        // Google Drive (drive.file) : un coffre envoyé par asukey dans un dossier créé avec l'app Google Drive n'est pas
        // atteignable depuis la racine. On demande donc aussi la liste de tous les fichiers visibles par asukey.
        if (store is GoogleDriveStore g)
            foreach (var (item, parent) in await g.FilesAsync(".vault", ct))
                if (!result.Any(c => c.Item.Id == item.Id))
                    result.Add(new(item, parent, parent != null && await g.FolderNameAsync(parent, ct) is { } name ? name : "Google Drive"));
        return result.OrderByDescending(c => c.Item.Name.Equals("asukey.vault", StringComparison.OrdinalIgnoreCase))
                     .ThenByDescending(c => c.Item.Modified).ToList();
    }

    /// <summary>Nouvel appareil : télécharge le coffre choisi (il remplace la copie de cet appareil) et garde le lien.</summary>
    public async Task UseRemoteVaultAsync(string provider, ICloudStore store, CloudToken token, CloudCandidate c, CancellationToken ct)
    {
        var link = new CloudLink
        {
            Provider = provider, Account = await store.AccountAsync(ct), FolderId = c.FolderId, FolderPath = c.FolderPath,
            FileName = c.Item.Name, Token = DeviceProtector.Protect(token.ToJson()),
        };
        if (string.IsNullOrEmpty(c.Item.Rev)) throw new CloudException(T("La synchronisation n'a pas pu démarrer avec ce dossier. Réessaie."));
        App.Lock();
        var tmp = App.VaultPath + ".telechargement";
        await new CloudSync(store, link).DownloadToAsync(c.Item, tmp, ct);
        if (File.Exists(App.VaultPath)) File.Copy(App.VaultPath, App.VaultPath + ".avant-liaison", overwrite: true);
        File.Move(tmp, App.VaultPath, overwrite: true);
        link.LocalHash = CloudSync.Hash(File.ReadAllBytes(App.VaultPath));
        App.Settings.Cloud = link;
        App.SaveSettings();
        StatusChanged?.Invoke();
    }

    /// <summary>
    /// Coffre ouvert sur ce téléphone, pas encore synchronisé : il est envoyé dans le dossier « asukey » du compte
    /// (créé si besoin). Si ce dossier contient déjà un coffre du même nom, il est relié puis fusionné.
    /// </summary>
    public async Task LinkCurrentVaultAsync(string provider, ICloudStore store, CloudToken token, CancellationToken ct)
    {
        var root = await store.ListAsync(null, ct);
        var folder = root.FirstOrDefault(i => i.IsFolder && i.Name.Equals("asukey", StringComparison.OrdinalIgnoreCase))
                     ?? await store.CreateFolderAsync(null, "asukey", ct);
        var link = new CloudLink
        {
            Provider = provider, Account = await store.AccountAsync(ct), FolderId = folder.Id, FolderPath = "asukey",
            FileName = "asukey.vault", Token = DeviceProtector.Protect(token.ToJson()),
        };
        var sync = new CloudSync(store, link);
        // Le lien n'est gardé qu'une fois la première synchronisation réussie, avec une révision connue.
        await gate.WaitAsync(ct);
        try
        {
            if (App.Session is not { } s) throw new CloudException(T("Déverrouille ton coffre avant de le synchroniser."));
            try { await Task.Run(() => sync.LinkAsync(s, ct), ct); }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException) { throw new CloudException(T("Déverrouille ton coffre avant de le synchroniser.")); }
            App.Settings.Cloud = link;
            App.SaveSettings();
        }
        finally { gate.Release(); }
        StatusChanged?.Invoke();
    }

    public void Disconnect()
    {
        App.Settings.Cloud = null;
        App.SaveSettings();
        StatusChanged?.Invoke();
    }

    /// <summary>Avant le déverrouillage : dernière version récupérée (8 secondes au plus ; hors ligne, on continue).</summary>
    public async Task PullBeforeUnlockAsync()
    {
        if (Link is not { } link) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await new CloudSync(StoreFor(link), link).PullBeforeUnlockAsync(App.VaultPath, cts.Token);
            App.SaveSettings();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or CloudException or VaultException or IOException or FormatException) { }
    }

    /// <summary>Annule la synchro différée (avant verrouillage : on ne lance pas un sync sur une session en cours de Dispose).</summary>
    public void CancelPending()
    {
        if (pending == null) return;
        main.RemoveCallbacks(pending);
        pending = null;
    }

    /// <summary>
    /// Attend la fin d'une synchro en cours. À appeler avant de Dispose la session : sinon Encrypt peut tourner
    /// avec une DEK déjà zéroée et corrompre le fichier coffre.
    /// </summary>
    public async Task DrainAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        gate.Release();
    }

    /// <summary>Le coffre a changé : synchronisation 4 secondes plus tard (regroupe les modifications rapprochées).</summary>
    public void MarkDirty()
    {
        if (Link == null) return;
        CancelPending();
        // Une nouvelle modification repose la question du Mode voyage si l'utilisateur l'avait remise à plus tard.
        ConflictAsked = null;
        pending = new Java.Lang.Runnable(() => { pending = null; _ = SyncNowAsync(quiet: true); });
        main.PostDelayed(pending, 4000);
    }

    Java.Lang.Runnable? heartbeat;

    /// <summary>
    /// App au premier plan : synchro toutes les 60 secondes, comme sur Windows, pour voir arriver sans rien faire
    /// ce qui a été ajouté sur un autre appareil. Arrêtée dès que l'app passe en arrière-plan (pas de batterie gâchée).
    /// </summary>
    public void StartHeartbeat()
    {
        StopHeartbeat();
        heartbeat = new Java.Lang.Runnable(() =>
        {
            if (App.IsUnlocked) Tick();
            if (heartbeat != null) main.PostDelayed(heartbeat, 60_000);
        });
        main.PostDelayed(heartbeat, 60_000);
    }

    public void StopHeartbeat()
    {
        if (heartbeat == null) return;
        main.RemoveCallbacks(heartbeat);
        heartbeat = null;
    }

    /// <summary>Appelé à chaque retour au premier plan et toutes les minutes ensuite : une synchro par minute au plus.</summary>
    public void Tick()
    {
        if (Link != null && !Busy && DateTime.UtcNow - lastRun > TimeSpan.FromSeconds(55)) _ = SyncNowAsync(quiet: true);
    }

    /// <summary>Synchronise maintenant. Renvoie un message d'erreur lisible, ou null.</summary>
    public async Task<string?> SyncNowAsync(bool quiet = false)
    {
        if (Link is not { } link) return null;
        if (!await gate.WaitAsync(0)) return null;
        Busy = true; lastRun = DateTime.UtcNow; ConflictPending = false;
        main.Post(() => StatusChanged?.Invoke());
        try
        {
            var sync = new CloudSync(StoreFor(link), link);
            // Capture locale : App.Session peut passer à null pendant l'await ; on garde la référence tant que
            // DrainAsync n'a pas rendu la main au verrouillage (voir App.Lock).
            if (App.Session is { } session)
            {
                var r = await Task.Run(() => sync.SyncAsync(session));
                if (r.Downloaded) App.InvalidateReport();
            }
            else await Task.Run(() => sync.PushWhileLockedAsync(App.VaultPath));
            App.SaveSettings();
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or CloudException or VaultException or IOException or FormatException or InvalidOperationException or ObjectDisposedException)
        {
            var msg = e is CloudException { Reconnect: true } ? T("Reconnecte ton compte {0} (Réglages › Synchronisation).", CloudApps.Name(link.Provider))
                : e is VaultException { Code: "SYNC_OTHER" } ? T("Ce fichier sur {0} appartient à un autre coffre. Choisis un autre dossier.", CloudApps.Name(link.Provider))
                : e is HttpRequestException or TaskCanceledException or OperationCanceledException ? T("{0} est injoignable. Nouvel essai dans une minute.", CloudApps.Name(link.Provider))
                : e is VaultWriteRefusedException ? SaveErrors.Explain(e)
                : e.Message;
            ConflictPending = quiet && App.Session?.TravelConflict == true;
            link.LastError = msg;
            App.SaveSettings();
            return quiet ? null : msg;
        }
        finally
        {
            Busy = false;
            gate.Release();
            main.Post(() => StatusChanged?.Invoke());
        }
    }
}
