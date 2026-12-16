using Android.Content;
using Android.Graphics;
using Asukey.Core.Security;
using Google.Android.Material.BottomSheet;
using ZXing;
using ZXing.Common;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Ajout d'un secret 2FA : collage otpauth://, ou Photo Picker (sélecteur Google) puis décodage QR.
/// Le scan caméra live (Google Code Scanner) arrive avec le SDK Play Services quand disponible.
/// </summary>
static class TotpScan
{
    public static void Offer(BaseActivity a, Action<string> apply)
    {
        var sheet = new BottomSheetDialog(a);
        var col = Ui.V(a, 12,
            Ui.Headline(a, T("Code 2FA")),
            Ui.Body(a, T("Scanne le QR du site, choisis une capture, ou colle le lien otpauth:// / la clé."), muted: true),
            Ui.Button(a, T("Choisir une photo du QR"), ButtonKind.Filled, Resource.Drawable.ms_photo_camera, () =>
            {
                sheet.Dismiss();
                _ = PickAndDecodeAsync(a, apply);
            }),
            Ui.Button(a, T("Coller depuis le presse-papiers"), ButtonKind.Tonal, Resource.Drawable.ms_content_copy, () =>
            {
                sheet.Dismiss();
                Paste(a, apply);
            }),
            Ui.Button(a, T("Annuler"), ButtonKind.Text, click: () => sheet.Dismiss()));
        Ui.Pad(col, 20, 8, 20, 24);
        sheet.SetContentView(col);
        sheet.Show();
    }

    static void Paste(BaseActivity a, Action<string> apply)
    {
        try
        {
            var cm = (ClipboardManager)a.GetSystemService(Context.ClipboardService)!;
            var text = cm.PrimaryClip?.GetItemAt(0)?.Text?.Trim() ?? "";
            if (text.Length == 0) { Ui.Snack(a.Window!.DecorView, T("Presse-papiers vide.")); return; }
            if (TryApply(text, apply, out var err)) return;
            Ui.Snack(a.Window!.DecorView, err ?? T("Ce texte n'est pas une clé 2FA."));
        }
        catch (Java.Lang.Exception) { Ui.Snack(a.Window!.DecorView, T("Impossible de lire le presse-papiers.")); }
    }

    static async Task PickAndDecodeAsync(BaseActivity a, Action<string> apply)
    {
        var uri = await a.PickFileAsync("image/*");
        if (uri == null) return;
        try
        {
            await using var input = a.ContentResolver!.OpenInputStream(uri);
            if (input == null) throw new IOException();
            using var bmp = await BitmapFactory.DecodeStreamAsync(input);
            if (bmp == null) throw new IOException();
            var text = DecodeQr(bmp);
            string? err = null;
            if (text == null || !TryApply(text, apply, out err))
                Ui.Snack(a.Window!.DecorView, err ?? T("Aucun QR 2FA reconnu dans cette image."));
        }
        catch (Exception e) when (e is IOException or Java.Lang.Exception)
        {
            Ui.Snack(a.Window!.DecorView, T("Image illisible."));
        }
    }

    static string? DecodeQr(Bitmap bmp)
    {
        var w = bmp.Width; var h = bmp.Height;
        var pixels = new int[w * h];
        bmp.GetPixels(pixels, 0, w, 0, 0, w, h);
        var source = new RGBLuminanceSource(ToRgb(pixels), w, h);
        try
        {
            var reader = new BarcodeReaderGeneric
            {
                AutoRotate = true,
                Options = new DecodingOptions
                {
                    PossibleFormats = [BarcodeFormat.QR_CODE],
                    TryHarder = true,
                },
            };
            return reader.Decode(source)?.Text;
        }
        catch (Exception) { return null; }
    }

    static byte[] ToRgb(int[] argb)
    {
        var rgb = new byte[argb.Length * 3];
        for (var i = 0; i < argb.Length; i++)
        {
            var p = argb[i];
            rgb[i * 3] = (byte)((p >> 16) & 0xFF);
            rgb[i * 3 + 1] = (byte)((p >> 8) & 0xFF);
            rgb[i * 3 + 2] = (byte)(p & 0xFF);
        }
        return rgb;
    }

    static bool TryApply(string raw, Action<string> apply, out string? error)
    {
        error = null;
        try
        {
            Totp.Parse(raw);
            apply(raw.Trim());
            return true;
        }
        catch (System.FormatException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
