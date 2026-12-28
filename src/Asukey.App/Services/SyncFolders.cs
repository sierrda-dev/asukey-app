using Asukey.Core.Sync;
using Microsoft.Win32;

namespace Asukey.App.Services;

/// <summary>
/// Dossiers synchronisés de ce PC (0.1.5.1) : OneDrive (personnel et professionnel), Dropbox, Google Drive, iCloud.
/// Sert à retrouver un coffre créé sur un autre appareil et à dire si le coffre est déjà synchronisé.
/// </summary>
internal static class SyncFolders
{
    public static IEnumerable<(string Name, string Path)> Roots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new List<(string, string?)>
        {
            ("OneDrive", Environment.GetEnvironmentVariable("OneDriveConsumer")),
            ("OneDrive", Environment.GetEnvironmentVariable("OneDrive")),
            ("OneDrive", Environment.GetEnvironmentVariable("OneDriveCommercial")),
            ("Dropbox", Path.Combine(home, "Dropbox")),
            ("iCloud Drive", Path.Combine(home, "iCloudDrive")),
        };
        // Google Drive pour ordinateur : lecteur virtuel (G:\Mon Drive, G:\My Drive…). pCloud Drive : lecteur « pCloud Drive ».
        try
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                foreach (var p in GoogleDriveApp.MyDriveIn(d.RootDirectory.FullName)) candidates.Add(("Google Drive", p));
                string label;
                try { label = d.VolumeLabel; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { label = ""; }
                if (label.Contains("pCloud", StringComparison.OrdinalIgnoreCase)) candidates.Add(("pCloud", d.RootDirectory.FullName));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        foreach (var p in GoogleDriveFolders(home)) candidates.Add(("Google Drive", p));
        foreach (var (name, path) in candidates)
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && seen.Add(Path.GetFullPath(path))) yield return (name, Path.GetFullPath(path));
    }

    /// <summary>« Mon Drive » hors lecteur virtuel (1.0.1) : dossier choisi à la place d'une lettre, puis fichiers copiés sur ce PC.</summary>
    private static IEnumerable<string> GoogleDriveFolders(string home)
    {
        string? preferences = null;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Google\DriveFS");
            preferences = k?.GetValue("PerAccountPreferences") as string;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        foreach (var mount in GoogleDriveApp.Mounts(preferences))
            foreach (var p in GoogleDriveApp.MyDriveIn(mount)) yield return p;

        var mirrors = GoogleDriveApp.Mirrors(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "DriveFS", "root_preference_sqlite.db"));
        // Réglages illisibles : emplacement par défaut. S'ils sont lisibles, un ancien dossier qui n'est plus synchronisé n'est pas proposé.
        if (mirrors == null && GoogleDriveExe != null) mirrors = [.. GoogleDriveApp.MyDriveIn(home)];
        foreach (var p in mirrors ?? []) yield return p;

        yield return Path.Combine(home, "Google Drive"); // ancienne application « Sauvegarde et synchronisation »
    }

    /// <summary>Programme Google Drive de ce PC, ou null s'il n'est pas installé (1.0.1).</summary>
    public static string? GoogleDriveExe => GoogleDriveApp.FindExe(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));

    /// <summary>Ce qui est détecté, résumé en une ligne : change quand un service est installé, connecté ou retiré (1.0.1).</summary>
    public static string Snapshot(IEnumerable<(string Name, string Path)> roots) => string.Join('|', roots.Select(r => r.Name + "=" + r.Path)) + "|" + GoogleDriveExe;

    /// <summary>Nom du service si le fichier est dans un dossier synchronisé (« OneDrive »…), sinon null.</summary>
    public static string? ProviderOf(string file)
    {
        var full = Path.GetFullPath(file);
        return Roots().FirstOrDefault(r => full.StartsWith(r.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).Name;
    }

    /// <summary>Coffres (.vault) trouvés aux emplacements habituels des dossiers synchronisés, du plus récent au plus ancien.</summary>
    public static List<(string Provider, FileInfo File)> FindVaults()
    {
        var found = new Dictionary<string, (string, FileInfo)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, root) in Roots())
            foreach (var dir in new[] { root, Path.Combine(root, "asukey"), Path.Combine(root, "Coffre"), Path.Combine(root, "Documents", "asukey"), Path.Combine(root, "Documents", "Coffre"), Path.Combine(root, "Documents") })
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var f in Directory.EnumerateFiles(dir, "*.vault"))
                        found[Path.GetFullPath(f)] = (name, new FileInfo(f));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        return [.. found.Values.OrderByDescending(x => x.Item2.LastWriteTimeUtc)];
    }
}
