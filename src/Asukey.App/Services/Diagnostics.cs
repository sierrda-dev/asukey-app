using Asukey.Core.Settings;

namespace Asukey.App.Services;

/// <summary>Journal technique local (jamais de secret) : %LOCALAPPDATA%\asukey\asukey.log, 1 Mo maximum.</summary>
public static class Diagnostics
{
    private static readonly Lock Gate = new();

    /// <summary>
    /// Mesure de performance (0.1.4), écrite seulement dans ce journal local : durée et mémoire de travail.
    /// Aucune donnée du coffre, rien n'est envoyé.
    /// </summary>
    public static void Perf(string what, TimeSpan elapsed)
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        Log($"Performance : {what} en {elapsed.TotalMilliseconds:F0} ms ; mémoire {p.WorkingSet64 / (1024 * 1024)} Mo");
    }

    public static void PerfSinceStart()
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        Perf("démarrage", DateTime.Now - p.StartTime);
    }

    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.Folder);
                var path = Path.Combine(AppSettings.Folder, "asukey.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".1", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
