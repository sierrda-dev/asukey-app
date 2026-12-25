using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Win32;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Asukey.App.Views;

/// <summary>
/// Icône d'un service de synchronisation (1.0.0), pour désigner ce service et rien d'autre. Google Drive et Dropbox : le
/// fichier officiel, livré tel quel dans Assets\Services (règles dans LISEZMOI.txt). OneDrive : Microsoft n'autorise pas
/// la copie de ses icônes, on montre donc celle de l'application installée sur ce PC, lue par Windows. Sinon, un nuage.
/// </summary>
internal static class ServiceLogo
{
    /// <summary>Carré de <paramref name="size"/> px : l'icône seule, sans cadre ni recoloration.</summary>
    public static FrameworkElement Tile(string name, double size, string glyph = "\uE753")
    {
        var host = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(host, AccessibilityView.Raw); // le nom du service est toujours écrit à côté
        var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Services", name.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant() + ".png");
        if (File.Exists(file)) { Show(host, new BitmapImage(new Uri(file)), size); return host; }
        host.Children.Add(Ui.Icon(glyph, size * 0.7, Theme.Ink2));
        if (name == "OneDrive") _ = InstalledIconAsync(host, size);
        return host;
    }

    private static void Show(Grid host, ImageSource source, double size)
    {
        host.Children.Clear();
        host.Children.Add(new Image { Source = source, Width = size * 0.86, Height = size * 0.86, Stretch = Stretch.Uniform });
    }

    private static async Task InstalledIconAsync(Grid host, double size)
    {
        try
        {
            if (OneDriveExe() is not { } exe) return;
            var app = await StorageFile.GetFileFromPathAsync(exe);
            using var icon = await app.GetThumbnailAsync(ThumbnailMode.SingleItem, 96);
            if (icon is not { Type: ThumbnailType.Icon or ThumbnailType.Image }) return;
            var image = new BitmapImage();
            await image.SetSourceAsync(icon);
            Show(host, image, size);
        }
        catch (Exception e) { Diagnostics.Log("Icône de OneDrive : " + e.Message); } // le nuage reste
    }

    private static string? OneDriveExe()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\OneDrive");
        string?[] places =
        [
            key?.GetValue("OneDriveTrigger") as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "OneDrive", "OneDrive.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft OneDrive", "OneDrive.exe"),
        ];
        return places.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
    }
}
