using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Asukey.Core.Security;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;

namespace Asukey.App.Services;

/// <summary>
/// Lit le QR code d'une double authentification (1.0.1), seulement quand on le demande : sur les écrans d'abord, puis dans une
/// image copiée (Win+Maj+S). L'image reste en mémoire le temps de la lecture, puis elle est effacée. Rien n'est envoyé.
/// </summary>
internal static class OtpScan
{
    public static async Task<(OtpQrResult Result, string? Uri)> FindAsync(AppHost host, MainWindow window)
    {
        var onScreen = await ScreenAsync(host, window);
        if (onScreen.Result == OtpQrResult.Found) return onScreen;
        var copied = await ClipboardAsync();
        return copied.Result != OtpQrResult.None ? copied : onScreen;
    }

    /// <summary>asukey s'efface de l'image : le site reste lisible même quand la fenêtre est posée dessus.</summary>
    private static async Task<(OtpQrResult Result, string? Uri)> ScreenAsync(AppHost host, MainWindow window)
    {
        var hidden = host.CaptureAffinity == Native.WDA_EXCLUDEFROMCAPTURE;
        try
        {
            if (!hidden) { Native.SetWindowDisplayAffinity(window.Hwnd, Native.WDA_EXCLUDEFROMCAPTURE); await Task.Delay(150); } // le temps que Windows redessine
            return await Task.Run(() =>
            {
                var (x, y, w, h) = Native.AllScreens();
                var pixels = Native.ScreenPixels(x, y, w, h);
                return Read(pixels, w, h);
            });
        }
        finally { if (!hidden) window.ApplyCaptureProtection(); }
    }

    private static async Task<(OtpQrResult Result, string? Uri)> ClipboardAsync()
    {
        try
        {
            var c = Clipboard.GetContent();
            if (!c.Contains(StandardDataFormats.Bitmap)) return (OtpQrResult.None, null);
            using var stream = await (await c.GetBitmapAsync()).OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if ((long)decoder.PixelWidth * decoder.PixelHeight > 80_000_000) return (OtpQrResult.None, null);
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            return await Task.Run(() => Read(pixels, (int)decoder.PixelWidth, (int)decoder.PixelHeight));
        }
        // Presse-papiers tenu par une autre application, ou image que Windows ne sait pas lire : rien trouvé.
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException or IOException)
        {
            Diagnostics.Log("QR code du presse-papiers : " + e.GetType().Name);
            return (OtpQrResult.None, null);
        }
    }

    private static (OtpQrResult Result, string? Uri) Read(byte[] pixels, int w, int h)
    {
        try { return OtpQr.Find(pixels, w, h); }
        finally { Array.Clear(pixels); }
    }
}
