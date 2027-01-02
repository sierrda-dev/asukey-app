using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Asukey.Core.Tools;

public sealed class UpdatePackageException(string message) : Exception(message);

/// <summary>
/// Mise à jour par l'installateur EXE. asukey télécharge le fichier annoncé, vérifie son empreinte SHA-256
/// — elle figure dans version.json, signé par la clé de l'éditeur — puis en tire le paquet MSIX de son
/// processeur. L'EXE n'est pas lancé : les fichiers d'installation sont lus à la fin du fichier (marque ASUKEYPL).
/// L'archive interne n'est pas un téléchargement : elle reste seulement à l'intérieur de l'EXE.
/// Windows vérifie ensuite que le paquet est signé par le même certificat.
/// </summary>
public static class UpdatePackage
{
    /// <summary>Taille maximale acceptée pour l'installateur (protection contre un téléchargement sans fin).</summary>
    public const long MaxSetupBytes = 600L * 1024 * 1024;

    private static readonly byte[] SetupMagic = "ASUKEYPL"u8.ToArray();

    public sealed record Extracted(string MainPackage, IReadOnlyList<string> Dependencies);

    /// <summary>Nom de l'installateur EXE tel qu'il est publié.</summary>
    public static string SetupName(UpdateInfo info) =>
        info.Setup is { } url && Uri.TryCreate(url, UriKind.Absolute, out var u) ? Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath)) : $"asukey-{info.Version}-setup.exe";

    /// <summary>Vrai si cette annonce permet la mise à jour par l'installateur EXE.</summary>
    public static bool SetupAvailable(UpdateInfo info) => info.Signed && info.Setup != null && info.Sha256.ContainsKey(SetupName(info));

    /// <summary>Vrai si l'installateur EXE peut être téléchargé. Une annonce qui n'a que le zip est refusée.</summary>
    public static bool PackageAvailable(UpdateInfo info) => SetupAvailable(info);

    /// <summary>Processeur de cet ordinateur, tel qu'il apparaît dans le nom des paquets (x64 ou arm64).</summary>
    public static string Architecture => RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";

    /// <summary>
    /// Télécharge l'installateur EXE, vérifie son empreinte, puis en extrait l'archive interne sans lancer l'EXE.
    /// Renvoie le chemin de cette archive, prêt pour <see cref="Extract"/>.
    /// </summary>
    public static async Task<string> DownloadSetupAsync(UpdateInfo info, HttpClient http, string folder, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!SetupAvailable(info)) throw new UpdatePackageException("Cette annonce de version ne permet pas la mise à jour par l'installateur.");
        var name = SetupName(info);
        var expected = info.Sha256[name];
        Directory.CreateDirectory(folder);
        var setupPath = Path.Combine(folder, "setup.exe");
        using var resp = await http.GetAsync(new Uri(info.Setup!), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength;
        if (total > MaxSetupBytes) throw new UpdatePackageException("L'installateur annoncé est anormalement gros.");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = File.Create(setupPath))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await input.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                done += n;
                if (done > MaxSetupBytes) throw new UpdatePackageException("L'installateur téléchargé est anormalement gros.");
                sha.AppendData(buf, 0, n);
                await output.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                if (total is > 0) progress?.Report(Math.Min(1.0, (double)done / total.Value));
            }
        }
        var actual = Convert.ToHexStringLower(sha.GetHashAndReset());
        if (!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(actual), System.Text.Encoding.ASCII.GetBytes(expected)))
        {
            File.Delete(setupPath);
            throw new UpdatePackageException("L'installateur téléchargé ne correspond pas à l'empreinte signée par l'éditeur : il a été supprimé, rien n'est installé.");
        }
        var archivePath = Path.Combine(folder, "payload.zip");
        try { ExtractPayloadFromSetup(setupPath, archivePath); }
        finally { try { if (File.Exists(setupPath)) File.Delete(setupPath); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        return archivePath;
    }

    /// <summary>Lit l'archive collée à la fin de l'installateur (marque ASUKEYPL). La signature Windows peut suivre la marque.</summary>
    public static void ExtractPayloadFromSetup(string setupExe, string archivePath)
    {
        using var file = File.OpenRead(setupExe);
        long length = file.Length;
        if (length < 16) throw new UpdatePackageException("L'installateur est trop petit.");
        int window = (int)Math.Min(length, 512 * 1024);
        var tail = new byte[window];
        file.Seek(length - window, SeekOrigin.Begin);
        int read = 0;
        while (read < window)
        {
            int n = file.Read(tail, read, window - read);
            if (n <= 0) break;
            read += n;
        }
        for (int i = read - 16; i >= 0; i--)
        {
            if (!tail.AsSpan(i, 8).SequenceEqual(SetupMagic)) continue;
            long zipLength = BitConverter.ToInt64(tail, i + 8);
            long markerAt = length - window + i;
            long zipAt = markerAt - zipLength;
            if (zipLength < 4 || zipLength > MaxSetupBytes || zipAt < 0) continue;
            file.Seek(zipAt, SeekOrigin.Begin);
            if (file.ReadByte() != 'P' || file.ReadByte() != 'K') continue;
            file.Seek(zipAt, SeekOrigin.Begin);
            using var output = File.Create(archivePath);
            var buf = new byte[81920];
            long left = zipLength;
            while (left > 0)
            {
                int n = file.Read(buf, 0, (int)Math.Min(buf.Length, left));
                if (n <= 0) throw new UpdatePackageException("Les fichiers dans l'installateur sont incomplets.");
                output.Write(buf, 0, n);
                left -= n;
            }
            return;
        }
        throw new UpdatePackageException("L'installateur ne contient pas les fichiers d'asukey.");
    }

    /// <summary>
    /// Extrait de l'archive interne le paquet de ce processeur (fichiers/Coffre_&lt;version&gt;_&lt;arch&gt;.msix) et ses dépendances
    /// (fichiers/dependances/&lt;arch&gt;/). Seuls ces fichiers sont extraits, sous un nom sûr.
    /// </summary>
    public static Extracted Extract(string archivePath, string version, string architecture, string folder)
    {
        Directory.CreateDirectory(folder);
        using var zip = ZipFile.OpenRead(archivePath);
        // Compress-Archive de Windows PowerShell écrit des « \ » dans les noms : les deux séparateurs sont acceptés.
        static string Norm(ZipArchiveEntry e) => e.FullName.Replace('\\', '/').TrimStart('/');
        // « asukey_… » à partir des paquets qui le portent ; « Coffre_… » pour les paquets publiés jusqu'ici.
        ZipArchiveEntry? Find(string arch) => zip.Entries.FirstOrDefault(e =>
            string.Equals(Norm(e), $"fichiers/asukey_{version}_{arch}.msix", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Norm(e), $"fichiers/Coffre_{version}_{arch}.msix", StringComparison.OrdinalIgnoreCase));
        var main = Find(architecture) ?? Find("x64") ?? throw new UpdatePackageException($"L'installateur ne contient pas le paquet de la version {version}.");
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
        if (e.Length > MaxSetupBytes) throw new UpdatePackageException("Paquet anormalement gros dans l'installateur.");
        using var input = e.Open();
        using var output = File.Create(dest);
        input.CopyTo(output);
    }
}
