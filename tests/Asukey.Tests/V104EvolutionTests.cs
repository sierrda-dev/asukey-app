using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Bridge;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Ssh;
using Asukey.Core.Vault;

namespace Asukey.Tests;

public static class V104EvolutionTests
{
    [Test("Presse-papiers : empreinte SHA-256 comparée et effacée sans garder le secret en clair")]
    public static void ClipboardDigestChecks()
    {
        var digest = ClipboardDigest.Compute("MotDePasse!99");
        Assert.True(ClipboardDigest.Matches(digest, "MotDePasse!99"), "même contenu reconnu");
        Assert.False(ClipboardDigest.Matches(digest, "AutreChose"), "contenu différent rejeté");
        Assert.False(ClipboardDigest.Matches(digest, null), "null rejeté");
        ClipboardDigest.Clear(ref digest);
        Assert.True(digest == null, "référence effacée");
        Assert.False(ClipboardDigest.Matches(digest, "MotDePasse!99"));
    }

    [Test("Applications bureau : app://, clients connus et exclusion des navigateurs")]
    public static void DesktopAppMatching()
    {
        var rdp = new VaultItem { Id = "1", Category = Categories.Login, Title = "Serveur Prod" };
        rdp.Fields["url"] = "app://mstsc.exe";
        Assert.True(AppMatch.Matches(rdp, "mstsc", "Serveur Prod — Bureau à distance"));
        Assert.False(AppMatch.Matches(rdp, "notepad"));

        var vpn = new VaultItem { Id = "2", Category = Categories.Login, Title = "OpenVPN Bureau" };
        Assert.True(AppMatch.Matches(vpn, "openvpn-gui"));
        Assert.False(AppMatch.Matches(vpn, "chrome"), "navigateur exclu (géré par l'extension)");

        var steam = new VaultItem { Id = "3", Category = Categories.Login, Title = "Steam Perso" };
        Assert.True(AppMatch.Matches(steam, "steam"));
    }

    [Test("Recherche tolérante aux fautes : githbu trouve GitHub, jamais les secrets")]
    public static void FuzzySearchChecks()
    {
        var s = new ItemSearch();
        var gh = new VaultItem { Id = "1", Category = Categories.Login, Title = "GitHub", Updated = 1 };
        gh.Fields["username"] = "sierra";
        gh.Fields["password"] = "SecretUltraPrivé!";
        Assert.False(s.Matches(gh, "githbu"), "recherche stricte reste exacte");
        Assert.True(s.MatchesFuzzy(gh, "githbu"), "transposition reconnue en mode flou");
        Assert.True(s.MatchesFuzzy(gh, "siera"), "omission reconnue en mode flou");
        Assert.False(s.MatchesFuzzy(gh, "SecretUltraPrive"), "secrets exclus même en mode flou");
    }

    [Test("Agent SSH : approbation temporaire mise en cache puis révoquée au verrouillage")]
    public static async Task SshTemporaryApproval()
    {
        var key = SshKey.Generate("ed25519", "clef-test");
        var prompts = 0;
        var next = SshApproval.AllowTemporary;
        var agent = new SshAgent(() => [key], (_, client) =>
        {
            prompts++;
            Assert.Equal("git.exe", client);
            return Task.FromResult(next);
        }) { TemporaryDuration = TimeSpan.FromMinutes(5) };

        byte[] SignPacket()
        {
            var w = new SshWriter();
            w.Byte(13); w.String(key.PublicBlob); w.String(Encoding.UTF8.GetBytes("commit")); w.UInt32(0);
            var body = w.ToArray();
            var frame = new byte[4 + body.Length];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)body.Length);
            body.CopyTo(frame, 4);
            return frame;
        }

        async Task<byte> SendOneAsync(byte[] packet)
        {
            using var ms = new MemoryStream();
            ms.Write(packet); ms.Position = 0;
            // Wrap input/output separately via duplex pipe
            var (c, s) = CreateDuplex();
            var serve = agent.HandleAsync(s, "git.exe");
            await c.WriteAsync(packet);
            var lenBuf = new byte[4];
            await c.ReadExactlyAsync(lenBuf);
            var len = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(lenBuf);
            var reply = new byte[len];
            await c.ReadExactlyAsync(reply);
            c.Dispose();
            await serve;
            s.Dispose();
            return reply[0];
        }

        static (Stream A, Stream B) CreateDuplex()
        {
            var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var accept = listener.AcceptTcpClientAsync();
            var client = new System.Net.Sockets.TcpClient();
            client.Connect(System.Net.IPAddress.Loopback, port);
            var server = accept.GetAwaiter().GetResult();
            listener.Stop();
            return (client.GetStream(), server.GetStream());
        }

        var pkt = SignPacket();
        Assert.Equal((byte)14, await SendOneAsync(pkt), "1re signature autorisée");
        Assert.Equal((byte)14, await SendOneAsync(pkt), "2e signature utilise le cache temporaire");
        Assert.Equal(1, prompts, "une seule invite demandée");

        agent.ClearApprovals();
        next = SshApproval.Deny;
        Assert.Equal((byte)5, await SendOneAsync(pkt), "refusé après ClearApprovals");
        Assert.Equal(2, prompts);
    }

    [Test("CXF chiffré : aller-retour, rejet mot de passe faux, rejet altération et refus en import clair")]
    public static void EncryptedCxfRoundTrip()
    {
        var item = new VaultItem { Id = "i1", Category = Categories.Login, Title = "GitHub" };
        item.Fields["username"] = "alice";
        item.Fields["password"] = "Vache-Lune-Soleil-99!";
        item.Fields["url"] = "https://github.com";

        var fastKdf = new Kdf("argon2id", Memory: 19456, Passes: 2, Parallelism: 1);
        var enc = Cxf.ExportEncrypted([item], "Alice", "Perso", "Export-MotDePasse-123!", fastKdf);
        Assert.False(enc.Contains("Vache-Lune-Soleil-99", StringComparison.Ordinal), "aucun secret en clair");
        Assert.True(Cxf.IsEncrypted(enc), "détecté comme CXF chiffré");

        Assert.Throws<ImportException>(() => Importers.Cxf(enc));
        Assert.Throws<ImportException>(() => Cxf.ImportEncrypted(enc, "MauvaisMotDePasse!"));

        var res = Cxf.ImportEncrypted(enc, "Export-MotDePasse-123!");
        Assert.Equal(1, res.Items.Count);
        Assert.Equal("GitHub", res.Items[0].Title);
        Assert.Equal("Vache-Lune-Soleil-99!", res.Items[0].Field("password"));

        // Altération de l'enveloppe détectée
        var obj = JsonNode.Parse(enc)!.AsObject();
        var ct = obj["ct"]!.GetValue<string>();
        var mutated = (ct[0] == 'A' ? 'B' : 'A') + ct[1..];
        obj["ct"] = mutated;
        Assert.Throws<ImportException>(() => Cxf.ImportEncrypted(obj.ToJsonString(), "Export-MotDePasse-123!"));
    }
}
