using System.Text.Json;
using System.Text.Json.Nodes;

namespace Asukey.Core.Settings;

/// <summary>
/// Reprise des réglages d'une autre installation d'asukey (0.1.6.1).
/// <para>
/// Windows range les réglages d'une application installée par paquet (MSIX) dans un dossier propre à ce paquet :
/// <c>%LOCALAPPDATA%\Packages\&lt;paquet&gt;\LocalCache\Local\Coffre</c>. Quand l'identité du paquet change
/// (éditeur « Erc » → « sierrda-dev » en 0.1.6.1, puis identité du Microsoft Store), la nouvelle installation ne voit
/// plus ce dossier. Au premier lancement, asukey y reprend donc les réglages, la clé secrète mémorisée (DPAPI,
/// liée au compte Windows : elle reste lisible), les sauvegardes, les logos et le journal.
/// </para>
/// <para>
/// Windows Hello n'est pas repris : sa clé appartient à l'ancien paquet. Il est désactivé dans les réglages repris et
/// l'utilisateur est invité à le réactiver après avoir saisi son mot de passe maître.
/// </para>
/// </summary>
public static class PackageMigration
{
    /// <summary>Fichier témoin : la reprise n'a lieu qu'une fois.</summary>
    public const string MarkerName = "reprise-installation.json";

    /// <summary>Paquets connus d'asukey, du plus ancien au plus récent.</summary>
    public static readonly string[] KnownPackageNames = ["Erc.Coffre", "sierrda-dev.asukey"];

    public sealed record Result(string SourceFolder, string SourcePackage, int Files, bool HelloWasEnabled);

    /// <summary>
    /// Cherche l'ancienne installation la plus récente et copie ses fichiers dans <paramref name="targetFolder"/>.
    /// </summary>
    /// <param name="localAppData">Dossier %LOCALAPPDATA% réel (contient « Packages »).</param>
    /// <param name="targetFolder">Dossier des réglages de cette installation (<see cref="AppSettings.Folder"/>).</param>
    /// <param name="currentFamilyName">Nom de famille du paquet en cours (exclu de la recherche).</param>
    /// <returns><c>null</c> si rien n'a été repris.</returns>
    public static Result? Run(string localAppData, string targetFolder, string? currentFamilyName)
    {
        if (File.Exists(Path.Combine(targetFolder, MarkerName))) return null;
        // Une installation qui a déjà ses propres réglages ne les remplace pas : seul le témoin est posé. Pour un paquet,
        // on regarde son dossier privé : un %LOCALAPPDATA%\Coffre « réel » (ligne de commande, version portable) est
        // visible à travers la virtualisation de Windows mais ne contient pas les réglages de l'application.
        var own = currentFamilyName is { Length: > 0 }
            ? new[] { "asukey", AppSettings.LegacyFolderName }.Select(n => Path.Combine(localAppData, "Packages", currentFamilyName, "LocalCache", "Local", n, "settings.json"))
            : [Path.Combine(targetFolder, "settings.json")];
        if (own.Any(File.Exists)) { WriteMarker(targetFolder, null); return null; }

        var source = FindSource(localAppData, currentFamilyName);
        if (source is null) return null;

        Directory.CreateDirectory(targetFolder);
        var files = 0;
        foreach (var file in Directory.EnumerateFiles(source.Value.Folder, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source.Value.Folder, file);
            if (rel.StartsWith("..", StringComparison.Ordinal) || Path.GetFileName(file) is "demarrage-en-cours" or MarkerName) continue;
            var dest = Path.Combine(targetFolder, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true); // l'écriture va dans le dossier privé du paquet, jamais dans l'original

            files++;
        }

        var hello = DisableHello(Path.Combine(targetFolder, "settings.json"));
        var result = new Result(source.Value.Folder, source.Value.Package, files, hello);
        WriteMarker(targetFolder, result);
        return result;
    }

    /// <summary>Dossier de réglages d'un ancien paquet (le plus récemment modifié), ou <c>null</c>.</summary>
    internal static (string Folder, string Package)? FindSource(string localAppData, string? currentFamilyName)
    {
        var packages = Path.Combine(localAppData, "Packages");
        if (!Directory.Exists(packages)) return null;
        (string Folder, string Package, DateTime When)? best = null;
        foreach (var name in KnownPackageNames)
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(packages, name + "_*"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var dir in dirs)
            {
                var family = Path.GetFileName(dir);
                if (currentFamilyName != null && string.Equals(family, currentFamilyName, StringComparison.OrdinalIgnoreCase)) continue;
                var folder = new[] { "asukey", AppSettings.LegacyFolderName }.Select(n => Path.Combine(dir, "LocalCache", "Local", n))
                    .FirstOrDefault(f => File.Exists(Path.Combine(f, "settings.json")));
                if (folder == null) continue;
                var settings = Path.Combine(folder, "settings.json");
                var when = File.GetLastWriteTimeUtc(settings);
                if (best is null || when > best.Value.When) best = (folder, family, when);
            }
        }
        return best is { } b ? (b.Folder, b.Package) : null;
    }

    /// <summary>Retire la clé Windows Hello des réglages repris ; indique si elle était active.</summary>
    internal static bool DisableHello(string settingsPath)
    {
        try
        {
            if (!File.Exists(settingsPath)) return false;
            var s = AppSettings.Load(settingsPath);
            if (string.IsNullOrEmpty(s.HelloBlob)) return false;
            s.HelloBlob = null;
            s.Save();
            return true;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }

    private static void WriteMarker(string targetFolder, Result? r)
    {
        try
        {
            Directory.CreateDirectory(targetFolder);
            var o = new JsonObject { ["date"] = DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture) };
            if (r != null) { o["source"] = r.SourcePackage; o["fichiers"] = r.Files; o["helloDesactive"] = r.HelloWasEnabled; }
            File.WriteAllText(Path.Combine(targetFolder, MarkerName), o.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
