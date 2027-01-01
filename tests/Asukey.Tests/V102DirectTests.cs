using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Sync;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>1.0.2 : synchronisation directe entre deux appareils du réseau local.</summary>
public static class V102DirectTests
{
    private static readonly CancellationToken Limit = new CancellationTokenSource(TimeSpan.FromMinutes(3)).Token;

    private static async Task<(NetworkStream, NetworkStream)> WireAsync()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var c = new TcpClient(); var accept = l.AcceptTcpClientAsync();
        await c.ConnectAsync((IPEndPoint)l.LocalEndpoint);
        var s = await accept; l.Stop();
        return (c.GetStream(), s.GetStream());
    }

    private static async Task<(DirectChannel, DirectChannel)> LinkAsync(byte[] key)
    {
        var (a, b) = await WireAsync();
        var accept = DirectChannel.AcceptAsync(b, _ => key, Limit);
        return (await DirectChannel.ConnectAsync(a, DirectMode.Sync, key, Limit), await accept);
    }

    private static async Task ExchangeAsync(VaultSession a, VaultSession b)
    {
        var (ca, cb) = await LinkAsync(a.DirectKey());
        using (ca) using (cb) await Task.WhenAll(DirectSync.SyncAsync(ca, true, a, "PC", Limit), DirectSync.SyncAsync(cb, false, b, "Mac", Limit));
    }

    private static VaultItem Note(VaultSession s, string title) { var n = s.NewItem(Categories.Note); n.Title = title; s.Upsert(n); return n; }

    private static (VaultSession, VaultSession) Twins()
    {
        string pa = Path.Combine(Tmp.Dir(), "Coffre.vault"), pb = Path.Combine(Tmp.Dir(), "Coffre.vault");
        var a = VaultSession.Create(pa, Tmp.Pw, null); Note(a, "Commun");
        File.Copy(pa, pb);
        return (a, VaultSession.OpenAsync(pb, Tmp.Pw).GetAwaiter().GetResult());
    }

    [Test("Synchro directe : la liaison refuse une autre clé, un message modifié, rejoué ou coupé")]
    public static async Task Channel()
    {
        var key = Enc.Random(32);
        var (a, b) = await WireAsync();
        var accept = DirectChannel.AcceptAsync(b, _ => key, Limit);
        var connect = DirectChannel.ConnectAsync(a, DirectMode.Sync, Enc.Random(32), Limit);
        Assert.Equal("HANDSHAKE", (await Assert.ThrowsAsync<DirectException>(() => accept)).Code, "serveur");
        b.Dispose();
        try { await connect; throw new AssertException("le client aurait dû échouer"); } catch (Exception e) when (e is DirectException or IOException) { }

        (a, b) = await WireAsync();
        accept = DirectChannel.AcceptAsync(b, m => m == DirectMode.Sync ? key : null, Limit);
        _ = DirectChannel.ConnectAsync(a, DirectMode.Pair, key, Limit).ContinueWith(t => t.Exception, TaskScheduler.Default);
        await Assert.ThrowsAsync<DirectException>(() => accept, "association fermée");
        a.Dispose(); b.Dispose();

        // Un intermédiaire change un octet du premier bloc chiffré.
        foreach (var attack in new[] { "modifié", "rejoué" })
        {
            var (ca, mitmIn) = await WireAsync(); var (mitmOut, sb) = await WireAsync();
            var server = DirectChannel.AcceptAsync(sb, _ => key, Limit);
            var client = DirectChannel.ConnectAsync(ca, DirectMode.Sync, key, Limit);
            var hello = new byte[DirectChannel.ClientHello]; await mitmIn.ReadExactlyAsync(hello); await mitmOut.WriteAsync(hello);
            var reply = new byte[DirectChannel.ServerHello]; await mitmOut.ReadExactlyAsync(reply); await mitmIn.WriteAsync(reply);
            using var cc = await client; using var ss = await server;
            await cc.SendAsync(new JsonObject { ["op"] = "x" }, Limit);
            var frame = new byte[4 + 10 + 16]; await mitmIn.ReadExactlyAsync(frame);
            Assert.False(System.Text.Encoding.UTF8.GetString(frame).Contains("op", StringComparison.Ordinal), "rien en clair");
            if (attack == "modifié") frame[6] ^= 1;
            await mitmOut.WriteAsync(frame);
            if (attack == "rejoué") { await ss.ReceiveAsync("x", Limit); await mitmOut.WriteAsync(frame); }
            Assert.Equal("PROTOCOL", (await Assert.ThrowsAsync<DirectException>(() => ss.ReceiveAsync("x", Limit))).Code, attack);
        }
    }

    [Test("Synchro directe : vecteurs communs avec l'app Mac")]
    public static void Vectors()
    {
        byte[] Fill(byte b, int n) => [.. Enumerable.Repeat(b, n)];
        var key = DirectChannel.PairKey("ABCDEFGHJKLMNPQR");
        var hello = DirectChannel.BuildClientHello(key, DirectMode.Pair, Fill(1, 32), Fill(2, 16));
        var reply = DirectChannel.BuildServerHello(key, Fill(3, 32), Fill(4, 16), hello);
        var text = string.Join("\n", Convert.ToHexStringLower(key), Convert.ToHexStringLower(DirectChannel.SyncKey(Fill(5, 32))), Convert.ToHexStringLower(hello), Convert.ToHexStringLower(reply));
        var file = Path.Combine(AppContext.BaseDirectory, "Vectors", "direct.txt");
        if (Environment.GetEnvironmentVariable("ASUKEY_WRITE_VECTORS") is { Length: > 0 } to) { File.WriteAllText(to, text + "\n"); return; }
        Assert.Equal(File.ReadAllText(file).Trim().ReplaceLineEndings("\n"), text, "poignée de main");
    }

    [Test("Synchro directe : les deux coffres se complètent, conflit gardé, pièce jointe transmise")]
    public static async Task Exchange()
    {
        var (a, b) = Twins();
        using (a) using (b)
        {
            var id = a.Items.Single().Id;
            var fromA = Note(a, "Depuis A"); Note(b, "Depuis B");
            var file = a.AddAttachment(fromA.Id, "billet.txt", "contenu"u8.ToArray(), "text/plain");
            var x = a.Get(id)!.Clone(); x.Notes = "version A"; a.Upsert(x); Thread.Sleep(5);
            var y = b.Get(id)!.Clone(); y.Notes = "version B"; b.Upsert(y);
            await ExchangeAsync(a, b);
            foreach (var s in new[] { a, b })
            {
                Assert.Equal("Commun,Depuis A,Depuis B", string.Join(',', s.Items.Select(i => i.Title).Order()), "réunion");
                Assert.Equal("version B", s.Get(id)!.Notes, "la plus récente");
                Assert.Equal("version A", VaultSession.ConflictItem(s.Get(id)!.Conflicts!.Single()).Notes, "l'autre est gardée");
            }
            Assert.Equal("contenu", System.Text.Encoding.UTF8.GetString(b.ReadAttachment(fromA.Id, file.Id)), "pièce jointe");
            Assert.Equal(a.DirectSnapshot().Digest, b.DirectSnapshot().Digest, "plus rien à échanger");
            Assert.Equal(0, Directory.GetFiles(b.FilePath + ".pj", "*.part").Length, "pas de reste");

            // Mot de passe maître changé sur un appareil : l'autre le suit.
            await a.ChangePasswordAsync(Tmp.Pw, "Nouveau-mot-de-passe-2027!");
            await ExchangeAsync(b, a);
            using var again = await VaultSession.OpenAsync(b.FilePath, "Nouveau-mot-de-passe-2027!");
            Assert.Equal(3, again.Items.Count(), "ouvert avec le nouveau mot de passe");
        }
    }

    [Test("Synchro directe : un nouvel appareil reçoit le coffre avec le code, une seule fois, puis reste à jour")]
    public static async Task PairThenFollow()
    {
        var folder = Tmp.Dir();
        using var a = VaultSession.Create(Path.Combine(Tmp.Dir(), "Mon coffre.vault"), Tmp.Pw, null);
        var n = Note(a, "Premier"); var att = a.AddAttachment(n.Id, "x.txt", "abc"u8.ToArray(), "text/plain");
        using var service = new DirectService(a, "PC", discover: false, IPAddress.Loopback);
        var at = new[] { new IPEndPoint(IPAddress.Loopback, service.Port) };
        Task<(string Path, string Device)> Join(string code) => DirectService.JoinAsync(code, at, folder, "Mac", false, Limit);
        await Assert.ThrowsAsync<DirectException>(() => Join(PairInvite.NewCode()), "aucune association ouverte");
        var invite = service.BeginPairing()!;
        await Assert.ThrowsAsync<DirectException>(() => Join(PairInvite.NewCode()), "mauvais code");
        var joined = new TaskCompletionSource<string>(); service.Joined += d => joined.TrySetResult(d);
        var got = await Join(invite.Code);
        Assert.Equal("Mac", await joined.Task.WaitAsync(Limit), "nom annoncé");
        Assert.Equal("Mon coffre.vault", Path.GetFileName(got.Path), "même nom");
        await Assert.ThrowsAsync<DirectException>(() => Join(invite.Code), "code déjà utilisé");

        using var b = await VaultSession.OpenAsync(got.Path, Tmp.Pw);
        Assert.Equal("abc", System.Text.Encoding.UTF8.GetString(b.ReadAttachment(n.Id, att.Id)), "pièce jointe reçue");
        using var other = new DirectService(b, "Mac", discover: false, IPAddress.Loopback) { Extra = at };
        var arrived = new TaskCompletionSource(); a.Changed += () => { if (a.Items.Any(i => i.Title == "Ajouté sur le Mac")) arrived.TrySetResult(); };
        Note(b, "Ajouté sur le Mac");
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30));
        for (var i = 0; i < 200 && !other.Devices.ContainsKey("PC"); i++) await Task.Delay(50); // la fin de l'échange suit la fusion
        Assert.True(other.Devices.ContainsKey("PC"), "appareil connu");
    }

    [Test("Synchro directe : code d'association, QR code et adresses")]
    public static void Codes()
    {
        var i = new PairInvite(PairInvite.NewCode(), 47923, ["192.168.1.20", "10.0.0.4"]);
        var p = PairInvite.Parse(i.ToUri())!;
        Assert.Equal(i.ToUri(), p.ToUri(), "aller-retour");
        Assert.Equal(i.Code, PairInvite.Normalize(" " + i.Display.ToLowerInvariant() + " "), "code tapé");
        var (pixels, size) = QrImage.Draw(i.ToUri(), 6);
        var read = new ZXing.QrCode.QRCodeReader().decode(new ZXing.BinaryBitmap(new ZXing.Common.HybridBinarizer(new ZXing.RGBLuminanceSource(pixels, size, size, ZXing.RGBLuminanceSource.BitmapFormat.BGRA32))));
        Assert.Equal(i.ToUri(), read.Text, "QR code relu");
        foreach (var bad in new[] { null, "", "https://exemple.fr", "asukey://pair?c=ABC&p=1", "asukey://pair?c=" + i.Code + "&p=99999" }) Assert.True(PairInvite.Parse(bad) == null, "refusé : " + bad);
        Assert.Equal(0, PairInvite.Parse("asukey://pair?c=" + i.Code + "&p=80&a=exemple.fr")!.Addresses.Count, "adresses seulement");
        Assert.True(DirectService.IsLocal(IPAddress.Parse("192.168.0.9")) && DirectService.IsLocal(IPAddress.Parse("172.20.0.1")) && !DirectService.IsLocal(IPAddress.Parse("8.8.8.8")) && !DirectService.IsLocal(IPAddress.Parse("172.32.0.1")), "réseau privé");
    }

    [Test("Synchro directe : annonce mDNS relue, paquets mal formés ignorés")]
    public static void Packets()
    {
        var raw = Mdns.Announce(7, "asukey-ab12", 47923, [IPAddress.Parse("192.168.1.20")], 120);
        var packet = Mdns.Parse(raw)!;
        Assert.Equal(new DirectPeer("asukey-ab12", IPAddress.Parse("192.168.1.20"), 47923), Mdns.Peers(packet.Records).Single(), "appareil");
        Assert.Equal(0, Mdns.Peers(Mdns.Parse(Mdns.Announce(0, "x", 1, [IPAddress.Loopback], 0))!.Records).Count, "départ");
        var q = Mdns.Parse(Mdns.Query(0, true))!;
        Assert.True(!q.Response && q.Questions.Single() is { Name: Mdns.Service, Type: 12, Unicast: true }, "question");
        for (var n = 0; n < raw.Length; n++) Mdns.Parse(raw.AsSpan(0, n));
        var random = new Random(1);
        for (var n = 0; n < 20000; n++) { var bad = (byte[])raw.Clone(); for (var k = 0; k < 4; k++) bad[random.Next(bad.Length)] = (byte)random.Next(256); if (Mdns.Parse(bad) is { } p) Mdns.Peers(p.Records); }
    }
}
