// Petit programme Windows : au double-clic, extrait les fichiers d'installation (ajoutés à la fin de l'EXE)
// puis lance « Installer asukey.cmd ». Compilé par Make-SetupExe.ps1. Ce n'est pas asukey.exe.
// L'archive interne est collée après le programme, avec la marque ASUKEYPL : asukey déjà installé peut
// la lire sans lancer l'EXE. Cette archive n'est pas proposée au téléchargement.
// La signature Authenticode, si elle est ajoutée ensuite, se place après cette marque.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

internal static class SetupStub
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ASUKEYPL");

    private static int Main()
    {
        string dest = Path.Combine(Path.GetTempPath(), "asukey-setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Console.WriteLine();
            Console.WriteLine("  Installation d'asukey");
            Console.WriteLine("  Préparation des fichiers…");
            Directory.CreateDirectory(dest);

            string self = Assembly.GetExecutingAssembly().Location;
            using (Stream zip = OpenPayload(self))
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(dest, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    string root = dest.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Chemin refusé dans l'installateur : " + entry.FullName);
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }

            string launcher = Path.Combine(dest, "Installer asukey.cmd");
            if (!File.Exists(launcher))
            {
                Console.WriteLine("  « Installer asukey.cmd » est introuvable après extraction.");
                Pause();
                return 1;
            }

            var start = new ProcessStartInfo();
            start.FileName = launcher;
            start.WorkingDirectory = dest;
            start.UseShellExecute = true;
            Process process = Process.Start(start);
            if (process == null) return 1;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Console.WriteLine("  L'installation n'a pas pu démarrer : " + ex.Message);
            Pause();
            return 1;
        }
        finally
        {
            try { if (Directory.Exists(dest)) Directory.Delete(dest, true); }
            catch { }
        }
    }

    // Cherche la marque dans les derniers 512 Ko : la signature Windows peut suivre l'archive.
    private static Stream OpenPayload(string exe)
    {
        using (var file = File.OpenRead(exe))
        {
            long length = file.Length;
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
                if (!Match(tail, i)) continue;
                long zipLength = BitConverter.ToInt64(tail, i + 8);
                long markerAt = length - window + i;
                long zipAt = markerAt - zipLength;
                if (zipLength < 4 || zipLength > 600L * 1024 * 1024 || zipAt < 0) continue;
                file.Seek(zipAt, SeekOrigin.Begin);
                if (file.ReadByte() != 'P' || file.ReadByte() != 'K') continue;
                var zip = new byte[zipLength];
                file.Seek(zipAt, SeekOrigin.Begin);
                int got = 0;
                while (got < zip.Length)
                {
                    int n = file.Read(zip, got, zip.Length - got);
                    if (n <= 0) break;
                    got += n;
                }
                if (got != zip.Length) throw new InvalidOperationException("Les fichiers dans cet installateur sont incomplets.");
                return new MemoryStream(zip, false);
            }
        }
        throw new InvalidOperationException("Les fichiers d'installation sont introuvables dans cet installateur.");
    }

    private static bool Match(byte[] tail, int i)
    {
        for (int k = 0; k < Magic.Length; k++)
            if (tail[i + k] != Magic[k]) return false;
        return true;
    }

    private static void Pause()
    {
        Console.WriteLine();
        Console.WriteLine("  Appuie sur une touche pour fermer.");
        try { Console.ReadKey(true); } catch { }
    }
}
