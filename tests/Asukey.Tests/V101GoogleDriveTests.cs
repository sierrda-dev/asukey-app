using System.Reflection;
using System.Runtime.InteropServices;
using Asukey.Core.Sync;

namespace Asukey.Tests;

/// <summary>1.0.1 : retrouver Google Drive pour ordinateur, quel que soit son mode.</summary>
public static partial class V101GoogleDriveTests
{
    [Test("Google Drive : lettre, dossier ou réglage illisible")]
    public static void ReadsMounts()
    {
        var mounts = GoogleDriveApp.Mounts("""{"per_account_preferences":[{"key":"1","value":{"mount_point_path":"G"}},{"key":"2","value":{"mount_point_path":"D:\\Nuage"}},{"key":"3","value":{}}]}""");
        Assert.Equal("G:\\|D:\\Nuage", string.Join('|', mounts), "emplacements");
        foreach (var bad in new[] { null, "", "{", "[]", "{\"per_account_preferences\":3}", "{\"per_account_preferences\":[1,{\"value\":2}]}" })
            Assert.Equal(0, GoogleDriveApp.Mounts(bad).Count, "réglage " + bad);
    }

    [Test("Google Drive : programme installé le plus récent")]
    public static void FindsNewestExe()
    {
        var programs = Tmp.Dir();
        Assert.True(GoogleDriveApp.FindExe(programs) == null, "pas installé");
        var root = Path.Combine(programs, "Google", "Drive File Stream");
        foreach (var v in new[] { "99.0.0.0", "112.0.3.0", "Drivers" })
        {
            Directory.CreateDirectory(Path.Combine(root, v));
            File.WriteAllText(Path.Combine(root, v, "GoogleDriveFS.exe"), "");
        }
        Directory.CreateDirectory(Path.Combine(root, "120.0.0.0")); // reste d'une mise à jour, sans programme
        Assert.Equal(Path.Combine(root, "112.0.3.0", "GoogleDriveFS.exe"), GoogleDriveApp.FindExe(programs), "version");
    }

    [Test("Google Drive : « Mon Drive » copié sur le PC, base ouverte par Google Drive")]
    public static void ReadsMirrors()
    {
        // Sous Linux, la même bibliothèque porte un autre nom.
        if (!OperatingSystem.IsWindows())
            foreach (var a in new[] { typeof(GoogleDriveApp).Assembly, Assembly.GetExecutingAssembly() })
                NativeLibrary.SetDllImportResolver(a, (name, _, _) => name == "winsqlite3" ? NativeLibrary.Load("libsqlite3.so.0") : 0);

        var file = Path.Combine(Tmp.Dir(), "root_preference_sqlite.db");
        Assert.True(GoogleDriveApp.Mirrors(file) == null, "base absente");
        Assert.Equal(0, sqlite3_open(file, out var db), "ouverture");
        try
        {
            void Exec(string sql) => Assert.Equal(0, sqlite3_exec(db, sql, 0, 0, 0), sql);
            Exec("PRAGMA journal_mode=WAL");
            Exec("CREATE TABLE autre (x)");
            Assert.True(GoogleDriveApp.Mirrors(file) == null, "table absente");
            Exec("CREATE TABLE roots (title TEXT, is_my_drive BOOL, last_seen_absolute_path TEXT)");
            Assert.Equal(0, GoogleDriveApp.Mirrors(file)!.Count, "aucun miroir");
            Exec(@"INSERT INTO roots VALUES ('Mon Drive', 1, '\\?\C:\Users\Zoé\Mon Drive'), ('Photos', 0, 'C:\Users\Zoé\Photos')");
            Assert.Equal(@"C:\Users\Zoé\Mon Drive", string.Join('|', GoogleDriveApp.Mirrors(file)!), "miroir");
        }
        finally { _ = sqlite3_close(db); }
    }

    [LibraryImport("winsqlite3", StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_open(string file, out nint db);
    [LibraryImport("winsqlite3", StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_exec(nint db, string sql, nint callback, nint arg, nint error);
    [LibraryImport("winsqlite3")] private static partial int sqlite3_close(nint db);
}
