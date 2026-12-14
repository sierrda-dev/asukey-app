using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Sharing;

/// <summary>Invitation lue et vérifiée (signature du propriétaire), avant la saisie du code.</summary>
public sealed record Invitation(
    string Id, string VaultId, string VaultName, string Color, string Role, string For, long Created, long Expires,
    string OwnerId, string OwnerName, string OwnerSpub, string OwnerXpub, string? Hint, string KeyId, JsonObject Raw)
{
    public bool Expired => Clock.Now() > Expires;
    public string OwnerEmojis => ShareCrypto.EmojiFingerprint(OwnerSpub, OwnerXpub);
}

/// <summary>
/// Invitation en une étape (0.1.5.2). Le propriétaire choisit un prénom et un rôle ; asukey crée un fichier
/// « .asukey-invitation » à côté du coffre partagé et un code de six mots. La clé du coffre y est chiffrée avec une clé
/// tirée du code par Argon2id (64 Mio) : sans le code, le fichier ne sert à rien. La personne invitée tape le code,
/// lit le coffre tout de suite (lecture seule) et dépose une demande d'adhésion authentifiée par le même code ; le
/// propriétaire l'ajoute alors comme membre (avec sa propre clé) dès qu'il ouvre asukey.
/// </summary>
public static class ShareInvitation
{
    public const string Extension = ".asukey-invitation";
    public const string Format = "asukey-invitation";
    public const string RequestsSuffix = ".demandes";
    private const int Words = 6, MemoryKiB = 65536, Passes = 3, Lanes = 4;

    /// <summary>Six mots de la liste française, séparés par des tirets (environ 54 bits, renforcés par Argon2id).</summary>
    public static string NewCode()
        => string.Join('-', Enumerable.Range(0, Words).Select(_ => WordList.Words[RandomNumberGenerator.GetInt32(WordList.Words.Length)]));

    /// <summary>Code tel que tapé : minuscules, accents et séparateurs ignorés.</summary>
    public static string Normalize(string code)
    {
        var d = code.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var words = new string(d.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray())
            .Split([' ', '-', '_', '.', ',', ';', '\t', '\n', '\r', '·'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join('-', words);
    }

    private static (byte[] wrap, byte[] mac) Keys(string code, byte[] salt, int m, int t, int p)
    {
        var k = Argon2.Hash(Argon2Type.Argon2id, Encoding.UTF8.GetBytes(Normalize(code)), salt, m, t, p, 64);
        try { return (k[..32], k[32..]); }
        finally { CryptographicOperations.ZeroMemory(k); }
    }

    private static byte[] Aad(string id, string vaultId, string keyId) => Encoding.UTF8.GetBytes($"asukey-invite|{id}|{vaultId}|{keyId}");

    private static JsonObject Signed(JsonObject o) { var c = (JsonObject)o.DeepClone(); c.Remove("sig"); return c; }

    /// <summary>Crée l'invitation (propriétaire). Renvoie le texte du fichier et l'invitation à garder dans le coffre.</summary>
    public static (string text, PendingInvite pending) Create(SharedState st, Identity owner, string vaultName, string color, string forName, string role, string code, string? hint, int days)
    {
        if (st.OwnerId != owner.Id) throw new ShareException("NOT_OWNER");
        if (role is not ("editor" or "viewer")) throw new ShareException("ROLE");
        var id = Enc.Id();
        var salt = Enc.Random(16);
        var (wk, mk) = Keys(code, salt, MemoryKiB, Passes, Lanes);
        var iv = Enc.Random(12); var ct = new byte[st.Key.Length]; var tag = new byte[16];
        using (var g = new AesGcm(wk, 16)) g.Encrypt(iv, st.Key, ct, tag, Aad(id, st.VaultId, st.KeyId));
        CryptographicOperations.ZeroMemory(wk);
        var now = Clock.Now();
        var o = new JsonObject
        {
            ["format"] = Format, ["version"] = 1, ["id"] = id, ["vaultId"] = st.VaultId, ["name"] = vaultName, ["color"] = color,
            ["role"] = role, ["for"] = forName.Trim(), ["created"] = now, ["expires"] = now + Math.Clamp(days, 1, 30) * 86_400_000L,
            ["owner"] = ShareCrypto.OwnerPublic(owner), ["hint"] = hint, ["keyId"] = st.KeyId,
            ["kdf"] = new JsonObject { ["salt"] = Enc.B64(salt), ["m"] = MemoryKiB, ["t"] = Passes, ["p"] = Lanes },
            ["wrap"] = new JsonObject { ["iv"] = Enc.B64(iv), ["ct"] = Enc.B64(ct), ["tag"] = Enc.B64(tag) },
        };
        o["sig"] = ShareCrypto.SignWith(owner.Spriv, o);
        var pending = new PendingInvite
        {
            Id = id, VaultId = st.VaultId, For = forName.Trim(), Role = role, Created = now, Expires = o["expires"]!.GetValue<long>(), MacKey = Enc.B64(mk),
        };
        CryptographicOperations.ZeroMemory(mk);
        return (o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), pending);
    }

    /// <summary>Lit une invitation et vérifie la signature du propriétaire (FORMAT, INVALID).</summary>
    public static Invitation Read(string text)
    {
        JsonObject o;
        try { o = JsonNode.Parse(text) as JsonObject ?? throw new ShareException("FORMAT"); }
        catch (JsonException) { throw new ShareException("FORMAT"); }
        if (o["format"]?.GetValue<string>() != Format) throw new ShareException("FORMAT");
        try
        {
            var owner = (JsonObject)o["owner"]!;
            var spub = owner["spub"]!.GetValue<string>(); var xpub = owner["xpub"]!.GetValue<string>();
            if (ShareCrypto.IdOf(spub, xpub) != owner["id"]!.GetValue<string>()) throw new ShareException("INVALID");
            if (!ShareCrypto.VerifyWith(spub, Signed(o), o["sig"]!.GetValue<string>())) throw new ShareException("INVALID");
            var role = o["role"]!.GetValue<string>();
            if (role is not ("editor" or "viewer")) throw new ShareException("INVALID");
            return new Invitation(o["id"]!.GetValue<string>(), o["vaultId"]!.GetValue<string>(), o["name"]!.GetValue<string>(),
                o["color"]?.GetValue<string>() ?? "#1a6ef5", role, o["for"]?.GetValue<string>() ?? "", o["created"]!.GetValue<long>(), o["expires"]!.GetValue<long>(),
                owner["id"]!.GetValue<string>(), owner["name"]!.GetValue<string>(), spub, xpub, o["hint"]?.GetValue<string>(), o["keyId"]!.GetValue<string>(), o);
        }
        catch (ShareException) { throw; }
        catch (Exception) { throw new ShareException("INVALID"); }
    }

    /// <summary>Ouvre l'invitation avec le code : clé du coffre et clé de la demande d'adhésion (CODE_WRONG, EXPIRED).</summary>
    public static (byte[] vaultKey, byte[] macKey) Open(Invitation inv, string code)
    {
        if (inv.Expired) throw new ShareException("EXPIRED");
        var kdf = (JsonObject)inv.Raw["kdf"]!; var w = (JsonObject)inv.Raw["wrap"]!;
        var m = kdf["m"]!.GetValue<int>(); var t = kdf["t"]!.GetValue<int>(); var p = kdf["p"]!.GetValue<int>();
        if (m is < 8192 or > 1_048_576 || t is < 1 or > 10 || p is < 1 or > 16) throw new ShareException("INVALID");
        var (wk, mk) = Keys(code, Enc.UnB64(kdf["salt"]!.GetValue<string>()), m, t, p);
        try
        {
            var ct = Enc.UnB64(w["ct"]!.GetValue<string>()); var key = new byte[ct.Length];
            using var g = new AesGcm(wk, 16);
            g.Decrypt(Enc.UnB64(w["iv"]!.GetValue<string>()), ct, Enc.UnB64(w["tag"]!.GetValue<string>()), key, Aad(inv.Id, inv.VaultId, inv.KeyId));
            return (key, mk);
        }
        catch (CryptographicException) { CryptographicOperations.ZeroMemory(mk); throw new ShareException("CODE_WRONG"); }
        finally { CryptographicOperations.ZeroMemory(wk); }
    }

    private static JsonObject RequestBody(string inviteId, Identity me) => new()
    {
        ["inviteId"] = inviteId, ["id"] = me.Id, ["name"] = me.Name, ["xpub"] = me.Xpub, ["spub"] = me.Spub,
    };

    /// <summary>Demande d'adhésion (personne invitée) : ses clés publiques, authentifiées par le code de l'invitation.</summary>
    public static string Request(string inviteId, Identity me, byte[] macKey)
    {
        var body = RequestBody(inviteId, me);
        body["at"] = Clock.Now();
        body["mac"] = Enc.B64(HMACSHA256.HashData(macKey, Canon.Bytes(RequestBody(inviteId, me))));
        return body.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Vérifie une demande d'adhésion (propriétaire) ; renvoie la personne, ou null si elle n'est pas valable.</summary>
    public static SharePerson? Verify(string text, PendingInvite invite)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject o || o["inviteId"]?.GetValue<string>() != invite.Id) return null;
            var id = o["id"]!.GetValue<string>(); var name = o["name"]!.GetValue<string>();
            var xpub = o["xpub"]!.GetValue<string>(); var spub = o["spub"]!.GetValue<string>();
            if (ShareCrypto.IdOf(spub, xpub) != id) return null;
            var body = new JsonObject { ["inviteId"] = invite.Id, ["id"] = id, ["name"] = name, ["xpub"] = xpub, ["spub"] = spub };
            var expected = HMACSHA256.HashData(Enc.UnB64(invite.MacKey), Canon.Bytes(body));
            if (!CryptographicOperations.FixedTimeEquals(expected, Enc.UnB64(o["mac"]!.GetValue<string>()))) return null;
            var clean = name.Trim();
            return new SharePerson(id, clean.Length == 0 ? invite.For : clean[..Math.Min(clean.Length, 60)], xpub, spub, ShareCrypto.FingerprintDisplay(spub, xpub));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException) { return null; }
    }
}
