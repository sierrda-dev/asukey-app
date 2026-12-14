using System.Text.Json;
using Asukey.Core.Crypto;

namespace Asukey.Tests;

/// <summary>Primitives validées contre des vecteurs produits par Node.js/OpenSSL et hash-wasm (tools/vectors).</summary>
public static class CryptoTests
{
    private static readonly JsonElement V = JsonElement.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", "crypto.json")));
    private static byte[] H(JsonElement e, string k) => e.TryGetProperty(k, out var v) ? Convert.FromHexString(v.GetString()!) : [];

    [Test("BLAKE2b = hash-wasm")]
    public static void Blake2bVectors()
    {
        foreach (var c in V.GetProperty("blake2b").EnumerateArray())
            Assert.Bytes(H(c, "out"), Blake2b.Hash(c.GetProperty("len").GetInt32(), H(c, "msg")), "blake2b");
    }

    [Test("Argon2 d/i/id (dont 64 Mio, 4 voies, secret) = hash-wasm")]
    public static void Argon2Vectors()
    {
        foreach (var c in V.GetProperty("argon2").EnumerateArray())
        {
            var type = c.GetProperty("t").GetString() switch { "argon2d" => Argon2Type.Argon2d, "argon2i" => Argon2Type.Argon2i, _ => Argon2Type.Argon2id };
            var tag = Argon2.Hash(type, H(c, "pw"), H(c, "salt"), c.GetProperty("m").GetInt32(), c.GetProperty("it").GetInt32(), c.GetProperty("p").GetInt32(), c.GetProperty("len").GetInt32(), H(c, "secret"));
            Assert.Bytes(H(c, "tag"), tag, $"{type} m={c.GetProperty("m").GetInt32()}");
        }
    }

    [Test("Ed25519 : clé publique et signature = OpenSSL, vérification")]
    public static void Ed25519Vectors()
    {
        foreach (var c in V.GetProperty("ed25519").EnumerateArray())
        {
            var seed = H(c, "seed"); var msg = H(c, "msg");
            Assert.Bytes(H(c, "pub"), Curve25519.Ed25519PublicKey(seed), "clé publique");
            Assert.Bytes(H(c, "sig"), Curve25519.Ed25519Sign(seed, msg), "signature");
            Assert.True(Curve25519.Ed25519Verify(H(c, "pub"), msg, H(c, "sig")), "vérification");
            var bad = H(c, "sig"); bad[5] ^= 1;
            Assert.False(Curve25519.Ed25519Verify(H(c, "pub"), msg, bad), "signature altérée refusée");
        }
    }

    [Test("X25519 : clé publique et secret partagé = OpenSSL")]
    public static void X25519Vectors()
    {
        foreach (var c in V.GetProperty("x25519").EnumerateArray())
        {
            Assert.Bytes(H(c, "pub"), Curve25519.X25519PublicKey(H(c, "priv")), "clé publique");
            Assert.Bytes(H(c, "shared"), Curve25519.X25519SharedSecret(H(c, "priv"), H(c, "peer")), "secret partagé");
        }
    }

    [Test("scrypt = OpenSSL")]
    public static void ScryptVectors()
    {
        foreach (var c in V.GetProperty("scrypt").EnumerateArray())
            Assert.Bytes(H(c, "dk"), Scrypt.Derive(H(c, "pw"), H(c, "salt"), c.GetProperty("N").GetInt32(), c.GetProperty("r").GetInt32(), c.GetProperty("p").GetInt32(), 32), "scrypt");
    }

    [Test("ChaCha20 = OpenSSL")]
    public static void ChaChaVectors()
    {
        foreach (var c in V.GetProperty("chacha20").EnumerateArray())
        {
            var data = H(c, "pt");
            new ChaCha20(H(c, "key"), H(c, "nonce")).Transform(data);
            Assert.Bytes(H(c, "ct"), data, "chacha20");
        }
    }
}
