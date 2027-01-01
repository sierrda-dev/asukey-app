using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Vault;

namespace Asukey.Core.Sharing;

public sealed class ShareException(string code) : Exception(code) { public string Code { get; } = code; }

public sealed record SharePerson(string Id, string Name, string Xpub, string Spub, string Fingerprint);

/// <summary>État déchiffré d'un coffre partagé.</summary>
public sealed class SharedState
{
    public string VaultId { get; set; } = "";
    public JsonObject Owner { get; set; } = [];
    public JsonObject Access { get; set; } = [];
    public string AccessSig { get; set; } = "";
    public byte[] Key { get; set; } = [];
    public JsonObject Payload { get; set; } = [];
    public string Role { get; set; } = "viewer";
    public string WriterId { get; set; } = "";
    public string WriterName { get; set; } = "";
    public string OwnerId => Owner["id"]!.GetValue<string>();
    public int Rev => Access["rev"]!.GetValue<int>();
    public string KeyId => Access["keyId"]!.GetValue<string>();
    public JsonArray Members => (JsonArray)Access["members"]!;
}

/// <summary>
/// Partage chiffré de bout en bout, sans serveur — format identique à la version Electron (sharing.js).
/// Clé du coffre enveloppée pour chaque membre (X25519 éphémère + HKDF-SHA256 + AES-256-GCM),
/// liste des membres signée par le propriétaire, contenu signé par son auteur (Ed25519).
/// </summary>
public static class ShareCrypto
{
    public const string Format = "coffre-shared";
    public static readonly string[] Roles = ["owner", "editor", "viewer"];

    public static string Fingerprint(string spub, string xpub) => Convert.ToHexString(SHA256.HashData([.. Enc.UnB64(spub), .. Enc.UnB64(xpub)]));
    public static string IdOf(string spub, string xpub) => Fingerprint(spub, xpub)[..16];

    /// <summary>
    /// Empreinte en six emojis (0.1.5.2), plus facile à comparer de vive voix que l'hexadécimal : mêmes octets que
    /// l'empreinte (SHA-256 des deux clés publiques), 6 bits par emoji. Même liste sur toutes les plateformes.
    /// </summary>
    public static readonly string[] Emojis =
    [
        "🐢", "🐙", "🦊", "🐼", "🦉", "🐝", "🦋", "🐬", "🦒", "🐘", "🦔", "🐧", "🦁", "🐸", "🦀", "🐳",
        "🍋", "🍓", "🍉", "🍇", "🥕", "🌽", "🍄", "🥑", "🍒", "🥐", "🧀", "🍩", "🍪", "🍕", "🌶", "🥥",
        "🚲", "🚀", "⛵", "🚂", "🎈", "🎸", "🎲", "🧩", "📚", "🔑", "⏰", "💡", "🎁", "🧭", "⚓", "🪁",
        "🌙", "⭐", "🌈", "❄", "🔥", "🌊", "🌵", "🌻", "🍀", "🌲", "⛰", "🏝", "☂", "⚡", "🌋", "🪐",
    ];

    public static string EmojiFingerprint(string spub, string xpub)
    {
        var h = SHA256.HashData([.. Enc.UnB64(spub), .. Enc.UnB64(xpub)]);
        var bits = ((ulong)h[0] << 40) | ((ulong)h[1] << 32) | ((ulong)h[2] << 24) | ((ulong)h[3] << 16) | ((ulong)h[4] << 8) | h[5];
        return string.Join(' ', Enumerable.Range(0, 6).Select(i => Emojis[(int)((bits >> (42 - 6 * i)) & 63)]));
    }
    public static string FingerprintDisplay(string spub, string xpub)
    {
        var f = Fingerprint(spub, xpub)[..24];
        return string.Join(' ', Enumerable.Range(0, 6).Select(i => f.Substring(i * 4, 4)));
    }

    public static Identity NewIdentity(string name)
    {
        var xpriv = Enc.Random(32); var seed = Enc.Random(32);
        var id = new Identity
        {
            Name = name.Length > 60 ? name[..60] : name,
            Xpriv = Enc.B64(Der.Pkcs8X25519(xpriv)), Xpub = Enc.B64(Der.SpkiX25519(Curve25519.X25519PublicKey(xpriv))),
            Spriv = Enc.B64(Der.Pkcs8Ed25519(seed)), Spub = Enc.B64(Der.SpkiEd25519(Curve25519.Ed25519PublicKey(seed))),
        };
        id.Id = IdOf(id.Spub, id.Xpub);
        CryptographicOperations.ZeroMemory(xpriv); CryptographicOperations.ZeroMemory(seed);
        return id;
    }

    public static string ShareCode(Identity me)
    {
        var json = new JsonObject { ["n"] = me.Name, ["x"] = me.Xpub, ["s"] = me.Spub }.ToJsonString();
        return "COFFRE1-" + Enc.B64Url(Encoding.UTF8.GetBytes(json));
    }

    public static SharePerson ParseShareCode(string code)
    {
        var compact = new string((code ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
        var i = compact.IndexOf("COFFRE1-", StringComparison.Ordinal);
        if (i < 0) throw new ShareException("CODE");
        var body = new string(compact[(i + 8)..].TakeWhile(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        try
        {
            var o = JsonNode.Parse(Encoding.UTF8.GetString(Enc.UnB64Url(body)))!.AsObject();
            var x = o["x"]!.GetValue<string>(); var s = o["s"]!.GetValue<string>();
            Der.RawX25519Public(Enc.UnB64(x)); Der.RawEd25519Public(Enc.UnB64(s));
            var name = o["n"]?.GetValue<string>() ?? "Sans nom";
            return new SharePerson(IdOf(s, x), name.Length > 60 ? name[..60] : name, x, s, FingerprintDisplay(s, x));
        }
        catch (Exception e) when (e is not ShareException) { throw new ShareException("CODE"); }
    }

    /* ---------- Enveloppes de clé ---------- */
    private static string Ctx(string vaultId, string keyId, string memberId) => $"{vaultId}|{keyId}|{memberId}";

    public static JsonObject WrapKey(byte[] vaultKey, string xpubB64, string ctx)
    {
        var ephPriv = Enc.Random(32);
        var epk = Der.SpkiX25519(Curve25519.X25519PublicKey(ephPriv));
        var shared = Curve25519.X25519SharedSecret(ephPriv, Der.RawX25519Public(Enc.UnB64(xpubB64)));
        var k = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, epk, Encoding.UTF8.GetBytes("coffre-share-v1|" + ctx));
        var iv = Enc.Random(12); var ct = new byte[vaultKey.Length]; var tag = new byte[16];
        using (var g = new AesGcm(k, 16)) g.Encrypt(iv, vaultKey, ct, tag);
        CryptographicOperations.ZeroMemory(ephPriv); CryptographicOperations.ZeroMemory(shared); CryptographicOperations.ZeroMemory(k);
        return new JsonObject { ["epk"] = Enc.B64(epk), ["iv"] = Enc.B64(iv), ["ct"] = Enc.B64(ct), ["tag"] = Enc.B64(tag) };
    }

    public static byte[] UnwrapKey(JsonObject w, string xprivB64, string ctx)
    {
        var epk = Enc.UnB64(w["epk"]!.GetValue<string>());
        var priv = Der.RawX25519Private(Enc.UnB64(xprivB64));
        var shared = Curve25519.X25519SharedSecret(priv, Der.RawX25519Public(epk));
        var k = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, epk, Encoding.UTF8.GetBytes("coffre-share-v1|" + ctx));
        var ct = Enc.UnB64(w["ct"]!.GetValue<string>()); var pt = new byte[ct.Length];
        using (var g = new AesGcm(k, 16)) g.Decrypt(Enc.UnB64(w["iv"]!.GetValue<string>()), ct, Enc.UnB64(w["tag"]!.GetValue<string>()), pt);
        CryptographicOperations.ZeroMemory(priv); CryptographicOperations.ZeroMemory(shared); CryptographicOperations.ZeroMemory(k);
        return pt;
    }

    private static string Sign(string sprivB64, JsonNode obj)
    {
        var seed = Der.RawEd25519Private(Enc.UnB64(sprivB64));
        try { return Enc.B64(Curve25519.Ed25519Sign(seed, Canon.Bytes(obj))); }
        finally { CryptographicOperations.ZeroMemory(seed); }
    }
    private static bool Verify(string spubB64, JsonNode obj, string sigB64)
    {
        try { return Curve25519.Ed25519Verify(Der.RawEd25519Public(Enc.UnB64(spubB64)), Canon.Bytes(obj), Enc.UnB64(sigB64)); }
        catch (Exception) { return false; }
    }

    /// <summary>Signature Ed25519 du JSON canonique (invitations, 0.1.5.2).</summary>
    public static string SignWith(string sprivB64, JsonNode obj) => Sign(sprivB64, obj);
    public static bool VerifyWith(string spubB64, JsonNode obj, string sigB64) => Verify(spubB64, obj, sigB64);

    /* ---------- Liste des membres ---------- */
    public static JsonObject OwnerPublic(Identity me) => new() { ["id"] = me.Id, ["name"] = me.Name, ["spub"] = me.Spub, ["xpub"] = me.Xpub };

    private static (JsonObject access, string sig) BuildAccess(string vaultId, JsonObject owner, Identity ownerIdentity, int rev, string keyId, byte[] key, IEnumerable<JsonObject> members)
    {
        var list = new JsonArray();
        foreach (var m in members)
        {
            var id = m["id"]!.GetValue<string>();
            list.Add(new JsonObject
            {
                ["id"] = id, ["name"] = m["name"]!.GetValue<string>(), ["xpub"] = m["xpub"]!.GetValue<string>(), ["spub"] = m["spub"]!.GetValue<string>(),
                ["role"] = m["role"]!.GetValue<string>(), ["key"] = WrapKey(key, m["xpub"]!.GetValue<string>(), Ctx(vaultId, keyId, id)),
            });
        }
        var access = new JsonObject { ["rev"] = rev, ["keyId"] = keyId, ["members"] = list };
        var sig = Sign(ownerIdentity.Spriv, new JsonObject { ["vaultId"] = vaultId, ["owner"] = owner.DeepClone(), ["access"] = access.DeepClone() });
        return (access, sig);
    }

    public static SharedState NewSharedVault(Identity me, string vaultId, JsonObject payload)
    {
        var key = Enc.Random(32); var keyId = Enc.B64(Enc.Random(9));
        var owner = OwnerPublic(me);
        var self = (JsonObject)owner.DeepClone(); self["role"] = "owner";
        var (access, sig) = BuildAccess(vaultId, owner, me, 1, keyId, key, [self]);
        return new SharedState { VaultId = vaultId, Owner = owner, Access = access, AccessSig = sig, Key = key, Payload = NormalizePayload(payload), Role = "owner" };
    }

    /// <summary>Modifie la liste des membres (propriétaire uniquement). Un retrait change la clé du coffre.</summary>
    public static void ChangeMembers(SharedState st, Identity me, Func<List<JsonObject>, List<JsonObject>> change, bool rekey = false)
    {
        if (st.OwnerId != me.Id) throw new ShareException("NOT_OWNER");
        var before = st.Members.Select(m => new JsonObject
        {
            ["id"] = m!["id"]!.GetValue<string>(), ["name"] = m["name"]!.GetValue<string>(), ["xpub"] = m["xpub"]!.GetValue<string>(),
            ["spub"] = m["spub"]!.GetValue<string>(), ["role"] = m["role"]!.GetValue<string>(),
        }).ToList();
        var ids = before.Select(m => m["id"]!.GetValue<string>()).ToList();
        var after = change(before);
        // Nouvelle clé si quelqu'un est retiré, ou sur demande (invitation annulée : la clé qu'elle contenait ne sert plus).
        var removed = rekey || ids.Any(id => after.All(m => m["id"]!.GetValue<string>() != id));
        if (removed) st.Key = Enc.Random(32);
        var keyId = removed ? Enc.B64(Enc.Random(9)) : st.KeyId;
        var (access, sig) = BuildAccess(st.VaultId, st.Owner, me, st.Rev + 1, keyId, st.Key, after);
        st.Access = access; st.AccessSig = sig;
    }

    /* ---------- Contenu ---------- */
    public static string Encode(SharedState st, Identity me)
    {
        var writer = st.Members.FirstOrDefault(m => m!["id"]!.GetValue<string>() == me.Id);
        if (writer == null || writer["role"]!.GetValue<string>() == "viewer") throw new ShareException("READ_ONLY");
        var iv = Enc.Random(12);
        var aad = Canon.Bytes(new JsonObject { ["vaultId"] = st.VaultId, ["keyId"] = st.KeyId });
        var pt = Encoding.UTF8.GetBytes(st.Payload.ToJsonString()); var ct = new byte[pt.Length]; var tag = new byte[16];
        using (var g = new AesGcm(st.Key, 16)) g.Encrypt(iv, pt, ct, tag, aad);
        var content = new JsonObject { ["writer"] = me.Id, ["writtenAt"] = Clock.Now(), ["iv"] = Enc.B64(iv), ["tag"] = Enc.B64(tag), ["data"] = Enc.B64(ct) };
        var contentSig = Sign(me.Spriv, new JsonObject { ["vaultId"] = st.VaultId, ["keyId"] = st.KeyId, ["content"] = content.DeepClone() });
        return new JsonObject
        {
            ["format"] = Format, ["version"] = 1, ["vaultId"] = st.VaultId, ["owner"] = st.Owner.DeepClone(), ["access"] = st.Access.DeepClone(),
            ["accessSig"] = st.AccessSig, ["content"] = content, ["contentSig"] = contentSig,
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static JsonObject PeekHeader(string text)
    {
        try
        {
            var f = JsonNode.Parse(text) as JsonObject;
            if (f == null || f["format"]?.GetValue<string>() != Format || f["vaultId"] == null || f["owner"] == null || f["access"] == null || f["content"] == null) throw new ShareException("FORMAT");
            return f;
        }
        catch (JsonException) { throw new ShareException("FORMAT"); }
    }

    public sealed record Pin(string? OwnerSpub = null, int Rev = 0, string? Key = null, string? KeyId = null);

    /// <summary>
    /// Lit et vérifie un fichier partagé ; lève FORMAT, INVALID, ROLLBACK ou REVOKED. <paramref name="guest"/> (0.1.5.2) :
    /// personne invitée pas encore ajoutée par le propriétaire, qui lit avec la clé reçue dans l'invitation (rôle « pending »,
    /// lecture seule) ; toutes les signatures sont vérifiées de la même façon.
    /// </summary>
    public static SharedState Decode(string text, Identity me, Pin? pin = null, bool guest = false)
    {
        pin ??= new Pin();
        JsonObject f;
        try { f = PeekHeader(text); } catch (ShareException) { throw new ShareException("FORMAT"); }
        try
        {
            var vaultId = f["vaultId"]!.GetValue<string>();
            var owner = (JsonObject)f["owner"]!; var access = (JsonObject)f["access"]!; var content = (JsonObject)f["content"]!;
            var ospub = owner["spub"]!.GetValue<string>(); var oxpub = owner["xpub"]!.GetValue<string>();
            if (IdOf(ospub, oxpub) != owner["id"]!.GetValue<string>()) throw new ShareException("INVALID");
            if (pin.OwnerSpub != null && pin.OwnerSpub != ospub) throw new ShareException("INVALID");
            if (!Verify(ospub, new JsonObject { ["vaultId"] = vaultId, ["owner"] = owner.DeepClone(), ["access"] = access.DeepClone() }, f["accessSig"]!.GetValue<string>()))
                throw new ShareException("INVALID");
            var rev = access["rev"]!.GetValue<int>();
            if (pin.Rev > 0 && rev < pin.Rev) throw new ShareException("ROLLBACK");
            var members = (JsonArray)access["members"]!;
            foreach (var m in members)
                if (IdOf(m!["spub"]!.GetValue<string>(), m["xpub"]!.GetValue<string>()) != m["id"]!.GetValue<string>() || !Roles.Contains(m["role"]!.GetValue<string>()))
                    throw new ShareException("INVALID");
            if (!members.Any(m => m!["id"]!.GetValue<string>() == owner["id"]!.GetValue<string>() && m["role"]!.GetValue<string>() == "owner")) throw new ShareException("INVALID");
            var mine = members.FirstOrDefault(m => m!["id"]!.GetValue<string>() == me.Id);
            var keyIdNow = access["keyId"]!.GetValue<string>();
            if (mine == null && !(guest && pin.Key != null && pin.KeyId == keyIdNow)) throw new ShareException("REVOKED");
            var writer = members.FirstOrDefault(m => m!["id"]!.GetValue<string>() == content["writer"]!.GetValue<string>());
            if (writer == null || writer["role"]!.GetValue<string>() == "viewer") throw new ShareException("INVALID");
            var keyId = access["keyId"]!.GetValue<string>();
            if (!Verify(writer["spub"]!.GetValue<string>(), new JsonObject { ["vaultId"] = vaultId, ["keyId"] = keyId, ["content"] = content.DeepClone() }, f["contentSig"]!.GetValue<string>()))
                throw new ShareException("INVALID");
            byte[] key;
            if (pin.Key != null && pin.KeyId == keyId) key = Enc.UnB64(pin.Key);
            else
            {
                try { key = UnwrapKey((JsonObject)mine!["key"]!, me.Xpriv, Ctx(vaultId, keyId, me.Id)); }
                catch (CryptographicException) { throw new ShareException("INVALID"); }
            }
            var ct = Enc.UnB64(content["data"]!.GetValue<string>()); var pt = new byte[ct.Length];
            try
            {
                using var g = new AesGcm(key, 16);
                g.Decrypt(Enc.UnB64(content["iv"]!.GetValue<string>()), ct, Enc.UnB64(content["tag"]!.GetValue<string>()), pt, Canon.Bytes(new JsonObject { ["vaultId"] = vaultId, ["keyId"] = keyId }));
            }
            catch (CryptographicException) { throw new ShareException("INVALID"); }
            var payload = JsonNode.Parse(pt) as JsonObject ?? [];
            return new SharedState
            {
                VaultId = vaultId, Owner = (JsonObject)owner.DeepClone(), Access = (JsonObject)access.DeepClone(), AccessSig = f["accessSig"]!.GetValue<string>(),
                Key = key, Payload = NormalizePayload(payload), Role = mine?["role"]!.GetValue<string>() ?? "pending",
                WriterId = writer["id"]!.GetValue<string>(), WriterName = writer["name"]!.GetValue<string>(),
            };
        }
        catch (ShareException) { throw; }
        catch (Exception) { throw new ShareException("INVALID"); }
    }

    /* ---------- Fusion : la modification la plus récente gagne, élément par élément ---------- */
    public static JsonObject NormalizePayload(JsonObject? p)
    {
        p ??= [];
        var meta = p["meta"] as JsonObject ?? [];
        meta["name"] ??= "Coffre partagé"; meta["color"] ??= "#1a6ef5"; meta["updated"] ??= 0;
        return new JsonObject { ["meta"] = meta.DeepClone(), ["items"] = (p["items"] as JsonArray)?.DeepClone() ?? new JsonArray(), ["tombs"] = (p["tombs"] as JsonObject)?.DeepClone() ?? new JsonObject() };
    }

    private static long Num(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? (long)d : 0) : 0;

    public static JsonObject Merge(JsonObject a, JsonObject b)
    {
        a = NormalizePayload(a); b = NormalizePayload(b);
        var tombs = (JsonObject)a["tombs"]!.DeepClone();
        foreach (var (id, t) in (JsonObject)b["tombs"]!) tombs[id] = Math.Max(Num(tombs[id]), Num(t));
        var map = new Dictionary<string, JsonObject>();
        var order = new List<string>();
        foreach (var it in (JsonArray)a["items"]!) { var id = it!["id"]!.GetValue<string>(); if (!map.ContainsKey(id)) order.Add(id); map[id] = (JsonObject)it.DeepClone(); }
        foreach (var it in (JsonArray)b["items"]!)
        {
            var id = it!["id"]!.GetValue<string>();
            if (!map.TryGetValue(id, out var cur)) { order.Add(id); map[id] = (JsonObject)it.DeepClone(); }
            else if (ItemConflicts.Merge(cur, (JsonObject)it) is var m && !ReferenceEquals(m, cur)) map[id] = (JsonObject)m.DeepClone();
        }
        var items = new JsonArray();
        foreach (var id in order) { var it = map[id]; if (!(tombs[id] != null && Num(tombs[id]) >= Num(it["updated"]))) items.Add(it); }
        var lim = Clock.Now() - 180L * 86_400_000;
        foreach (var id in tombs.Select(k => k.Key).ToList()) if (Num(tombs[id]) < lim) tombs.Remove(id);
        var meta = Num(b["meta"]!["updated"]) > Num(a["meta"]!["updated"]) ? b["meta"]!.DeepClone() : a["meta"]!.DeepClone();
        return new JsonObject { ["meta"] = meta, ["items"] = items, ["tombs"] = tombs };
    }
}
