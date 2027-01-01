using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Asukey.Core.Crypto;
using Asukey.Core.Vault;

namespace Asukey.Core.Sync;

/// <summary>
/// Synchronisation directe d'un coffre ouvert (1.0.2) : écoute, cherche les autres appareils asukey du réseau local et
/// échange avec ceux qui ont le même coffre ouvert. N'importe lequel des deux peut appeler l'autre : un pare-feu qui bloque
/// les appels entrants d'un côté ne gêne pas.
/// </summary>
public sealed class DirectService : IDisposable
{
    public const int PreferredPort = 47923;
    public static readonly TimeSpan PairLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Handshake = TimeSpan.FromSeconds(10), Session = TimeSpan.FromMinutes(10);

    private readonly VaultSession _vault;
    private readonly string _device;
    private readonly string _instance = "asukey-" + Enc.Hex(Enc.Random(5)).ToLowerInvariant();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1), _slots = new(8, 8);
    private readonly ConcurrentDictionary<string, DateTime> _seen = new();
    private readonly TcpListener? _listener;
    private readonly byte[] _key;
    private readonly Lock _gate = new();
    private (string Code, byte[] Key, DateTime Until)? _pairing;

    /// <summary>Un appareil vient d'être synchronisé (fil d'arrière-plan).</summary>
    public event Action<DirectResult>? Synced;
    /// <summary>Un nouvel appareil a reçu le coffre (fil d'arrière-plan).</summary>
    public event Action<string>? Joined;
    /// <summary>Échange impossible : code de l'erreur (fil d'arrière-plan).</summary>
    public event Action<string>? Failed;
    /// <summary>Appareils synchronisés depuis l'ouverture du coffre, et quand.</summary>
    public IReadOnlyDictionary<string, DateTime> Devices => _seen;
    public int Port { get; }
    /// <summary>Adresses essayées en plus de la recherche (tests, réseau qui bloque la recherche).</summary>
    public IReadOnlyList<IPEndPoint> Extra { get; set; } = [];

    /// <param name="discover">Faux dans les tests : ni annonce, ni recherche sur le réseau.</param>
    public DirectService(VaultSession vault, string device, bool discover = true, IPAddress? bind = null)
    {
        (_vault, _device, _key) = (vault, device, vault.DirectKey());
        foreach (var port in new[] { discover ? PreferredPort : 0, 0 })
        {
            try { var l = new TcpListener(bind ?? IPAddress.Any, port); l.Start(8); _listener = l; break; }
            catch (SocketException) { } // port pris par une autre session Windows : un port libre suffit
        }
        Port = ((IPEndPoint?)_listener?.LocalEndpoint)?.Port ?? 0;
        vault.Changed += Wake;
        if (_listener != null) _ = ListenAsync(_listener);
        if (discover && Port > 0) _ = Mdns.AdvertiseAsync(_instance, Port, _stop.Token);
        _ = LoopAsync(discover);
    }

    /// <summary>Synchronise sans attendre le prochain tour.</summary>
    public void Wake() { try { _wake.Release(); } catch (Exception e) when (e is SemaphoreFullException or ObjectDisposedException) { } }

    /* ---------- Association d'un nouvel appareil ---------- */

    /// <summary>Code à montrer à l'écran ; remplace le précédent. null si cet appareil ne peut pas écouter.</summary>
    public PairInvite? BeginPairing()
    {
        if (_listener == null) return null;
        var code = PairInvite.NewCode();
        lock (_gate) _pairing = (code, DirectChannel.PairKey(code), DateTime.UtcNow + PairLifetime);
        return new PairInvite(code, Port, [.. Mdns.LocalAddresses().Select(a => a.ToString())]);
    }

    public void EndPairing() { lock (_gate) _pairing = null; }

    private byte[]? KeyFor(DirectMode mode)
    {
        if (mode == DirectMode.Sync) return _key;
        lock (_gate) return _pairing is { } p && p.Until > DateTime.UtcNow ? p.Key : null;
    }

    /// <summary>
    /// Nouvel appareil : rejoint celui qui montre <paramref name="code"/>, aux adresses du QR code puis à celles trouvées sur le
    /// réseau, et reçoit le coffre dans <paramref name="folder"/>. Lève NOT_FOUND si personne ne répond à ce code.
    /// </summary>
    public static async Task<(string Path, string Device)> JoinAsync(string code, IReadOnlyList<IPEndPoint> known, string folder, string device, bool discover, CancellationToken ct)
    {
        var key = DirectChannel.PairKey(code);
        var tried = new HashSet<IPEndPoint>();
        for (var round = 0; round < (discover ? 4 : 1); round++)
        {
            var targets = round == 0 ? known : [.. (await Mdns.BrowseAsync(TimeSpan.FromSeconds(2), ct)).Select(p => new IPEndPoint(p.Address, p.Port))];
            foreach (var at in targets.Where(tried.Add))
            {
                DirectChannel ch;
                try { ch = await OpenAsync(at, DirectMode.Pair, key, ct); }
                catch (Exception e) when (e is DirectException or IOException or SocketException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { continue; }
                using (ch) return await DirectSync.ReceiveVaultAsync(ch, folder, device, ct);
            }
        }
        throw new DirectException("NOT_FOUND");
    }

    /* ---------- Boucles ---------- */

    private static async Task<DirectChannel> OpenAsync(IPEndPoint at, DirectMode mode, byte[] key, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Handshake);
        var c = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try { await c.ConnectAsync(at, limit.Token); return await DirectChannel.ConnectAsync(c.GetStream(), mode, key, limit.Token); }
        catch { c.Dispose(); throw; }
    }

    /// <summary>Réseau privé seulement : rien ne doit venir d'Internet, même si le routeur laisse passer.</summary>
    internal static bool IsLocal(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a) || a.IsIPv6LinkLocal || a.IsIPv6UniqueLocal) return true;
        var b = a.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and < 128));
    }

    private async Task ListenAsync(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { try { await Task.Delay(500, _stop.Token); } catch (OperationCanceledException) { return; } continue; }
            if (c.Client.RemoteEndPoint is not IPEndPoint from || !IsLocal(from.Address) || !_slots.Wait(0)) { c.Dispose(); continue; }
            _ = ServeAsync(c);
        }
    }

    private async Task ServeAsync(TcpClient c)
    {
        try
        {
            using (c)
            {
                c.NoDelay = true;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(Handshake);
                using var ch = await DirectChannel.AcceptAsync(c.GetStream(), KeyFor, limit.Token);
                limit.CancelAfter(Session);
                if (ch.Mode == DirectMode.Pair)
                {
                    EndPairing(); // un code ne sert qu'une fois
                    Joined?.Invoke(await DirectSync.GiveVaultAsync(ch, _vault, _device, limit.Token));
                }
                else Done(await DirectSync.SyncAsync(ch, client: false, _vault, _device, limit.Token));
            }
        }
        catch (Exception e) when (Expected(e)) { Report(e); }
        finally { _slots.Release(); }
    }

    private void Done(DirectResult r)
    {
        _seen[r.Device] = DateTime.UtcNow;
        Synced?.Invoke(r);
    }

    private static bool Expected(Exception e) =>
        e is DirectException or IOException or SocketException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException
            or VaultException or CryptographicException or System.Text.Json.JsonException or FormatException or InvalidOperationException;

    private void Report(Exception e)
    {
        if (_stop.IsCancellationRequested || e is OperationCanceledException or ObjectDisposedException or DirectException { Code: "HANDSHAKE" or "CLOSED" }) return;
        Failed?.Invoke(e switch { VaultException v => v.Code, DirectException d => d.Code, _ => "IO" });
    }

    private async Task LoopAsync(bool discover)
    {
        // Hors du fil de l'interface : la fusion et le chiffrement peuvent prendre un moment.
        await Task.Yield();
        var ct = _stop.Token;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var found = discover ? (await Mdns.BrowseAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false)).Where(p => p.Name != _instance) : [];
                // Un appareil à plusieurs adresses (Wi-Fi et câble) : la première qui répond suffit.
                var targets = found.GroupBy(p => p.Name).Select(g => g.Select(p => new IPEndPoint(p.Address, p.Port)).ToList()).Concat(Extra.Select(e => new List<IPEndPoint> { e }));
                foreach (var addresses in targets) await CallAsync(addresses, ct).ConfigureAwait(false);
                if (await _wake.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false))
                {
                    await Task.Delay(1500, ct).ConfigureAwait(false); // plusieurs modifications de suite partent ensemble
                    _wake.Wait(0, CancellationToken.None);
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task CallAsync(List<IPEndPoint> addresses, CancellationToken ct)
    {
        foreach (var at in addresses)
        {
            DirectChannel ch;
            try { ch = await OpenAsync(at, DirectMode.Sync, _key, ct).ConfigureAwait(false); }
            catch (Exception e) when (Expected(e) && !ct.IsCancellationRequested) { continue; }
            using (ch)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(Session);
                try { Done(await DirectSync.SyncAsync(ch, client: true, _vault, _device, limit.Token).ConfigureAwait(false)); }
                catch (Exception e) when (Expected(e)) { Report(e); }
            }
            return;
        }
    }

    public void Dispose()
    {
        _vault.Changed -= Wake;
        _stop.Cancel();
        _listener?.Stop();
        EndPairing();
        CryptographicOperations.ZeroMemory(_key);
    }
}
