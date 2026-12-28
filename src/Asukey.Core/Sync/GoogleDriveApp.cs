using System.Runtime.InteropServices;
using System.Text.Json;

namespace Asukey.Core.Sync;

/// <summary>
/// Application Google Drive pour ordinateur (1.0.1) : est-elle installée, et où range-t-elle « Mon Drive » ? Trois cas :
/// lecteur virtuel (G:), dossier choisi à la place d'une lettre, ou fichiers copiés sur le PC (mode miroir).
/// Aucun accès au Registre ici : l'app Windows fournit les valeurs, les tests les leurs.
/// </summary>
public static partial class GoogleDriveApp
{
    /// <summary>Noms de « Mon Drive » selon la langue du compte Google.</summary>
    private static readonly string[] MyDriveNames = ["Mon Drive", "My Drive", "Mi unidad", "Meine Ablage", "Il mio Drive", "Meu Drive", "O meu disco", "Mijn Drive"];

    /// <summary>Programme installé le plus récent (« Program Files\Google\Drive File Stream\version »), sinon null.</summary>
    public static string? FindExe(string programFiles)
    {
        try
        {
            var dir = Path.Combine(programFiles, "Google", "Drive File Stream");
            if (!Directory.Exists(dir)) return null;
            return Directory.EnumerateDirectories(dir)
                .Select(d => (Version: Version.TryParse(Path.GetFileName(d), out var v) ? v : null, Exe: Path.Combine(d, "GoogleDriveFS.exe")))
                .Where(x => x.Version != null && File.Exists(x.Exe))
                .OrderByDescending(x => x.Version).Select(x => x.Exe).FirstOrDefault();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Emplacements du lecteur virtuel, d'après la valeur « PerAccountPreferences » de HKCU\Software\Google\DriveFS :
    /// une lettre seule (« G ») ou un dossier, un par compte.
    /// </summary>
    public static IReadOnlyList<string> Mounts(string? preferences)
    {
        var found = new List<string>();
        if (string.IsNullOrWhiteSpace(preferences)) return found;
        try
        {
            using var doc = JsonDocument.Parse(preferences);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("per_account_preferences", out var accounts) || accounts.ValueKind != JsonValueKind.Array) return found;
            foreach (var account in accounts.EnumerateArray())
                if (account.ValueKind == JsonValueKind.Object && account.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Object
                    && value.TryGetProperty("mount_point_path", out var mount) && mount.ValueKind == JsonValueKind.String
                    && mount.GetString() is { Length: > 0 } path)
                    found.Add(path.Length <= 2 && char.IsAsciiLetter(path[0]) ? path[0] + ":\\" : path);
        }
        catch (JsonException) { }
        return found;
    }

    /// <summary>Dossiers « Mon Drive » présents dans un emplacement.</summary>
    public static IEnumerable<string> MyDriveIn(string location) => MyDriveNames.Select(n => Path.Combine(location, n)).Where(Directory.Exists);

    /// <summary>
    /// Dossiers « Mon Drive » copiés sur ce PC (mode miroir), lus dans « root_preference_sqlite.db ».
    /// Null si la base est absente ou illisible : on ne sait pas, ce qui est différent d'une liste vide.
    /// </summary>
    public static IReadOnlyList<string>? Mirrors(string database)
    {
        if (!File.Exists(database)) return null;
        nint db = 0, query = 0;
        try
        {
            if (sqlite3_open_v2(database, out db, OpenReadOnly, 0) != Ok) return null;
            _ = sqlite3_busy_timeout(db, 200);
            if (sqlite3_prepare_v2(db, "SELECT last_seen_absolute_path FROM roots WHERE is_my_drive = 1", -1, out query, 0) != Ok) return null;
            var found = new List<string>();
            int step;
            while ((step = sqlite3_step(query)) == Row)
                if (Marshal.PtrToStringUTF8(sqlite3_column_text(query, 0)) is { Length: > 0 } path)
                    found.Add(path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path);
            return step == Done ? found : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally
        {
            if (query != 0) _ = sqlite3_finalize(query);
            if (db != 0) _ = sqlite3_close(db);
        }
    }

    // SQLite fourni avec Windows 10 et 11 : aucune bibliothèque à ajouter.
    private const string Sqlite = "winsqlite3";
    private const int Ok = 0, Row = 100, Done = 101, OpenReadOnly = 1;

    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_open_v2(string file, out nint db, int flags, nint vfs);
    [LibraryImport(Sqlite)] private static partial int sqlite3_busy_timeout(nint db, int ms);
    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_prepare_v2(nint db, string sql, int bytes, out nint query, nint tail);
    [LibraryImport(Sqlite)] private static partial int sqlite3_step(nint query);
    [LibraryImport(Sqlite)] private static partial nint sqlite3_column_text(nint query, int column);
    [LibraryImport(Sqlite)] private static partial int sqlite3_finalize(nint query);
    [LibraryImport(Sqlite)] private static partial int sqlite3_close(nint db);
}
