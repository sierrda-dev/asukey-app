using System.Net;
using System.Net.Sockets;

namespace Asukey.Core.Tools;

/// <summary>
/// Connexion rapide aux serveurs qui ont des adresses IPv6 et IPv4 (0.1.9, « Happy Eyeballs », RFC 8305). .NET essaie
/// les adresses l'une après l'autre : quand l'IPv6 de la box ou de l'opérateur ne mène nulle part, chaque essai attend
/// de longues secondes et la requête dépasse son délai (connexion OneDrive bloquée), alors que le navigateur, lui,
/// se rabat aussitôt sur l'IPv4. Ici, les adresses sont essayées en alternant les familles, une nouvelle toutes les
/// 250 ms ; la première qui répond gagne.
/// </summary>
public static class FastConnect
{
    public static readonly TimeSpan Stagger = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan PerAttempt = TimeSpan.FromSeconds(10);

    /// <summary>Gestionnaire HTTP qui se connecte ainsi.</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        ConnectCallback = (ctx, ct) => Guard(async () => new NetworkStream(await ConnectAsync(ctx.DnsEndPoint.Host, ctx.DnsEndPoint.Port, ct), ownsSocket: true)),
        ConnectTimeout = TimeSpan.FromSeconds(30),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };

    /// <summary>
    /// Enveloppe d'un ConnectCallback : l'échec (nom sans adresse, serveur injoignable…) est attrapé ici et rendu à .NET
    /// sous forme de tâche en échec, au lieu d'une exception qui sort du code d'asukey. Le résultat est le même pour
    /// HttpClient (requête en échec, déjà gérée), mais Visual Studio ne s'arrête plus dessus en débogage
    /// (« non gérée dans le code utilisateur » avec « Uniquement mon code »).
    /// </summary>
    public static ValueTask<Stream> Guard(Func<Task<Stream>> connect)
    {
        var tcs = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Run();
        return new ValueTask<Stream>(tcs.Task);

        async Task Run()
        {
            try { tcs.TrySetResult(await connect().ConfigureAwait(false)); }
            catch (OperationCanceledException e) { tcs.TrySetCanceled(e.CancellationToken); }
            catch (Exception e) { tcs.TrySetException(e); }
        }
    }

    public static async Task<Socket> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(host, out var ip) ? [ip] : await Dns.GetHostAddressesAsync(host, ct);
        return await ConnectAsync(addresses, port, ct);
    }

    /// <summary>Ordre RFC 8305 : IPv6 et IPv4 en alternance, en commençant par la famille de la première adresse.</summary>
    public static List<IPAddress> Interleave(IEnumerable<IPAddress> addresses)
    {
        var list = addresses.Distinct().ToList();
        if (list.Count == 0) return list;
        var first = list[0].AddressFamily;
        var a = list.Where(x => x.AddressFamily == first).ToList();
        var b = list.Where(x => x.AddressFamily != first).ToList();
        var r = new List<IPAddress>(list.Count);
        for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
        {
            if (i < a.Count) r.Add(a[i]);
            if (i < b.Count) r.Add(b[i]);
        }
        return r;
    }

    public static async Task<Socket> ConnectAsync(IEnumerable<IPAddress> addresses, int port, CancellationToken ct)
    {
        var order = Interleave(addresses);
        if (order.Count == 0) throw new SocketException((int)SocketError.HostNotFound);
        using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<Task<Socket?>>();
        Exception? last = null;

        async Task<Socket?> Attempt(IPAddress address)
        {
            Socket? s = null;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(race.Token);
            limit.CancelAfter(PerAttempt);
            try
            {
                // Création dans le try : sans IPv6 sur la machine, le socket lui-même est refusé.
                s = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await s.ConnectAsync(new IPEndPoint(address, port), limit.Token);
                return s;
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException or NotSupportedException) { last = e; s?.Dispose(); return null; }
        }

        Socket Win(Socket s)
        {
            race.Cancel();
            // Les essais encore en cours se terminent seuls ; un éventuel second gagnant est fermé.
            foreach (var p in pending) _ = p.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result?.Dispose(); }, TaskScheduler.Default);
            return s;
        }

        foreach (var address in order)
        {
            pending.Add(Attempt(address));
            var delay = Task.Delay(Stagger, race.Token);
            while (pending.Count > 0)
            {
                var done = await Task.WhenAny(pending.Cast<Task>().Append(delay));
                if (done == delay) break; // au suivant, sans abandonner les essais en cours
                var t = (Task<Socket?>)done;
                pending.Remove(t);
                if (t.Result is { } s) return Win(s);
            }
            ct.ThrowIfCancellationRequested();
        }
        while (pending.Count > 0)
        {
            var t = await Task.WhenAny(pending);
            pending.Remove(t);
            if (t.Result is { } s) return Win(s);
        }
        ct.ThrowIfCancellationRequested();
        throw last as SocketException ?? new SocketException((int)SocketError.TimedOut);
    }
}
