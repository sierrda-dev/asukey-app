using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Import;
using Asukey.Core.Json;
using Asukey.Core.Model;

namespace Asukey.Core.Vault;

/// <summary>
/// Export chiffré d'un coffre (0.1.8) : fichier « .asukey-export » protégé par un mot de passe choisi au moment de
/// l'export (Argon2id, puis AES-256-GCM). Il sert de sauvegarde d'un seul coffre, ou à le transmettre à un autre asukey,
/// qui le rouvre par Réglages › Importer. Les pièces jointes ne sont pas incluses.
/// </summary>
public static class VaultExport
{
    public const string Extension = ".asukey-export";
    private const string Format = "asukey-export";
    public static int MinPasswordLength => 10;

    /// <summary>Crée le fichier (texte JSON) ; <paramref name="kdf"/> remplaçable pour les tests.</summary>
    public static byte[] Create(string vaultName, IEnumerable<VaultItem> items, string password, Kdf? kdf = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength) throw new VaultException("EXPORT_PASSWORD", $"Mot de passe d'export trop court ({MinPasswordLength} caractères minimum)");
        kdf ??= Kdf.Default;
        var list = items.Where(i => i.DeletedAt == null).Select(i =>
        {
            var c = i.Clone();
            c.VaultId = ""; c.Attachments = null; c.Versions = null; c.Conflicts = null; c.Ignore = null; c.Pending = null; c.By = null;
            return c;
        }).ToList();
        var payload = new JsonObject
        {
            ["vault"] = vaultName,
            ["items"] = JsonSerializer.SerializeToNode(list, Canon.Options),
        };
        var salt = Enc.Random(16);
        var iv = Enc.Random(12);
        var header = new JsonObject
        {
            ["format"] = Format, ["version"] = 1, ["vault"] = vaultName, ["items"] = list.Count, ["created"] = Clock.Now(),
            ["kdf"] = new JsonObject { ["name"] = "argon2id", ["memory"] = kdf.Memory, ["passes"] = kdf.Passes, ["parallelism"] = kdf.Parallelism, ["salt"] = Enc.B64(salt) },
        };
        var key = kdf.Derive(password, salt);
        var plain = Encoding.UTF8.GetBytes(payload.ToJsonString());
        try
        {
            var ct = new byte[plain.Length]; var tag = new byte[16];
            using (var g = new AesGcm(key, 16)) g.Encrypt(iv, plain, ct, tag, Aad(header));
            header["iv"] = Enc.B64(iv);
            header["ct"] = Enc.B64([.. ct, .. tag]);
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
        return Encoding.UTF8.GetBytes(header.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Le fichier est-il un export asukey (sans le déchiffrer) ?</summary>
    public static bool IsExport(ReadOnlySpan<byte> file)
    {
        try { return JsonNode.Parse(Encoding.UTF8.GetString(file)) is JsonObject o && o["format"]?.GetValue<string>() == Format; }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Lit un export : nouveaux identifiants, tag « importé ». Mot de passe faux ou fichier modifié : ImportException.</summary>
    public static ImportResult Read(byte[] file, string password)
    {
        JsonObject h;
        try { h = JsonNode.Parse(Encoding.UTF8.GetString(file)) as JsonObject ?? throw new ImportException("Fichier d'export illisible."); }
        catch (JsonException) { throw new ImportException("Fichier d'export illisible."); }
        if (h["format"]?.GetValue<string>() != Format) throw new ImportException("Ce fichier n'est pas un export asukey.");
        if (h["version"]?.GetValue<int>() != 1) throw new ImportException("Export créé par une version plus récente d'asukey : mets asukey à jour.");
        var k = h["kdf"] as JsonObject ?? throw new ImportException("Fichier d'export illisible.");
        int memory = k["memory"]?.GetValue<int>() ?? 0, passes = k["passes"]?.GetValue<int>() ?? 0, par = k["parallelism"]?.GetValue<int>() ?? 0;
        // Paramètres bornés (Kdf.Check) : un fichier piégé ne peut pas bloquer l'ordinateur.
        var kdf = new Kdf("argon2id", Memory: memory, Passes: passes, Parallelism: par);
        if (k["name"]?.GetValue<string>() != "argon2id") throw new ImportException("Fichier d'export illisible.");
        try { kdf.Check(); } catch (VaultException) { throw new ImportException("Fichier d'export illisible."); }
        var salt = Enc.UnB64(k["salt"]?.GetValue<string>());
        var iv = Enc.UnB64(h["iv"]?.GetValue<string>());
        var blob = Enc.UnB64(h["ct"]?.GetValue<string>());
        if (salt.Length < 16 || iv.Length != 12 || blob.Length < 16) throw new ImportException("Fichier d'export illisible.");

        byte[] key;
        try { key = kdf.Derive(password ?? "", salt); }
        catch (VaultException) { throw new ImportException("Mot de passe incorrect, ou fichier modifié."); }
        var ct = blob.AsSpan(0, blob.Length - 16); var tag = blob.AsSpan(blob.Length - 16);
        var plain = new byte[ct.Length];
        try
        {
            using var g = new AesGcm(key, 16);
            g.Decrypt(iv, ct, tag, plain, Aad(h));
        }
        catch (AuthenticationTagMismatchException) { throw new ImportException("Mot de passe incorrect, ou fichier modifié."); }
        finally { CryptographicOperations.ZeroMemory(key); }

        try
        {
            var p = JsonNode.Parse(plain)!.AsObject();
            var name = p["vault"]?.GetValue<string>() ?? "";
            var r = new ImportResult { Source = name.Length > 0 ? $"asukey ({name})" : "asukey" };
            var now = Clock.Now();
            foreach (var it in p["items"].Deserialize<List<VaultItem>>(Canon.Options) ?? [])
            {
                it.Id = Enc.Id(); it.VaultId = ""; it.Attachments = null;
                if (it.Created == 0) it.Created = now;
                if (!it.Tags.Contains("importé")) it.Tags.Add("importé");
                r.Items.Add(it);
            }
            return r;
        }
        catch (JsonException) { throw new ImportException("Fichier d'export illisible."); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    /// <summary>En-tête authentifié : toute modification (paramètres, nom, nombre d'éléments) est détectée.</summary>
    private static byte[] Aad(JsonObject header)
    {
        var o = new JsonObject();
        foreach (var name in new[] { "format", "version", "vault", "items", "created", "kdf" }) o[name] = header[name]?.DeepClone();
        return Encoding.UTF8.GetBytes(o.ToJsonString());
    }
}
