using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Sharing;

namespace Asukey.Core.Vault;

/// <summary>
/// Accès d'urgence par un contact de confiance (0.1.1), sans serveur. Le propriétaire crée un fichier
/// « .coffre-secours » pour un contact (à partir de son code de partage) : la clé des données du coffre y est
/// chiffrée pour la clé X25519 du contact, avec une copie chiffrée du coffre. Seul ce contact, dans son propre
/// Coffre déverrouillé, peut l'ouvrir : il obtient une copie du coffre et choisit un nouveau mot de passe.
/// Pas de délai d'attente ni de révocation possibles sans serveur : le fichier se remet comme une enveloppe scellée
/// (chez un notaire, dans un coffre-fort), et une nouvelle « clé des données » invalide tous les accès donnés.
/// </summary>
public sealed partial class VaultSession
{
    public IReadOnlyList<EmergencyContact> EmergencyContacts => Data.Emergency ?? [];

    /// <summary>Contenu du fichier .coffre-secours pour ce contact. La copie du coffre est celle d'aujourd'hui.</summary>
    public string CreateEmergencyAccess(string contactShareCode, string note = "") => WithWriteLock(() =>
    {
        var contact = ShareCrypto.ParseShareCode(contactShareCode);
        var me = Data.Identity ?? throw new VaultException("IDENTITY");
        if (contact.Id == me.Id) throw new VaultException("SELF", "C'est ton propre code de partage : demande celui de ton contact");
        SaveCore(); // la copie jointe contient l'état actuel
        var keyId = Enc.Id();
        var pkg = new JsonObject
        {
            ["type"] = "coffre-secours", ["v"] = 1, ["id"] = keyId,
            ["owner"] = Data.Profile?.FullName is { Length: > 0 } n ? n : me.Name,
            ["ownerFingerprint"] = ShareCrypto.FingerprintDisplay(me.Spub, me.Xpub),
            ["contact"] = new JsonObject { ["id"] = contact.Id, ["name"] = contact.Name },
            ["created"] = Clock.Now(),
            ["note"] = note,
            ["key"] = ShareCrypto.WrapKey(_dek, contact.Xpub, "secours|" + keyId + "|" + contact.Id),
            ["vault"] = File.ReadAllText(FilePath),
        };
        (Data.Emergency ??= []).RemoveAll(c => c.Id == contact.Id);
        Data.Emergency.Add(new EmergencyContact { Id = contact.Id, Name = contact.Name, Fingerprint = contact.Fingerprint, Created = Clock.Now(), Key = keyId });
        Log("emergency_grant", detail: contact.Name);
        SaveCore();
        return pkg.ToJsonString();
    });

    /// <summary>Retire un contact de la liste (le fichier déjà remis reste valable : voir la remarque de la classe).</summary>
    public void ForgetEmergencyContact(string id) => WithWriteLock(() =>
    {
        if (Data.Emergency?.RemoveAll(c => c.Id == id) > 0) { if (Data.Emergency.Count == 0) Data.Emergency = null; SaveCore(); }
    });

    /// <summary>Lit l'en-tête d'un fichier .coffre-secours (propriétaire, destinataire, date) sans l'ouvrir.</summary>
    public static (string Owner, string OwnerFingerprint, string ContactId, string ContactName, long Created, string Note) PeekEmergency(string text)
    {
        try
        {
            var o = JsonNode.Parse(text)!.AsObject();
            if (o["type"]?.GetValue<string>() != "coffre-secours") throw new VaultException("FORMAT", "Ce fichier n'est pas un accès d'urgence asukey");
            return (o["owner"]!.GetValue<string>(), o["ownerFingerprint"]?.GetValue<string>() ?? "", o["contact"]!["id"]!.GetValue<string>(),
                o["contact"]!["name"]?.GetValue<string>() ?? "", o["created"]!.GetValue<long>(), o["note"]?.GetValue<string>() ?? "");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or NullReferenceException or InvalidOperationException or FormatException)
        {
            throw new VaultException("FORMAT", "Ce fichier n'est pas un accès d'urgence asukey");
        }
    }

    /// <summary>
    /// Côté contact : ouvre l'accès avec l'identité de son propre coffre et écrit la copie du coffre dans
    /// <paramref name="destination"/>. Un nouveau mot de passe maître doit ensuite être choisi (ChangePasswordAsync).
    /// <paramref name="liveVaultFile"/> : le fichier actuel du coffre, s'il est accessible (plus récent que la copie jointe).
    /// </summary>
    public static VaultSession OpenEmergency(string packageText, Identity me, string destination, string? liveVaultFile = null, Policy? policy = null)
    {
        var info = PeekEmergency(packageText);
        if (info.ContactId != me.Id) throw new VaultException("NOT_FOR_YOU", $"Cet accès d'urgence a été créé pour « {info.ContactName} », pas pour toi");
        var o = JsonNode.Parse(packageText)!.AsObject();
        byte[] dek;
        try { dek = ShareCrypto.UnwrapKey(o["key"]!.AsObject(), me.Xpriv, "secours|" + o["id"]!.GetValue<string>() + "|" + me.Id); }
        catch (CryptographicException) { throw new VaultException("NOT_FOR_YOU", "Impossible d'ouvrir cet accès avec ton identité"); }
        try
        {
            if (File.Exists(destination)) throw new VaultException("EXISTS", "Un fichier existe déjà à cet emplacement");
            var text = o["vault"]!.GetValue<string>();
            if (liveVaultFile != null)
            {
                // Le fichier actuel n'est retenu que s'il s'ouvre avec la même clé (même coffre).
                var live = File.ReadAllText(liveVaultFile);
                try { var pt = VaultFile.Parse(live).Decrypt(dek); CryptographicOperations.ZeroMemory(pt); text = live; }
                catch (VaultException) { throw new VaultException("SYNC_OTHER", "Le fichier choisi n'est pas le coffre de " + info.Owner); }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            File.WriteAllText(destination, text);
            var f = VaultFile.Parse(text);
            var data = f.Decrypt(dek);
            VaultData vd;
            try { vd = Deserialize(data); } finally { CryptographicOperations.ZeroMemory(data); }
            vd.Emergency = null; vd.Tombs = null;
            // Ton identité de partage n'est pas celle du propriétaire : la copie en reçoit une nouvelle.
            vd.Identity = null;
            // Les coffres partagés du propriétaire restent les siens (fichiers et clés à part) : la copie ne les reprend pas.
            vd.Vaults.RemoveAll(v => v.Share != null);
            var s = new VaultSession(destination, vd, (byte[])dek.Clone(), f.Salt, f.Kdf, f.Wrap!, f.Recovery, policy ?? Policy.Default) { MustChangePassword = true };
            s._recovery = null; // le kit d'urgence du propriétaire n'a pas à ouvrir ta copie
            s.AfterOpen("unlock_emergency");
            s.WithWriteLock(() => { s.Log("emergency_open", detail: info.Owner); s.SaveCore(); });
            return s;
        }
        finally { CryptographicOperations.ZeroMemory(dek); }
    }
}
