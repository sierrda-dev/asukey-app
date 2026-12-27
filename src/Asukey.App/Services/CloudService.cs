using Asukey.Core.Sync;
using Asukey.Core.Vault;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// Synchronisation directe avec OneDrive, Google Drive, Dropbox ou un serveur WebDAV (0.1.5.1, 0.3.1) : connexion au compte, création du lien,
/// synchronisation à l'ouverture, toutes les minutes, après chaque modification (quelques secondes plus tard) et au
/// verrouillage. Les jetons du compte sont chiffrés par Windows pour cet utilisateur (DPAPI).
/// </summary>
public sealed class CloudService(AppHost host)
{
    // Connexion IPv6/IPv4 en parallèle (0.1.9) : une IPv6 sans issue faisait dépasser le délai à l'échange du code.
    private static readonly HttpClient Http = new(Asukey.Core.Tools.FastConnect.CreateHandler()) { Timeout = TimeSpan.FromSeconds(60), DefaultRequestHeaders = { { "User-Agent", "asukey/" + Asukey.Core.Tools.UpdateInfo.Current } } };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastRun = DateTime.MinValue;
    private DateTime _dirtySince = DateTime.MinValue;

    private string CurrentPath => host.Session?.FilePath ?? host.Settings.VaultPath;
    /// <summary>Liaison du coffre ouvert (ou de celui de l'écran de verrouillage) : chaque coffre a la sienne.</summary>
    public CloudLink? Link => host.Settings.CloudOf(CurrentPath);
    public bool Busy { get; private set; }
    public event Action? StatusChanged;

    /// <summary>Accès au service d'un lien (jeton déchiffré ; renouvellement enregistré).</summary>
    public ICloudStore StoreFor(CloudLink link)
    {
        var token = CloudToken.FromJson(DpapiSecretKeyStore.UnprotectText(link.Token));
        return StoreFor(link.Provider, token, t => { link.Token = DpapiSecretKeyStore.ProtectText(t.ToJson()); host.SaveSettings(); });
    }

    public static ICloudStore StoreFor(string provider, CloudToken token, Action<CloudToken>? changed = null)
    {
        CloudStoreBase s = provider switch
        {
            "onedrive" => new OneDriveStore(Http, token),
            "gdrive" => new GoogleDriveStore(Http, token),
            "dropbox" => new DropboxStore(Http, token),
            "webdav" => new WebDavStore(Http, token),
            _ => throw new ArgumentException("Service inconnu", nameof(provider)),
        };
        if (changed != null) s.TokenChanged += changed;
        return s;
    }

    /// <summary>Ouvre la page de connexion du service dans le navigateur et attend le retour (5 minutes au plus).</summary>
    public static async Task<(ICloudStore Store, CloudToken Token)> ConnectAsync(string provider, CancellationToken ct)
    {
        var p = CloudOAuth.Begin(provider);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        Diagnostics.Log($"Cloud {provider} : connexion, attente du retour du navigateur sur {CloudOAuth.RedirectUri(provider)}");
        var wait = CloudOAuth.CompleteAsync(p, Http, timeout.Token, step => Diagnostics.Log($"Cloud {provider} : {step}"));
        await Windows.System.Launcher.LaunchUriAsync(new Uri(p.Url));
        var token = await wait;
        Diagnostics.Log($"Cloud {provider} : jetons reçus");
        return (StoreFor(provider, token), token);
    }

    public static string Protect(CloudToken t) => DpapiSecretKeyStore.ProtectText(t.ToJson());

    /// <summary>Enregistre le lien (après la connexion et le choix du dossier).</summary>
    public void SetLink(CloudLink? link, string? path = null)
    {
        host.Settings.SetCloudOf(path ?? CurrentPath, link);
        host.SaveSettings();
        StatusChanged?.Invoke();
    }

    /// <summary>Avant le déverrouillage : récupère la dernière version (8 secondes au plus ; hors ligne, on continue).</summary>
    public async Task PullBeforeUnlockAsync()
    {
        var path = host.Settings.VaultPath;
        if (host.Settings.CloudOf(path) is not { } link) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            if (await new CloudSync(StoreFor(link), link).PullBeforeUnlockAsync(path, cts.Token))
                Diagnostics.Log($"Synchronisation {CloudApps.Name(link.Provider)} : version plus récente récupérée avant le déverrouillage");
            host.SaveSettings();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or CloudException or VaultException or IOException or UnauthorizedAccessException or FormatException)
        {
            Diagnostics.Log("Synchronisation avant déverrouillage : " + e.Message);
        }
    }

    /// <summary>Le coffre a changé : synchronisation quelques secondes plus tard (regroupe les modifications rapprochées).</summary>
    public void MarkDirty() { if (Link != null) _dirtySince = DateTime.UtcNow; }

    /// <summary>Appelé toutes les 5 secondes par l'application.</summary>
    public void Tick()
    {
        if (Link == null || Busy) return;
        var due = (_dirtySince != DateTime.MinValue && DateTime.UtcNow - _dirtySince > TimeSpan.FromSeconds(4)) || DateTime.UtcNow - _lastRun > TimeSpan.FromSeconds(60);
        if (due) _ = SyncNowAsync(quiet: true);
    }

    /// <summary>Synchronise maintenant (coffre ouvert : fusion puis envoi ; verrouillé : envoi des dernières modifications).</summary>
    public Task<string?> SyncNowAsync(bool quiet = false)
    {
        var session = host.Session;
        return RunAsync(session, session?.FilePath ?? host.Settings.VaultPath, quiet);
    }

    /// <summary>Après le verrouillage : envoie les dernières modifications du coffre qui vient d'être fermé.</summary>
    public Task<string?> PushAfterLockAsync(string path)
    {
        if (host.Session is { } open && CloudLink.SamePath(open.FilePath, path)) return SyncNowAsync(quiet: true);
        return RunAsync(null, path, quiet: true);
    }

    private async Task<string?> RunAsync(VaultSession? session, string path, bool quiet)
    {
        if (host.Settings.CloudOf(path) is not { } link) return null;
        if (!await _gate.WaitAsync(0)) return null;
        Busy = true; _dirtySince = DateTime.MinValue; _lastRun = DateTime.UtcNow; StatusChanged?.Invoke();
        try
        {
            var sync = new CloudSync(StoreFor(link), link);
            if (session != null)
            {
                var r = await Task.Run(() => sync.SyncAsync(session)).ConfigureAwait(true);
                if (r.Downloaded && !quiet) host.Notify(T("Ton coffre a été mis à jour depuis {0}", CloudApps.Name(link.Provider)));
                else if (r.Downloaded) host.Notify(T("Modifications reçues de {0}", CloudApps.Name(link.Provider)));
            }
            else await sync.PushWhileLockedAsync(path);
            host.SaveSettings();
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or CloudException or VaultException or IOException or UnauthorizedAccessException or FormatException or InvalidOperationException or ObjectDisposedException)
        {
            var msg = e is CloudException { Reconnect: true } ? T("Reconnecte ton compte {0} (Réglages › Synchronisation).", CloudApps.Name(link.Provider))
                : e is VaultException { Code: "SYNC_OTHER" } ? T("Ce fichier sur {0} appartient à un autre coffre. Choisis un autre dossier.", CloudApps.Name(link.Provider))
                : e is HttpRequestException or TaskCanceledException ? T("{0} est injoignable. Nouvel essai dans une minute.", CloudApps.Name(link.Provider))
                : e.Message;
            link.LastError = msg; host.SaveSettings();
            Diagnostics.Log("Synchronisation cloud : " + e.Message);
            if (!quiet) host.NotifyError(msg);
            return msg;
        }
        finally { Busy = false; _gate.Release(); StatusChanged?.Invoke(); }
    }
}
