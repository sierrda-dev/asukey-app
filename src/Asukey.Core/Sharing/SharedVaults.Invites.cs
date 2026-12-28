using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Vault;

namespace Asukey.Core.Sharing;

/// <summary>Invitation reçue, lue avant la saisie du code (page Partage › « J'ai une invitation »).</summary>
public sealed record InvitationFound(string File, Invitation Invitation);

/// <summary>Une modification récente dans un coffre partagé (fil d'activité de la page Partage).</summary>
public sealed record ShareActivity(string VaultId, string VaultName, string ItemTitle, string By, long When, bool Deleted);

/// <summary>Membre d'un coffre partagé, avec ses deux empreintes (emojis à comparer de vive voix, hexadécimale).</summary>
public sealed record ShareMember(string Id, string Name, string Role, string Fingerprint, string Emojis, bool IsMe);

/// <summary>
/// Partage plus simple (0.1.5.2) : emplacement relatif aux dossiers synchronisés (le fichier se retrouve sur chaque
/// appareil), invitations en une étape avec un code de six mots, adhésion confirmée automatiquement par le
/// propriétaire, fil d'activité.
/// </summary>
public sealed partial class SharedVaults
{
    /// <summary>
    /// Dossiers synchronisés de cet appareil (service, racine), fournis par l'application : OneDrive, Dropbox,
    /// Google Drive, iCloud, pCloud. Sert à enregistrer et retrouver l'emplacement relatif des fichiers partagés.
    /// </summary>
    public static Func<IReadOnlyList<(string Provider, string Root)>>? Roots { get; set; }

    /// <summary>Sous-dossier proposé pour les coffres partagés, dans chaque service.</summary>
    public static readonly string SharedFolder = Path.Combine("asukey", "Partagés");

    private static IReadOnlyList<(string Provider, string Root)> RootList()
    {
        try { return Roots?.Invoke() ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>« OneDrive|asukey/Partagés/Famille.coffre-partage », ou null hors d'un dossier synchronisé.</summary>
    public static string? HintFor(string file)
    {
        var full = Path.GetFullPath(file);
        foreach (var (provider, root) in RootList().OrderByDescending(r => r.Root.Length))
        {
            var rel = Path.GetRelativePath(root, full);
            if (rel == full || rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) continue;
            return provider + "|" + rel.Replace('\\', '/');
        }
        return null;
    }

    /// <summary>Chemin sur cet appareil d'un emplacement relatif (le fichier doit exister).</summary>
    public static string? ResolveHint(string? hint)
    {
        if (hint == null) return null;
        var bar = hint.IndexOf('|');
        if (bar <= 0) return null;
        var provider = hint[..bar]; var rel = hint[(bar + 1)..].Replace('/', Path.DirectorySeparatorChar);
        if (rel.Contains("..", StringComparison.Ordinal) || Path.IsPathRooted(rel)) return null;
        foreach (var (p, root) in RootList())
        {
            if (!string.Equals(p, provider, StringComparison.OrdinalIgnoreCase)) continue;
            var f = Path.Combine(root, rel);
            if (File.Exists(f)) return f;
        }
        return null;
    }

    private static IEnumerable<string> SearchFolders()
    {
        foreach (var (_, root) in RootList())
        {
            yield return Path.Combine(root, SharedFolder);
            yield return Path.Combine(root, "asukey");
            yield return root;
        }
    }

    /// <summary>Fichiers d'une extension dans les dossiers synchronisés (trois niveaux au plus, 300 fichiers au plus).</summary>
    private static List<string> FindFiles(string extension, IEnumerable<string>? extraFolders = null)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        foreach (var dir in (extraFolders ?? []).Concat(SearchFolders()))
        {
            if (found.Count > 300 || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*" + extension, opts))
                    if (seen.Add(Path.GetFullPath(f))) { found.Add(Path.GetFullPath(f)); if (found.Count > 300) break; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    /// <summary>
    /// Retrouve le fichier d'un coffre partagé introuvable à son chemin enregistré : emplacement relatif dans le même
    /// service, puis même nom de fichier ou même coffre dans les dossiers synchronisés.
    /// </summary>
    private static string? Locate(VaultRef r)
    {
        if (ResolveHint(r.Share!.Hint) is { } byHint) return byHint;
        var name = Path.GetFileName(r.Share.Path.Replace('/', '\\'));
        var candidates = FindFiles(Extension, [Path.GetDirectoryName(r.Share.Path) ?? ""]);
        foreach (var f in candidates.OrderByDescending(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase)))
        {
            try { if (ShareCrypto.PeekHeader(File.ReadAllText(f))["vaultId"]!.GetValue<string>() == r.Id) return f; }
            catch (Exception e) when (e is ShareException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>Emplacement proposé pour un nouveau coffre partagé dans un service : « …\asukey\Partagés\Famille.coffre-partage ».</summary>
    private static string SafeName(string s) => new(s.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray());

    public static string SuggestedFile(string root, string vaultName) =>
        FreeFile(Path.Combine(root, SharedFolder), vaultName);

    /// <summary>Nom de fichier partagé libre dans <paramref name="dir"/>.</summary>
    public static string FreeFile(string dir, string vaultName)
    {
        var safe = SafeName(vaultName).Trim('.', ' ');
        if (safe.Length == 0) safe = "Coffre partagé";
        var file = Path.Combine(dir, safe + Extension);
        for (var i = 2; File.Exists(file) || Directory.Exists(file); i++) file = Path.Combine(dir, $"{safe} ({i}){Extension}");
        return file;
    }

    /* ---------- Invitations (propriétaire) ---------- */

    public IReadOnlyList<PendingInvite> Invitations(string vaultId)
        => (session.Data.Invites ?? []).Where(i => i.VaultId == vaultId && i.Cancelled != true).OrderByDescending(i => i.Created).ToList();

    /// <summary>
    /// Invite une personne : le fichier d'invitation est écrit à côté du coffre partagé (le dossier partagé avec elle)
    /// et le code de six mots est renvoyé, à lui transmettre (message, téléphone). Valable <paramref name="days"/> jours.
    /// </summary>
    public (string Code, string File, PendingInvite Invite) CreateInvitation(string vaultId, string forName, string role, int days = 7)
        => session.WithWriteLock(() => CreateInvitationLocked(vaultId, forName, role, days));

    private (string Code, string File, PendingInvite Invite) CreateInvitationLocked(string vaultId, string forName, string role, int days)
    {
        if (string.IsNullOrWhiteSpace(forName)) throw new ShareException("NAME");
        SharedVault sv;
        lock (_gate) { sv = OwnerVault(vaultId); LoadOne(sv.Ref); }
        var code = ShareInvitation.NewCode();
        var (text, pending) = ShareInvitation.Create(sv.State!, Me, sv.Ref.Name, sv.Ref.Color, forName.Trim()[..Math.Min(forName.Trim().Length, 60)], role, code, sv.Ref.Share!.Hint, days);
        var dir = Path.GetDirectoryName(sv.Ref.Share.Path)!;
        var stem = SafeName($"Invitation {sv.Ref.Name} pour {pending.For}");
        var file = Path.Combine(dir, stem + ShareInvitation.Extension);
        for (var i = 2; File.Exists(file); i++) file = Path.Combine(dir, $"{stem} ({i}){ShareInvitation.Extension}");
        VaultFile.WriteAtomic(file, text, backup: false);
        pending.File = file;
        (session.Data.Invites ??= []).Add(pending);
        session.Log("share_invite", detail: $"{pending.For} ({role}, invitation)");
        session.Save();
        return (code, file, pending);
    }

    /// <summary>Annule une invitation : son fichier est supprimé et la clé du coffre change (celle qu'elle contenait ne sert plus).</summary>
    public void CancelInvitation(string inviteId) => session.WithWriteLock(() =>
    {
        var inv = (session.Data.Invites ?? []).FirstOrDefault(i => i.Id == inviteId) ?? throw new VaultException("NOT_FOUND");
        if (inv.AcceptedAt != null) throw new ShareException("ACCEPTED");
        inv.Cancelled = true;
        DeleteQuietly(inv.File);
        try { EditMembers(inv.VaultId, m => m, "share_invite_cancel", inv.For, rekey: true); }
        catch (ShareException e) when (e.Code == "NOT_OWNER") { session.Save(); }
    });

    private static void DeleteQuietly(string? file)
    {
        if (file == null) return;
        try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Demandes d'adhésion déposées à côté du coffre (« Famille.coffre-partage.demandes\*.json ») : chaque demande
    /// valable (invitation ouverte, code prouvé) ajoute la personne comme membre avec ses propres clés. Renvoie les prénoms.
    /// </summary>
    private List<string> ProcessRequests(SharedVault sv)
    {
        var joined = new List<string>();
        var dir = sv.Ref.Share!.Path + ShareInvitation.RequestsSuffix;
        if (!Directory.Exists(dir)) return joined;
        List<string> files;
        try { files = Directory.EnumerateFiles(dir, "*.json").ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return joined; }
        foreach (var f in files)
        {
            string text;
            try { text = File.ReadAllText(f); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            JsonObject? o = null;
            try { o = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
            var inviteId = o?["inviteId"]?.GetValue<string>();
            var inv = (session.Data.Invites ?? []).FirstOrDefault(i => i.Id == inviteId && i.VaultId == sv.Ref.Id);
            if (inv == null || inv.Cancelled == true) { DeleteQuietly(f); continue; }
            if (inv.AcceptedAt != null) { DeleteQuietly(f); continue; }
            if (inv.Expires < Clock.Now()) { DeleteQuietly(f); DeleteQuietly(inv.File); continue; }
            var person = ShareInvitation.Verify(text, inv);
            if (person == null) { DeleteQuietly(f); continue; }
            try
            {
                Edit(sv, st => ShareCrypto.ChangeMembers(st, Me, m =>
                {
                    m.RemoveAll(x => x["id"]!.GetValue<string>() == person.Id && x["role"]!.GetValue<string>() != "owner");
                    m.Add(new JsonObject { ["id"] = person.Id, ["name"] = person.Name, ["xpub"] = person.Xpub, ["spub"] = person.Spub, ["role"] = inv.Role });
                    return m;
                }));
            }
            catch (Exception e) when (SaveErrors.IsFileProblem(e) || e is VaultException) { break; }
            inv.AcceptedAt = Clock.Now(); inv.AcceptedBy = person.Name;
            DeleteQuietly(f); DeleteQuietly(inv.File);
            session.Log("share_join_accepted", detail: $"{person.Name} ({inv.Role})");
            joined.Add(person.Name);
        }
        return joined;
    }

    /* ---------- Invitations (personne invitée) ---------- */

    /// <summary>Invitations présentes dans les dossiers synchronisés de cet appareil, pas encore utilisées.</summary>
    public IReadOnlyList<InvitationFound> FindInvitations()
    {
        var mine = session.Data.Vaults.Select(v => v.Id).ToHashSet();
        var list = new List<InvitationFound>();
        foreach (var f in FindFiles(ShareInvitation.Extension))
        {
            try
            {
                var inv = ShareInvitation.Read(File.ReadAllText(f));
                if (mine.Contains(inv.VaultId) || inv.OwnerId == Me.Id || inv.Expired) continue;
                list.Add(new InvitationFound(f, inv));
            }
            catch (Exception e) when (e is ShareException or IOException or UnauthorizedAccessException) { }
        }
        return list.OrderByDescending(x => x.Invitation.Created).ToList();
    }

    public static Invitation ReadInvitation(string file) => ShareInvitation.Read(File.ReadAllText(file));

    /// <summary>
    /// Rejoint un coffre avec une invitation et son code. Le fichier partagé est cherché à côté de l'invitation puis
    /// dans les dossiers synchronisés ; s'il reste introuvable, lève LOCATE : redemander avec <paramref name="sharedFile"/>.
    /// Le coffre est lisible tout de suite ; il devient modifiable (selon le rôle) quand le propriétaire a confirmé.
    /// </summary>
    public string AcceptInvitation(string invitationFile, string code, string? sharedFile = null)
    {
        var inv = ReadInvitation(invitationFile);
        if (session.Data.Vaults.Any(v => v.Id == inv.VaultId)) throw new ShareException("ALREADY");
        if (inv.OwnerId == Me.Id) throw new ShareException("SELF");
        var (key, mac) = ShareInvitation.Open(inv, code);
        try
        {
            var path = sharedFile ?? FindSharedFile(inv, invitationFile) ?? throw new ShareException("LOCATE");
            var text = File.ReadAllText(path);
            if (ShareCrypto.PeekHeader(text)["vaultId"]!.GetValue<string>() != inv.VaultId) throw new ShareException("OTHER_VAULT");
            var pin = new ShareCrypto.Pin(inv.OwnerSpub, 0, Enc.B64(key), inv.KeyId);
            SharedState st;
            var pending = true;
            try { st = ShareCrypto.Decode(text, Me, pin); pending = false; }
            catch (ShareException e) when (e.Code == "REVOKED")
            {
                // La clé du coffre a changé depuis l'invitation (membre retiré, invitation annulée) : elle ne sert plus.
                try { st = ShareCrypto.Decode(text, Me, pin, guest: true); }
                catch (ShareException g) when (g.Code == "REVOKED") { throw new ShareException("STALE"); }
            }
            var meta = st.Payload["meta"]!;
            var r = new VaultRef
            {
                Id = inv.VaultId, Name = meta["name"]?.GetValue<string>() ?? inv.VaultName, Color = VaultSession.ValidColor(meta["color"]?.GetValue<string>() ?? inv.Color),
                Share = new ShareRef
                {
                    Path = Path.GetFullPath(path), OwnerId = inv.OwnerId, OwnerSpub = inv.OwnerSpub, Rev = st.Rev, KeyId = st.KeyId, Key = Enc.B64(st.Key),
                    Role = pending ? inv.Role : st.Role, Hint = HintFor(path) ?? inv.Hint, Pending = pending ? true : null, InviteId = pending ? inv.Id : null,
                },
            };
            if (pending)
            {
                var dir = path + ShareInvitation.RequestsSuffix;
                Directory.CreateDirectory(dir);
                VaultFile.WriteAtomic(Path.Combine(dir, Me.Id + ".json"), ShareInvitation.Request(inv.Id, Me, mac), backup: false);
            }
            session.WithWriteLock(() =>
            {
                session.Data.Vaults.Add(r);
                lock (_gate) LoadOne(r);
                session.Log("share_join", detail: r.Name);
                session.Save();
            });
            return r.Id;
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(key); System.Security.Cryptography.CryptographicOperations.ZeroMemory(mac); }
    }

    private static string? FindSharedFile(Invitation inv, string invitationFile)
    {
        if (ResolveHint(inv.Hint) is { } byHint) return byHint;
        var near = Path.GetDirectoryName(Path.GetFullPath(invitationFile));
        foreach (var f in FindFiles(Extension, near == null ? null : [near]))
        {
            try { if (ShareCrypto.PeekHeader(File.ReadAllText(f))["vaultId"]!.GetValue<string>() == inv.VaultId) return f; }
            catch (Exception e) when (e is ShareException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /* ---------- Membres, activité ---------- */

    public IReadOnlyList<ShareMember> MemberList(string vaultId)
    {
        var sv = Get(vaultId);
        if (sv?.State == null) return [];
        return sv.State.Members.Select(m =>
        {
            var spub = m!["spub"]!.GetValue<string>(); var xpub = m["xpub"]!.GetValue<string>(); var id = m["id"]!.GetValue<string>();
            return new ShareMember(id, m["name"]!.GetValue<string>(), m["role"]!.GetValue<string>(), ShareCrypto.FingerprintDisplay(spub, xpub),
                ShareCrypto.EmojiFingerprint(spub, xpub), id == Me.Id);
        }).ToList();
    }

    /// <summary>Dernières modifications dans les coffres partagés (élément, auteur, date), les plus récentes d'abord.</summary>
    public IReadOnlyList<ShareActivity> Activity(string? vaultId = null, int max = 12)
    {
        var list = new List<ShareActivity>();
        lock (_gate)
            foreach (var sv in _map.Values.Where(v => v.State != null && (vaultId == null || v.Ref.Id == vaultId)))
            {
                var name = sv.State!.Payload["meta"]?["name"]?.GetValue<string>() ?? sv.Ref.Name;
                foreach (var n in (JsonArray)sv.State.Payload["items"]!)
                {
                    var o = n as JsonObject;
                    var updated = o?["updated"]?.GetValue<long>() ?? 0;
                    if (o == null || updated <= 0) continue;
                    var deleted = o["deletedAt"] is JsonValue;
                    list.Add(new ShareActivity(sv.Ref.Id, name, o["title"]?.GetValue<string>() ?? "", o["by"]?.GetValue<string>() ?? "", updated, deleted));
                }
            }
        return list.OrderByDescending(a => a.When).Take(max).ToList();
    }

    /// <summary>Dernier signe de vie d'un coffre partagé : date du fichier, ou null s'il est introuvable.</summary>
    public DateTime? LastWrite(string vaultId) => Get(vaultId) is { Status: "ok" } sv ? sv.Mtime : null;
}
