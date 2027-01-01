using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Asukey.Core.Sync;

public sealed record DirectPeer(string Name, IPAddress Address, int Port);

/// <summary>
/// Ce qu'il faut de mDNS / DNS-SD (RFC 6762 et 6763), compatible avec Bonjour d'Apple, pour trouver les appareils asukey du
/// réseau local. Le nom annoncé est tiré au hasard à chaque lancement : il ne dit ni à qui est l'appareil, ni son modèle.
/// </summary>
public static class Mdns
{
    public const string Service = "_asukey._tcp.local";
    private static readonly IPEndPoint Group = new(IPAddress.Parse("224.0.0.251"), 5353);
    private const ushort A = 1, Ptr = 12, Txt = 16, Srv = 33, Any = 255;

    internal sealed record Record(string Name, ushort Type, uint Ttl, string? Target = null, int Port = 0, IPAddress? Address = null);
    internal sealed record Question(string Name, ushort Type, bool Unicast);
    internal sealed record Packet(ushort Id, bool Response, List<Question> Questions, List<Record> Records);

    /* ---------- Paquets ---------- */

    private static void PutName(MemoryStream m, string name)
    {
        foreach (var label in name.Split('.')) { var b = Encoding.UTF8.GetBytes(label); m.WriteByte((byte)b.Length); m.Write(b); }
        m.WriteByte(0);
    }

    private static void Put16(MemoryStream m, int v) { m.WriteByte((byte)(v >> 8)); m.WriteByte((byte)v); }

    internal static byte[] Query(ushort id, bool unicast)
    {
        var m = new MemoryStream();
        Put16(m, id); Put16(m, 0); Put16(m, 1); Put16(m, 0); Put16(m, 0); Put16(m, 0);
        PutName(m, Service); Put16(m, Ptr); Put16(m, unicast ? 0x8001 : 1);
        return m.ToArray();
    }

    /// <summary>Annonce complète : service, port et adresses. <paramref name="ttl"/> à 0 pour dire qu'il s'en va.</summary>
    internal static byte[] Announce(ushort id, string instance, int port, IReadOnlyList<IPAddress> addresses, uint ttl)
    {
        string full = instance + "." + Service, host = instance + ".local";
        var m = new MemoryStream();
        Put16(m, id); Put16(m, 0x8400); Put16(m, 0); Put16(m, 3 + addresses.Count); Put16(m, 0); Put16(m, 0);
        void Head(string name, ushort type, bool unique) { PutName(m, name); Put16(m, type); Put16(m, unique ? 0x8001 : 1); Put16(m, (int)(ttl >> 16)); Put16(m, (int)(ttl & 0xFFFF)); }
        void Body(Action<MemoryStream> write) { var b = new MemoryStream(); write(b); Put16(m, (int)b.Length); b.WriteTo(m); }
        Head(Service, Ptr, false); Body(b => PutName(b, full));
        Head(full, Srv, true); Body(b => { Put16(b, 0); Put16(b, 0); Put16(b, port); PutName(b, host); });
        Head(full, Txt, true); Body(b => b.WriteByte(0));
        foreach (var a in addresses) { Head(host, A, true); Body(b => b.Write(a.GetAddressBytes())); }
        return m.ToArray();
    }

    private static string ReadName(ReadOnlySpan<byte> p, ref int at)
    {
        var labels = new List<string>();
        int pos = at, end = -1, jumps = 0;
        while (true)
        {
            var n = p[pos];
            if (n == 0) { pos++; break; }
            if ((n & 0xC0) == 0xC0)
            {
                if (++jumps > 16) throw new FormatException();
                if (end < 0) end = pos + 2;
                pos = ((n & 0x3F) << 8) | p[pos + 1];
                continue;
            }
            if (n > 63 || labels.Count > 32) throw new FormatException();
            labels.Add(Encoding.UTF8.GetString(p.Slice(pos + 1, n)));
            pos += 1 + n;
        }
        at = end < 0 ? pos : end;
        return string.Join('.', labels);
    }

    /// <summary>Lit un paquet venu du réseau ; null s'il est mal formé.</summary>
    internal static Packet? Parse(ReadOnlySpan<byte> p)
    {
        try
        {
            var id = BinaryPrimitives.ReadUInt16BigEndian(p);
            var response = (p[2] & 0x80) != 0;
            int questions = BinaryPrimitives.ReadUInt16BigEndian(p[4..]);
            var records = BinaryPrimitives.ReadUInt16BigEndian(p[6..]) + BinaryPrimitives.ReadUInt16BigEndian(p[8..]) + BinaryPrimitives.ReadUInt16BigEndian(p[10..]);
            if (questions > 64 || records > 256) return null;
            var at = 12;
            var q = new List<Question>(); var r = new List<Record>();
            for (var i = 0; i < questions; i++)
            {
                var name = ReadName(p, ref at);
                q.Add(new Question(name, BinaryPrimitives.ReadUInt16BigEndian(p[at..]), (p[at + 2] & 0x80) != 0));
                at += 4;
            }
            for (var i = 0; i < records; i++)
            {
                var name = ReadName(p, ref at);
                var type = BinaryPrimitives.ReadUInt16BigEndian(p[at..]);
                var ttl = BinaryPrimitives.ReadUInt32BigEndian(p[(at + 4)..]);
                int size = BinaryPrimitives.ReadUInt16BigEndian(p[(at + 8)..]), data = at + 10;
                at = data + size;
                if (at > p.Length) return null;
                if (type == Ptr) { var t = data; r.Add(new Record(name, type, ttl, Target: ReadName(p, ref t))); }
                else if (type == Srv && size >= 7) { var t = data + 6; r.Add(new Record(name, type, ttl, Target: ReadName(p, ref t), Port: BinaryPrimitives.ReadUInt16BigEndian(p[(data + 4)..]))); }
                else if (type == A && size == 4) r.Add(new Record(name, type, ttl, Address: new IPAddress(p.Slice(data, 4))));
            }
            return new Packet(id, response, q, r);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or IndexOutOfRangeException) { return null; }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Appareils complets (nom, port, adresse) trouvés dans des réponses.</summary>
    internal static List<DirectPeer> Peers(IEnumerable<Record> records)
    {
        var all = records.ToList(); var peers = new List<DirectPeer>();
        foreach (var full in all.Where(r => r.Type == Ptr && r.Ttl > 0 && Same(r.Name, Service)).Select(r => r.Target!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!full.EndsWith("." + Service, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var srv in all.Where(r => r.Type == Srv && Same(r.Name, full) && r.Port > 0))
                foreach (var a in all.Where(r => r.Type == A && Same(r.Name, srv.Target!)))
                    peers.Add(new DirectPeer(full[..^(Service.Length + 1)], a.Address!, srv.Port));
        }
        return [.. peers.Distinct()];
    }

    /* ---------- Réseau ---------- */

    /// <summary>Adresses IPv4 de cet appareil sur ses réseaux locaux (ni boucle locale, ni cartes éteintes).</summary>
    public static List<IPAddress> LocalAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                // Une carte qui a une passerelle mène à un vrai réseau ; les cartes virtuelles passent après.
                .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal)).Distinct().Take(6)];
        }
        catch (NetworkInformationException) { return []; }
    }

    /// <summary>
    /// Cherche les appareils asukey pendant <paramref name="wait"/>. La question part d'un port ordinaire et demande une réponse
    /// directe : le pare-feu de Windows la laisse revenir sans rien demander.
    /// </summary>
    public static async Task<List<DirectPeer>> BrowseAsync(TimeSpan wait, CancellationToken ct)
    {
        var records = new List<Record>();
        async Task AskAsync(IPAddress from)
        {
            using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                udp.Bind(new IPEndPoint(from, 0));
                udp.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, from.GetAddressBytes());
                udp.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stop.CancelAfter(wait);
                var question = Query(0, unicast: true);
                await udp.SendToAsync(question, Group, ct);
                var buffer = new byte[9000];
                while (true)
                {
                    var r = await udp.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), stop.Token);
                    if (Parse(buffer.AsSpan(0, r.ReceivedBytes)) is { Response: true } p) lock (records) records.AddRange(p.Records);
                }
            }
            catch (Exception e) when (e is SocketException or OperationCanceledException) { }
        }
        await Task.WhenAll(LocalAddresses().Select(AskAsync));
        ct.ThrowIfCancellationRequested();
        return Peers(records);
    }

    /// <summary>Annonce cet appareil et répond aux questions, jusqu'à l'annulation. Sans effet si le port 5353 est refusé.</summary>
    public static async Task AdvertiseAsync(string instance, int port, CancellationToken ct)
    {
        using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            udp.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); // partagé avec le service DNS de Windows
            udp.Bind(new IPEndPoint(IPAddress.Any, 5353));
            udp.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
        }
        catch (SocketException) { return; }
        var joined = new HashSet<IPAddress>();
        void Join()
        {
            foreach (var a in LocalAddresses().Where(joined.Add))
                try { udp.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group.Address, a)); } catch (SocketException) { }
        }
        async Task SayAsync(ushort id, EndPoint to, uint ttl, CancellationToken stop)
        {
            foreach (var a in LocalAddresses())
            {
                try
                {
                    if (Equals(to, Group)) udp.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, a.GetAddressBytes());
                    // Une adresse par annonce : celle du réseau où elle part, sauf réponse directe.
                    await udp.SendToAsync(Announce(id, instance, port, Equals(to, Group) ? [a] : LocalAddresses(), ttl), to, stop);
                }
                catch (SocketException) { }
                if (!Equals(to, Group)) return;
            }
        }
        try
        {
            Join();
            await SayAsync(0, Group, 120, ct);
            var buffer = new byte[9000];
            var full = instance + "." + Service;
            while (true)
            {
                SocketReceiveFromResult r;
                try { r = await udp.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0), ct); }
                catch (SocketException) { await Task.Delay(1000, ct); continue; }
                Join(); // un réseau rejoint depuis le lancement
                if (Parse(buffer.AsSpan(0, r.ReceivedBytes)) is not { Response: false } p) continue;
                var asked = p.Questions.Where(q => (q.Type is Ptr or Any && Same(q.Name, Service)) || (q.Type is Srv or Txt or Any && Same(q.Name, full)) || (q.Type is A or Any && Same(q.Name, instance + ".local"))).ToList();
                if (asked.Count == 0) continue;
                var legacy = ((IPEndPoint)r.RemoteEndPoint).Port != 5353;
                await SayAsync(legacy ? p.Id : (ushort)0, legacy || asked.All(q => q.Unicast) ? r.RemoteEndPoint : Group, legacy ? 10u : 120u, ct);
            }
        }
        catch (OperationCanceledException) { await SayAsync(0, Group, 0, CancellationToken.None); }
        catch (ObjectDisposedException) { }
    }
}
