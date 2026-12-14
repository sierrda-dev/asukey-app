using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Asukey.Core.Tools;

public sealed class UpdatePackageException(string message) : Exception(message);

/// <summary>
/// Mise à jour par le kit (0.1.6.1). La version GitHub ne contient plus qu'un fichier, le kit
/// (asukey-&lt;version&gt;-kit.zip). asukey le télécharge, vérifie son empreinte SHA-256 — elle figure dans version.json,
/// signé par la clé de l'éditeur : un zip modifié est refusé — puis en extrait le paquet MSIX de son processeur
/// et les paquets dont il dépend. Windows vérifie ensuite que le paquet est signé par le même certificat.
/// </summary>
public static class UpdatePackage
{
    /// <summary>Taille maximale acceptée pour le kit (protection contre un téléchargement sans fin).</summary>
    public const long MaxKitBytes = 600L * 1024 * 1024;

    public sealed record Extracted(string MainPackage, IReadOnlyList<string> Dependencies);

    /// <summary>Nom du kit tel qu'il est publié (et listé dans les empreintes de version.json).</summary>
    public static string KitName(UpdateInfo info) =>
        info.Kit is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u) ? Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath)) : $"asukey-{info.Version}-kit.zip";

    /// <summary>Vrai si cette annonce permet la mise à jour par le kit (adresse et empreinte signées).</summary>
    public static bool Available(UpdateInfo info) => info.Signed && info.Kit != null && info.Sha256.ContainsKey(KitName(info));

    /// <summary>Processeur de cet ordinateur, tel qu'il apparaît dans le nom des paquets (x64 ou arm64).</summary>
    public static string Architecture => RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";

    /// <summary>Télécharge le kit dans <paramref name="folder"/> et vérifie son empreinte ; renvoie le chemin du zip.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, HttpClient http, string folder, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!Available(info)) throw new UpdatePackageException("Cette annonce de version ne permet pas la mise à jour par le kit.");
        var name = KitName(info);
        var expected = info.Sha256[name];
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "kit.zip");
        using var resp = await http.GetAsync(new Uri(info.Kit!), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength;
        if (total > MaxKitBytes) throw new UpdatePackageException("Le kit annoncé est anormalement gros.");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = File.Create(path))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await input.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                done += n;
                if (done > MaxKitBytes) throw new UpdatePackageException("Le kit téléchargé est anormalement gros.");
                sha.AppendData(buf, 0, n);
                await output.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                if (total is > 0) progress?.Report(Math.Min(1.0, (double)done / total.Value));
            }
        }
        var actual = Convert.ToHexStringLower(sha.GetHashAndReset());
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(actual), System.Text.Encoding.ASCII.GetBytes(expected)))
        {
            File.Delete(path);
            throw new UpdatePackageException("Le kit téléchargé ne correspond pas à l'empreinte signée par l'éditeur : il a été supprimé, rien n'est installé.");
        }
        return path;
    }

    /// <summary>
    /// Extrait du kit le paquet de ce processeur (fichiers/Coffre_&lt;version&gt;_&lt;arch&gt;.msix) et ses dépendances
    /// (fichiers/dependances/&lt;arch&gt;/). Seuls ces fichiers sont extraits, sous un nom sûr.
    /// </summary>
    public static Extracted Extract(string kitZip, string version, string architecture, string folder)
    {
        Directory.CreateDirectory(folder);
        using var zip = ZipFile.OpenRead(kitZip);
        // Compress-Archive de Windows PowerShell écrit des « \ » dans les noms : les deux séparateurs sont acceptés.
        static string Norm(ZipArchiveEntry e) => e.FullName.Replace('\\', '/').TrimStart('/');
        // « asukey_… » à partir des kits qui le portent ; « Coffre_… » pour les kits publiés jusqu'ici.
        ZipArchiveEntry? Find(string arch) => zip.Entries.FirstOrDefault(e =>
            string.Equals(Norm(e), $"fichiers/asukey_{version}_{arch}.msix", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Norm(e), $"fichiers/Coffre_{version}_{arch}.msix", StringComparison.OrdinalIgnoreCase));
        var main = Find(architecture) ?? Find("x64") ?? throw new UpdatePackageException($"Le kit ne contient pas le paquet de la version {version}.");
        var mainPath = Path.Combine(folder, $"asukey_{version}.msix");
        Copy(main, mainPath);
        var arch = Norm(main).EndsWith("_arm64.msix", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
        var deps = new List<string>();
        foreach (var e in zip.Entries)
        {
            var n = Norm(e);
            if (!n.StartsWith($"fichiers/dependances/{arch}/", StringComparison.OrdinalIgnoreCase) || n.Split('/').Any(s => s is ".." or ".")) continue;
            var file = Path.GetFileName(n);
            if (file.Length == 0 || !(file.EndsWith(".appx", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".msix", StringComparison.OrdinalIgnoreCase))) continue;
            if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file.Contains("..", StringComparison.Ordinal)) continue;
            var dest = Path.Combine(folder, "dependances", file);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Copy(e, dest);
            deps.Add(dest);
        }
        return new Extracted(mainPath, deps);
    }

    private static void Copy(ZipArchiveEntry e, string dest)
    {
        if (e.Length > MaxKitBytes) throw new UpdatePackageException("Paquet anormalement gros dans le kit.");
        using var input = e.Open();
        using var output = File.Create(dest);
        input.CopyTo(output);
    }
}
