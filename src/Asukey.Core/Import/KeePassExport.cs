using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Import;

/// <summary>Résultat d'un export KeePass : le fichier et ce qui n'a pas pu y entrer.</summary>
public sealed record KeePassExportResult(byte[] File, int Entries, int Passkeys, int SkippedAttachments);

/// <summary>
/// Export au format KeePass KDBX 4 (0.4.0), lisible par KeePassXC, KeePass, KeePassDX, Strongbox… : tes données ne
/// dépendent jamais d'asukey. Chiffrement ChaCha20, dérivation Argon2id, protection interne des secrets comme
/// KeePassXC. Les passkeys sont écrites dans les attributs de KeePassXC (KPEX_PASSKEY_*), qui sait les utiliser ;
/// les codes 2FA dans l'attribut « otp ». Les pièces jointes ne sont pas incluses.
/// </summary>
public static class KeePassExport
{
    public const string Extension = ".kdbx";
    public static int MinPasswordLength => 10;

    /// <summary>Attribut qui garde la catégorie asukey (carte, Wi-Fi…) pour un retour sans perte.</summary>
    public const string CategoryAttribute = "ASUKEY_CATEGORY";

    private static readonly Guid ChaChaCipher = new("d6038a2b-8b6f-4cb5-a524-339a31dbb59a");
    private static readonly Guid Argon2idKdf = new("9e298b19-56db-4773-b23d-fc3ec6f0a1e6");
    private const int BlockSize = 1024 * 1024;

    /// <summary>Champs secrets des catégories, protégés dans le fichier (comme le mot de passe).</summary>
    private static readonly HashSet<string> SecretKeys = new(StringComparer.Ordinal) { "password", "number", "cvc", "pin", "iban", "credential", "secret", "privateKey", "idNumber" };
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal) { "Title", "UserName", "Password", "URL", "Notes", "otp", "Tags", CategoryAttribute };

    /// <summary>Crée la base. <paramref name="memoryKiB"/> et <paramref name="iterations"/> remplaçables pour les tests.</summary>
    public static KeePassExportResult Create(string databaseName, IEnumerable<VaultItem> items, string password, int memoryKiB = 65536, int iterations = 3)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw new ImportException($"Mot de passe de la base trop court ({MinPasswordLength} caractères minimum)");
        var list = items.Where(i => i.DeletedAt == null).ToList();

        var streamKey = Enc.Random(64);
        var sk = SHA512.HashData(streamKey);
        var inner = new ChaCha20(sk.AsSpan(0, 32), sk.AsSpan(32, 12));
        var (xml, entries, passkeys) = Xml(databaseName, list, inner);
        var skipped = list.Sum(i => i.Attachments?.Count ?? 0);

        // Contenu : en-tête interne (flux protégé ChaCha20 et sa clé), puis le XML ; compressé, puis chiffré.
        byte[] plain;
        using (var ms = new MemoryStream())
        {
            using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                Field(w, 1, BitConverter.GetBytes(3));
                Field(w, 2, streamKey);
                Field(w, 0, []);
                w.Write(xml);
            }
            plain = ms.ToArray();
        }
        CryptographicOperations.ZeroMemory(xml);
        byte[] payload;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(plain);
            payload = ms.ToArray();
        }
        CryptographicOperations.ZeroMemory(plain);

        var seed = Enc.Random(32); var iv = Enc.Random(12); var salt = Enc.Random(32);
        var header = Header(seed, iv, salt, memoryKiB, iterations);

        var composite = SHA256.HashData(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
        var transformed = Argon2.Hash(Argon2Type.Argon2id, composite, salt, memoryKiB, iterations, 4, 32);
        var masterKey = SHA256.HashData([.. seed, .. transformed]);
        var hmacBase = SHA512.HashData([.. seed, .. transformed, 1]);
        CryptographicOperations.ZeroMemory(composite); CryptographicOperations.ZeroMemory(transformed);
        new ChaCha20(masterKey, iv).Transform(payload);
        CryptographicOperations.ZeroMemory(masterKey);

        byte[] BlockKey(ulong index)
        {
            var b = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, index);
            return SHA512.HashData([.. b, .. hmacBase]);
        }

        using var file = new MemoryStream();
        using (var w = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(header);
            w.Write(SHA256.HashData(header));
            w.Write(HMACSHA256.HashData(BlockKey(ulong.MaxValue), header));
            ulong idx = 0;
            for (var off = 0; ; idx++)
            {
                var len = Math.Min(BlockSize, payload.Length - off);
                var data = payload.AsSpan(off, len).ToArray();
                var idxB = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(idxB, idx);
                var lenB = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(lenB, len);
                w.Write(HMACSHA256.HashData(BlockKey(idx), (byte[])[.. idxB, .. lenB, .. data]));
                w.Write(len);
                w.Write(data);
                if (len == 0) break;
                off += len;
            }
        }
        CryptographicOperations.ZeroMemory(hmacBase);
        return new KeePassExportResult(file.ToArray(), entries, passkeys, skipped);
    }

    private static void Field(BinaryWriter w, byte id, byte[] data) { w.Write(id); w.Write(data.Length); w.Write(data); }

    private static byte[] Header(byte[] seed, byte[] iv, byte[] salt, int memoryKiB, int iterations)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(0x9AA2D903u); w.Write(0xB54BFB67u);
            w.Write((ushort)0); w.Write((ushort)4); // KDBX 4.0
            Field(w, 2, ChaChaCipher.ToByteArray(bigEndian: true));
            Field(w, 3, BitConverter.GetBytes(1u)); // GZip
            Field(w, 4, seed);
            Field(w, 7, iv);
            Field(w, 11, KdfParameters(salt, memoryKiB, iterations));
            Field(w, 0, "\r\n\r\n"u8.ToArray());
        }
        return ms.ToArray();
    }

    /// <summary>Dictionnaire de variantes KeePass : Argon2id, sel, mémoire (octets), passes, parallélisme, version 0x13.</summary>
    private static byte[] KdfParameters(byte[] salt, int memoryKiB, int iterations)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write((ushort)0x0100);
            void Item(byte type, string name, byte[] value)
            {
                var n = Encoding.UTF8.GetBytes(name);
                w.Write(type); w.Write(n.Length); w.Write(n); w.Write(value.Length); w.Write(value);
            }
            Item(0x42, "$UUID", Argon2idKdf.ToByteArray(bigEndian: true));
            Item(0x42, "S", salt);
            Item(0x04, "P", BitConverter.GetBytes(4u));
            Item(0x05, "M", BitConverter.GetBytes((ulong)memoryKiB * 1024));
            Item(0x05, "I", BitConverter.GetBytes((ulong)iterations));
            Item(0x04, "V", BitConverter.GetBytes(0x13u));
            w.Write((byte)0);
        }
        return ms.ToArray();
    }

    /* ======================= XML ======================= */

    private static string Time(long unixMs)
    {
        var ticks = DateTimeOffset.FromUnixTimeMilliseconds(Math.Max(0, unixMs)).UtcTicks;
        var b = new byte[8]; BinaryPrimitives.WriteInt64LittleEndian(b, ticks / TimeSpan.TicksPerSecond);
        return Convert.ToBase64String(b);
    }

    private static (byte[] Xml, int Entries, int Passkeys) Xml(string databaseName, List<VaultItem> items, ChaCha20 inner)
    {
        var entries = 0; var passkeys = 0;
        var now = Clock.Now();
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false };
        using (var x = XmlWriter.Create(ms, settings))
        {
            x.WriteStartDocument(true);
            x.WriteStartElement("KeePassFile");
            x.WriteStartElement("Meta");
            x.WriteElementString("Generator", "asukey");
            x.WriteElementString("DatabaseName", databaseName);
            x.WriteStartElement("MemoryProtection");
            x.WriteElementString("ProtectTitle", "False"); x.WriteElementString("ProtectUserName", "False");
            x.WriteElementString("ProtectPassword", "True"); x.WriteElementString("ProtectURL", "False");
            x.WriteElementString("ProtectNotes", "False");
            x.WriteEndElement();
            x.WriteElementString("RecycleBinEnabled", "False");
            x.WriteEndElement(); // Meta

            x.WriteStartElement("Root");
            x.WriteStartElement("Group");
            x.WriteElementString("UUID", Convert.ToBase64String(Enc.Random(16)));
            x.WriteElementString("Name", databaseName.Length > 0 ? databaseName : "asukey");
            x.WriteElementString("IconID", "48");
            WriteTimes(x, now, now);
            x.WriteElementString("IsExpanded", "True");

            foreach (var it in items)
            {
                var keys = it.Passkeys ?? [];
                WriteEntry(x, inner, it, keys.Count > 0 ? keys[0] : null, null);
                entries++;
                if (keys.Count > 0) passkeys++;
                for (var i = 1; i < keys.Count; i++)
                {
                    // KeePassXC ne range qu'une passkey par entrée : les suivantes ont leur propre entrée.
                    WriteEntry(x, inner, it, keys[i], i + 1);
                    entries++; passkeys++;
                }
            }
            x.WriteEndElement(); // Group
            x.WriteStartElement("DeletedObjects"); x.WriteEndElement();
            x.WriteEndElement(); // Root
            x.WriteEndElement(); // KeePassFile
            x.WriteEndDocument();
        }
        return (ms.ToArray(), entries, passkeys);
    }

    private static void WriteTimes(XmlWriter x, long created, long updated)
    {
        x.WriteStartElement("Times");
        x.WriteElementString("CreationTime", Time(created));
        x.WriteElementString("LastModificationTime", Time(updated));
        x.WriteElementString("LastAccessTime", Time(updated));
        x.WriteElementString("ExpiryTime", Time(updated));
        x.WriteElementString("Expires", "False");
        x.WriteElementString("UsageCount", "0");
        x.WriteElementString("LocationChanged", Time(updated));
        x.WriteEndElement();
    }

    private static void WriteString(XmlWriter x, ChaCha20 inner, string key, string value, bool protect)
    {
        x.WriteStartElement("String");
        x.WriteElementString("Key", key);
        x.WriteStartElement("Value");
        if (protect && value.Length > 0)
        {
            // Protection interne : XOR avec le flux ChaCha20, dans l'ordre exact du document.
            var b = Encoding.UTF8.GetBytes(value);
            inner.Transform(b);
            x.WriteAttributeString("Protected", "True");
            x.WriteString(Convert.ToBase64String(b));
        }
        else x.WriteString(value);
        x.WriteEndElement();
        x.WriteEndElement();
    }

    /// <summary>Clé 2FA au format otpauth:// attendu par KeePassXC.</summary>
    private static string OtpUri(string raw, string title, string account)
    {
        if (raw.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase)) return raw;
        try
        {
            var c = Totp.Parse(raw);
            var secret = new string(raw.Where(ch => !char.IsWhiteSpace(ch) && ch != '-' && ch != '=').ToArray()).ToUpperInvariant();
            var label = Uri.EscapeDataString(title.Length > 0 ? title : "asukey") + (account.Length > 0 ? ":" + Uri.EscapeDataString(account) : "");
            return $"otpauth://totp/{label}?secret={secret}&period={c.Period}&digits={c.Digits}&algorithm={c.Algorithm}&issuer={Uri.EscapeDataString(title)}";
        }
        catch (FormatException) { return raw; }
    }

    private static string Pem(string pkcs8Base64)
    {
        var b64 = Convert.ToBase64String(Enc.UnB64(pkcs8Base64));
        var sb = new StringBuilder("-----BEGIN PRIVATE KEY-----\n");
        for (var i = 0; i < b64.Length; i += 64) sb.Append(b64.AsSpan(i, Math.Min(64, b64.Length - i))).Append('\n');
        return sb.Append("-----END PRIVATE KEY-----").ToString();
    }

    private static void WriteEntry(XmlWriter x, ChaCha20 inner, VaultItem it, PasskeyRecord? passkey, int? extra)
    {
        x.WriteStartElement("Entry");
        x.WriteElementString("UUID", Convert.ToBase64String(Enc.Random(16)));
        x.WriteElementString("IconID", "0");
        var tags = it.Tags.Where(t => t.Length > 0 && t != "importé").Select(t => t.Replace(';', ',')).ToList();
        if (passkey != null) tags.Add("Passkey");
        if (tags.Count > 0) x.WriteElementString("Tags", string.Join(";", tags.Distinct(StringComparer.Ordinal)));
        WriteTimes(x, it.Created, it.Updated);

        var used = new HashSet<string>(Reserved, StringComparer.Ordinal);
        string Unique(string label)
        {
            var k = label.Trim().Length > 0 ? label.Trim() : "Champ";
            var key = k;
            for (var n = 2; used.Contains(key); n++) key = $"{k} ({n})";
            used.Add(key);
            return key;
        }

        var isLogin = it.Category is Categories.Login or Categories.Password;
        var user = it.Field("username").Length > 0 ? it.Field("username") : it.Field("email");
        if (extra is { } n2)
        {
            // Entrée d'une passkey supplémentaire : titre, compte et site de la passkey seulement.
            WriteString(x, inner, "Title", $"{it.Title} (passkey {n2})", false);
            WriteString(x, inner, "UserName", passkey!.UserName, false);
            WriteString(x, inner, "URL", "https://" + passkey.RpId, false);
        }
        else
        {
            WriteString(x, inner, "Title", it.Title, false);
            WriteString(x, inner, "UserName", isLogin ? user : "", false);
            WriteString(x, inner, "Password", isLogin || it.Category == Categories.Wifi ? it.Field("password") : "", true);
            WriteString(x, inner, "URL", it.Field("url"), false);
            WriteString(x, inner, "Notes", it.Notes, false);
            if (it.Field("totp") is { Length: > 0 } otp) WriteString(x, inner, "otp", OtpUri(otp, it.Title, user), true);
            if (!isLogin) WriteString(x, inner, CategoryAttribute, it.Category, false);
            foreach (var (key, value) in it.Fields)
            {
                if (value.Length == 0 || key is "url" or "totp") continue;
                if (isLogin && (key is "username" or "password" || (key == "email" && it.Field("username").Length == 0))) continue;
                if (!isLogin && it.Category == Categories.Wifi && key == "password") continue;
                used.Add(key);
                WriteString(x, inner, key, value, SecretKeys.Contains(key));
            }
            foreach (var c in it.Custom.Where(c => c.Value.Length > 0))
                WriteString(x, inner, Unique(c.Label), c.Value, c.Type is "secret" or "totp");
        }

        if (passkey != null)
        {
            WriteString(x, inner, "KPEX_PASSKEY_USERNAME", passkey.UserName, false);
            WriteString(x, inner, "KPEX_PASSKEY_CREDENTIAL_ID", passkey.Id, true);
            WriteString(x, inner, "KPEX_PASSKEY_PRIVATE_KEY_PEM", Pem(passkey.PrivateKey), true);
            WriteString(x, inner, "KPEX_PASSKEY_RELYING_PARTY", passkey.RpId, false);
            WriteString(x, inner, "KPEX_PASSKEY_USER_HANDLE", passkey.UserId, true);
            WriteString(x, inner, "KPEX_PASSKEY_FLAG_BE", "1", false);
            WriteString(x, inner, "KPEX_PASSKEY_FLAG_BS", "1", false);
        }
        x.WriteEndElement(); // Entry
    }
}
