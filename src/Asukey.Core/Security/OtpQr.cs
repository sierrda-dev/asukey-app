using ZXing;
using ZXing.Common;
using ZXing.Multi.QrCode;
using ZXing.QrCode;

namespace Asukey.Core.Security;

public enum OtpQrResult { None, Found, Several, Export }

/// <summary>Ce qui a été lu, et où. <paramref name="Copied"/> : dans l'image copiée, à confirmer avant de l'utiliser.</summary>
public sealed record OtpQrRead(OtpQrResult Result, string? Uri, bool Copied);

/// <summary>
/// Cherche le QR code d'une double authentification dans une image (1.0.1) : tout l'écran, ou une image copiée. Les
/// autres QR codes (un lien, un Wi-Fi) sont ignorés. Rien ne quitte l'ordinateur, l'image n'est pas gardée.
/// </summary>
public static class OtpQr
{
    private const int Tile = 640;

    /// <param name="bgra">Pixels BGRA, de haut en bas.</param>
    /// <returns><c>Uri</c> n'est rempli que pour <see cref="OtpQrResult.Found"/>.</returns>
    public static (OtpQrResult Result, string? Uri) Find(byte[] bgra, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        if (width <= 0 || height <= 0 || bgra.Length < (long)width * height * 4) return (OtpQrResult.None, null);
        var gray = new byte[width * height];
        for (int i = 0, p = 0; i < gray.Length; i++, p += 4) gray[i] = (byte)((bgra[p] * 29 + bgra[p + 1] * 150 + bgra[p + 2] * 77) >> 8);
        try
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            var export = false;
            void Keep(string? text)
            {
                if (text == null) return;
                if (text.StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase)) { export = true; return; }
                if (!text.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase)) return;
                try { Totp.Parse(text); found.Add(text.Trim()); }
                catch (System.FormatException) { } // « hotp », clé abîmée
            }
            Read(gray, width, height, Keep);
            // Un écran est grand et chargé : on le relit par morceaux qui se recouvrent, un QR code y prend plus de place.
            // Toujours, même après une première trouvaille : deux codes à l'écran, c'est à la personne de choisir.
            if (width > Tile || height > Tile)
                foreach (var size in new[] { Tile, Tile * 2 })
                    foreach (var y in Steps(height, size))
                        foreach (var x in Steps(width, size))
                        {
                            var (w, h) = (Math.Min(size, width - x), Math.Min(size, height - y));
                            var part = new byte[w * h];
                            for (var row = 0; row < h; row++) Buffer.BlockCopy(gray, (y + row) * width + x, part, row * w, w);
                            if (!Flat(part)) Read(part, w, h, Keep);
                            Array.Clear(part);
                        }
            return found.Count switch
            {
                1 => (OtpQrResult.Found, found.First()),
                > 1 => (OtpQrResult.Several, null),
                _ => (export ? OtpQrResult.Export : OtpQrResult.None, null),
            };
        }
        finally { Array.Clear(gray); }
    }

    /// <summary>
    /// L'écran d'abord. L'image copiée ne sert que si l'écran n'a aucun QR code 2FA : elle peut dater, et venir d'un autre compte.
    /// </summary>
    public static async Task<OtpQrRead> PickAsync((OtpQrResult Result, string? Uri) screen, Func<Task<(OtpQrResult Result, string? Uri)>> copied)
    {
        ArgumentNullException.ThrowIfNull(copied);
        if (screen.Result != OtpQrResult.None) return new(screen.Result, screen.Uri, Copied: false);
        var (result, uri) = await copied().ConfigureAwait(false);
        return new(result, uri, Copied: result != OtpQrResult.None);
    }

    private static IEnumerable<int> Steps(int length, int size)
    {
        for (var at = 0; ; at += size / 2)
        {
            if (at + size >= length) { yield return Math.Max(0, length - size); yield break; }
            yield return at;
        }
    }

    /// <summary>Zone unie, ou presque : pas de QR code à y chercher.</summary>
    private static bool Flat(byte[] gray)
    {
        byte min = 255, max = 0;
        foreach (var v in gray) { if (v < min) min = v; if (v > max) max = v; }
        return max - min < 40;
    }

    private static void Read(byte[] gray, int width, int height, Action<string?> keep)
    {
        var hints = new Dictionary<DecodeHintType, object> { [DecodeHintType.TRY_HARDER] = true, [DecodeHintType.POSSIBLE_FORMATS] = new List<BarcodeFormat> { BarcodeFormat.QR_CODE } };
        LuminanceSource source = new PlanarYUVLuminanceSource(gray, width, height, 0, 0, width, height, false);
        foreach (var s in new[] { source, source.invert() }) // un site sombre peut dessiner son code en clair
        {
            var image = new BinaryBitmap(new HybridBinarizer(s));
            try
            {
                foreach (var r in new QRCodeMultiReader().decodeMultiple(image, hints) ?? []) keep(r?.Text);
                keep(new QRCodeReader().decode(image, hints)?.Text);
            }
            // La bibliothèque lit n'importe quelle image : un faux repère ne doit pas arrêter la recherche.
            catch (Exception e) when (e is ReaderException or IndexOutOfRangeException or ArgumentException or InvalidOperationException or NullReferenceException or ArithmeticException) { }
        }
    }
}
