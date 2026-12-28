using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;

namespace Asukey.Core.Vault;

/// <summary>
/// Mode voyage (0.0.7), adapté à une application sans serveur : les coffres non marqués « sûrs pour le voyage »
/// sont retirés de l'appareil et placés dans une archive chiffrée que tu ranges ailleurs (clé USB restée à la maison,
/// OneDrive…). La clé de l'archive est enveloppée par la clé du coffre : l'archive seule est illisible, et sans
/// l'archive, l'appareil ne contient plus ces données. Au retour, Coffre réintègre l'archive.
/// </summary>
public static class Travel
{
    public const string Extension = ".coffre-voyage";
    private const string Format = "coffre-voyage";

    public sealed record Plan(List<VaultRef> Leaving, int Items, int Attachments, List<string> Keeping);

    public static Plan Preview(VaultSession s)
    {
        var leaving = s.Data.Vaults.Where(v => v.SafeForTravel != true).ToList();
        var ids = leaving.Select(v => v.Id).ToHashSet();
        var items = s.Data.Items.Where(i => ids.Contains(i.VaultId)).ToList();
        var shared = leaving.Where(v => v.Share != null).Sum(v => s.Items.Count(i => i.VaultId == v.Id));
        return new Plan(leaving, items.Count + shared, items.Sum(i => i.Attachments?.Count ?? 0),
            s.Data.Vaults.Where(v => v.SafeForTravel == true).Select(v => v.Name).ToList());
    }

    /// <summary>Crée l'archive, la vérifie, puis retire les coffres non sûrs de l'appareil.</summary>
    public static TravelState Enable(VaultSession s, string archivePath) => s.WithWriteLock(() => EnableLocked(s, archivePath));

    private static TravelState EnableLocked(VaultSession s, string archivePath)
    {
        s.MergeDiskChanges();
        if (s.Data.Travel != null) throw new VaultException("TRAVEL_ON", "Le Mode voyage est déjà activé");
        var plan = Preview(s);
        if (plan.Leaving.Count == 0) throw new VaultException("TRAVEL_NOTHING", "Tous les coffres sont marqués sûrs pour le voyage : rien à retirer");
        if (plan.Keeping.Count == 0) throw new VaultException("TRAVEL_NONE_SAFE", "Marque au moins un coffre « sûr pour le voyage »");
        var ids = plan.Leaving.Select(v => v.Id).ToHashSet();
        var items = s.Data.Items.Where(i => ids.Contains(i.VaultId)).ToList();
        var archiveId = Enc.Id();

        // Contenu : coffres (dont les références des coffres partagés), éléments, brouillons et pièces jointes chiffrées.
        var payload = new JsonObject
        {
            ["vaults"] = JsonSerializer.SerializeToNode(plan.Leaving, Canon.Options),
            ["items"] = JsonSerializer.SerializeToNode(items, Canon.Options),
            ["favs"] = JsonSerializer.SerializeToNode(s.Data.SharedFavs, Canon.Options),
        };
        var key = Enc.Random(32);
        var iv = Enc.Random(12);
        var plain = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var ct = new byte[plain.Length]; var tag = new byte[16];
        using (var g = new AesGcm(key, 16)) g.Encrypt(iv, plain, ct, tag, Encoding.UTF8.GetBytes("coffre-voyage|" + archiveId));
        CryptographicOperations.ZeroMemory(plain);
        var wiv = Enc.Random(12); var wct = new byte[32]; var wtag = new byte[16];
        using (var g = new AesGcm(s.DataKey, 16)) g.Encrypt(wiv, key, wct, wtag, Encoding.UTF8.GetBytes("coffre-voyage-key|" + archiveId));
        CryptographicOperations.ZeroMemory(key);
        var header = new JsonObject
        {
            ["format"] = Format, ["version"] = 1, ["id"] = archiveId, ["created"] = Clock.Now(), ["vaults"] = plan.Leaving.Count, ["items"] = items.Count,
            ["wrap"] = new JsonObject { ["iv"] = Enc.B64(wiv), ["ct"] = Enc.B64([.. wct, .. wtag]) },
            ["iv"] = Enc.B64(iv), ["ct"] = Enc.B64([.. ct, .. tag]),
        };

        var tmp = archivePath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("voyage.json").Open())) w.Write(header.ToJsonString());
            var pj = s.FilePath + ".pj";
            foreach (var a in items.SelectMany(i => i.Attachments ?? []))
            {
                var f = VaultSession.AttachmentFile(pj, a.Id);
                if (f != null && File.Exists(f)) zip.CreateEntryFromFile(f, "pj/" + a.Id + ".bin", CompressionLevel.NoCompression);
            }
        }
        // Vérification avant tout retrait : l'archive doit se relire entièrement.
        var check = Read(tmp, s.DataKey);
        if (check.Items.Count != items.Count) throw new VaultException("TRAVEL_VERIFY", "Vérification de l'archive impossible");
        File.Move(tmp, archivePath, true);

        // Retrait de l'appareil
        var st = new TravelState { ArchiveId = archiveId, Since = Clock.Now(), Items = plan.Items, Vaults = plan.Leaving.Select(v => v.Name).ToList() };
        s.SaveItemsOrRevert(() =>
        {
            s.Data.Items.RemoveAll(i => ids.Contains(i.VaultId));
            s.Data.Drafts?.RemoveAll(d => ids.Contains(d.VaultId));
            s.Data.Vaults.RemoveAll(v => ids.Contains(v.Id));
            s.Data.Travel = st;
            s.Log("travel_on", detail: $"{plan.Leaving.Count} coffres, {plan.Items} éléments");
        });
        foreach (var v in plan.Leaving) if (v.Share != null) s.Shared.Forget(v.Id);
        foreach (var a in items.SelectMany(i => i.Attachments ?? []))
            if (VaultSession.AttachmentFile(s.FilePath + ".pj", a.Id) is { } f) VaultSession.TryDelete(f);
        // La copie de sécurité (.bak) contient encore les données retirées : elle est supprimée.
        VaultSession.TryDelete(s.FilePath + ".bak");
        return st;
    }

    private sealed record Content(List<VaultRef> Vaults, List<VaultItem> Items, List<string> Favs, string Id);

    private static Content Read(string archivePath, byte[] dataKey)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        var entry = zip.GetEntry("voyage.json") ?? throw new VaultException("FORMAT", "Ce fichier n'est pas une archive de voyage asukey");
        JsonObject h;
        using (var r = new StreamReader(entry.Open())) h = JsonNode.Parse(r.ReadToEnd())!.AsObject();
        if (h["format"]?.GetValue<string>() != Format) throw new VaultException("FORMAT", "Ce fichier n'est pas une archive de voyage asukey");
        var id = h["id"]!.GetValue<string>();
        var w = h["wrap"]!.AsObject();
        var wall = Enc.UnB64(w["ct"]!.GetValue<string>());
        var key = new byte[32];
        try
        {
            using (var g = new AesGcm(dataKey, 16)) g.Decrypt(Enc.UnB64(w["iv"]!.GetValue<string>()), wall.AsSpan(0, 32), wall.AsSpan(32), key, Encoding.UTF8.GetBytes("coffre-voyage-key|" + id));
            var all = Enc.UnB64(h["ct"]!.GetValue<string>());
            var plain = new byte[all.Length - 16];
            using (var g = new AesGcm(key, 16)) g.Decrypt(Enc.UnB64(h["iv"]!.GetValue<string>()), all.AsSpan(0, plain.Length), all.AsSpan(plain.Length), plain, Encoding.UTF8.GetBytes("coffre-voyage|" + id));
            var p = JsonNode.Parse(plain)!.AsObject();
            CryptographicOperations.ZeroMemory(plain);
            return new Content(p["vaults"].Deserialize<List<VaultRef>>(Canon.Options) ?? [], p["items"].Deserialize<List<VaultItem>>(Canon.Options) ?? [],
                p["favs"].Deserialize<List<string>>(Canon.Options) ?? [], id);
        }
        catch (CryptographicException) { throw new VaultException("TRAVEL_FOREIGN", "Cette archive appartient à un autre coffre ou a été modifiée"); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    /// <summary>Réintègre l'archive (fin du voyage).</summary>
    public static int Disable(VaultSession s, string archivePath)
    {
        if (s.Data.Travel is not { } t) throw new VaultException("TRAVEL_OFF", "Le Mode voyage n'est pas activé");
        var c = Read(archivePath, s.DataKey);
        if (c.Id != t.ArchiveId) throw new VaultException("TRAVEL_OTHER", "Ce n'est pas l'archive de ce voyage (une archive plus récente existe)");
        var pj = s.FilePath + ".pj";
        Directory.CreateDirectory(pj);
        using (var zip = ZipFile.OpenRead(archivePath))
            foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("pj/", StringComparison.Ordinal) && e.FullName.EndsWith(".bin", StringComparison.Ordinal)))
                if (VaultSession.AttachmentFile(pj, e.FullName[3..^4]) is { } f) e.ExtractToFile(f, true);
        return s.WithWriteLock(() =>
        {
            try
            {
                s.SaveItemsOrRevert(() =>
                {
                    foreach (var v in c.Vaults.Where(v => s.Data.Vaults.All(x => x.Id != v.Id))) s.Data.Vaults.Add(v);
                    var existing = s.Data.Items.Select(i => i.Id).ToHashSet();
                    s.Data.Items.AddRange(c.Items.Where(i => !existing.Contains(i.Id)));
                    s.Data.Travel = null;
                    s.Shared.LoadAll();
                    s.Log("travel_off", detail: $"{c.Items.Count} éléments réintégrés");
                });
            }
            catch { s.Shared.Reload(); throw; }
            return c.Items.Count;
        });
    }
}
