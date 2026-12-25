#if CAPTURES
using System.Runtime.InteropServices.WindowsRuntime;
using Asukey.App.Services;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace Asukey.App.Views;

/// <summary>
/// Captures des écrans avec le coffre d'exemple (données inventées), pour voir l'interface avant de fusionner un changement :
/// workflow « Captures Windows ». Ce mode n'existe que dans une compilation avec -p:Captures=true, jamais dans l'app
/// distribuée. Dossier de sortie : ASUKEY_CAPTURES.
/// </summary>
public sealed partial class ShellView
{
    private static string _out = "";

    public static async void Capture(AppHost host, MainWindow window)
    {
        var code = 0;
        try
        {
            _out = Environment.GetEnvironmentVariable("ASUKEY_CAPTURES")!;
            Directory.CreateDirectory(_out);
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
            var path = Path.Combine(Path.GetTempPath(), "asukey-demo-" + Environment.ProcessId + ".vault");
            host.Opened(DemoVault.Create(path), viaPassword: true);
            await Task.Delay(2500);
            await window.Shell!.CaptureAllAsync(window);
        }
        catch (Exception e)
        {
            code = 1;
            await File.WriteAllTextAsync(Path.Combine(_out, "erreur.txt"), e.ToString());
        }
        Environment.Exit(code);
    }

    private async Task CaptureAllAsync(MainWindow window)
    {
        var size = 0;
        async Task Shot(string name)
        {
            await Task.Delay(900); // fondus terminés
            await SaveAsync(window.Root, $"{++size:00}-{name}");
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.Root.XamlRoot);
            for (var i = 0; i < popups.Count; i++)
                if (popups[i].Child is FrameworkElement { ActualWidth: > 8 } child) await SaveAsync(child, $"{size:00}-{name}-menu{i}");
        }
        string Id(string title) => S.Items.First(i => i.Title == title).Id;
        async Task Menu(Button b, string name)
        {
            b.Flyout.ShowAt(b); await Shot(name); b.Flyout.Hide(); await Task.Delay(300);
        }

        await Shot("liste");
        Select(Id("Voyages Alizé")); SetListActive(true); await Shot("fiche-liste-active");
        Select(Id("Nébula Mail")); await Shot("fiche");
        Select(Id("Marché Vert")); SetListActive(false); await Shot("fiche-alerte");
        Select(S.Items.First(i => i.Category == "card").Id); await Shot("fiche-carte");
        await Menu(_filterButton, "filtrer");
        await Menu(_sideBottom.Children.OfType<Button>().Last(), "menu-profil");
        Navigate("vault:" + S.Vaults[1].Id); await Shot("coffre");
        Navigate("archived"); await Shot("archives");
        Navigate("watchtower"); await Shot("sentinelle");
        ((WatchtowerView)_main.Child).CaptureList(); await Shot("sentinelle-sujet");
        ChangePasswordGuided(Id("Marché Vert")); await Shot("changer");
        ShowSettings(Asukey.Core.L10n.Strings.T("Apparence")); await Shot("reglages");
        Navigate("all"); Select(Id("Nébula Mail"));
        SetSidebarCollapsed(true); await Shot("sans-barre"); SetSidebarCollapsed(false); await Task.Delay(400);
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(900, 760)); await Shot("fenetre-moyenne");
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(600, 760)); await Shot("fenetre-etroite");
        ShowNarrowDetail(); await Shot("fenetre-etroite-fiche");
        Navigate("watchtower"); await Shot("fenetre-etroite-sentinelle");
    }

    private static async Task SaveAsync(FrameworkElement e, string name)
    {
        var bmp = new RenderTargetBitmap();
        await bmp.RenderAsync(e);
        var pixels = (await bmp.GetPixelsAsync()).ToArray();
        // Mica n'est pas dans l'image : on met la teinte moyenne que Windows donnerait derrière les zones transparentes.
        var (r, g, b) = Theme.Dark ? (0x1D, 0x20, 0x28) : (0xEB, 0xF1, 0xFA);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var rest = 255 - pixels[i + 3]; // alpha prémultiplié
            pixels[i] = (byte)(pixels[i] + b * rest / 255);
            pixels[i + 1] = (byte)(pixels[i + 1] + g * rest / 255);
            pixels[i + 2] = (byte)(pixels[i + 2] + r * rest / 255);
            pixels[i + 3] = 255;
        }
        using var file = File.Create(Path.Combine(_out, name + ".png"));
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)bmp.PixelWidth, (uint)bmp.PixelHeight, 96, 96, pixels);
        await enc.FlushAsync();
    }
}

public sealed partial class WatchtowerView
{
    internal void CaptureList() => ShowList(new[] { "twofa", "old", "insecure", "duplicate", "expiring" }.First(k => IdsFor(_report, k)!.Count > 0));
}
#endif
