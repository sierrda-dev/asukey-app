using Asukey.Core.Security;
using ZXing;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace Asukey.Tests;

/// <summary>1.0.1 : lire le QR code d'une double authentification sur un écran chargé.</summary>
public static class V101OtpQrTests
{
    private const string A = "otpauth://totp/Exemple:lea%40exemple.fr?secret=JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP&issuer=Exemple";
    private const string B = "otpauth://totp/Autre:lea?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&issuer=Autre";

    /// <summary>Faux écran : fond, fenêtres, lignes de texte simulées, toujours les mêmes.</summary>
    private static byte[] Screen(int w, int h, bool dark = false)
    {
        var px = new byte[w * h * 4];
        Fill(px, w, 0, 0, w, h, dark ? (byte)24 : (byte)240);
        var rnd = new Random(7);
        for (var i = 0; i < w * h / 700; i++) Fill(px, w, rnd.Next(w - 40), rnd.Next(h - 12), rnd.Next(2, 38), rnd.Next(1, 10), (byte)rnd.Next(256));
        return px;
    }

    private static void Fill(byte[] px, int w, int x, int y, int cw, int ch, byte v)
    {
        for (var r = y; r < y + ch; r++) for (var c = x; c < x + cw; c++) { var p = (r * w + c) * 4; px[p] = px[p + 1] = px[p + 2] = v; px[p + 3] = 255; }
    }

    private static void Draw(byte[] px, int w, string text, int x, int y, int size, bool inverted = false)
    {
        var m = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, size, size, new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 4, [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M });
        for (var r = 0; r < m.Height; r++) for (var c = 0; c < m.Width; c++) Fill(px, w, x + c, y + r, 1, 1, m[c, r] != inverted ? (byte)0 : (byte)255);
    }

    [Test("QR code 2FA : trouvé sur un écran chargé, petit ou grand, clair ou inversé")]
    public static void FoundOnBusyScreens()
    {
        foreach (var (w, h, x, y, size, inv) in new[] { (1920, 1080, 1210, 480, 200, false), (1920, 1080, 40, 30, 150, false), (3840, 2160, 2900, 1500, 420, false), (3840, 1080, 1800, 700, 180, false), (1920, 1080, 700, 300, 240, true), (220, 220, 0, 0, 220, false) })
        {
            var px = Screen(w, h, inv);
            Draw(px, w, A, x, y, size, inv);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (result, uri) = OtpQr.Find(px, w, h);
            Console.WriteLine($"    {w}x{h} code {size} : {result} en {clock.ElapsedMilliseconds} ms");
            Assert.True(result == OtpQrResult.Found, $"trouvé : {w}x{h}, {size}, inversé {inv}");
            Assert.Equal(A, uri!, "lien complet");
        }
    }

    [Test("QR code 2FA : les autres codes sont ignorés, deux codes 2FA ne sont pas départagés")]
    public static void OtherCodes()
    {
        const int W = 1920, H = 1080;
        Assert.True(OtpQr.Find(Screen(W, H), W, H).Result == OtpQrResult.None, "écran sans code");
        Assert.True(OtpQr.Find([], 0, 0).Result == OtpQrResult.None, "image vide");
        var px = Screen(W, H);
        Draw(px, W, "https://exemple.fr/une-page", 100, 100, 200);
        Assert.True(OtpQr.Find(px, W, H).Result == OtpQrResult.None, "un lien n'est pas une 2FA");
        Draw(px, W, A, 900, 500, 220);
        Assert.True(OtpQr.Find(px, W, H) is (OtpQrResult.Found, A), "le code 2FA à côté d'un lien");
        Draw(px, W, B, 1500, 120, 220);
        Assert.True(OtpQr.Find(px, W, H).Result == OtpQrResult.Several, "deux comptes à l'écran");
        px = Screen(W, H);
        Draw(px, W, "otpauth-migration://offline?data=CjEKCkhlbGxvId6tvu8SGEV4YW1wbGU6YWxpY2VAZ29vZ2xlLmNvbRoHRXhhbXBsZTABOAE%3D", 600, 300, 300);
        Assert.True(OtpQr.Find(px, W, H).Result == OtpQrResult.Export, "export de Google Authenticator");
    }

    [Test("QR code 2FA : l'image copiée ne sert que si l'écran n'a rien, et reste à confirmer")]
    public static async Task CopiedImageIsNeverSilent()
    {
        foreach (var screen in new[] { OtpQrResult.Found, OtpQrResult.Several, OtpQrResult.Export })
        {
            var read = await OtpQr.PickAsync((screen, screen == OtpQrResult.Found ? A : null), () => throw new InvalidOperationException("image copiée lue"));
            Assert.True(read.Result == screen && !read.Copied, "l'écran décide : " + screen);
        }
        var copied = await OtpQr.PickAsync((OtpQrResult.None, null), () => Task.FromResult((OtpQrResult.Found, (string?)B)));
        Assert.True(copied is { Result: OtpQrResult.Found, Copied: true } && copied.Uri == B, "trouvé dans l'image copiée, à confirmer");
        var nothing = await OtpQr.PickAsync((OtpQrResult.None, null), () => Task.FromResult((OtpQrResult.None, (string?)null)));
        Assert.True(nothing is { Result: OtpQrResult.None, Copied: false, Uri: null }, "rien nulle part");
    }
}
