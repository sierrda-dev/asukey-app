using System.Diagnostics;
using System.Text.Json.Nodes;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Microsoft.Win32;

namespace Asukey.App.Services;

/// <summary>Navigateur pris en charge : nom, programme, page des extensions.</summary>
internal sealed record BrowserTarget(string Id, string Name, string Exe, string ExtensionsPage, bool Firefox);

/// <summary>
/// Installation de l'extension de navigateur depuis Coffre (0.1.5.1). L'extension est livrée avec l'application ;
/// Coffre la copie dans Documents\Coffre\Extensions (un dossier que le navigateur peut lire, même pour la version
/// Microsoft Store), ouvre la page des extensions du navigateur et guide les deux clics restants. Après une mise à
/// jour de Coffre, la copie est actualisée au démarrage ; le navigateur la recharge à son prochain lancement.
/// Chrome et Edge n'autorisent pas une application à installer seule une extension hors de leur boutique.
/// </summary>
internal static class BrowserExtensions
{
    public static readonly BrowserTarget[] Browsers =
    [
        new("chrome", "Google Chrome", "chrome.exe", "chrome://extensions", false),
        new("edge", "Microsoft Edge", "msedge.exe", "edge://extensions", false),
        new("brave", "Brave", "brave.exe", "brave://extensions", false),
        new("firefox", "Firefox", "firefox.exe", "about:debugging#/runtime/this-firefox", true),
    ];

    private static string Bundled => Path.Combine(AppContext.BaseDirectory, "Extensions", "navigateur");

    /// <summary>Dossier à charger dans le navigateur (un pour Chrome, Edge et Brave ; un pour Firefox).</summary>
    public static string FolderFor(bool firefox) =>
        Path.Combine(AppSettings.DocumentsFolder, "Extensions", firefox ? "Firefox" : "Chrome-Edge");

    public static bool Available => File.Exists(Path.Combine(Bundled, "manifest.json"));
    public static string BundledVersion => ReadVersion(Path.Combine(Bundled, "manifest.json")) ?? "";
    public static string? PreparedVersion(bool firefox) => ReadVersion(Path.Combine(FolderFor(firefox), "manifest.json"));

    private static string? ReadVersion(string manifest)
    {
        try { return File.Exists(manifest) ? JsonNode.Parse(File.ReadAllText(manifest))?["version"]?.GetValue<string>() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Chemin du programme du navigateur (clés « App Paths » de Windows), ou null s'il n'est pas installé.</summary>
    public static string? ExePath(BrowserTarget b)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + b.Exe);
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }

    /// <summary>Copie (ou actualise) l'extension pour ce type de navigateur ; renvoie le dossier à charger.</summary>
    public static string Prepare(bool firefox)
    {
        if (!Available) throw new IOException("Les fichiers de l'extension sont absents de cette installation d'asukey.");
        var dest = FolderFor(firefox);
        if (Directory.Exists(dest)) Directory.Delete(dest, recursive: true);
        foreach (var f in Directory.EnumerateFiles(Bundled, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(dest, Path.GetRelativePath(Bundled, f));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(f, to, overwrite: true);
        }
        var firefoxManifest = Path.Combine(dest, "manifest.firefox.json");
        if (firefox && File.Exists(firefoxManifest)) File.Move(firefoxManifest, Path.Combine(dest, "manifest.json"), overwrite: true);
        else if (File.Exists(firefoxManifest)) File.Delete(firefoxManifest);
        return dest;
    }

    /// <summary>Au démarrage : actualise les copies déjà installées si Coffre apporte une extension plus récente.</summary>
    public static void RefreshPrepared()
    {
        if (!Available) return;
        foreach (var firefox in new[] { false, true })
        {
            try
            {
                if (PreparedVersion(firefox) is { } v && UpdateInfo.IsNewer(BundledVersion, v))
                {
                    Prepare(firefox);
                    Diagnostics.Log($"Extension de navigateur actualisée ({(firefox ? "Firefox" : "Chrome, Edge")}) : {v} → {BundledVersion}");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Diagnostics.Log("Extension : " + e.Message); }
        }
    }

    /// <summary>Ouvre la page des extensions du navigateur ; faux s'il n'est pas installé.</summary>
    public static bool OpenExtensionsPage(BrowserTarget b) => OpenPage(b, b.ExtensionsPage);

    /// <summary>Ouvre une adresse dans ce navigateur précis ; faux s'il n'est pas installé.</summary>
    public static bool OpenPage(BrowserTarget b, string url)
    {
        if (ExePath(b) is not { } exe) return false;
        try { Process.Start(new ProcessStartInfo(exe, url) { UseShellExecute = false }); return true; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Diagnostics.Log("Extension : " + e.Message); return false; }
    }
}
