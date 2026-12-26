using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;

namespace Asukey.Core.Vault;

public class VaultException(string code, string? message = null) : Exception(message ?? code)
{
    public string Code { get; } = code;
}

/// <summary>Paramètres de dérivation de clé, tels qu'écrits dans l'en-tête du fichier.</summary>
public sealed record Kdf(string Name, int Memory = 0, int Passes = 0, int Parallelism = 0, int N = 0, int R = 0, int P = 0)
{
    public static readonly Kdf Default = new("argon2id", Memory: 65536, Passes: 3, Parallelism: 4); // 64 Mio

    /* ---------- Réglage selon l'appareil (0.1.5) ----------
     * Les nouveaux mots de passe sont dérivés avec le réglage le plus coûteux que cet appareil calcule en environ
     * une seconde : 256 Mio si possible, jamais moins que 64 Mio. Chaque doublement multiplie d'autant le coût d'une
     * attaque par force brute sur un fichier volé. Mêmes paliers sur Mac (VaultFile.swift). */
    public static readonly Kdf[] Ladder =
    [
        new("argon2id", Memory: 262144, Passes: 3, Parallelism: 4),
        new("argon2id", Memory: 196608, Passes: 3, Parallelism: 4),
        new("argon2id", Memory: 131072, Passes: 3, Parallelism: 4),
        Default,
    ];
    /// <summary>Durée visée pour une dérivation.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(1.2);
    /// <summary>Pour les tests : réglage imposé (sinon calibré sur cet appareil).</summary>
    public static Kdf? TargetOverride { get; set; }
    private static Kdf? _calibrated;
    private static readonly Lock CalibrationLock = new();

    /// <summary>
    /// Réglage visé sur cet appareil. Mesuré une fois par lancement (une dérivation de 16 Mio, quelques dizaines de
    /// millisecondes) puis extrapolé : le temps d'Argon2id est proportionnel à la mémoire × le nombre de passes.
    /// </summary>
    public static Kdf Target
    {
        get
        {
            if (TargetOverride is { } o) return o;
            lock (CalibrationLock)
            {
                if (_calibrated is { } c) return c;
                var probe = new Kdf("argon2id", Memory: 16384, Passes: 1, Parallelism: 4);
                var pw = "calibration"u8.ToArray(); var salt = new byte[16];
                Argon2.Hash(Argon2Type.Argon2id, pw, salt, probe.Memory, 1, 4); // échauffement (compilation à la volée)
                var sw = System.Diagnostics.Stopwatch.StartNew();
                CryptographicOperations.ZeroMemory(Argon2.Hash(Argon2Type.Argon2id, pw, salt, probe.Memory, 1, 4));
                var unit = sw.Elapsed.TotalSeconds / probe.Memory; // secondes par Kio et par passe
                _calibrated = Ladder.FirstOrDefault(k => unit * k.Memory * k.Passes <= Budget.TotalSeconds) ?? Default;
                return _calibrated;
            }
        }
    }

    /// <summary>Vrai si ce réglage protège moins que <paramref name="other"/> (le coffre gagne à être ré-enveloppé).</summary>
    public bool IsWeakerThan(Kdf other) => Name != "argon2id" || (long)Memory * Passes < (long)other.Memory * other.Passes;

    public void Check()
    {
        static bool In(int v, int lo, int hi) => v >= lo && v <= hi;
        var ok = Name switch
        {
            "argon2id" => In(Memory, 19456, 1048576) && In(Passes, 2, 16) && In(Parallelism, 1, 16),
            "scrypt" => In(N, 1 << 14, 1 << 20) && (N & (N - 1)) == 0 && In(R, 8, 16) && In(P, 1, 4),
            _ => false,
        };
        if (!ok) throw new VaultException("KDF", "Paramètres de dérivation refusés");
    }

    public byte[] Derive(string password, byte[] salt)
    {
        Check();
        if (string.IsNullOrEmpty(password)) throw new VaultException("PASSWORD");
        var pw = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
        try
        {
            return Name == "argon2id"
                ? Argon2.Hash(Argon2Type.Argon2id, pw, salt, Memory, Passes, Parallelism)
                : Scrypt.Derive(pw, salt, N, R, P, 32);
        }
        finally { CryptographicOperations.ZeroMemory(pw); }
    }

#pragma warning disable CA1507 // clés JSON du format de fichier, pas des noms de paramètres
    internal JsonObject ToJson(string saltB64) => Name == "argon2id"
        ? new JsonObject { ["name"] = Name, ["memory"] = Memory, ["passes"] = Passes, ["parallelism"] = Parallelism, ["salt"] = saltB64 }
        : new JsonObject { ["name"] = Name, ["N"] = N, ["r"] = R, ["p"] = P, ["salt"] = saltB64 };

    internal static Kdf FromJson(JsonObject o)
    {
        int I(string k) => o[k] is JsonValue v && v.TryGetValue<int>(out var x) ? x : (o[k] is JsonValue v2 && v2.TryGetValue<double>(out var d) ? (int)d : 0);
        return new Kdf(o["name"]?.GetValue<string>() ?? "", I("memory"), I("passes"), I("parallelism"), I("N"), I("r"), I("p"));
    }
#pragma warning restore CA1507

}

/// <summary>
/// Fichier de coffre chiffré.
///
/// v3 (actuel) — hiérarchie de clés :
///   { format, version: 3, kdf: { name: 'argon2id', memory, passes, parallelism, salt },
///     wrap: { iv, tag, ct },        clé des données (DEK, 256 bits aléatoires) chiffrée par la clé dérivée du mot de passe
///     recovery?: { v, salt, iv, tag, ct },   DEK chiffrée par la clé de récupération
///     iv, tag, data }               données chiffrées par la DEK, AAD = JSON canonique de { format, version, kdf, iv }
///   Changer de mot de passe ne ré-enveloppe que la DEK : la clé de récupération et Windows Hello restent valables.
/// v2 (Electron 2.1) : données chiffrées directement par la clé Argon2id. Lu puis converti en v3.
/// v1 (Electron 2.0) : scrypt, AAD dans l'ordre d'insertion. Lu puis converti en v3.
/// </summary>
public sealed class VaultFile
{
    public const string Format = "coffre-vault";
    public int Version { get; private init; }
    public Kdf Kdf { get; private init; } = Kdf.Default;
    public byte[] Salt { get; private init; } = [];
    public string SaltB64 => Enc.B64(Salt);
    public JsonObject? Wrap { get; private init; }
    public JsonObject? Recovery { get; private init; }
    private JsonObject _raw = [];

    /// <summary>Lit l'en-tête ; tout fichier malformé ou piégé lève VaultException (FORMAT ou KDF), jamais autre chose.</summary>
    public static VaultFile Parse(string text)
    {
        try { return ParseCore(text); }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException or JsonException or KeyNotFoundException)
        {
            throw new VaultException("FORMAT");
        }
    }

    private static VaultFile ParseCore(string text)
    {
        JsonObject f;
        try { f = JsonNode.Parse(text) as JsonObject ?? throw new VaultException("FORMAT"); }
        catch (JsonException) { throw new VaultException("FORMAT"); }
        if (f["format"]?.GetValue<string>() != Format || f["kdf"] is not JsonObject kdfObj || f["iv"] is null || f["tag"] is null || f["data"] is null)
            throw new VaultException("FORMAT");
        var version = f["version"] is JsonValue vv && vv.TryGetValue<int>(out var ver) ? ver : 0;
        if (version is not (1 or 2 or 3)) throw new VaultException("FORMAT");
        var kdf = Kdf.FromJson(kdfObj);
        kdf.Check();
        if (version == 1 && kdf.Name != "scrypt") throw new VaultException("FORMAT");
        if (version == 3 && f["wrap"] is not JsonObject) throw new VaultException("FORMAT");
        // Champs chiffrés : chaînes base64 obligatoires (contrôlé ici plutôt qu'au déchiffrement).
        foreach (var k in new[] { "iv", "tag", "data" }) Enc.UnB64(f[k]!.GetValue<string>());
        if (f["wrap"] is JsonObject w) foreach (var k in new[] { "iv", "tag", "ct" }) Enc.UnB64(w[k]?.GetValue<string>() ?? throw new VaultException("FORMAT"));
        return new VaultFile { Version = version, Kdf = kdf, Salt = Enc.UnB64(kdfObj["salt"]?.GetValue<string>()), Wrap = f["wrap"] as JsonObject, Recovery = f["recovery"] as JsonObject, _raw = f };
    }

    private byte[] Aad()
    {
        if (Version == 1)
        {
            var k = (JsonObject)_raw["kdf"]!;
            // Ordre exact de la version 1 : format, version, kdf { name, N, r, p, salt }, iv.
            var sb = new StringBuilder();
            sb.Append("{\"format\":").Append(Canon.Stringify(Format)).Append(",\"version\":1,\"kdf\":{\"name\":").Append(Canon.Stringify(k["name"]!.GetValue<string>()))
              .Append(",\"N\":").Append(Kdf.N).Append(",\"r\":").Append(Kdf.R).Append(",\"p\":").Append(Kdf.P)
              .Append(",\"salt\":").Append(Canon.Stringify(k["salt"]!.GetValue<string>())).Append("},\"iv\":").Append(Canon.Stringify(_raw["iv"]!.GetValue<string>())).Append('}');
            return Encoding.UTF8.GetBytes(sb.ToString());
        }
        return Canon.Bytes(new JsonObject { ["format"] = Format, ["version"] = Version, ["kdf"] = _raw["kdf"]!.DeepClone(), ["iv"] = _raw["iv"]!.GetValue<string>() });
    }

    /// <summary>Clé des données à partir de la clé dérivée du mot de passe (v3), ou la clé elle-même (v1/v2).</summary>
    public byte[] DataKeyFromPasswordKey(byte[] kek) => Version == 3 ? UnwrapDek(Wrap!, kek, SaltB64) : (byte[])kek.Clone();

    /// <summary>Déchiffre les données avec la clé des données ; lève PASSWORD si la clé est fausse ou le fichier modifié.</summary>
    public byte[] Decrypt(byte[] dataKey)
    {
        var iv = Enc.UnB64(_raw["iv"]!.GetValue<string>());
        var tag = Enc.UnB64(_raw["tag"]!.GetValue<string>());
        var ct = Enc.UnB64(_raw["data"]!.GetValue<string>());
        var pt = new byte[ct.Length];
        if (iv.Length != 12 || tag.Length != 16) throw new VaultException("FORMAT");
        try
        {
            using var gcm = new AesGcm(dataKey, 16);
            gcm.Decrypt(iv, ct, tag, pt, Aad());
            return pt;
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException) { throw new VaultException("PASSWORD"); }
    }

    public static JsonObject WrapDek(byte[] dek, byte[] kek, string saltB64)
    {
        var iv = Enc.Random(12); var ct = new byte[dek.Length]; var tag = new byte[16];
        using (var g = new AesGcm(kek, 16)) g.Encrypt(iv, dek, ct, tag, Encoding.UTF8.GetBytes("coffre-kek|" + saltB64));
        return new JsonObject { ["iv"] = Enc.B64(iv), ["tag"] = Enc.B64(tag), ["ct"] = Enc.B64(ct) };
    }

    public static byte[] UnwrapDek(JsonObject wrap, byte[] kek, string saltB64)
    {
        try
        {
            var ct = Enc.UnB64(wrap["ct"]!.GetValue<string>()); var pt = new byte[ct.Length];
            using var g = new AesGcm(kek, 16);
            g.Decrypt(Enc.UnB64(wrap["iv"]!.GetValue<string>()), ct, Enc.UnB64(wrap["tag"]!.GetValue<string>()), pt, Encoding.UTF8.GetBytes("coffre-kek|" + saltB64));
            return pt;
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or FormatException or InvalidOperationException or NullReferenceException)
        {
            throw new VaultException("PASSWORD");
        }
    }

    public static string Encrypt(ReadOnlySpan<byte> plaintext, byte[] dek, byte[] salt, Kdf kdf, JsonObject wrap, JsonObject? recovery)
    {
        var iv = Enc.Random(12);
        var header = new JsonObject { ["format"] = Format, ["version"] = 3, ["kdf"] = kdf.ToJson(Enc.B64(salt)), ["iv"] = Enc.B64(iv) };
        var aad = Canon.Bytes(header);
        var ct = new byte[plaintext.Length];
        var tag = new byte[16];
        using (var gcm = new AesGcm(dek, 16)) gcm.Encrypt(iv, plaintext, ct, tag, aad);
        header["wrap"] = wrap.DeepClone();
        if (recovery != null) header["recovery"] = recovery.DeepClone();
        header["tag"] = Enc.B64(tag);
        header["data"] = Enc.B64(ct);
        return header.ToJsonString();
    }

    /// <summary>Écrit dans un fichier temporaire, force l'écriture sur disque puis remplace l'original (atomique).</summary>
    public static void WriteAtomic(string path, string text, bool backup = true)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        if (backup && File.Exists(path)) { try { File.Copy(path, path + ".bak", true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        var tmp = path + "." + Environment.ProcessId + "." + Enc.Hex(Enc.Random(4)) + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                fs.Write(bytes);
                fs.Flush(true);
            }
            Replace(tmp, path);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    /// <summary>
    /// Remplace le fichier. OneDrive, Dropbox ou un antivirus le tiennent parfois un instant : quelques essais rapprochés
    /// suffisent (1.0.1, un tiers de seconde au plus).
    /// </summary>
    private static void Replace(string tmp, string path)
    {
        for (var i = 1; ; i++)
        {
            try { File.Move(tmp, path, true); return; }
            catch (Exception e) when (i < 6 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(20 * i); }
        }
    }
}
