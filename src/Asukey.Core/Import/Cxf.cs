using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Core.Import;

/// <summary>
/// Format d'échange de la FIDO Alliance, Credential Exchange Format 1.0 (0.4.0) : le format commun des gestionnaires
/// pour se passer mots de passe, passkeys, codes 2FA, cartes, Wi-Fi et notes. Sur Windows, asukey propose le format
/// CXF standard (.json) ainsi qu'une enveloppe CXF chiffrée par Argon2id + AES-256-GCM (.asukey-cxf).
/// Les champs propres à asukey sans équivalent sont rangés dans une liste de champs nommée « asukey ».
/// </summary>
public static class Cxf
{
    public const string Extension = ".json";
    public const string EncryptedExtension = ".asukey-cxf";
    private const string EncryptedFormat = "asukey-cxf-encrypted";
    private const string AsukeyFields = "asukey";
    public static int MinPasswordLength => VaultExport.MinPasswordLength;

    public static bool IsEncrypted(string text)
    {
        try { return JsonNode.Parse(text) is JsonObject o && o["format"]?.GetValue<string>() == EncryptedFormat; }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    public static string ExportEncrypted(IEnumerable<VaultItem> items, string accountName, string vaultName, string password, Kdf? kdf = null)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
            throw new VaultException("EXPORT_PASSWORD", $"Mot de passe d'export trop court ({MinPasswordLength} caractères minimum)");
        kdf ??= Kdf.Default;
        var json = Export(items, accountName, vaultName);
        var plain = Encoding.UTF8.GetBytes(json);
        var salt = Enc.Random(16);
        var iv = Enc.Random(12);
        var header = new JsonObject
        {
            ["format"] = EncryptedFormat, ["version"] = 1, ["created"] = Clock.Now(),
            ["kdf"] = new JsonObject { ["name"] = "argon2id", ["memory"] = kdf.Memory, ["passes"] = kdf.Passes, ["parallelism"] = kdf.Parallelism, ["salt"] = Enc.B64(salt) },
        };
        var aad = Encoding.UTF8.GetBytes($"{EncryptedFormat}|1|{kdf.Memory}|{kdf.Passes}|{kdf.Parallelism}|{Enc.B64(salt)}");
        var key = kdf.Derive(password, salt);
        try
        {
            var ct = new byte[plain.Length]; var tag = new byte[16];
            using (var g = new AesGcm(key, 16)) g.Encrypt(iv, plain, ct, tag, aad);
            header["iv"] = Enc.B64(iv);
            header["ct"] = Enc.B64([.. ct, .. tag]);
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
        return header.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static ImportResult ImportEncrypted(string text, string password)
    {
        JsonObject h;
        try { h = JsonNode.Parse(text) as JsonObject ?? throw new ImportException("Fichier CXF chiffré illisible."); }
        catch (JsonException) { throw new ImportException("Fichier CXF chiffré illisible."); }
        if (h["format"]?.GetValue<string>() != EncryptedFormat) throw new ImportException("Ce fichier n'est pas un export CXF chiffré.");
        if (h["version"]?.GetValue<int>() != 1) throw new ImportException("Export créé par une version plus récente d'asukey.");
        var k = h["kdf"] as JsonObject ?? throw new ImportException("Fichier CXF chiffré illisible.");
        if (k["name"]?.GetValue<string>() != "argon2id") throw new ImportException("Fichier CXF chiffré illisible.");
        int memory = k["memory"]?.GetValue<int>() ?? 0, passes = k["passes"]?.GetValue<int>() ?? 0, par = k["parallelism"]?.GetValue<int>() ?? 0;
        var kdf = new Kdf("argon2id", Memory: memory, Passes: passes, Parallelism: par);
        try { kdf.Check(); } catch (VaultException) { throw new ImportException("Fichier CXF chiffré illisible."); }
        var saltB64 = k["salt"]?.GetValue<string>() ?? "";
        byte[] salt, iv, blob;
        try { salt = Enc.UnB64(saltB64); iv = Enc.UnB64(h["iv"]?.GetValue<string>()); blob = Enc.UnB64(h["ct"]?.GetValue<string>()); }
        catch (FormatException) { throw new ImportException("Fichier CXF chiffré illisible."); }
        if (salt.Length < 16 || iv.Length != 12 || blob.Length < 16) throw new ImportException("Fichier CXF chiffré illisible.");
        var aad = Encoding.UTF8.GetBytes($"{EncryptedFormat}|1|{memory}|{passes}|{par}|{saltB64}");
        byte[] key;
        try { key = kdf.Derive(password ?? "", salt); }
        catch (VaultException) { throw new ImportException("Mot de passe incorrect, ou fichier modifié."); }
        var ct = blob.AsSpan(0, blob.Length - 16); var tag = blob.AsSpan(blob.Length - 16);
        var plain = new byte[ct.Length];
        try
        {
            using var g = new AesGcm(key, 16);
            g.Decrypt(iv, ct, tag, plain, aad);
            return Importers.Cxf(Encoding.UTF8.GetString(plain));
        }
        catch (CryptographicException) { throw new ImportException("Mot de passe incorrect, ou fichier modifié."); }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(plain); }
    }

    /* ======================= Export ======================= */

    private static JsonObject F(string type, string value, string? label = null)
    {
        var o = new JsonObject { ["fieldType"] = type, ["value"] = value };
        if (label != null) o["label"] = label;
        return o;
    }

    private static long Seconds(long ms) => Math.Max(0, ms / 1000);

    /// <summary>Fichier CXF d'un coffre : un compte, une collection (le coffre), ses éléments.</summary>
    public static string Export(IEnumerable<VaultItem> items, string accountName, string vaultName)
    {
        var list = items.Where(i => i.IsActive).ToList();
        var arr = new JsonArray(); var links = new JsonArray();
        foreach (var it in list)
        {
            arr.Add(Item(it));
            links.Add(new JsonObject { ["item"] = it.Id });
        }
        var account = new JsonObject
        {
            ["id"] = Enc.B64Url(Enc.Random(16)), ["username"] = accountName, ["email"] = "",
            ["collections"] = new JsonArray(new JsonObject { ["id"] = Enc.B64Url(Enc.Random(16)), ["title"] = vaultName, ["items"] = links }),
            ["items"] = arr,
        };
        var header = new JsonObject
        {
            ["version"] = new JsonObject { ["major"] = 1, ["minor"] = 0 },
            ["exporterRpId"] = "asukey.com", ["exporterDisplayName"] = "asukey",
            ["timestamp"] = Seconds(Clock.Now()),
            ["accounts"] = new JsonArray(account),
        };
        return header.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string WifiType(string s) => s.Trim().ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal) switch
    {
        "WPA3" or "WPA3-PERSONAL" => "wpa3-personal", "WPA2" or "WPA2-PERSONAL" => "wpa2-personal", "WPA" or "WPA-PERSONAL" => "wpa-personal",
        "WEP" => "wep", "" or "AUCUNE" or "NONE" or "OUVERT" or "OPEN" => "unsecured", _ => s.Trim(),
    };

    private static JsonObject Item(VaultItem it)
    {
        var creds = new JsonArray();
        var extra = new JsonArray(); // champs asukey sans équivalent
        void Extra(string key, bool secret = false) { if (it.Field(key) is { Length: > 0 } v) extra.Add(F(secret ? "concealed-string" : "string", v, key)); }

        switch (it.Category)
        {
            case Categories.Login or Categories.Password:
            {
                var basic = new JsonObject { ["type"] = "basic-auth" };
                var user = it.Field("username").Length > 0 ? it.Field("username") : it.Field("email");
                if (user.Length > 0) basic["username"] = F("string", user);
                if (it.Field("password").Length > 0) basic["password"] = F("concealed-string", it.Field("password"));
                if (basic.Count > 1) creds.Add(basic);
                if (it.Field("username").Length > 0) Extra("email");
                Extra("signin");
                break;
            }
            case Categories.Card:
            {
                var c = new JsonObject { ["type"] = "credit-card" };
                if (it.Field("number") is { Length: > 0 } n) c["number"] = F("concealed-string", n);
                if (it.Field("holder") is { Length: > 0 } h) c["fullName"] = F("string", h);
                if (it.Field("cvc") is { Length: > 0 } cvc) c["verificationNumber"] = F("concealed-string", cvc);
                if (it.Field("pin") is { Length: > 0 } pin) c["pin"] = F("concealed-string", pin);
                var m = System.Text.RegularExpressions.Regex.Match(it.Field("expiry"), @"^\s*(\d{1,2})\s*/\s*(\d{2}|\d{4})\s*$");
                if (m.Success) c["expiryDate"] = F("year-month", $"{(m.Groups[2].Value.Length == 2 ? "20" + m.Groups[2].Value : m.Groups[2].Value)}-{int.Parse(m.Groups[1].Value):00}");
                else Extra("expiry");
                creds.Add(c);
                break;
            }
            case Categories.Wifi:
            {
                var w = new JsonObject { ["type"] = "wifi" };
                if (it.Field("ssid") is { Length: > 0 } ssid) w["ssid"] = F("string", ssid);
                if (it.Field("password") is { Length: > 0 } pw) w["passphrase"] = F("concealed-string", pw);
                if (it.Field("security") is { Length: > 0 } sec) w["networkSecurityType"] = F("wifi-network-security-type", WifiType(sec));
                creds.Add(w);
                break;
            }
            case Categories.Identity:
            {
                if (it.Field("address").Length > 0 || it.Field("phone").Length > 0)
                {
                    var a = new JsonObject { ["type"] = "address" };
                    if (it.Field("address") is { Length: > 0 } ad) a["streetAddress"] = F("string", ad);
                    if (it.Field("phone") is { Length: > 0 } tel) a["tel"] = F("string", tel);
                    creds.Add(a);
                }
                var doc = new JsonObject { ["type"] = "identity-document" };
                var full = string.Join(' ', new[] { it.Field("firstName"), it.Field("lastName") }.Where(x => x.Length > 0));
                if (full.Length > 0) doc["fullName"] = F("string", full);
                if (it.Field("birthDate") is { Length: > 0 } bd && IsDate(bd)) doc["birthDate"] = F("date", bd); else Extra("birthDate");
                if (it.Field("idNumber") is { Length: > 0 } idn) doc["documentNumber"] = F("string", idn);
                if (it.Field("idExpires") is { Length: > 0 } ie && IsDate(ie)) doc["expiryDate"] = F("date", ie); else Extra("idExpires");
                if (doc.Count > 1) creds.Add(doc);
                Extra("firstName"); Extra("lastName"); Extra("email");
                break;
            }
            case Categories.ApiKey:
            {
                var k = new JsonObject { ["type"] = "api-key" };
                if (it.Field("credential") is { Length: > 0 } key) k["key"] = F("concealed-string", key);
                if (it.Field("url") is { Length: > 0 } url) k["url"] = F("string", url);
                if (it.Field("expires") is { Length: > 0 } exp && IsDate(exp)) k["expiryDate"] = F("date", exp); else Extra("expires");
                creds.Add(k);
                Extra("service"); Extra("secret", true);
                break;
            }
            default:
                foreach (var (key, value) in it.Fields)
                    if (value.Length > 0 && key != "url") extra.Add(F(IsSecretKey(key) ? "concealed-string" : "string", value, key));
                break;
        }

        if (it.Field("totp") is { Length: > 0 } otp)
        {
            try
            {
                var c = Totp.Parse(otp);
                var t = new JsonObject
                {
                    ["type"] = "totp", ["secret"] = Base32(c.Secret), ["period"] = c.Period, ["digits"] = c.Digits,
                    ["algorithm"] = c.Algorithm.ToLowerInvariant(),
                };
                if (c.Issuer.Length > 0) t["issuer"] = c.Issuer;
                if (c.Account.Length > 0) t["username"] = c.Account;
                creds.Add(t);
            }
            catch (FormatException) { extra.Add(F("concealed-string", otp, "totp")); }
        }
        foreach (var p in it.Passkeys ?? [])
            creds.Add(new JsonObject
            {
                ["type"] = "passkey", ["credentialId"] = p.Id, ["rpId"] = p.RpId, ["username"] = p.UserName,
                ["userDisplayName"] = p.UserDisplayName.Length > 0 ? p.UserDisplayName : p.UserName,
                ["userHandle"] = p.UserId, ["key"] = Enc.B64Url(Enc.UnB64(p.PrivateKey)),
            });
        if (it.Notes.Length > 0) creds.Add(new JsonObject { ["type"] = "note", ["content"] = F("string", it.Notes) });
        if (extra.Count > 0) creds.Add(new JsonObject { ["type"] = "custom-fields", ["label"] = AsukeyFields, ["fields"] = extra });
        var custom = it.Custom.Where(cf => cf.Value.Length > 0).ToList();
        if (custom.Count > 0)
        {
            var fields = new JsonArray();
            foreach (var cf in custom)
                fields.Add(F(cf.Type switch { "secret" or "totp" => "concealed-string", "email" => "email", "date" when IsDate(cf.Value) => "date", _ => "string" }, cf.Value, cf.Label));
            creds.Add(new JsonObject { ["type"] = "custom-fields", ["fields"] = fields });
        }

        var o = new JsonObject
        {
            ["id"] = it.Id, ["creationAt"] = Seconds(it.Created), ["modifiedAt"] = Seconds(it.Updated),
            ["title"] = it.Title, ["favorite"] = it.Fav, ["credentials"] = creds,
        };
        var urls = new JsonArray();
        foreach (var (url, _) in Asukey.Core.Bridge.AutofillRules.Urls(it)) urls.Add(url);
        if (urls.Count > 0) o["scope"] = new JsonObject { ["urls"] = urls, ["androidApps"] = new JsonArray() };
        var tags = new JsonArray();
        foreach (var tag in it.Tags.Where(tg => tg.Length > 0 && tg != "importé")) tags.Add(tag);
        if (tags.Count > 0) o["tags"] = tags;
        return o;
    }

    private static bool IsDate(string s) => DateOnly.TryParseExact(s.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
    private static bool IsSecretKey(string key) => key is "password" or "number" or "cvc" or "pin" or "iban" or "credential" or "secret" or "privateKey" or "idNumber";

    private static string Base32(byte[] data)
    {
        const string A = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var sb = new System.Text.StringBuilder();
        int bits = 0, val = 0;
        foreach (var b in data)
        {
            val = (val << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(A[(val >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(A[(val << (5 - bits)) & 31]);
        return sb.ToString();
    }

    /* ======================= Import ======================= */

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    /// <summary>Valeur d'un champ modifiable (« { fieldType, value } »), ou d'une chaîne simple.</summary>
    private static string Val(JsonNode? n) => n is JsonObject o ? Str(o["value"]) : Str(n);
    private static long Long(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && d is > 0 and < 1e11 ? (long)d : 0;
    private static int Int(JsonNode? n, int fallback) => n is JsonValue v && v.TryGetValue<double>(out var d) && d is > 0 and < 100000 ? (int)d : fallback;

    internal static ImportResult Read(string json)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { MaxDepth = 64 }) as JsonObject ?? throw new ImportException("Fichier CXF illisible");
        if (root["format"]?.GetValue<string>() == EncryptedFormat) throw new ImportException("Ce fichier CXF est chiffré : saisis son mot de passe pour l'importer.");
        if (root["accounts"] is not JsonArray accounts) throw new ImportException("Ce fichier n'est pas au format CXF");
        if (root["version"] is JsonObject ver && Int(ver["major"], 1) > 1) throw new ImportException("Fichier CXF d'une version plus récente : mets asukey à jour.");
        var r = new ImportResult { Source = Str(root["exporterDisplayName"]) is { Length: > 0 } from ? $"CXF ({from})" : "CXF" };
        foreach (var acc in accounts.OfType<JsonObject>())
        {
            var folders = new Dictionary<string, string>(StringComparer.Ordinal);
            void Collections(JsonArray? list, string path)
            {
                foreach (var c in list?.OfType<JsonObject>() ?? [])
                {
                    var name = Str(c["title"]); var full = path.Length > 0 ? path + " › " + name : name;
                    foreach (var link in (c["items"] as JsonArray)?.OfType<JsonObject>() ?? [])
                        if (Str(link["item"]) is { Length: > 0 } id) folders.TryAdd(id, full);
                    Collections(c["subCollections"] as JsonArray, full);
                }
            }
            Collections(acc["collections"] as JsonArray, "");
            foreach (var o in (acc["items"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                var it = ReadItem(o, r);
                if (it == null) continue;
                if (folders.TryGetValue(Str(o["id"]), out var folder) && folder.Length > 0 && !it.Tags.Contains(folder)) it.Tags.Add(folder);
                r.Items.Add(it);
            }
        }
        return r;
    }

    private static VaultItem? ReadItem(JsonObject o, ImportResult r)
    {
        var creds = (o["credentials"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var types = creds.Select(c => Str(c["type"])).ToList();
        var category =
            types.Contains("basic-auth") || types.Contains("passkey") ? Categories.Login :
            types.Contains("credit-card") ? Categories.Card :
            types.Contains("wifi") ? Categories.Wifi :
            types.Contains("api-key") ? Categories.ApiKey :
            types.Contains("ssh-key") ? Categories.SshKey :
            types.Contains("address") || types.Contains("identity-document") ? Categories.Identity :
            types.Contains("totp") ? Categories.Login : Categories.Note;
        var now = Clock.Now();
        var it = new VaultItem
        {
            Id = Enc.Id(), Category = category, Title = Str(o["title"]).Trim() is { Length: > 0 } t ? t : "Sans titre",
            Created = Long(o["creationAt"]) is > 0 and var ca ? ca * 1000L : now, Updated = now, PwChanged = now,
            Fav = o["favorite"] is JsonValue fv && fv.TryGetValue<bool>(out var fav) && fav, Tags = ["importé"],
        };
        foreach (var tag in (o["tags"] as JsonArray)?.Select(Str).Where(x => x.Length > 0) ?? []) if (!it.Tags.Contains(tag)) it.Tags.Add(tag);
        void Set(string key, string v) { if (v.Length > 0 && !it.Fields.ContainsKey(key)) it.Fields[key] = v; }
        var urls = (o["scope"]?["urls"] as JsonArray)?.Select(Str).Where(u => u.Length > 0).ToList() ?? [];
        if (urls.Count > 0 && category is Categories.Login or Categories.ApiKey) Set("url", urls[0]);
        foreach (var u in urls.Skip(category is Categories.Login or Categories.ApiKey ? 1 : 0))
            it.Custom.Add(new CustomField { Id = Enc.Id(), Label = "Site web", Type = "url", Value = u });

        foreach (var c in creds)
        {
            switch (Str(c["type"]))
            {
                case "basic-auth":
                    var user = Val(c["username"]);
                    if (user.Contains('@', StringComparison.Ordinal) && !user.Contains(' ', StringComparison.Ordinal)) Set("email", user); else Set("username", user);
                    Set("password", Val(c["password"]));
                    break;
                case "passkey":
                    if (Importers.PasskeyFromPem(Str(c["credentialId"]), Str(c["key"]), Str(c["rpId"]), Str(c["userHandle"]), Str(c["username"]), Str(c["userDisplayName"])) is { } pk)
                    {
                        it.Passkeys = [.. it.Passkeys ?? [], pk];
                        Set("url", "https://" + pk.RpId);
                    }
                    else r.Warnings.Add($"{it.Title} : passkey d'un type non pris en charge, ignorée");
                    break;
                case "totp":
                    var secret = Str(c["secret"]).Replace(" ", "", StringComparison.Ordinal);
                    if (secret.Length == 0) break;
                    var alg = Str(c["algorithm"]).ToUpperInvariant() is { Length: > 0 } a ? a : "SHA1";
                    var issuer = Str(c["issuer"]); var account = Str(c["username"]);
                    var label = Uri.EscapeDataString(issuer.Length > 0 ? issuer : it.Title) + (account.Length > 0 ? ":" + Uri.EscapeDataString(account) : "");
                    var uri = $"otpauth://totp/{label}?secret={secret}&period={Int(c["period"], 30)}&digits={Int(c["digits"], 6)}&algorithm={alg}" + (issuer.Length > 0 ? "&issuer=" + Uri.EscapeDataString(issuer) : "");
                    try { Totp.Parse(uri); Set("totp", uri); } catch (FormatException) { r.Warnings.Add($"{it.Title} : clé 2FA ignorée"); }
                    break;
                case "note":
                    var text = Val(c["content"]);
                    if (text.Length > 0) it.Notes = it.Notes.Length > 0 ? it.Notes + "\n\n" + text : text;
                    break;
                case "credit-card":
                    Set("number", Val(c["number"])); Set("holder", Val(c["fullName"])); Set("cvc", Val(c["verificationNumber"])); Set("pin", Val(c["pin"]));
                    if (System.Text.RegularExpressions.Regex.Match(Val(c["expiryDate"]), @"^(\d{4})-(\d{2})") is { Success: true } m) Set("expiry", m.Groups[2].Value + "/" + m.Groups[1].Value[2..]);
                    break;
                case "wifi":
                    Set("ssid", Val(c["ssid"])); Set("password", Val(c["passphrase"]));
                    Set("security", Val(c["networkSecurityType"]) switch { "wpa3-personal" => "WPA3", "wpa2-personal" => "WPA2", "wpa-personal" => "WPA", "wep" => "WEP", "unsecured" => "Aucune", var s => s });
                    break;
                case "api-key":
                    Set("credential", Val(c["key"])); Set(category == Categories.ApiKey ? "url" : "apiUrl", Val(c["url"])); Set("expires", Val(c["expiryDate"]));
                    if (Val(c["username"]) is { Length: > 0 } apiUser) it.Custom.Add(new CustomField { Id = Enc.Id(), Label = "Nom d'utilisateur", Value = apiUser });
                    break;
                case "ssh-key":
                    if (Str(c["privateKey"]) is { Length: > 0 } der)
                    {
                        try
                        {
                            var b64 = Convert.ToBase64String(Enc.UnB64Url(der));
                            var pem = "-----BEGIN PRIVATE KEY-----\n" + string.Join("\n", Enumerable.Range(0, (b64.Length + 63) / 64).Select(i => b64.Substring(i * 64, Math.Min(64, b64.Length - i * 64)))) + "\n-----END PRIVATE KEY-----";
                            Set("privateKey", pem);
                        }
                        catch (FormatException) { r.Warnings.Add($"{it.Title} : clé SSH illisible"); }
                    }
                    Set("keyType", Str(c["keyType"]));
                    if (Str(c["keyComment"]) is { Length: > 0 } comment) it.Custom.Add(new CustomField { Id = Enc.Id(), Label = "Commentaire", Value = comment });
                    break;
                case "address":
                    var lines = new[] { Val(c["streetAddress"]), string.Join(' ', new[] { Val(c["postalCode"]), Val(c["city"]) }.Where(x => x.Length > 0)), Val(c["country"]) }.Where(x => x.Length > 0);
                    Set("address", string.Join("\n", lines)); Set("phone", Val(c["tel"]));
                    break;
                case "identity-document":
                    var full = Val(c["fullName"]);
                    if (full.Length > 0 && it.Field("firstName").Length == 0 && it.Field("lastName").Length == 0)
                    {
                        var sp = full.IndexOf(' ', StringComparison.Ordinal);
                        if (sp > 0) { Set("firstName", full[..sp]); Set("lastName", full[(sp + 1)..]); } else Set("lastName", full);
                    }
                    Set("birthDate", Val(c["birthDate"])); Set("idNumber", Val(c["documentNumber"]) is { Length: > 0 } dn ? dn : Val(c["identificationNumber"]));
                    Set("idExpires", Val(c["expiryDate"]));
                    break;
                case "custom-fields":
                    var mine = Str(c["label"]) == AsukeyFields;
                    foreach (var f in (c["fields"] as JsonArray)?.OfType<JsonObject>() ?? [])
                    {
                        var value = Str(f["value"]); var name = Str(f["label"]);
                        if (value.Length == 0) continue;
                        if (mine && name.Length > 0) { it.Fields[name] = value; continue; } // champ d'asukey, remis à sa place
                        var type = Str(f["fieldType"]) switch { "concealed-string" => "secret", "email" => "email", "date" => "date", _ => "text" };
                        it.Custom.Add(new CustomField { Id = Enc.Id(), Label = name.Length > 0 ? name : "Champ", Type = type, Value = value });
                    }
                    break;
            }
        }
        if (it.Fields.Count == 0 && it.Custom.Count == 0 && it.Notes.Length == 0 && it.Passkeys is not { Count: > 0 }) return null;
        if (it.Title == "Sans titre" && Watchtower.HostOf(it.Field("url")) is { Length: > 0 } host) it.Title = host;
        return it;
    }
}
