using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Asukey.Core.Model;

/// <summary>Contenu déchiffré du coffre personnel. Compatible avec le format de la version Electron.</summary>
public sealed class VaultData
{
    public int Version { get; set; } = 2;
    public long Created { get; set; }
    public long Updated { get; set; }
    public Profile? Profile { get; set; }
    public Identity? Identity { get; set; }
    public List<VaultRef> Vaults { get; set; } = [];
    public List<VaultItem> Items { get; set; } = [];
    public List<string> SharedFavs { get; set; } = [];
    public JsonObject? Migrations { get; set; }
    public List<AuditEntry> Audit { get; set; } = [];
    /// <summary>Brouillons d'éléments non enregistrés (0.0.7), chiffrés avec le reste du coffre.</summary>
    public List<VaultItem>? Drafts { get; set; }
    /// <summary>Mode voyage actif : identifiant et date de l'archive retirée de l'appareil (0.0.7).</summary>
    public TravelState? Travel { get; set; }
    /// <summary>Envois sécurisés effectués (historique, sans les secrets).</summary>
    public List<SendRecord>? Sends { get; set; }
    /// <summary>Éléments et coffres effacés définitivement (identifiant → date), pour la synchronisation entre appareils (0.1.1).</summary>
    public Dictionary<string, long>? Tombs { get; set; }
    /// <summary>Contacts de confiance qui ont reçu un accès d'urgence (0.1.1).</summary>
    public List<EmergencyContact>? Emergency { get; set; }
    /// <summary>Invitations aux coffres partagés envoyées depuis ce coffre (0.1.5.2).</summary>
    public List<PendingInvite>? Invites { get; set; }
    /// <summary>Clés de récupération remplacées (leur sel) : un appareil resté ouvert ne peut pas les faire revenir.</summary>
    public List<string>? RetiredRecovery { get; set; }
    /// <summary>Dernière vérification HIBP (date et empreintes SHA-256 des mots de passe compromis uniquement).</summary>
    public BreachCache? Breaches { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class BreachCache
{
    public long CheckedAt { get; set; }
    public List<string> Hashes { get; set; } = [];
}

public sealed class Profile
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Phone { get; set; } = "";
    /// <summary>Adresse e-mail du compte (0.1.6, Gérer le compte › Tes informations).</summary>
    public string Email { get; set; } = "";
    public string? Photo { get; set; }
    /// <summary>Identité et carte proposées en premier pour remplir les formulaires (page Profil, 0.0.9).</summary>
    public string? DefaultIdentity { get; set; }
    public string? DefaultCard { get; set; }
    public long Created { get; set; }
    public long Updated { get; set; }
    [JsonIgnore] public string FullName => string.Join(' ', new[] { FirstName, LastName }.Where(s => !string.IsNullOrWhiteSpace(s)));
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Identité de partage : clés X25519 (échange) et Ed25519 (signature), au format DER base64.</summary>
public sealed class Identity
{
    public string Name { get; set; } = "";
    public string Id { get; set; } = "";
    public string Xpub { get; set; } = "";
    public string Xpriv { get; set; } = "";
    public string Spub { get; set; } = "";
    public string Spriv { get; set; } = "";
}

public sealed class VaultRef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#1a6ef5";
    /// <summary>Icône choisie (0.2.0), clé de <see cref="Asukey.Core.Vault.VaultLook.Icons"/> ; propre à cet utilisateur, même pour un coffre partagé.</summary>
    public string? Icon { get; set; }
    public ShareRef? Share { get; set; }
    /// <summary>Gardé sur l'appareil quand le Mode voyage est activé (0.0.7).</summary>
    public bool? SafeForTravel { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class ShareRef
{
    public string Path { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string OwnerSpub { get; set; } = "";
    public int Rev { get; set; }
    public string KeyId { get; set; } = "";
    public string Key { get; set; } = "";
    public string Role { get; set; } = "viewer";
    /// <summary>
    /// Emplacement relatif au dossier synchronisé (0.1.5.2), « OneDrive|asukey/Partagés/Famille.coffre-partage » :
    /// chaque appareil retrouve le fichier dans son propre dossier OneDrive, même si le chemin complet diffère.
    /// </summary>
    public string? Hint { get; set; }
    /// <summary>Rejoint par invitation, en attente de confirmation par le propriétaire (lecture seule d'ici là).</summary>
    public bool? Pending { get; set; }
    public string? InviteId { get; set; }
}

/// <summary>Invitation envoyée par le propriétaire d'un coffre partagé (0.1.5.2), gardée dans son coffre.</summary>
public sealed class PendingInvite
{
    public string Id { get; set; } = "";
    public string VaultId { get; set; } = "";
    /// <summary>Prénom de la personne invitée, tel que saisi.</summary>
    public string For { get; set; } = "";
    public string Role { get; set; } = "viewer";
    public long Created { get; set; }
    public long Expires { get; set; }
    /// <summary>Clé (issue du code) qui authentifie la demande d'adhésion de la personne.</summary>
    public string MacKey { get; set; } = "";
    public string? File { get; set; }
    public string? AcceptedBy { get; set; }
    public long? AcceptedAt { get; set; }
    public bool? Cancelled { get; set; }
    [JsonIgnore] public bool Open => AcceptedAt == null && Cancelled != true && Expires > Clock.Now();
}

public static class Categories
{
    public const string Login = "login", Password = "password", Card = "card", Note = "note", Identity = "identity",
        Wifi = "wifi", Bank = "bank", ApiKey = "apikey", SshKey = "sshkey", Document = "document", Environment = "environment";
    public static readonly string[] All = [Login, Password, Card, Identity, Wifi, Bank, ApiKey, SshKey, Environment, Document, Note];
}

public sealed class VaultItem
{
    public string Id { get; set; } = "";
    public string VaultId { get; set; } = "";
    public string Category { get; set; } = Categories.Login;
    public string Title { get; set; } = "";
    public bool Fav { get; set; }
    public List<string> Tags { get; set; } = [];
    public Dictionary<string, string> Fields { get; set; } = [];
    public List<CustomField> Custom { get; set; } = [];
    public string Notes { get; set; } = "";
    public List<HistoryEntry> History { get; set; } = [];
    public List<PasskeyRecord>? Passkeys { get; set; }
    public List<AttachmentRef>? Attachments { get; set; }
    public List<ItemVersion>? Versions { get; set; }
    /// <summary>Versions modifiées ailleurs en même temps, gardées jusqu'au choix de l'utilisateur (1.0.2). Voir <c>ItemConflicts</c>.</summary>
    public List<ItemVersion>? Conflicts { get; set; }
    public long Created { get; set; }
    public long Updated { get; set; }
    public long? PwChanged { get; set; }
    public bool? Archived { get; set; }
    public long? DeletedAt { get; set; }
    public string? By { get; set; }
    /// <summary>Alertes Watchtower ignorées pour cet élément (weak, reused, twofa, passkey, old, insecure, expiring, duplicate…), 0.1.0.</summary>
    public List<string>? Ignore { get; set; }
    /// <summary>
    /// Nouveau mot de passe proposé, pas encore confirmé (1.0.0) : le site a peut-être toujours l'ancien, qui reste dans
    /// <see cref="Fields"/> jusqu'à la confirmation. Voir <c>VaultSession.SetPendingPassword</c>.
    /// </summary>
    public HistoryEntry? Pending { get; set; }
    /// <summary>Remplissage automatique sur le site principal (0.1.4) : null = tout le site, « host » = cet hôte seulement, « never » = jamais.</summary>
    public string? UrlMatch { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public string Field(string key) => Fields.TryGetValue(key, out var v) ? v : "";
    [JsonIgnore] public bool IsActive => DeletedAt == null && Archived != true;

    public VaultItem Clone() => JsonSerializer.Deserialize<VaultItem>(JsonSerializer.Serialize(this, Json.Canon.Options), Json.Canon.Options)!;
}

public sealed class CustomField
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Type { get; set; } = "text"; // text, secret, url, email, phone, date, totp
    public string Value { get; set; } = "";
    /// <summary>Pour une adresse web : comme <see cref="VaultItem.UrlMatch"/> (0.1.4).</summary>
    public string? Match { get; set; }
}

public sealed class HistoryEntry
{
    public string V { get; set; } = "";
    public long T { get; set; }
}

public sealed class ItemVersion
{
    public long T { get; set; }
    public string? By { get; set; }
    public JsonObject Item { get; set; } = [];
}

public sealed class PasskeyRecord
{
    public string Id { get; set; } = "";
    public string RpId { get; set; } = "";
    public string RpName { get; set; } = "";
    public string UserId { get; set; } = "";
    public string UserName { get; set; } = "";
    public string UserDisplayName { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public int Alg { get; set; } = -7;
    public long Created { get; set; }
}

public sealed class AttachmentRef
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Mime { get; set; } = "application/octet-stream";
    public string Key { get; set; } = "";
    public long Created { get; set; }
}

public sealed class AuditEntry
{
    public long T { get; set; }
    public string A { get; set; } = "";
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? D { get; set; }
    public string? Dev { get; set; }
}

public static class Clock
{
    /// <summary>Horloge remplaçable (tests).</summary>
    public static Func<long> Now { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed class TravelState
{
    public string ArchiveId { get; set; } = "";
    public long Since { get; set; }
    public int Items { get; set; }
    public List<string> Vaults { get; set; } = [];
}

public sealed class EmergencyContact
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public long Created { get; set; }
    public string Key { get; set; } = "";
}

public sealed class SendRecord
{
    public string Id { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string Title { get; set; } = "";
    public List<string> Recipients { get; set; } = [];
    public long Created { get; set; }
    public long Expires { get; set; }
    public string File { get; set; } = "";
}
