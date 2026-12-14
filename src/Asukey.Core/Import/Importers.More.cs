using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Import;

/// <summary>Imports ajoutés en 0.4.0 : format d'échange CXF et Proton Pass.</summary>
public static partial class Importers
{
    /// <summary>Fichier CXF 1.0 (FIDO Alliance) : mots de passe, passkeys, 2FA, cartes, Wi-Fi, notes.</summary>
    public static ImportResult Cxf(string json) => Guard("CXF", () => global::Asukey.Core.Import.Cxf.Read(json));

    /// <summary>Export Proton Pass non chiffré : l'archive .zip telle quelle, ou son data.json.</summary>
    public static ImportResult ProtonPass(byte[] file) => Guard("Proton Pass", () => ProtonPassCore(file));

    private static ImportResult ProtonPassCore(byte[] file)
    {
        string json;
        if (file.Length > 4 && file[0] == (byte)'P' && file[1] == (byte)'K')
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("data.json", StringComparison.OrdinalIgnoreCase))
                ?? throw new ImportException(zip.Entries.Any(e => e.FullName.EndsWith(".pgp", StringComparison.OrdinalIgnoreCase))
                    ? "Export Proton Pass chiffré : exporte-le sans chiffrement (format .zip), puis supprime le fichier après l'import"
                    : "Archive Proton Pass invalide (data.json absent)");
            if (entry.Length > 512L * 1024 * 1024) throw new ImportException("Archive Proton Pass trop volumineuse");
            using var s = entry.Open();
            using var rd = new StreamReader(s, Encoding.UTF8);
            json = rd.ReadToEnd();
        }
        else
        {
            json = Encoding.UTF8.GetString(file).TrimStart('﻿');
            if (json.StartsWith("-----BEGIN PGP", StringComparison.Ordinal))
                throw new ImportException("Export Proton Pass chiffré : exporte-le sans chiffrement (format .zip), puis supprime le fichier après l'import");
        }

        var root = JsonNode.Parse(json) as JsonObject ?? throw new ImportException("Fichier Proton Pass illisible");
        if (root["encrypted"] is JsonValue enc && enc.TryGetValue<bool>(out var e2) && e2)
            throw new ImportException("Export Proton Pass chiffré : exporte-le sans chiffrement (format .zip), puis supprime le fichier après l'import");
        if (root["vaults"] is not JsonObject vaults) throw new ImportException("Ce fichier n'est pas un export Proton Pass");

        static string S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var str) ? str : "";
        var r = new ImportResult { Source = "Proton Pass" };
        var passkeysSkipped = 0;
        foreach (var (_, vNode) in vaults)
        {
            if (vNode is not JsonObject vault) continue;
            var vaultName = S(vault["name"]);
            foreach (var n in (vault["items"] as JsonArray)?.OfType<JsonObject>() ?? [])
            {
                // État 1 = actif, 2 = corbeille (ignorée).
                if (n["state"] is JsonValue st && st.TryGetValue<double>(out var state) && state == 2) continue;
                if (n["data"] is not JsonObject data) continue;
                var meta = data["metadata"] as JsonObject ?? [];
                var content = data["content"] as JsonObject ?? [];
                var type = S(data["type"]);
                var cat = type switch
                {
                    "login" => Categories.Login, "creditCard" => Categories.Card, "identity" => Categories.Identity,
                    "wifi" => Categories.Wifi, "sshKey" => Categories.SshKey, "alias" => Categories.Login, _ => Categories.Note,
                };
                var it = New(cat, S(meta["name"]));
                it.Notes = S(meta["note"]);
                Tag(it, vaultName);
                if (n["pinned"] is JsonValue pv && pv.TryGetValue<bool>(out var pinned)) it.Fav = pinned;
                if (n["createTime"] is JsonValue ct && ct.TryGetValue<double>(out var created) && created > 0) it.Created = (long)created * 1000;

                switch (type)
                {
                    case "login":
                        var email = S(content["itemEmail"]); var user = S(content["itemUsername"]);
                        if (user.Length == 0) user = S(content["username"]);
                        Set(it, "username", user.Length > 0 ? user : email);
                        if (user.Length > 0) Set(it, "email", email);
                        Set(it, "password", S(content["password"]));
                        var urls = (content["urls"] as JsonArray)?.Select(S).Where(u => u.Length > 0).ToList() ?? [];
                        if (urls.Count > 0) Set(it, "url", urls[0]);
                        foreach (var u in urls.Skip(1)) it.Custom.Add(new CustomField { Id = Asukey.Core.Crypto.Enc.Id(), Label = "Site web", Type = "url", Value = u });
                        if (S(content["totpUri"]) is { Length: > 0 } otp)
                        {
                            try { Totp.Parse(otp); Set(it, "totp", otp); } catch (FormatException) { r.Warnings.Add($"{it.Title} : clé 2FA ignorée"); }
                        }
                        // Les passkeys de Proton Pass sont dans un format propre à Proton : on ne peut pas les reprendre.
                        if (content["passkeys"] is JsonArray { Count: > 0 } pks) passkeysSkipped += pks.Count;
                        break;
                    case "alias":
                        Set(it, "email", S(n["aliasEmail"]));
                        it.Tags.Add("alias");
                        break;
                    case "creditCard":
                        Set(it, "holder", S(content["cardholderName"])); Set(it, "number", S(content["number"]));
                        Set(it, "cvc", S(content["verificationCode"])); Set(it, "pin", S(content["pin"]));
                        var exp = S(content["expirationDate"]); // « 2028-07 » ou « 072028 »
                        if (System.Text.RegularExpressions.Regex.Match(exp, @"^(\d{4})-(\d{1,2})$") is { Success: true } m1) Set(it, "expiry", m1.Groups[2].Value.PadLeft(2, '0') + "/" + m1.Groups[1].Value[2..]);
                        else if (System.Text.RegularExpressions.Regex.Match(exp, @"^(\d{2})(\d{4})$") is { Success: true } m2) Set(it, "expiry", m2.Groups[1].Value + "/" + m2.Groups[2].Value[2..]);
                        break;
                    case "identity":
                        Set(it, "firstName", S(content["firstName"])); Set(it, "lastName", S(content["lastName"]));
                        if (it.Field("firstName").Length == 0 && it.Field("lastName").Length == 0) Set(it, "lastName", S(content["fullName"]));
                        Set(it, "email", S(content["email"])); Set(it, "phone", S(content["phoneNumber"]));
                        Set(it, "birthDate", S(content["birthdate"]));
                        var address = string.Join("\n", new[]
                        {
                            S(content["streetAddress"]),
                            string.Join(' ', new[] { S(content["zipOrPostalCode"]), S(content["city"]) }.Where(x => x.Length > 0)),
                            S(content["countryOrRegion"]),
                        }.Where(x => x.Length > 0));
                        Set(it, "address", address);
                        Set(it, "idNumber", S(content["passportNumber"]) is { Length: > 0 } pn ? pn : S(content["licenseNumber"]));
                        break;
                    case "wifi":
                        Set(it, "ssid", S(content["ssid"])); Set(it, "password", S(content["password"]));
                        if (content["security"] is JsonValue sv && sv.TryGetValue<double>(out var sec))
                            Set(it, "security", (int)sec switch { 1 => "WPA", 2 => "WPA2", 3 => "WPA3", 4 => "WEP", _ => "" });
                        break;
                    case "sshKey":
                        Set(it, "privateKey", S(content["privateKey"])); Set(it, "publicKey", S(content["publicKey"]));
                        break;
                }
                foreach (var f in (data["extraFields"] as JsonArray)?.OfType<JsonObject>() ?? [])
                {
                    var value = S(f["data"]?["content"]);
                    if (value.Length == 0) continue;
                    var kind = S(f["type"]);
                    if (kind == "totp" && it.Field("totp").Length == 0)
                    {
                        try { Totp.Parse(value); Set(it, "totp", value); continue; } catch (FormatException) { }
                    }
                    it.Custom.Add(new CustomField
                    {
                        Id = Asukey.Core.Crypto.Enc.Id(), Label = S(f["fieldName"]) is { Length: > 0 } fn ? fn : "Champ",
                        Type = kind is "hidden" or "totp" ? "secret" : "text", Value = value,
                    });
                }
                if (it.Fields.Count == 0 && it.Custom.Count == 0 && it.Notes.Length == 0) continue;
                if (it.Title == "Sans titre" && Watchtower.HostOf(it.Field("url")) is { Length: > 0 } host) it.Title = host;
                r.Items.Add(it);
            }
        }
        if (passkeysSkipped > 0) r.Warnings.Add($"{passkeysSkipped} passkey(s) Proton Pass non reprise(s) : Proton ne les exporte pas dans un format standard. Recrée-les dans asukey.");
        return r;
    }
}
