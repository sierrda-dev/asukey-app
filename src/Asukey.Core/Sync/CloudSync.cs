using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Vault;

namespace Asukey.Core.Sync;

/// <summary>Liaison du coffre à un dossier d'un service cloud (gardée dans les réglages de l'appareil).</summary>
public sealed class CloudLink
{
    public string Provider { get; set; } = "";        // onedrive | gdrive | dropbox | webdav
    public string Account { get; set; } = "";
    public string? FolderId { get; set; }
    public string FolderPath { get; set; } = "";      // pour l'affichage : « Mes fichiers/Coffre »
    public string? FileId { get; set; }
    public string FileName { get; set; } = "asukey.vault";
    public string? AttachmentsFolderId { get; set; }
    public string? Rev { get; set; }                  // version distante lue ou écrite en dernier
    public string? LocalHash { get; set; }            // empreinte du fichier local à ce moment-là
    /// <summary>Fichier du coffre local auquel cette liaison est rattachée (Windows) ; null : non rattachée à un chemin.</summary>
    public string? VaultPath { get; set; }
    /// <summary>Empreinte du coffre vérifié lors d'une synchronisation coffre ouvert.</summary>
    public string? VaultId { get; set; }
    /// <summary>Empreinte de l'enveloppe de clé du dernier fichier reconnu : contrôle l'envoi coffre verrouillé.</summary>
    public string? WrapHash { get; set; }

    /// <summary>Vrai si cette liaison concerne le coffre local <paramref name="path"/>.</summary>
    public bool BelongsTo(string path) => VaultPath == null || SamePath(VaultPath, path);

    public static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
    public DateTime? LastSync { get; set; }
    public string? LastError { get; set; }
    /// <summary>Jetons du compte, chiffrés par Windows (DPAPI) pour cet utilisateur et cet appareil.</summary>
    public string Token { get; set; } = "";
}

/// <summary>Connexion au compte : navigateur, puis retour vers Coffre sur http://localhost:47921 (OAuth 2.0 + PKCE).</summary>
public static class CloudOAuth
{
    public const int Port = 47921;

    public static string RedirectUri(string provider) => provider == "gdrive" ? $"http://127.0.0.1:{Port}/" : $"http://localhost:{Port}/";

    public sealed record Pending(string Provider, string Url, string Verifier, string State);

    public static Pending Begin(string provider)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        var redirect = Uri.EscapeDataString(RedirectUri(provider));
        var url = provider switch
        {
            "onedrive" => $"{OneDriveStore.AuthUrl}?client_id={CloudApps.OneDriveClientId}&response_type=code&redirect_uri={redirect}&response_mode=query&scope={Uri.EscapeDataString(OneDriveStore.Scope)}&state={state}&code_challenge={challenge}&code_challenge_method=S256&prompt=select_account",
            "gdrive" => $"{GoogleDriveStore.AuthUrl}?client_id={CloudApps.GoogleClientId}&response_type=code&redirect_uri={redirect}&scope={Uri.EscapeDataString(GoogleDriveStore.Scope)}&state={state}&code_challenge={challenge}&code_challenge_method=S256&access_type=offline&prompt=consent",
            "dropbox" => $"{DropboxStore.AuthUrl}?client_id={CloudApps.DropboxAppKey}&response_type=code&redirect_uri={redirect}&state={state}&code_challenge={challenge}&code_challenge_method=S256&token_access_type=offline",
            _ => throw new ArgumentException("Service inconnu", nameof(provider)),
        };
        return new Pending(provider, url, verifier, state);
    }

    /// <summary>Attend le retour du navigateur (code d'autorisation), puis échange le code contre les jetons.</summary>
    public static async Task<CloudToken> CompleteAsync(Pending p, HttpClient http, CancellationToken ct, Action<string>? log = null)
    {
        var query = await WaitForRedirectAsync(p.State, ct, log);
        log?.Invoke(query.ContainsKey("code") ? "retour du navigateur reçu, échange du code" : "retour du navigateur sans code : " + string.Join(", ", query.Keys));
        if (query.TryGetValue("error", out var err)) throw new CloudException("Connexion refusée : " + (query.GetValueOrDefault("error_description") ?? err));
        var code = query.GetValueOrDefault("code") ?? throw new CloudException("Connexion interrompue (pas de code d'autorisation)");
        CloudToken? t = p.Provider switch
        {
            "onedrive" => await Exchange(http, OneDriveStore.TokenUrl, new() { ["client_id"] = CloudApps.OneDriveClientId, ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri(p.Provider), ["code_verifier"] = p.Verifier, ["scope"] = OneDriveStore.Scope }, ct),
            "gdrive" => await Exchange(http, GoogleDriveStore.TokenUrl, new() { ["client_id"] = CloudApps.GoogleClientId, ["client_secret"] = CloudApps.GoogleClientSecret, ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri(p.Provider), ["code_verifier"] = p.Verifier }, ct),
            "dropbox" => await Exchange(http, DropboxStore.TokenUrl, new() { ["client_id"] = CloudApps.DropboxAppKey, ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri(p.Provider), ["code_verifier"] = p.Verifier }, ct),
            _ => throw new ArgumentException("Service inconnu", nameof(p)),
        };
        return t ?? throw new CloudException("Le service a refusé la connexion d'asukey");
    }

    private static async Task<CloudToken?> Exchange(HttpClient http, string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var r = await http.PostAsync(new Uri(url), new FormUrlEncodedContent(form), ct);
        // (0.1.9) Une réponse, même un refus, arrive ici ; un délai dépassé lève OperationCanceledException.
        var text = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new CloudException("Connexion refusée : " + (text.Length > 200 ? text[..200] : text));
        var o = JsonNode.Parse(text)!.AsObject();
        var expires = o["expires_in"] is JsonValue v && v.TryGetValue<int>(out var s) ? DateTime.UtcNow.AddSeconds(s) : DateTime.MaxValue;
        return o["access_token"]?.GetValue<string>() is { } a ? new CloudToken { Access = a, Refresh = o["refresh_token"]?.GetValue<string>(), ExpiresUtc = expires } : null;
    }

    /// <summary>
    /// Petit serveur local (127.0.0.1 et ::1) qui attend le retour du navigateur. Chaque connexion est traitée à part,
    /// avec un délai de lecture (0.1.9) : les navigateurs ouvrent des connexions à l'avance sans rien y envoyer, et
    /// attendre sur l'une d'elles bloquait la connexion au compte.
    /// </summary>
    public static async Task<Dictionary<string, string>> WaitForRedirectAsync(string state, CancellationToken ct, Action<string>? log = null)
    {
        var listeners = new List<TcpListener>();
        foreach (var ip in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            try { var l = new TcpListener(ip, Port); l.Start(); listeners.Add(l); }
            catch (SocketException) { }
        }
        if (listeners.Count == 0) throw new CloudException($"Le port {Port} est occupé : ferme les autres fenêtres de connexion et réessaie");
        log?.Invoke("écoute sur " + string.Join(" et ", listeners.Select(l => l.LocalEndpoint)));
        var result = new TaskCompletionSource<Dictionary<string, string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var slots = new SemaphoreSlim(16, 16);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);

        async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    using var read = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    read.CancelAfter(TimeSpan.FromSeconds(15));
                    var stream = client.GetStream();
                    var buf = new byte[8192]; var n = 0;
                    // Lecture jusqu'à la fin de la première ligne (GET /?code=…&state=… HTTP/1.1).
                    while (n < buf.Length)
                    {
                        var r = await stream.ReadAsync(buf.AsMemory(n), read.Token);
                        if (r == 0) break;
                        n += r;
                        if (buf.AsSpan(0, n).IndexOf("\r\n"u8) >= 0) break;
                    }
                    if (n == 0) return; // connexion ouverte à l'avance puis refermée : rien à faire
                    var line = Encoding.ASCII.GetString(buf, 0, n).Split("\r\n")[0];
                    var parts = line.Split(' ');
                    if (parts.Length < 2 || !string.Equals(parts[0], "GET", StringComparison.Ordinal)) return;
                    var target = parts[1];
                    var query = Parse(target.Contains('?', StringComparison.Ordinal) ? target[(target.IndexOf('?', StringComparison.Ordinal) + 1)..] : "");
                    var ours = query.GetValueOrDefault("state") == state;
                    log?.Invoke($"requête reçue : {parts[0]} {target.Split('?')[0]} ({(ours ? "retour attendu" : "ignorée")})");
                    var html = ours
                        ? "<!doctype html><meta charset=utf-8><title>asukey</title><body style=\"font-family:Segoe UI,sans-serif;text-align:center;padding:60px\"><h2>asukey est connecté</h2><p>Tu peux fermer cet onglet et revenir dans asukey.</p>"
                        : "<!doctype html><meta charset=utf-8><title>asukey</title><body>…";
                    var body = Encoding.UTF8.GetBytes(html);
                    var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(head, read.Token); await stream.WriteAsync(body, read.Token);
                    await stream.FlushAsync(read.Token);
                    if (ours) result.TrySetResult(query); // favicon et autres requêtes ignorées
                }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
                finally { slots.Release(); }
            }
        }

        async Task AcceptAsync(TcpListener l)
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await l.AcceptTcpClientAsync(stop.Token); }
                catch (Exception e) when (e is SocketException or OperationCanceledException or ObjectDisposedException) { return; }
                if (!slots.Wait(0, CancellationToken.None)) { client.Dispose(); continue; }
                _ = ServeAsync(client);
            }
        }

        foreach (var l in listeners) _ = AcceptAsync(l);
        try { return await result.Task.WaitAsync(ct); }
        finally
        {
            await stop.CancelAsync();
            foreach (var l in listeners) l.Stop();
        }
    }

    private static Dictionary<string, string> Parse(string q)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = kv.IndexOf('=', StringComparison.Ordinal);
            if (i > 0) d[Uri.UnescapeDataString(kv[..i].Replace('+', ' '))] = Uri.UnescapeDataString(kv[(i + 1)..].Replace('+', ' '));
        }
        return d;
    }

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Résultat d'une synchronisation.</summary>
public sealed record CloudSyncResult(bool Downloaded, bool Uploaded, int AttachmentsUp, int AttachmentsDown);

/// <summary>
/// Synchronisation directe avec un service cloud (0.1.5.1). Le coffre reste un fichier local (copie de travail) ; Coffre
/// envoie lui-même ce fichier chiffré dans le dossier choisi, et récupère les modifications des autres appareils :
///   • avant le déverrouillage, si le fichier local n'a pas changé depuis la dernière synchronisation, il est remplacé
///     par la version distante plus récente ;
///   • coffre ouvert, la version distante est fusionnée élément par élément (mêmes règles que la synchronisation par
///     dossier), puis la version locale est envoyée — avec contrôle de version : si un autre appareil a écrit
///     entre-temps, Coffre refusionne puis renvoie.
/// Les pièces jointes (fichiers chiffrés, jamais modifiés) sont copiées dans un sous-dossier « …vault.pj ».
/// Le service ne reçoit que des fichiers chiffrés.
/// </summary>
public sealed class CloudSync(ICloudStore store, CloudLink link)
{
    public ICloudStore Store { get; } = store;
    public CloudLink Link { get; } = link;

    public static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    private static string? LocalHashOf(string path) => File.Exists(path) ? Hash(File.ReadAllBytes(path)) : null;

    private static string? WrapHashOf(byte[] data)
    {
        try
        {
            var f = VaultFile.Parse(Encoding.UTF8.GetString(data));
            return f.Wrap == null ? null : Hash(Encoding.UTF8.GetBytes(f.SaltB64 + "|" + f.Wrap.ToJsonString()));
        }
        catch (VaultException) { return null; }
    }

    private static VaultException OtherVault() => new("SYNC_OTHER", "Le fichier synchronisé appartient à un autre coffre");

    /// <summary>
    /// Juste avant le verrouillage : retient l'enveloppe de clé actuelle si ce coffre est bien celui de la liaison
    /// (mot de passe changé depuis la dernière synchronisation). L'envoi coffre verrouillé reste alors possible.
    /// </summary>
    public static void RememberBeforeLock(CloudLink link, VaultSession s)
    {
        if (link.VaultId == null || !link.BelongsTo(s.FilePath)) return;
        try
        {
            if (s.CloudIdentity() != link.VaultId) return;
            var bytes = File.ReadAllBytes(s.FilePath);
            if (s.Owns(bytes)) link.WrapHash = WrapHashOf(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException) { }
    }

    /// <summary>Coffre verrouillé : récupère la version distante si le fichier local n'a pas bougé. Vrai si remplacé.</summary>
    public async Task<bool> PullBeforeUnlockAsync(string localPath, CancellationToken ct = default)
    {
        if (Link.FileId == null || !Link.BelongsTo(localPath)) return false;
        var remote = await Store.StatAsync(Link.FileId, ct);
        if (remote == null || remote.Rev == Link.Rev) return false;
        var local = LocalHashOf(localPath);
        if (local != null && local != Link.LocalHash) return false; // modifié ici hors ligne : sera fusionné après l'ouverture
        var bytes = await Store.DownloadAsync(Link.FileId, ct);
        VaultFile.Parse(Encoding.UTF8.GetString(bytes)); // contrôle : c'est bien un coffre
        VaultFile.WriteAtomic(localPath, Encoding.UTF8.GetString(bytes));
        Link.Rev = remote.Rev; Link.LocalHash = Hash(File.ReadAllBytes(localPath)); Link.LastSync = DateTime.UtcNow; Link.LastError = null;
        return true;
    }

    /// <summary>
    /// Coffre verrouillé : envoie le fichier local s'il a changé depuis la dernière synchronisation (dernières
    /// modifications avant le verrouillage). Si un autre appareil a écrit entre-temps, rien n'est envoyé : la fusion se
    /// fera au prochain déverrouillage. Vrai si envoyé.
    /// </summary>
    public async Task<bool> PushWhileLockedAsync(string localPath, CancellationToken ct = default)
    {
        // Sans révision connue, l'envoi écraserait le fichier distant sans contrôle.
        if (Link.FileId == null || string.IsNullOrEmpty(Link.Rev) || !Link.BelongsTo(localPath) || !File.Exists(localPath)) return false;
        var bytes = await File.ReadAllBytesAsync(localPath, ct);
        var hash = Hash(bytes);
        if (hash == Link.LocalHash) return false;
        // Enveloppe inconnue : peut-être un autre coffre. La vérification se fera au prochain déverrouillage.
        if (Link.WrapHash == null || WrapHashOf(bytes) != Link.WrapHash) return false;
        try
        {
            var up = await Store.UploadAsync(Link.FolderId, Link.FileName, Link.FileId, bytes, Link.Rev, ct);
            Link.Rev = up.Rev; Link.LocalHash = hash; Link.LastSync = DateTime.UtcNow; Link.LastError = null;
            return true;
        }
        catch (CloudConflictException) { return false; }
    }

    /// <summary>Coffre ouvert : fusionne la version distante puis envoie la version locale si elle a changé.</summary>
    public async Task<CloudSyncResult> SyncAsync(VaultSession s, CancellationToken ct = default)
    {
        if (!Link.BelongsTo(s.FilePath)) throw OtherVault();
        var id = s.CloudIdentity();
        if (Link.VaultId != null && Link.VaultId != id) throw OtherVault();
        var downloaded = false; var uploaded = false;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            CloudItem? remote = Link.FileId != null ? await Store.StatAsync(Link.FileId, ct) : null;
            if (remote == null && Link.FileId != null) { Link.FileId = null; Link.Rev = null; } // supprimé sur le cloud : renvoyé
            if (remote != null && remote.Rev != Link.Rev)
            {
                var bytes = await Store.DownloadAsync(remote.Id, ct);
                var tmp = Path.Combine(Path.GetTempPath(), "coffre-cloud-" + Guid.NewGuid().ToString("N") + ".vault");
                try
                {
                    await File.WriteAllBytesAsync(tmp, bytes, ct);
                    await s.MergeFromAsync(tmp).ConfigureAwait(false);
                }
                finally { try { File.Delete(tmp); } catch (IOException) { } }
                Link.Rev = remote.Rev; downloaded = true;
            }
            var local = await File.ReadAllBytesAsync(s.FilePath, ct);
            if (!s.Owns(local)) throw OtherVault();
            var hash = Hash(local);
            if (Link.VaultId == null)
            {
                // Liaison pas encore vérifiée : le fichier distant doit être ce même coffre avant tout envoi.
                if (remote != null && !downloaded && hash != Link.LocalHash && !s.Owns(await Store.DownloadAsync(remote.Id, ct), legacy: true)) throw OtherVault();
                Link.VaultId = id;
            }
            Link.WrapHash = WrapHashOf(local);
            if (Link.FileId != null && hash == Link.LocalHash) break; // rien de nouveau ici : rien à envoyer
            try
            {
                var up = await Store.UploadAsync(Link.FolderId, Link.FileName, Link.FileId, local, Link.FileId != null ? Link.Rev : null, ct);
                Link.FileId = up.Id; Link.Rev = up.Rev; Link.LocalHash = hash; uploaded = true;
                break;
            }
            catch (CloudConflictException) { /* un autre appareil a écrit : on recommence (fusion puis envoi) */ }
        }
        var (up2, down2) = await SyncAttachmentsAsync(s.FilePath + ".pj", ct);
        Link.LastSync = DateTime.UtcNow; Link.LastError = null;
        return new CloudSyncResult(downloaded, uploaded, up2, down2);
    }

    /// <summary>Pièces jointes : fichiers « id.bin » chiffrés et immuables, copiés dans les deux sens.</summary>
    private async Task<(int Up, int Down)> SyncAttachmentsAsync(string localDir, CancellationToken ct)
    {
        var localFiles = Directory.Exists(localDir) ? Directory.GetFiles(localDir, "*.bin").ToDictionary(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase) : [];
        // Dossier des pièces jointes créé par un autre appareil : on le retrouve.
        Link.AttachmentsFolderId ??= (await Store.ListAsync(Link.FolderId, ct)).FirstOrDefault(i => i.IsFolder && string.Equals(i.Name, Link.FileName + ".pj", StringComparison.OrdinalIgnoreCase))?.Id;
        if (localFiles.Count == 0 && Link.AttachmentsFolderId == null) return (0, 0);
        Link.AttachmentsFolderId ??= (await Store.CreateFolderAsync(Link.FolderId, Link.FileName + ".pj", ct)).Id;
        // Dernier gagne : Drive peut renvoyer plusieurs .bin du même nom (évite ArgumentException de ToDictionary).
        var remote = (await Store.ListAsync(Link.AttachmentsFolderId, ct)).Where(i => !i.IsFolder && i.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            .GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        int up = 0, down = 0;
        foreach (var (name, path) in localFiles.Where(f => !remote.ContainsKey(f.Key)))
        {
            await Store.UploadAsync(Link.AttachmentsFolderId, name, null, await File.ReadAllBytesAsync(path, ct), null, ct); up++;
        }
        foreach (var (name, item) in remote.Where(r => !localFiles.ContainsKey(r.Key)))
        {
            Directory.CreateDirectory(localDir);
            var dest = Path.Combine(localDir, Path.GetFileName(name));
            await File.WriteAllBytesAsync(dest + ".tmp", await Store.DownloadAsync(item.Id, ct), ct);
            File.Move(dest + ".tmp", dest, overwrite: true); down++;
        }
        return (up, down);
    }

    /// <summary>
    /// Première liaison, depuis un appareil dont le coffre est ouvert : si le dossier contient déjà un coffre du même nom,
    /// il est relié (et fusionné à la prochaine synchronisation, s'il s'agit du même coffre) ; sinon le coffre est envoyé.
    /// </summary>
    public async Task<CloudItem?> FindExistingAsync(CancellationToken ct = default)
        => (await Store.ListAsync(Link.FolderId, ct)).FirstOrDefault(i => !i.IsFolder && string.Equals(i.Name, Link.FileName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Relie le coffre ouvert à ce dossier et fait la première synchronisation. Lève une erreur si la liaison n'aboutit
    /// pas à une révision connue : l'appelant n'enregistre le lien qu'après ce succès.
    /// </summary>
    public async Task LinkAsync(VaultSession s, CancellationToken ct = default)
    {
        if (await FindExistingAsync(ct) is { } existing) { Link.FileId = existing.Id; Link.Rev = null; }
        await SyncAsync(s, ct);
        if (Link.FileId == null || string.IsNullOrEmpty(Link.Rev))
            throw new CloudException(Asukey.Core.L10n.Strings.T("La synchronisation n'a pas pu démarrer avec ce dossier. Réessaie."));
    }

    /// <summary>Nouvel appareil : télécharge le coffre du dossier vers <paramref name="localPath"/> (coffre verrouillé).</summary>
    public async Task DownloadToAsync(CloudItem file, string localPath, CancellationToken ct = default)
    {
        var bytes = await Store.DownloadAsync(file.Id, ct);
        VaultFile.Parse(Encoding.UTF8.GetString(bytes));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(localPath))!);
        VaultFile.WriteAtomic(localPath, Encoding.UTF8.GetString(bytes));
        Link.FileId = file.Id; Link.FileName = file.Name; Link.Rev = file.Rev; Link.LocalHash = Hash(File.ReadAllBytes(localPath)); Link.LastSync = DateTime.UtcNow;
        Link.VaultId = null; Link.WrapHash = WrapHashOf(bytes);
    }
}
