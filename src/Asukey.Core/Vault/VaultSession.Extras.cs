using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Crypto;
using Asukey.Core.Model;

namespace Asukey.Core.Vault;

/// <summary>Coffre ouvert : pièces jointes, journal d'audit, envois, profil, alertes, remplissage par défaut (0.1.8).</summary>
public sealed partial class VaultSession
{
    /* ================= Pièces jointes chiffrées ================= */
    public const long MaxAttachmentBytes = 50L * 1024 * 1024;

    public string AttachmentDir(string vaultId)
    {
        var v = Data.Vaults.First(x => x.Id == vaultId);
        return (v.Share?.Path ?? FilePath) + ".pj";
    }

    /// <summary>Identifiant de pièce jointe utilisable comme nom de fichier : lettres, chiffres, « - » et « _ » (base64url).</summary>
    public static bool IsAttachmentId(string? id) =>
        id is { Length: > 0 and <= 128 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Chemin du fichier chiffré d'une pièce jointe, ou null si son identifiant sortirait du dossier.</summary>
    internal static string? AttachmentFile(string dir, string? id) => IsAttachmentId(id) ? Path.Combine(dir, id + ".bin") : null;

    /// <summary>Copie des pièces jointes chiffrées ; les originaux ne partent qu'une fois la destination enregistrée.</summary>
    internal sealed class AttachmentCopy
    {
        private readonly List<(string Src, string Dst, bool Created)> _files = [];

        public void Add(string fromDir, string toDir, IEnumerable<AttachmentRef>? attachments)
        {
            if (attachments == null || string.Equals(Path.GetFullPath(fromDir), Path.GetFullPath(toDir), StringComparison.OrdinalIgnoreCase)) return;
            foreach (var a in attachments)
            {
                if (AttachmentFile(fromDir, a.Id) is not { } src || AttachmentFile(toDir, a.Id) is not { } dst || !File.Exists(src)) continue;
                var created = !File.Exists(dst);
                if (created)
                {
                    Directory.CreateDirectory(toDir);
                    try { File.Copy(src, dst); }
                    catch { TryDelete(dst); throw; }
                }
                _files.Add((src, dst, created));
            }
        }

        public void Commit() { foreach (var f in _files) TryDelete(f.Src); }
        public void Undo() { foreach (var f in _files) if (f.Created) TryDelete(f.Dst); }
    }

    internal static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception e) when (SaveErrors.IsFileProblem(e)) { }
    }

    public AttachmentRef AddAttachment(string itemId, string name, ReadOnlySpan<byte> content, string mime = "application/octet-stream")
    {
        if (content.Length > MaxAttachmentBytes) throw new VaultException("TOO_BIG", "Pièce jointe limitée à 50 Mo");
        var copy = content.ToArray();
        try
        {
            return WithWriteLock(() =>
            {
                var it = Get(itemId) ?? throw new VaultException("NOT_FOUND");
                if (!CanEdit(it.VaultId)) throw new VaultException("READ_ONLY");
                var att = new AttachmentRef { Id = Enc.Id(), Name = Trim(Path.GetFileName(name), 200), Size = copy.Length, Mime = mime, Key = Enc.B64(Enc.Random(32)), Created = Clock.Now() };
                var key = Enc.UnB64(att.Key);
                var iv = Enc.Random(12); var ct = new byte[copy.Length]; var tag = new byte[16];
                using (var g = new AesGcm(key, 16)) g.Encrypt(iv, copy, ct, tag, Encoding.UTF8.GetBytes(att.Id));
                var dir = AttachmentDir(it.VaultId);
                Directory.CreateDirectory(dir);
                using (var fs = new FileStream(Path.Combine(dir, att.Id + ".bin"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
                { fs.Write(iv); fs.Write(tag); fs.Write(ct); fs.Flush(true); }
                CryptographicOperations.ZeroMemory(key);
                it.Attachments ??= [];
                it.Attachments.Add(att);
                UpsertLocked(it);
                Log("attach", it, att.Name);
                return att;
            });
        }
        finally { CryptographicOperations.ZeroMemory(copy); }
    }

    public byte[] ReadAttachment(string itemId, string attId)
    {
        var it = Get(itemId) ?? throw new VaultException("NOT_FOUND");
        var att = it.Attachments?.FirstOrDefault(a => a.Id == attId) ?? throw new VaultException("NOT_FOUND");
        var file = AttachmentFile(AttachmentDir(it.VaultId), att.Id) ?? throw new VaultException("INVALID", "Pièce jointe altérée");
        if (!File.Exists(file)) throw new VaultException("MISSING", "Fichier de la pièce jointe introuvable");
        var all = File.ReadAllBytes(file);
        if (all.Length < 28) throw new VaultException("INVALID");
        var pt = new byte[all.Length - 28];
        try
        {
            using var g = new AesGcm(Enc.UnB64(att.Key), 16);
            g.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), pt, Encoding.UTF8.GetBytes(att.Id));
        }
        catch (CryptographicException) { throw new VaultException("INVALID", "Pièce jointe altérée"); }
        Log("attach_open", it, att.Name);
        return pt;
    }

    public void RemoveAttachment(string itemId, string attId) => WithWriteLock(() =>
    {
        var it = Get(itemId) ?? throw new VaultException("NOT_FOUND");
        var att = it.Attachments?.FirstOrDefault(a => a.Id == attId) ?? throw new VaultException("NOT_FOUND");
        it.Attachments!.Remove(att);
        UpsertLocked(it);
        DeleteAttachmentFile(it.VaultId, attId);
    });

    private void DeleteAttachmentFile(string vaultId, string attId)
    {
        if (AttachmentFile(AttachmentDir(vaultId), attId) is { } f) TryDelete(f);
    }

    /* ================= Journal d'audit ================= */
    public void Log(string action, VaultItem? item = null, string? detail = null) => WithWriteLock(() =>
    {
        Data.Audit.Add(new AuditEntry { T = Clock.Now(), A = action, Id = item?.Id, Title = item?.Title, D = detail, Dev = Device });
        if (Data.Audit.Count > 5000) Data.Audit.RemoveRange(0, Data.Audit.Count - 5000);
    });

    /// <summary>Note une consultation ou une copie de secret (sans réécrire le fichier à chaque fois).</summary>
    public void LogAccess(string action, VaultItem item, string? detail = null) => Log(action, item, detail);

    /* ================= Envois sécurisés (0.0.7) ================= */
    /// <summary>Historique des envois : qui a reçu quoi et jusqu'à quand (le contenu envoyé n'est pas conservé).</summary>
    public IReadOnlyList<SendRecord> Sends => Data.Sends ?? [];

    public SendRecord RecordSend(VaultItem item, IReadOnlyList<string> recipients, DateTimeOffset expires, string file) => WithWriteLock(() => RecordSendLocked(item, recipients, expires, file));

    private SendRecord RecordSendLocked(VaultItem item, IReadOnlyList<string> recipients, DateTimeOffset expires, string file)
    {
        var r = new SendRecord
        {
            Id = Enc.Id(), ItemId = item.Id, Title = item.Title, Recipients = recipients.Where(x => x.Length > 0).ToList(),
            Created = Clock.Now(), Expires = expires.ToUnixTimeMilliseconds(), File = Path.GetFileName(file),
        };
        (Data.Sends ??= []).Add(r);
        if (Data.Sends.Count > 500) Data.Sends.RemoveRange(0, Data.Sends.Count - 500);
        Log("send", item, string.Join(", ", r.Recipients.DefaultIfEmpty(r.File)));
        SaveCore();
        return r;
    }

    public void ForgetSends(string? itemId = null) => WithWriteLock(() =>
    {
        if (Data.Sends == null) return;
        if (itemId == null) Data.Sends.Clear(); else Data.Sends.RemoveAll(x => x.ItemId == itemId);
        SaveCore();
    });

    /* ================= Profil ================= */
    public void UpdateProfile(Profile p) => WithWriteLock(() =>
    {
        p.Photo = CleanPhoto(p.Photo);
        p.FirstName = Trim(p.FirstName, 60); p.LastName = Trim(p.LastName, 60); p.Phone = Trim(p.Phone, 40); p.Email = Trim(p.Email, 120);
        p.Created = Data.Profile?.Created ?? Clock.Now(); p.Updated = Clock.Now();
        p.DefaultIdentity ??= Data.Profile?.DefaultIdentity; p.DefaultCard ??= Data.Profile?.DefaultCard;
        Data.Profile = p;
        if (p.FullName.Length > 0 && Data.Identity != null) Data.Identity.Name = Trim(p.FullName, 60);
        SaveCore();
    });

    /// <summary>Ignore (ou réactive) une alerte Watchtower pour un élément (0.1.0).</summary>
    public void SetAlertIgnored(string itemId, string kind, bool ignored) => WithWriteLock(() =>
    {
        // Sans nouvelle version de l'élément : ce n'est pas une modification de son contenu.
        Mutate(itemId, it =>
        {
            it.Ignore ??= [];
            if (ignored && !it.Ignore.Contains(kind)) it.Ignore.Add(kind);
            if (!ignored) it.Ignore.Remove(kind);
            if (it.Ignore.Count == 0) it.Ignore = null;
        }, ignored ? "alert_ignore" : "alert_restore", touch: Get(itemId) is { } x && IsShared(x.VaultId)); // la fusion des coffres partagés se fie à la date
    });

    /// <summary>
    /// Changement de mot de passe commencé (1.0.0) : garde le nouveau à côté de l'ancien, qui continue de servir au
    /// remplissage. Enregistré et synchronisé tout de suite : fermer asukey après avoir changé le mot de passe sur le site
    /// ne fait rien perdre. null abandonne le changement.
    /// </summary>
    public void SetPendingPassword(string itemId, string? password) => WithWriteLock(() =>
    {
        var it = Get(itemId);
        if (it?.Pending?.V == password)
        {
            // Déjà en mémoire après un échec : on réécrit avant de laisser copier ce mot de passe.
            if (Unsaved || _batchDirty) { WriteNow(); Changed?.Invoke(); }
            return;
        }
        Mutate(itemId, x => x.Pending = string.IsNullOrEmpty(password) ? null : new HistoryEntry { V = password, T = Clock.Now() },
            password == null ? "pw_change_cancel" : "pw_change_start");
        if (_batchDirty) { WriteNow(); Changed?.Invoke(); }
    });

    /// <summary>Le mot de passe est changé sur le site : le nouveau remplace l'ancien, qui rejoint l'historique.</summary>
    public void ConfirmPendingPassword(string itemId) => WithWriteLock(() =>
    {
        if (Get(itemId) is not { Pending.V: { Length: > 0 } next } it) return;
        var copy = it.Clone();
        copy.Fields["password"] = next;
        copy.Pending = null;
        UpsertLocked(copy);
    });

    /// <summary>Identité (ou carte) par défaut pour le remplissage ; null pour aucune.</summary>
    public void SetDefaultFill(string category, string? itemId) => WithWriteLock(() =>
    {
        var p = Data.Profile ??= new Profile { Created = Clock.Now() };
        if (itemId != null && Items.FirstOrDefault(i => i.Id == itemId)?.Category != category) throw new VaultException("NOT_FOUND", "Élément introuvable");
        if (category == Categories.Card) p.DefaultCard = itemId; else p.DefaultIdentity = itemId;
        p.Updated = Clock.Now();
        SaveCore();
    });

    /// <summary>Identité ou carte par défaut, si elle existe encore (sinon la favorite, sinon la plus récente).</summary>
    public VaultItem? DefaultFill(string category)
    {
        var id = category == Categories.Card ? Data.Profile?.DefaultCard : Data.Profile?.DefaultIdentity;
        var list = Items.Where(i => i.IsActive && i.Category == category).ToList();
        return list.FirstOrDefault(i => i.Id == id) ?? list.OrderByDescending(i => i.Fav).ThenByDescending(i => i.Updated).FirstOrDefault();
    }

    /* ================= Fuites mémorisées (Sentinelle) ================= */
    /// <summary>Empreinte SHA-256 d'un mot de passe pour mémoriser uniquement ceux apparus dans une fuite.</summary>
    public static string BreachHash(string password) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(password)));

    /// <summary>Enregistre le résultat d'une vérification HIBP (horodatage et empreintes des mots de passe compromis).</summary>
    public void SaveBreaches(IReadOnlyDictionary<string, int> found) => WithWriteLock(() =>
    {
        var hashes = found.Where(kv => kv.Value > 0).Select(kv => BreachHash(kv.Key)).Distinct(StringComparer.Ordinal).ToList();
        Data.Breaches = new BreachCache { CheckedAt = Clock.Now(), Hashes = hashes };
        SaveCore();
    });

    /// <summary>Efface l'historique local des fuites (lorsque l'option est désactivée dans Confidentialité).</summary>
    public void ClearBreaches() => WithWriteLock(() =>
    {
        if (Data.Breaches == null) return;
        Data.Breaches = null;
        SaveCore();
    });
}
