using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Asukey.Core.Bridge;
using Asukey.Core.Crypto;
using Asukey.Core.Settings;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>
/// 0.1.6.1 : sécurité des primitives écrites à la main. Les vecteurs viennent de sources indépendantes :
/// Project Wycheproof (cas limites et attaques connues, Apache 2.0) et des milliers d'entrées aléatoires calculées
/// par OpenSSL et hash-wasm (tools/vectors/gen-differential.js).
/// </summary>
public static class V0161SecurityTests
{
    private static JsonElement Load(string name) => JsonElement.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", name)));
    private static byte[] H(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? Convert.FromHexString(v.GetString()!) : [];

    [Test("Wycheproof X25519 : 518 cas (points de petit ordre, clés non canoniques, torsion…)")]
    public static void WycheproofX25519()
    {
        int valid = 0, refused = 0;
        foreach (var t in Load("wycheproof_x25519.json").GetProperty("tests").EnumerateArray())
        {
            var id = t.GetProperty("id").GetInt32();
            var result = t.GetProperty("result").GetString();
            var expected = H(t, "shared");
            byte[]? got;
            try { got = Curve25519.X25519SharedSecret(H(t, "priv"), H(t, "pub")); }
            catch (CryptographicException) { got = null; }
            if (result == "valid")
            {
                Assert.True(got != null, $"cas {id} : secret attendu");
                Assert.Bytes(expected, got!, $"cas {id}");
                valid++;
            }
            else
            {
                // « acceptable » : un secret nul doit être refusé ; sinon, le résultat doit être celui de la référence.
                if (expected.All(b => b == 0)) Assert.True(got == null, $"cas {id} : secret nul refusé");
                else if (got != null) Assert.Bytes(expected, got, $"cas {id} (acceptable)");
                if (got == null) refused++;
            }
        }
        Assert.True(valid > 200, $"cas valides vérifiés : {valid}");
        Assert.True(refused > 0, "des points de petit ordre sont refusés");
    }

    [Test("Wycheproof Ed25519 : 210 cas (signatures malléables, encodages non canoniques, petit ordre…)")]
    public static void WycheproofEd25519()
    {
        int valid = 0, invalid = 0;
        foreach (var t in Load("wycheproof_ed25519.json").GetProperty("tests").EnumerateArray())
        {
            var id = t.GetProperty("id").GetInt32();
            var result = t.GetProperty("result").GetString();
            var pk = H(t, "pk");
            bool ok;
            try { ok = Curve25519.Ed25519Verify(pk, H(t, "msg"), H(t, "sig")); }
            catch (Exception e) when (e is ArgumentException or CryptographicException or IndexOutOfRangeException) { ok = false; }
            if (result == "valid") { Assert.True(ok, $"cas {id} : signature valide acceptée"); valid++; }
            else if (result == "invalid") { Assert.False(ok, $"cas {id} ({t.GetProperty("comment").GetString()}) : signature invalide refusée"); invalid++; }
        }
        Assert.True(valid > 100 && invalid > 50, $"{valid} valides, {invalid} invalides vérifiés");
    }

    [Test("Différentiel : 300 BLAKE2b et 60 Argon2 aléatoires = hash-wasm")]
    public static void DifferentialHashes()
    {
        var v = Load("differential.json");
        foreach (var c in v.GetProperty("blake2b").EnumerateArray())
            Assert.Bytes(H(c, "out"), Blake2b.Hash(c.GetProperty("len").GetInt32(), H(c, "msg")), $"blake2b ({H(c, "msg").Length} octets → {c.GetProperty("len").GetInt32()})");
        foreach (var c in v.GetProperty("argon2").EnumerateArray())
        {
            var type = c.GetProperty("t").GetString() switch { "argon2d" => Argon2Type.Argon2d, "argon2i" => Argon2Type.Argon2i, _ => Argon2Type.Argon2id };
            int m = c.GetProperty("m").GetInt32(), it = c.GetProperty("it").GetInt32(), p = c.GetProperty("p").GetInt32(), len = c.GetProperty("len").GetInt32();
            Assert.Bytes(H(c, "tag"), Argon2.Hash(type, H(c, "pw"), H(c, "salt"), m, it, p, len), $"{type} m={m} t={it} p={p} len={len}");
        }
    }

    [Test("Différentiel : 120 Ed25519 et 120 X25519 aléatoires = OpenSSL")]
    public static void DifferentialCurves()
    {
        var v = Load("differential.json");
        foreach (var c in v.GetProperty("ed25519").EnumerateArray())
        {
            byte[] seed = H(c, "seed"), msg = H(c, "msg"), pub = H(c, "pub");
            Assert.Bytes(pub, Curve25519.Ed25519PublicKey(seed), "clé publique Ed25519");
            Assert.Bytes(H(c, "sig"), Curve25519.Ed25519Sign(seed, msg), "signature Ed25519 (déterministe)");
            Assert.True(Curve25519.Ed25519Verify(pub, msg, H(c, "sig")), "vérification");
            Assert.Equal(c.GetProperty("badValid").GetBoolean(), Curve25519.Ed25519Verify(pub, msg, H(c, "bad")), "signature altérée : même verdict qu'OpenSSL");
        }
        foreach (var c in v.GetProperty("x25519").EnumerateArray())
        {
            Assert.Bytes(H(c, "pub"), Curve25519.X25519PublicKey(H(c, "priv")), "clé publique X25519");
            Assert.Bytes(H(c, "shared"), Curve25519.X25519SharedSecret(H(c, "priv"), H(c, "peer")), "secret partagé X25519");
        }
    }

    private sealed class FakeHost : IBridgeHost
    {
        public VaultSession? Session => null;
        public AppSettings Settings { get; } = new();
        public void SaveSettings() { }
        public void ShowWindow() { }
        public Task<T> RunAsync<T>(Func<T> work) => Task.FromResult(work());
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        return port;
    }

    private static async Task<string> Http(int port, string raw)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        var s = c.GetStream();
        await s.WriteAsync(Encoding.ASCII.GetBytes(raw));
        using var r = new StreamReader(s, Encoding.UTF8);
        return await r.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static string Post(int port, string route, string body, string? host = null, string? origin = null, string? token = null) =>
        $"POST /v1/{route} HTTP/1.1\r\nHost: {host ?? "127.0.0.1:" + port}\r\n" + (origin != null ? $"Origin: {origin}\r\n" : "") + (token != null ? $"Authorization: Bearer {token}\r\n" : "")
        + $"Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

    [Test("Pont de l'extension : Host, origine, association et jeton vérifiés")]
    public static async Task BridgeChecks()
    {
        var host = new FakeHost(); var port = FreePort();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        Assert.True(bridge.Listening, "pont démarré");
        Assert.True((await Http(port, Post(port, "status", "{}", host: "evil.example:" + port))).Contains("\"HOST\"", StringComparison.Ordinal), "Host étranger refusé (DNS rebinding)");
        Assert.True((await Http(port, Post(port, "status", "{}", origin: "https://evil.example"))).Contains("\"ORIGIN\"", StringComparison.Ordinal), "page web refusée");
        Assert.True((await Http(port, Post(port, "status", "{}"))).Contains("\"UNPAIRED\"", StringComparison.Ordinal), "sans jeton : refusé");
        Assert.True((await Http(port, Post(port, "status", "{}", token: "faux"))).Contains("\"UNPAIRED\"", StringComparison.Ordinal), "jeton inconnu refusé");
        Assert.True((await Http(port, Post(port, "pair", "{\"code\":\"AAAA-AAAA\"}"))).Contains("PAIR_EXPIRED", StringComparison.Ordinal), "association sans code demandé refusée");
        var (code, _) = bridge.NewPairingCode();
        for (var i = 0; i < 5; i++) Assert.True((await Http(port, Post(port, "pair", "{\"code\":\"ZZZZ-ZZZZ\"}"))).Contains("\"ok\":false", StringComparison.Ordinal), "mauvais code");
        Assert.True((await Http(port, Post(port, "pair", "{\"code\":\"" + code + "\"}"))).Contains("PAIR_EXPIRED", StringComparison.Ordinal), "code annulé après 5 essais");
        (code, _) = bridge.NewPairingCode();
        var paired = await Http(port, Post(port, "pair", "{\"code\":\"" + code.ToLowerInvariant() + "\",\"name\":\"Test\"}", origin: "chrome-extension://abc"));
        var token = JsonElement.Parse(paired[paired.IndexOf('{', StringComparison.Ordinal)..]).GetProperty("token").GetString()!;
        Assert.Equal(1, host.Settings.Browsers.Count, "navigateur associé");
        Assert.False(host.Settings.Browsers[0].Hash.Contains(token, StringComparison.Ordinal), "jeton conservé seulement haché");
        var status = await Http(port, Post(port, "status", "{}", origin: "chrome-extension://abc", token: token));
        Assert.True(status.Contains("\"ok\":true", StringComparison.Ordinal) && status.Contains("\"unlocked\":false", StringComparison.Ordinal), "jeton accepté : " + status);
        Assert.True((await Http(port, Post(port, "login/list", "{\"origin\":\"https://exemple.fr\"}", token: token))).Contains("LOCKED", StringComparison.Ordinal), "coffre verrouillé : rien n'est livré");
    }

    [Test("Pont de l'extension : connexion muette fermée, connexions simultanées plafonnées")]
    public static async Task BridgeLimits()
    {
        var port = FreePort();
        var before = BridgeServer.RequestTimeout;
        BridgeServer.RequestTimeout = TimeSpan.FromMilliseconds(300);
        try
        {
            using var bridge = new BridgeServer(new FakeHost(), port);
            bridge.Start();
            // Une connexion qui n'envoie rien est fermée au bout du délai, sans attendre 2 minutes.
            using (var idle = new TcpClient())
            {
                await idle.ConnectAsync(IPAddress.Loopback, port);
                var buf = new byte[16];
                var n = await idle.GetStream().ReadAsync(buf).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(0, n, "connexion muette fermée par le pont");
            }
            // Au-delà du plafond, les connexions en trop sont fermées tout de suite, et le pont reste utilisable.
            BridgeServer.RequestTimeout = TimeSpan.FromSeconds(5);
            var hold = new List<TcpClient>();
            try
            {
                for (var i = 0; i < BridgeServer.MaxConnections; i++) { var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, port); hold.Add(c); }
                await Task.Delay(300);
                using (var extra = new TcpClient())
                {
                    await extra.ConnectAsync(IPAddress.Loopback, port);
                    var n = await extra.GetStream().ReadAsync(new byte[16]).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
                    Assert.Equal(0, n, "connexion en trop fermée");
                }
            }
            finally { foreach (var c in hold) c.Dispose(); }
            await Task.Delay(500);
            Assert.True((await Http(port, Post(port, "status", "{}"))).Contains("UNPAIRED", StringComparison.Ordinal), "le pont répond de nouveau");
        }
        finally { BridgeServer.RequestTimeout = before; }
    }

    [Test("Logos des sites : seules les adresses publiques sont contactées")]
    public static async Task PublicNetworkOnly()
    {
        foreach (var a in new[] { "8.8.8.8", "1.1.1.1", "151.101.1.69", "2606:4700:4700::1111", "2a00:1450:4007:80e::200e", "64:ff9b::808:808" })
            Assert.True(Asukey.Core.Tools.PublicNetwork.IsPublicAddress(IPAddress.Parse(a)), a + " publique");
        foreach (var a in new[] { "127.0.0.1", "10.1.2.3", "172.16.0.1", "172.31.255.255", "192.168.1.1", "169.254.169.254", "100.64.0.1", "0.0.0.0",
                     "224.0.0.1", "255.255.255.255", "192.0.2.10", "::1", "::", "fe80::1", "fd00::1", "fc00::5", "ff02::1", "::ffff:192.168.1.1", "64:ff9b::a00:1", "2001:db8::1" })
            Assert.False(Asukey.Core.Tools.PublicNetwork.IsPublicAddress(IPAddress.Parse(a)), a + " refusée");

        // Un serveur sur cet ordinateur n'est jamais joint, même par son nom.
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            using var http = new HttpClient(Asukey.Core.Tools.PublicNetwork.CreateHandler()) { Timeout = TimeSpan.FromSeconds(5) };
            foreach (var url in new[] { $"http://127.0.0.1:{port}/", $"http://localhost:{port}/", $"http://[::1]:{port}/" })
            {
                var e = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(url), url);
                Assert.True(e.Message.Contains("non publique", StringComparison.Ordinal) || e.InnerException?.Message.Contains("non publique", StringComparison.Ordinal) == true, url + " : " + e.Message);
            }
            Assert.False(listener.Pending(), "aucune connexion n'a atteint le serveur local");
        }
        finally { listener.Stop(); }
    }

    [Test("Ed25519 : entrées de mauvaise taille refusées sans exception")]
    public static void Ed25519Malformed()
    {
        var seed = Enc.Random(32);
        var pub = Curve25519.Ed25519PublicKey(seed);
        var sig = Curve25519.Ed25519Sign(seed, [1, 2, 3]);
        Assert.False(Curve25519.Ed25519Verify(pub, [1, 2, 3], sig.AsSpan(0, 63)), "signature courte");
        Assert.False(Curve25519.Ed25519Verify(pub, [1, 2, 3], [.. sig, 0]), "signature longue");
        Assert.False(Curve25519.Ed25519Verify(pub.AsSpan(0, 31), [1, 2, 3], sig), "clé courte");
        Assert.False(Curve25519.Ed25519Verify(new byte[32], [1, 2, 3], sig), "clé nulle");
        Assert.False(Curve25519.Ed25519Verify(pub, [1, 2, 3], new byte[64]), "signature nulle");
    }
}
