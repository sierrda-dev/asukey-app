using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Vault;

namespace Asukey.Core.Sync;

/// <summary>Code d'association : 16 caractères tirés au hasard (80 bits), valables une fois et quelques minutes.</summary>
public sealed record PairInvite(string Code, int Port, IReadOnlyList<string> Addresses)
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sans I, O, 0 ni 1
    private const string Prefix = "asukey://pair?";

    public static string NewCode() => RandomNumberGenerator.GetString(Alphabet, 16);

    /// <summary>« ABCD-EFGH-JKLM-NPQR », pour l'afficher et le recopier.</summary>
    public string Display => string.Join('-', Code.Chunk(4).Select(c => new string(c)));

    /// <summary>Code tel que tapé (minuscules, espaces, tirets), ou null s'il n'est pas complet.</summary>
    public static string? Normalize(string? typed)
    {
        var c = new string((typed ?? "").ToUpperInvariant().Where(x => x is not ('-' or ' ')).ToArray());
        return c.Length == 16 && c.All(x => Alphabet.Contains(x, StringComparison.Ordinal)) ? c : null;
    }

    /// <summary>Contenu du QR code : le code et où joindre cet appareil.</summary>
    public string ToUri() => string.Create(CultureInfo.InvariantCulture, $"{Prefix}c={Code}&p={Port}&a={string.Join(',', Addresses)}");

    public static PairInvite? Parse(string? text)
    {
        if (text == null || !text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var q = text[Prefix.Length..].Split('&').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);
        if (Normalize(q.GetValueOrDefault("c")) is not { } code || !int.TryParse(q.GetValueOrDefault("p"), NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535) return null;
        return new PairInvite(code, port, [.. (q.GetValueOrDefault("a") ?? "").Split(',').Where(a => IPAddress.TryParse(a, out _)).Take(8)]);
    }
}

/// <summary>Résultat d'une synchronisation directe.</summary>
public sealed record DirectResult(string Device, bool Changed, int Files);

/// <summary>
/// Échange entre deux appareils une fois la liaison ouverte (1.0.2). Synchronisation : chacun envoie son coffre chiffré et
/// fusionne celui de l'autre avec les règles habituelles, puis les pièces jointes qui manquent. Chacun parle à son tour, le
/// client d'abord.
/// </summary>
public static class DirectSync
{
    private const long MaxVault = 256L << 20, MaxFile = 1L << 30;

    public static async Task<DirectResult> SyncAsync(DirectChannel ch, bool client, VaultSession s, string device, CancellationToken ct)
    {
        // Notre état part tel qu'il était au début : chacun fusionne l'autre, et les deux arrivent au même résultat.
        var (mine, digest) = s.DirectSnapshot();
        var state = new JsonObject { ["op"] = "state", ["device"] = device, ["digest"] = digest, ["size"] = mine.Length };
        var other = await TurnAsync(client, () => ch.SendAsync(state, ct), () => ch.ReceiveAsync("state", ct));
        var changed = false;
        if (DirectChannel.Text(other, "digest") != digest)
        {
            var theirs = await TurnAsync(client, () => ch.SendBlobAsync(new MemoryStream(mine), mine.Length, ct), async () =>
            {
                using var m = new MemoryStream();
                await ch.ReceiveBlobAsync(m, DirectChannel.Number(other, "size"), MaxVault, ct);
                return m.ToArray();
            });
            changed = s.MergeFromBytes(theirs);
        }
        var files = await ExchangeFilesAsync(ch, client, s, ct);
        return new DirectResult(Name(other), changed, files);
    }

    private static string Name(JsonObject o) { var n = (DirectChannel.Text(o, "device") ?? "").Trim(); return n.Length > 60 ? n[..60] : n; }

    private static async Task<T> TurnAsync<T>(bool first, Func<Task> send, Func<Task<T>> receive)
    {
        if (first) { await send(); return await receive(); }
        var r = await receive(); await send(); return r;
    }

    private static async Task<int> ExchangeFilesAsync(DirectChannel ch, bool client, VaultSession s, CancellationToken ct)
    {
        var want = new JsonObject { ["op"] = "want", ["files"] = new JsonArray([.. s.MissingAttachments().Select(id => (JsonNode)id)]) };
        var asked = await TurnAsync(client, () => ch.SendAsync(want, ct), () => ch.ReceiveAsync("want", ct));
        var ids = (asked["files"] as JsonArray)?.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var id) ? id : "").Where(VaultSession.IsAttachmentId).Distinct().ToList() ?? [];
        var dir = s.FilePath + ".pj";
        return await TurnAsync(client, () => SendFilesAsync(ch, dir, ids, ct), () => ReceiveFilesAsync(ch, dir, ct));
    }

    private static async Task SendFilesAsync(DirectChannel ch, string dir, IEnumerable<string> ids, CancellationToken ct)
    {
        foreach (var id in ids)
        {
            FileStream f;
            try { f = new FileStream(Path.Combine(dir, id + ".bin"), FileMode.Open, FileAccess.Read, FileShare.Read); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            await using (f)
            {
                var size = f.Length;
                if (size > MaxFile) continue;
                await ch.SendAsync(new JsonObject { ["op"] = "file", ["id"] = id, ["size"] = size }, ct);
                await ch.SendBlobAsync(f, size, ct);
            }
        }
        await ch.SendAsync(new JsonObject { ["op"] = "end" }, ct);
    }

    private static async Task<int> ReceiveFilesAsync(DirectChannel ch, string dir, CancellationToken ct)
    {
        for (var n = 0; ; n++)
        {
            var o = await ch.ReceiveAnyAsync(ct);
            if (DirectChannel.Op(o) == "end") return n;
            var id = DirectChannel.Text(o, "id");
            if (DirectChannel.Op(o) != "file" || !VaultSession.IsAttachmentId(id)) throw new DirectException("PROTOCOL");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, id + ".bin");
            var part = target + "." + Enc.Id() + ".part";
            try
            {
                await using (var f = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    await ch.ReceiveBlobAsync(f, DirectChannel.Number(o, "size"), MaxFile, ct);
                if (!File.Exists(target)) File.Move(part, target); // déjà arrivé autrement : on ne l'écrase pas
            }
            finally { if (File.Exists(part)) VaultSession.TryDelete(part); }
        }
    }

    /// <summary>Donne le coffre chiffré et ses pièces jointes à un nouvel appareil. Le mot de passe maître n'est jamais envoyé.</summary>
    public static async Task<string> GiveVaultAsync(DirectChannel ch, VaultSession s, string device, CancellationToken ct)
    {
        var hello = await ch.ReceiveAsync("join", ct);
        var (mine, _) = s.DirectSnapshot();
        await ch.SendAsync(new JsonObject { ["op"] = "vault", ["device"] = device, ["name"] = Path.GetFileName(s.FilePath), ["size"] = mine.Length }, ct);
        await ch.SendBlobAsync(new MemoryStream(mine), mine.Length, ct);
        await SendFilesAsync(ch, s.FilePath + ".pj", s.PersonalAttachments(), ct);
        await ch.ReceiveAsync("done", ct);
        return Name(hello);
    }

    /// <summary>
    /// Reçoit le coffre d'un autre appareil dans <paramref name="folder"/>, sans remplacer un fichier présent. Renvoie son
    /// chemin ; il s'ouvre avec le mot de passe maître habituel.
    /// </summary>
    public static async Task<(string Path, string Device)> ReceiveVaultAsync(DirectChannel ch, string folder, string device, CancellationToken ct)
    {
        await ch.SendAsync(new JsonObject { ["op"] = "join", ["device"] = device }, ct);
        var o = await ch.ReceiveAsync("vault", ct);
        using var m = new MemoryStream();
        await ch.ReceiveBlobAsync(m, DirectChannel.Number(o, "size"), MaxVault, ct);
        if (VaultFile.Parse(Encoding.UTF8.GetString(m.ToArray())).Version != 3) throw new VaultException("FORMAT");
        Directory.CreateDirectory(folder);
        var path = VaultSession.FreePath(Path.Combine(folder, SafeName(DirectChannel.Text(o, "name"))));
        try
        {
            await ReceiveFilesAsync(ch, path + ".pj", ct);
            await using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { m.Position = 0; await m.CopyToAsync(f, ct); }
        }
        catch
        {
            // Transfert interrompu : ce dossier vient d'être créé ici, rien d'autre ne s'y trouve.
            if (!File.Exists(path) && Directory.Exists(path + ".pj")) Directory.Delete(path + ".pj", recursive: true);
            throw;
        }
        await ch.SendAsync(new JsonObject { ["op"] = "done" }, ct);
        return (path, Name(o));
    }

    private static string SafeName(string? name)
    {
        var stem = new string(Path.GetFileNameWithoutExtension((name ?? "").Replace('\\', '/').Split('/')[^1]).Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').Take(60).ToArray()).Trim();
        return (stem.Length == 0 ? "asukey" : stem) + ".vault";
    }
}
