// Petit programme Windows : au double-clic, extrait le kit d'asukey (inclus dans l'EXE)
// puis lance « Installer asukey.cmd ». Compilé par Make-SetupExe.ps1. Ce n'est pas asukey.exe.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;

internal static class SetupStub
{
    private static int Main()
    {
        string dest = Path.Combine(Path.GetTempPath(), "asukey-setup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Console.WriteLine();
            Console.WriteLine("  Installation d'asukey");
            Console.WriteLine("  Préparation des fichiers…");
            Directory.CreateDirectory(dest);

            Stream zip = Assembly.GetExecutingAssembly().GetManifestResourceStream("kit.zip");
            if (zip == null)
            {
                Console.WriteLine("  Le kit est introuvable dans cet installateur.");
                Pause();
                return 1;
            }
            using (zip)
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(dest, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    string root = dest.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Chemin refusé dans le kit : " + entry.FullName);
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

    private static void Pause()
    {
        Console.WriteLine();
        Console.WriteLine("  Appuie sur une touche pour fermer.");
        try { Console.ReadKey(true); } catch { }
    }
}
