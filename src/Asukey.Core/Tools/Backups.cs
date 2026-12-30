using System.Globalization;
using System.IO.Compression;
using Asukey.Core.Vault;

namespace Asukey.Core.Tools;

public sealed record BackupInfo(string Path, DateTime Created, long Size);

/// <summary>
/// Sauvegardes automatiques : une archive .zip par sauvegarde (fichier du coffre chiffré + pièces jointes chiffrées),
/// vérifiée après écriture, avec rotation des plus anciennes. Rien n'y est en clair.
/// </summary>
public static class Backups
{
    private const string Prefix = "asukey-sauvegarde-";
    private const string LegacyPrefix = "Coffre-sauvegarde-";   // sauvegardes faites avant le renommage : toujours listées

    public static BackupInfo Run(string vaultPath, string targetDir, int keep = 30)
    {
        if (!File.Exists(vaultPath)) throw new VaultException("MISSING");
        Directory.CreateDirectory(targetDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var zip = Path.Combine(targetDir, Prefix + stamp + ".zip");
        var tmp = zip + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(vaultPath, "Coffre.vault", CompressionLevel.Optimal);
            var pj = vaultPath + ".pj";
            if (Directory.Exists(pj))
                foreach (var f in Directory.EnumerateFiles(pj, "*.bin")) archive.CreateEntryFromFile(f, "asukey.vault.pj/" + Path.GetFileName(f), CompressionLevel.NoCompression);
        }
        Verify(tmp);
        File.Move(tmp, zip, true);
        foreach (var old in List(targetDir).Skip(Math.Max(1, keep))) { try { File.Delete(old.Path); } catch (IOException) { } }
        return new BackupInfo(zip, DateTime.Now, new FileInfo(zip).Length);
    }

    /// <summary>Contrôle qu'une archive contient un coffre lisible (en-tête valide).</summary>
    public static void Verify(string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var e = archive.GetEntry("Coffre.vault") ?? throw new VaultException("FORMAT", "Sauvegarde sans fichier de coffre");
        using var r = new StreamReader(e.Open());
        VaultFile.Parse(r.ReadToEnd());
    }

    public static List<BackupInfo> List(string targetDir)
    {
        if (!Directory.Exists(targetDir)) return [];
        return Directory.EnumerateFiles(targetDir, Prefix + "*.zip").Concat(Directory.EnumerateFiles(targetDir, LegacyPrefix + "*.zip"))
            .Select(p => new FileInfo(p)).OrderByDescending(Stamp, StringComparer.Ordinal)
            .Select(f => new BackupInfo(f.FullName, f.LastWriteTime, f.Length)).ToList();
    }

    private static string Stamp(FileInfo f) => f.Name.StartsWith(LegacyPrefix, StringComparison.Ordinal) ? f.Name[LegacyPrefix.Length..] : f.Name[Prefix.Length..];

    /// <summary>
    /// Où garder le coffre actuel avant une restauration (1.0.1) : jamais à la place d'une copie plus ancienne. Après deux
    /// restaurations de suite, la première copie est la seule à contenir le coffre d'origine.
    /// </summary>
    private static string SafetyCopy(string vaultPath)
    {
        var first = vaultPath + ".avant-restauration";
        if (!File.Exists(first)) return first;
        var dated = first + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = dated;
        for (var n = 2; File.Exists(path); n++) path = dated + "-" + n.ToString(CultureInfo.InvariantCulture);
        return path;
    }

    /// <summary>Restaure une sauvegarde ; le coffre actuel est conservé à côté (.avant-restauration), sans écraser une copie d'avant.</summary>
    public static void Restore(string zipPath, string vaultPath)
    {
        Verify(zipPath);
        if (File.Exists(vaultPath)) File.Copy(vaultPath, SafetyCopy(vaultPath), overwrite: false);
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var e in archive.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            string dest;
            if (name == "Coffre.vault") dest = vaultPath;
            else if ((name.StartsWith("asukey.vault.pj/", StringComparison.Ordinal) || name.StartsWith("Coffre.vault.pj/", StringComparison.Ordinal))
                && !name.Contains("..", StringComparison.Ordinal) && Path.GetFileName(name).EndsWith(".bin", StringComparison.Ordinal))
            { Directory.CreateDirectory(vaultPath + ".pj"); dest = Path.Combine(vaultPath + ".pj", Path.GetFileName(name)); }
            else continue; // jamais de chemin arbitraire (zip slip)
            e.ExtractToFile(dest, true);
        }
    }

    public static bool IsDue(DateTime? last, string frequency) => frequency != "off" && (last == null || frequency switch
    {
        "hourly" => DateTime.Now - last > TimeSpan.FromHours(1),
        "weekly" => DateTime.Now - last > TimeSpan.FromDays(7),
        _ => DateTime.Now - last > TimeSpan.FromDays(1),
    });
}
