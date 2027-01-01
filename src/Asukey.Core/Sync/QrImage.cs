using ZXing;
using ZXing.QrCode;
using ZXing.QrCode.Internal;

namespace Asukey.Core.Sync;

/// <summary>QR code d'association (1.0.2), dessiné sur cet ordinateur.</summary>
public static class QrImage
{
    /// <summary>Image carrée en BGRA, noir sur blanc, avec sa marge ; <paramref name="scale"/> pixels par case.</summary>
    public static (byte[] Bgra, int Size) Draw(string text, int scale)
    {
        var m = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.ERROR_CORRECTION] = ErrorCorrectionLevel.M, [EncodeHintType.MARGIN] = 4,
        });
        var size = m.Width * scale;
        var px = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var at = (y * size + x) * 4;
                px[at] = px[at + 1] = px[at + 2] = m[x / scale, y / scale] ? (byte)0 : (byte)255;
                px[at + 3] = 255;
            }
        return (px, size);
    }
}
