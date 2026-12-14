using System.Security.Cryptography;
using System.Text;

namespace Asukey.Core.Vault;

/// <summary>
/// Clé secrète de l'appareil (0.0.7), combinée au mot de passe maître : 128 bits aléatoires,
/// combinés au mot de passe maître. Format affiché : C7-XXXXXX-XXXXX-XXXXX-XXXXX-XXXXX.
/// </summary>
public static class SecretKey
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // 31 symboles, 26 tirages ≈ 128,8 bits
    private const string Prefix = "C7";

    public static string New()
    {
        var c = new char[26];
        for (var i = 0; i < c.Length; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return Prefix + new string(c);
    }

    /// <summary>Majuscules, sans tirets ni espaces ; O→0 et I/L→1 ne sont pas utilisés par l'alphabet.</summary>
    public static string Normalize(string key)
    {
        var s = new string(key.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        if (!s.StartsWith(Prefix, StringComparison.Ordinal)) s = Prefix + s;
        if (s.Length != 28 || s[2..].Any(ch => !Alphabet.Contains(ch, StringComparison.Ordinal))) throw new VaultException("SECRET_KEY_WRONG", "Clé secrète invalide (format C7-XXXXXX-XXXXX-XXXXX-XXXXX-XXXXX)");
        return s;
    }

    public static string Format(string key)
    {
        var n = Normalize(key);
        return $"{n[..2]}-{n[2..8]}-{n[8..13]}-{n[13..18]}-{n[18..23]}-{n[23..28]}";
    }

    /// <summary>Identifiant public de la clé (stocké dans le fichier du coffre, ne révèle rien de la clé).</summary>
    public static string IdOf(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes("coffre-sk-id|" + Normalize(key))))[..16];
}

/// <summary>Rangement des clés secrètes sur l'appareil.</summary>
public interface ISecretKeyStore
{
    string? Get(string id);
    void Put(string id, string secretKey);
    void Remove(string id);
}

public sealed class MemorySecretKeyStore : ISecretKeyStore
{
    private readonly Dictionary<string, string> _keys = [];
    public string? Get(string id) => _keys.GetValueOrDefault(id);
    public void Put(string id, string secretKey) => _keys[id] = secretKey;
    public void Remove(string id) => _keys.Remove(id);
}
