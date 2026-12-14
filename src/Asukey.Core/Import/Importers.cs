using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Import;

public sealed class ImportResult
{
    public List<VaultItem> Items { get; } = [];
    public List<string> Warnings { get; } = [];
    public string Source { get; init; } = "";
}

public sealed class ImportException(string message) : Exception(message);

/// <summary>Imports depuis d'autres gestionnaires. Les éléments reçoivent le tag « importé » et le nom du dossier d'origine.</summary>
public static partial class Importers
{
    private static VaultItem New(string category, string title)
    {
        var now = Clock.Now();
        return new VaultItem { Id = Enc.Id(), Category = category, Title = string.IsNullOrWhiteSpace(title) ? "Sans titre" : title.Trim(), Created = now, Updated = now, PwChanged = now, Tags = ["importé"] };
    }

    private static void Set(VaultItem it, string key, string? v) { if (!string.IsNullOrEmpty(v)) it.Fields[key] = v; }
    private static void Tag(VaultItem it, string? folder) { if (!string.IsNullOrWhiteSpace(folder)) it.Tags.Add(folder.Trim().Replace('/', '›')); }

    /* ======================= CSV ======================= */
    /* ======================= Points d'entrée (0.1.5) =======================
     * Un fichier endommagé ou piégé ne doit jamais faire planter Coffre : toute erreur de lecture inattendue
     * devient un message « fichier illisible ». Vérifié par des milliers de fichiers corrompus (V015SecurityTests). */
    private static ImportResult Guard(string what, Func<ImportResult> read)
    {
        try { return read(); }
        catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException or NullReferenceException
            or KeyNotFoundException or IndexOutOfRangeException or InvalidCastException or OverflowException
            or System.Security.Cryptography.CryptographicException or EndOfStreamException or NotSupportedException)
        {
            throw new ImportException($"Fichier {what} illisible ou endommagé");
        }
    }

    /// <summary>Chrome, Edge, Firefox, Safari, LastPass, Dashlane, NordPass, KeePass (CSV), 1Password (CSV).</summary>
    public static ImportResult Csv(string text) => Guard("CSV", () => CsvCore(text));
    public static ImportResult Bitwarden(string json) => Guard("Bitwarden", () => BitwardenCore(json));
    public static ImportResult OnePux(Stream zip) => Guard(".1pux", () => OnePuxCore(zip));
    public static ImportResult KeePass(byte[] file, string password, byte[]? keyFile = null) => Guard("KeePass", () => KeePassCore(file, password, keyFile));

    public static List<List<string>> ParseCsv(string text)
    {
        text = text.TrimStart('﻿');
        var firstLine = text.Split('\n')[0];
        var sep = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
        var rows = new List<List<string>>(); var row = new List<string>(); var f = new StringBuilder(); var q = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (q) { if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { f.Append('"'); i++; } else q = false; } else f.Append(c); }
            else if (c == '"') q = true;
            else if (c == sep) { row.Add(f.ToString()); f.Clear(); }
            else if (c is '\n' or '\r') { if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++; row.Add(f.ToString()); f.Clear(); rows.Add(row); row = []; }
            else f.Append(c);
        }
        if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); rows.Add(row); }
        return rows.Where(r => r.Any(x => x.Trim().Length > 0)).ToList();
    }

    /// <summary>Chrome, Edge, Firefox, Safari, LastPass, Dashlane, NordPass, KeePass (CSV), 1Password (CSV).</summary>
    private static ImportResult CsvCore(string text)
    {
        var rows = ParseCsv(text);
        if (rows.Count < 2) throw new ImportException("Fichier CSV vide");
        var h = rows[0].Select(x => x.Trim().ToLowerInvariant()).ToList();
        int Col(params string[] names) { foreach (var n in names) { var i = h.IndexOf(n); if (i >= 0) return i; } return -1; }
        int iT = Col("name", "title", "nom", "account", "titre"), iU = Col("url", "login_uri", "website", "site", "web site", "urls", "login url"),
            iL = Col("username", "login_username", "login", "user name", "email", "identifiant", "username2"), iP = Col("password", "login_password", "mot de passe"),
            iN = Col("notes", "note", "extra", "comments", "comment"), iO = Col("otpauth", "totp", "login_totp", "otp", "one-time password", "otpsecret", "otp secret"),
            iG = Col("grouping", "folder", "group", "category", "dossier"), iF = Col("fav", "favorite", "favourite");
        if (iP < 0) throw new ImportException("Colonne « password » introuvable");
        var r = new ImportResult { Source = "CSV" };
        string G(List<string> row, int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
        foreach (var row in rows.Skip(1))
        {
            var url = G(row, iU); var pw = iP < row.Count ? row[iP] : "";
            if (pw.Length == 0 && G(row, iL).Length == 0) continue;
            var title = G(row, iT); if (title.Length == 0) title = Watchtower.HostOf(url);
            var it = New(Categories.Login, title);
            Set(it, "username", G(row, iL)); Set(it, "password", pw); Set(it, "url", url);
            var otp = G(row, iO); if (otp.Length > 0) { try { Totp.Parse(otp); Set(it, "totp", otp); } catch (FormatException) { r.Warnings.Add($"{it.Title} : clé 2FA ignorée"); } }
            it.Notes = G(row, iN); Tag(it, G(row, iG)); it.Fav = G(row, iF) is "1" or "true";
            r.Items.Add(it);
        }
        return r;
    }

    /* ======================= Bitwarden (JSON non chiffré) ======================= */
    private static ImportResult BitwardenCore(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject ?? throw new ImportException("Fichier Bitwarden illisible");
        if (root["encrypted"]?.GetValue<bool>() == true) throw new ImportException("Exporte Bitwarden en JSON non chiffré, puis supprime le fichier après l'import");
        var folders = (root["folders"] as JsonArray ?? []).ToDictionary(f => f!["id"]!.GetValue<string>(), f => f!["name"]?.GetValue<string>() ?? "");
        var r = new ImportResult { Source = "Bitwarden" };
        foreach (var n in root["items"] as JsonArray ?? [])
        {
            var o = n!.AsObject(); var type = o["type"]?.GetValue<int>() ?? 1;
            var cat = type switch { 2 => Categories.Note, 3 => Categories.Card, 4 => Categories.Identity, 5 => Categories.SshKey, _ => Categories.Login };
            var it = New(cat, o["name"]?.GetValue<string>() ?? "");
            it.Notes = o["notes"]?.GetValue<string>() ?? ""; it.Fav = o["favorite"]?.GetValue<bool>() == true;
            if (o["folderId"]?.GetValue<string>() is { } fid && folders.TryGetValue(fid, out var fn)) Tag(it, fn);
            if (o["login"] is JsonObject l)
            {
                Set(it, "username", l["username"]?.GetValue<string>()); Set(it, "password", l["password"]?.GetValue<string>());
                Set(it, "totp", l["totp"]?.GetValue<string>());
                Set(it, "url", (l["uris"] as JsonArray)?.FirstOrDefault()?["uri"]?.GetValue<string>());
                if (l["fido2Credentials"] is JsonArray { Count: > 0 }) r.Warnings.Add($"{it.Title} : la passkey Bitwarden ne peut pas être exportée, recrée-la");
            }
            if (o["card"] is JsonObject c)
            {
                Set(it, "holder", c["cardholderName"]?.GetValue<string>()); Set(it, "number", c["number"]?.GetValue<string>()); Set(it, "cvc", c["code"]?.GetValue<string>());
                var m = c["expMonth"]?.GetValue<string>(); var y = c["expYear"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(m) && !string.IsNullOrEmpty(y)) Set(it, "expiry", m.PadLeft(2, '0') + "/" + y[^2..]);
            }
            if (o["identity"] is JsonObject id)
            {
                Set(it, "firstName", id["firstName"]?.GetValue<string>()); Set(it, "lastName", id["lastName"]?.GetValue<string>());
                Set(it, "email", id["email"]?.GetValue<string>()); Set(it, "phone", id["phone"]?.GetValue<string>());
                Set(it, "address", string.Join("\n", new[] { "address1", "address2", "postalCode", "city", "country" }.Select(k => id[k]?.GetValue<string>()).Where(v => !string.IsNullOrEmpty(v))));
            }
            if (o["sshKey"] is JsonObject sk) { Set(it, "privateKey", sk["privateKey"]?.GetValue<string>()); Set(it, "publicKey", sk["publicKey"]?.GetValue<string>()); Set(it, "fingerprint", sk["keyFingerprint"]?.GetValue<string>()); }
            foreach (var f in o["fields"] as JsonArray ?? [])
                it.Custom.Add(new CustomField { Id = Enc.Id(), Label = f!["name"]?.GetValue<string>() ?? "", Value = f["value"]?.GetValue<string>() ?? "", Type = f["type"]?.GetValue<int>() == 1 ? "secret" : "text" });
            r.Items.Add(it);
        }
        return r;
    }

    /* ======================= 1Password (.1pux) ======================= */
    private static ImportResult OnePuxCore(Stream zip)
    {
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        var entry = archive.GetEntry("export.data") ?? throw new ImportException("Fichier .1pux invalide (export.data absent)");
        using var s = entry.Open();
        var root = JsonNode.Parse(s)!.AsObject();
        var r = new ImportResult { Source = "1Password" };
        foreach (var acc in root["accounts"] as JsonArray ?? [])
            foreach (var vault in acc!["vaults"] as JsonArray ?? [])
            {
                var vaultName = vault!["attrs"]?["name"]?.GetValue<string>();
                foreach (var n in vault["items"] as JsonArray ?? [])
                {
                    var o = n!.AsObject();
                    if (o["state"]?.GetValue<string>() == "archived") continue;
                    var ov = o["overview"] as JsonObject ?? []; var d = o["details"] as JsonObject ?? [];
                    var cat = o["categoryUuid"]?.GetValue<string>() switch
                    {
                        "002" => Categories.Card, "003" => Categories.Note, "004" => Categories.Identity, "005" => Categories.Password,
                        "109" => Categories.Wifi, "101" => Categories.Bank, "114" => Categories.SshKey, "112" => Categories.ApiKey, "006" => Categories.Document, _ => Categories.Login,
                    };
                    var it = New(cat, ov["title"]?.GetValue<string>() ?? "");
                    Tag(it, vaultName);
                    foreach (var t in ov["tags"] as JsonArray ?? []) Tag(it, t!.GetValue<string>());
                    it.Fav = (o["favIndex"]?.GetValue<int>() ?? 0) > 0;
                    Set(it, "url", ov["url"]?.GetValue<string>());
                    foreach (var lf in d["loginFields"] as JsonArray ?? [])
                    {
                        var des = lf!["designation"]?.GetValue<string>(); var v = lf["value"]?.GetValue<string>();
                        if (des == "username") Set(it, "username", v); else if (des == "password") Set(it, "password", v);
                    }
                    Set(it, "password", d["password"]?.GetValue<string>());
                    it.Notes = d["notesPlain"]?.GetValue<string>() ?? "";
                    foreach (var sec in d["sections"] as JsonArray ?? [])
                        foreach (var f in sec!["fields"] as JsonArray ?? [])
                        {
                            var title = f!["title"]?.GetValue<string>() ?? ""; var val = f["value"] as JsonObject; if (val == null) continue;
                            var (kind, node) = val.First();
                            var text = node switch { JsonValue v when v.TryGetValue<string>(out var str) => str, JsonValue v2 => v2.ToJsonString(), JsonObject jo => jo["fileName"]?.GetValue<string>() ?? jo.ToJsonString(), _ => "" };
                            if (kind == "totp") { if (!it.Fields.ContainsKey("totp")) Set(it, "totp", text); continue; }
                            if (string.IsNullOrEmpty(text)) continue;
                            var key = (cat, title.ToLowerInvariant()) switch
                            {
                                (Categories.Card, "cardholder name" or "titulaire") => "holder", (Categories.Card, "number" or "numéro") => "number",
                                (Categories.Card, "verification number" or "cvv") => "cvc", (Categories.Card, "pin") => "pin",
                                (Categories.Wifi, "network name" or "nom du réseau") => "ssid", (Categories.Wifi, "wireless network password" or "mot de passe du réseau sans fil") => "password",
                                (Categories.SshKey, "private key" or "clé privée") => "privateKey", (Categories.SshKey, "public key" or "clé publique") => "publicKey",
                                _ => null,
                            };
                            if (kind == "monthYear" && cat == Categories.Card && int.TryParse(text, out var my)) { Set(it, "expiry", (my % 100).ToString("00") + "/" + (my / 100 % 100).ToString("00")); continue; }
                            if (key != null) Set(it, key, text);
                            else it.Custom.Add(new CustomField { Id = Enc.Id(), Label = title, Value = text, Type = kind == "concealed" ? "secret" : kind == "url" ? "url" : kind == "email" ? "email" : "text" });
                        }
                    if (d["passkey"] != null) r.Warnings.Add($"{it.Title} : les passkeys 1Password ne sont pas exportables, recrée-la");
                    r.Items.Add(it);
                }
            }
        return r;
    }

    /* ======================= KeePass (KDBX 4) ======================= */
    private static readonly Guid AesCbc = new("31c1f2e6-bf71-4350-be58-05216afc5aff");
    private static readonly Guid ChaChaCipher = new("d6038a2b-8b6f-4cb5-a524-339a31dbb59a");
    private static readonly Guid AesKdf = new("c9d9f39a-628a-4460-bf74-0d08c18a4fea");
    private static readonly Guid Argon2dKdf = new("ef636ddf-8c29-444b-91f7-a9a403e30a0c");
    private static readonly Guid Argon2idKdf = new("9e298b19-56db-4773-b23d-fc3ec6f0a1e6");

    private static ImportResult KeePassCore(byte[] file, string password, byte[]? keyFile)
    {
        var rd = new BinaryReader(new MemoryStream(file));
        if (rd.ReadUInt32() != 0x9AA2D903 || rd.ReadUInt32() != 0xB54BFB67) throw new ImportException("Ce fichier n'est pas une base KeePass");
        var minor = rd.ReadUInt16(); var major = rd.ReadUInt16();
        if (major != 4) throw new ImportException($"Base KeePass {major}.{minor} : ouvre-la dans KeePass et enregistre-la au format KDBX 4");
        Guid cipher = default; var compressed = false; byte[] seed = [], iv = []; Dictionary<string, object> kdf = [];
        while (true)
        {
            var id = rd.ReadByte(); var size = rd.ReadInt32(); var data = rd.ReadBytes(size);
            if (id == 0) break;
            switch (id)
            {
                case 2: cipher = new Guid(data, bigEndian: true); break;
                case 3: compressed = BinaryPrimitives.ReadUInt32LittleEndian(data) == 1; break;
                case 4: seed = data; break;
                case 7: iv = data; break;
                case 11: kdf = VariantDictionary(data); break;
            }
        }
        var headerLen = (int)rd.BaseStream.Position;
        var headerHash = rd.ReadBytes(32); var headerHmac = rd.ReadBytes(32);
        if (!SHA256.HashData(file.AsSpan(0, headerLen)).SequenceEqual(headerHash)) throw new ImportException("En-tête KeePass corrompu");

        // Clé composite : SHA-256(SHA-256(mot de passe) [‖ fichier clé])
        var parts = new List<byte>();
        if (!string.IsNullOrEmpty(password)) parts.AddRange(SHA256.HashData(Encoding.UTF8.GetBytes(password)));
        if (keyFile != null) parts.AddRange(KeyFileHash(keyFile));
        var composite = SHA256.HashData(parts.ToArray());
        var kdfId = new Guid((byte[])kdf["$UUID"], bigEndian: true);
        byte[] transformed;
        if (kdfId == AesKdf)
        {
            var kseed = (byte[])kdf["S"]; var rounds = (ulong)kdf["R"];
            using var aes = Aes.Create(); aes.Key = kseed;
            var k = composite.ToArray();
            for (ulong i = 0; i < rounds; i++) k = aes.EncryptEcb(k, PaddingMode.None);
            transformed = SHA256.HashData(k);
        }
        else if (kdfId == Argon2dKdf || kdfId == Argon2idKdf)
        {
            var mem = (ulong)kdf["M"] / 1024; var it = (ulong)kdf["I"]; var par = (uint)kdf["P"];
            if (mem > 1048576 || it > 100 || par > 64) throw new ImportException("Paramètres Argon2 de la base trop élevés");
            transformed = Argon2.Hash(kdfId == Argon2dKdf ? Argon2Type.Argon2d : Argon2Type.Argon2id, composite, (byte[])kdf["S"], (int)mem, (int)it, (int)par, 32,
                kdf.TryGetValue("K", out var sk) ? (byte[])sk : default, kdf.TryGetValue("A", out var ad) ? (byte[])ad : default);
        }
        else throw new ImportException("Méthode de dérivation KeePass non prise en charge");

        var masterKey = SHA256.HashData([.. seed, .. transformed]);
        var hmacBase = SHA512.HashData([.. seed, .. transformed, 1]);
        byte[] BlockKey(ulong index) { var b = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, index); return SHA512.HashData([.. b, .. hmacBase]); }
        if (!HMACSHA256.HashData(BlockKey(ulong.MaxValue), file.AsSpan(0, headerLen)).SequenceEqual(headerHmac))
            throw new ImportException("Mot de passe KeePass incorrect");

        // Blocs HMAC
        using var payload = new MemoryStream();
        for (ulong idx = 0; ; idx++)
        {
            var mac = rd.ReadBytes(32); var len = rd.ReadInt32(); var data = rd.ReadBytes(len);
            var idxB = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(idxB, idx);
            var lenB = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(lenB, len);
            if (!HMACSHA256.HashData(BlockKey(idx), (byte[])[.. idxB, .. lenB, .. data]).SequenceEqual(mac)) throw new ImportException("Base KeePass corrompue");
            if (len == 0) break;
            payload.Write(data);
        }
        byte[] plain;
        if (cipher == AesCbc) { using var aes = Aes.Create(); aes.Key = masterKey; plain = aes.DecryptCbc(payload.ToArray(), iv, PaddingMode.PKCS7); }
        else if (cipher == ChaChaCipher) { plain = payload.ToArray(); new ChaCha20(masterKey, iv).Transform(plain); }
        else throw new ImportException("Algorithme de chiffrement KeePass non pris en charge (Twofish)");
        if (compressed) { using var gz = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress); using var ms = new MemoryStream(); gz.CopyTo(ms); plain = ms.ToArray(); }

        // En-tête interne : flux aléatoire protégé (ChaCha20)
        var ir = new BinaryReader(new MemoryStream(plain));
        int streamId = 0; byte[] streamKey = [];
        while (true)
        {
            var id = ir.ReadByte(); var size = ir.ReadInt32(); var data = ir.ReadBytes(size);
            if (id == 0) break;
            if (id == 1) streamId = BinaryPrimitives.ReadInt32LittleEndian(data);
            if (id == 2) streamKey = data;
        }
        if (streamId != 3) throw new ImportException("Flux protégé KeePass non pris en charge");
        var sk2 = SHA512.HashData(streamKey);
        var inner = new ChaCha20(sk2.AsSpan(0, 32), sk2.AsSpan(32, 12));
        var xml = plain.AsSpan((int)ir.BaseStream.Position).ToArray();
        return ParseKeePassXml(xml, inner);
    }

    private static byte[] KeyFileHash(byte[] keyFile)
    {
        var text = Encoding.UTF8.GetString(keyFile);
        if (text.Contains("<KeyFile>", StringComparison.Ordinal))
        {
            var doc = new XmlDocument { XmlResolver = null }; doc.LoadXml(text);
            var data = doc.SelectSingleNode("//Key/Data")?.InnerText ?? "";
            var hex = new string(data.Where(char.IsAsciiHexDigit).ToArray());
            return hex.Length == 64 ? Convert.FromHexString(hex) : Convert.FromBase64String(data.Trim());
        }
        if (keyFile.Length == 32) return keyFile;
        if (keyFile.Length == 64 && text.All(char.IsAsciiHexDigit)) return Convert.FromHexString(text);
        return SHA256.HashData(keyFile);
    }

    private static Dictionary<string, object> VariantDictionary(byte[] data)
    {
        var r = new BinaryReader(new MemoryStream(data)); r.ReadUInt16();
        var d = new Dictionary<string, object>();
        while (true)
        {
            var type = r.ReadByte(); if (type == 0) break;
            var name = Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
            var val = r.ReadBytes(r.ReadInt32());
            d[name] = type switch
            {
                0x04 => BinaryPrimitives.ReadUInt32LittleEndian(val), 0x05 => BinaryPrimitives.ReadUInt64LittleEndian(val),
                0x08 => val[0] != 0, 0x0C => BinaryPrimitives.ReadInt32LittleEndian(val), 0x0D => BinaryPrimitives.ReadInt64LittleEndian(val),
                0x18 => Encoding.UTF8.GetString(val), _ => val,
            };
        }
        return d;
    }

    private static ImportResult ParseKeePassXml(byte[] xml, ChaCha20 inner)
    {
        var r = new ImportResult { Source = "KeePass" };
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true };
        using var x = XmlReader.Create(new MemoryStream(xml), settings);
        var groups = new Stack<string>(); string? pendingGroupName = null;
        VaultItem? cur = null; var depthHistory = 0; string? key = null; string recycleBinUuid = "", currentGroupUuid = "";
        var groupUuids = new Stack<string>(); var skipDepth = -1;
        // Les lectures ReadElementContentAsString avancent déjà le lecteur : « continue » saute le Read() de fin de boucle.
        x.Read();
        while (!x.EOF)
        {
            if (x.NodeType == XmlNodeType.Element)
            {
                switch (x.Name)
                {
                    case "RecycleBinUUID": recycleBinUuid = x.ReadElementContentAsString(); continue;
                    case "Group": groups.Push(""); groupUuids.Push(""); pendingGroupName = ""; break;
                    case "UUID" when cur == null && groups.Count > 0 && groupUuids.Peek() == "":
                        currentGroupUuid = x.ReadElementContentAsString(); groupUuids.Pop(); groupUuids.Push(currentGroupUuid);
                        if (currentGroupUuid == recycleBinUuid && skipDepth < 0) skipDepth = groups.Count;
                        continue;
                    case "Name" when cur == null && pendingGroupName == "":
                        var gname = x.ReadElementContentAsString(); groups.Pop(); groups.Push(gname); pendingGroupName = null; continue;
                    case "History": depthHistory++; break;
                    case "Entry" when depthHistory == 0:
                        cur = New(Categories.Login, ""); break;
                    case "Key" when cur != null: key = x.ReadElementContentAsString(); continue;
                    case "Tags" when cur != null && depthHistory == 0:
                        foreach (var tag in x.ReadElementContentAsString().Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            if (tag != "Passkey" && !cur.Tags.Contains(tag)) cur.Tags.Add(tag);
                        continue;
                    case "Value":
                        var prot = x.GetAttribute("Protected") == "True";
                        var raw = x.ReadElementContentAsString();
                        if (prot && raw.Length > 0)
                        {
                            var b = Convert.FromBase64String(raw); inner.Transform(b); raw = Encoding.UTF8.GetString(b);
                        }
                        if (cur != null && depthHistory == 0 && key != null) Assign(cur, key, raw, prot);
                        key = null; continue;
                }
            }
            else if (x.NodeType == XmlNodeType.EndElement)
            {
                switch (x.Name)
                {
                    case "History": depthHistory--; break;
                    case "Entry" when depthHistory == 0 && cur != null:
                        FinishKeePassEntry(cur, r);
                        if (skipDepth < 0 && (cur.Fields.Count > 0 || cur.Custom.Count > 0 || cur.Notes.Length > 0 || cur.Passkeys is { Count: > 0 }))
                        {
                            var path = string.Join(" › ", groups.Reverse().Skip(1).Where(g => g.Length > 0));
                            Tag(cur, path);
                            if (cur.Title == "Sans titre" || cur.Title.Length == 0) cur.Title = Watchtower.HostOf(cur.Field("url")) is { Length: > 0 } h ? h : "Sans titre";
                            r.Items.Add(cur);
                        }
                        cur = null; break;
                    case "Group":
                        if (skipDepth == groups.Count) skipDepth = -1;
                        groups.Pop(); groupUuids.Pop(); break;
                }
            }
            x.Read();
        }
        return r;
    }

    /// <summary>
    /// Fin d'une entrée KeePass (0.4.0) : passkey au format de KeePassXC (attributs KPEX_PASSKEY_*), catégorie asukey
    /// (attribut ASUKEY_CATEGORY, écrit par l'export KeePass d'asukey) et ses champs.
    /// </summary>
    private static void FinishKeePassEntry(VaultItem it, ImportResult r)
    {
        string Take(string label)
        {
            var c = it.Custom.FirstOrDefault(f => f.Label == label);
            if (c == null) return "";
            it.Custom.Remove(c);
            return c.Value;
        }
        var credId = Take("KPEX_PASSKEY_CREDENTIAL_ID"); var pem = Take("KPEX_PASSKEY_PRIVATE_KEY_PEM");
        var rp = Take("KPEX_PASSKEY_RELYING_PARTY"); var handle = Take("KPEX_PASSKEY_USER_HANDLE");
        var pkUser = Take("KPEX_PASSKEY_USERNAME");
        if (pkUser.Length == 0) pkUser = Take("KPXC_PASSKEY_USERNAME");
        if (Take("KPEX_PASSKEY_GENERATED_USER_ID") is { Length: > 0 } generated) credId = generated; // Strongbox
        Take("KPEX_PASSKEY_FLAG_BE"); Take("KPEX_PASSKEY_FLAG_BS");
        if (credId.Length > 0 || pem.Length > 0)
        {
            if (PasskeyFromPem(credId, pem, rp, handle, pkUser) is { } pk)
            {
                it.Passkeys = [.. it.Passkeys ?? [], pk];
                if (it.Field("url").Length == 0) it.Fields["url"] = "https://" + rp;
            }
            else r.Warnings.Add($"{it.Title} : passkey illisible, ignorée");
        }
        var category = Take(Asukey.Core.Import.KeePassExport.CategoryAttribute);
        if (category.Length > 0 && Array.IndexOf(Categories.All, category) >= 0 && category != Categories.Login)
        {
            it.Category = category;
            // Champs de la catégorie écrits sous leur clé par l'export d'asukey : ils retrouvent leur place.
            foreach (var field in it.Custom.Where(f => CategoryKeys.Contains(f.Label) && !it.Fields.ContainsKey(f.Label)).ToList())
            {
                it.Fields[field.Label] = field.Value;
                it.Custom.Remove(field);
            }
            if (category != Categories.Wifi && category != Categories.Password) it.Fields.Remove("username");
        }
        else foreach (var key in new[] { "email", "signin" })
            if (it.Custom.FirstOrDefault(f => f.Label == key) is { } extraField && !it.Fields.ContainsKey(key)) { it.Fields[key] = extraField.Value; it.Custom.Remove(extraField); }
    }

    private static readonly HashSet<string> CategoryKeys = new(StringComparer.Ordinal)
    {
        "holder", "number", "expiry", "cvc", "pin", "firstName", "lastName", "birthDate", "email", "phone", "address", "idNumber", "idExpires",
        "ssid", "security", "bank", "iban", "bic", "service", "credential", "secret", "expires", "publicKey", "fingerprint", "keyType", "privateKey",
        "project", "stage",
    };

    /// <summary>Passkey ECDSA P-256 (seule prise en charge par asukey) à partir d'une clé PKCS#8 en PEM ou base64.</summary>
    internal static PasskeyRecord? PasskeyFromPem(string credentialId, string pemOrBase64, string rpId, string userHandle, string userName, string displayName = "")
    {
        if (credentialId.Length == 0 || rpId.Length == 0 || pemOrBase64.Length == 0) return null;
        try
        {
            var body = new string(pemOrBase64.Replace("-----BEGIN PRIVATE KEY-----", "", StringComparison.Ordinal)
                .Replace("-----END PRIVATE KEY-----", "", StringComparison.Ordinal).Where(c => !char.IsWhiteSpace(c)).ToArray());
            var der = Enc.UnB64Url(body); // base64 ou base64url, avec ou sans « = »
            using (var ec = ECDsa.Create())
            {
                ec.ImportPkcs8PrivateKey(der, out _);
                if (ec.KeySize != 256) return null;
            }
            var id = Enc.B64Url(Enc.UnB64Url(credentialId));
            return new PasskeyRecord
            {
                Id = id, RpId = rpId.Trim().ToLowerInvariant(), RpName = rpId.Trim(), UserId = userHandle,
                UserName = userName, UserDisplayName = displayName.Length > 0 ? displayName : userName,
                PrivateKey = Enc.B64(der), Alg = -7, Created = Clock.Now(),
            };
        }
        catch (Exception e) when (e is FormatException or CryptographicException or ArgumentException) { return null; }
    }

    private static void Assign(VaultItem it, string key, string value, bool protectedValue)
    {
        switch (key)
        {
            case "Title": it.Title = value; break;
            case "UserName": Set(it, "username", value); break;
            case "Password": Set(it, "password", value); break;
            case "URL": Set(it, "url", value); break;
            case "Notes": it.Notes = value; break;
            case "otp" or "TOTP Seed" or "TimeOtp-Secret-Base32":
                Set(it, "totp", value.StartsWith("otpauth://", StringComparison.Ordinal) ? value : value.Replace(" ", "", StringComparison.Ordinal)); break;
            case "TOTP Settings": break;
            default:
                if (value.Length > 0) it.Custom.Add(new CustomField { Id = Enc.Id(), Label = key, Value = value, Type = protectedValue ? "secret" : "text" });
                break;
        }
    }

    /* ======================= Export ======================= */
    public static string ToCsv(IEnumerable<VaultItem> items)
    {
        static string Q(string? v) => "\"" + (v ?? "").Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        var sb = new StringBuilder("name,url,username,password,otpauth,notes,folder\r\n");
        foreach (var it in items.Where(i => i.IsActive && i.Category is Categories.Login or Categories.Password))
            sb.Append(string.Join(',', Q(it.Title), Q(it.Field("url")), Q(it.Field("username")), Q(it.Field("password")), Q(it.Field("totp")), Q(it.Notes), Q(string.Join(" ", it.Tags)))).Append("\r\n");
        return sb.ToString();
    }
}
