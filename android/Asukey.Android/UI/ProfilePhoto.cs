using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Asukey.Core.Vault;
using Google.Android.Material.BottomSheet;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Photo de profil : galerie (sélecteur de photos d'Android, sans autorisation), appareil photo (application photo
/// du téléphone, sans autorisation non plus) ou Google Drive / Fichiers (sélecteur de documents). Comme sur Windows :
/// recadrée en carré au centre, 256 px, réencodée en JPEG sans métadonnées, gardée dans le profil chiffré du coffre
/// (donc synchronisée avec les autres appareils).
/// </summary>
static class ProfilePhoto
{
    const int Size = 256;

    /// <summary>
    /// Pastille ronde du profil : la photo si elle existe, sinon les initiales.
    /// Avec <paramref name="editable"/>, un petit glyphe appareil photo en bas à droite invite à choisir une photo
    /// (surtout visible sur l'avatar vide — plus besoin d'un bouton « Ajouter une photo » à part).
    /// </summary>
    public static View Avatar(Context c, Profile? p, string name, int sizeDp, bool editable = false)
    {
        View face;
        if (Decode(p?.Photo) is { } bmp)
        {
            var iv = new ImageView(c) { LayoutParameters = new FrameLayout.LayoutParams(Ui.Dp(c, sizeDp), Ui.Dp(c, sizeDp)) };
            iv.SetScaleType(ImageView.ScaleType.CenterCrop);
            iv.SetImageBitmap(bmp);
            iv.Background = Ui.Round(c, Ui.Container(c), sizeDp / 2f);
            iv.ClipToOutline = true;
            iv.ContentDescription = T("Photo du profil");
            face = iv;
        }
        else face = Ui.Initials(c, name, sizeDp);

        if (!editable) return face;

        var frame = new FrameLayout(c) { LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, sizeDp), Ui.Dp(c, sizeDp)) };
        frame.AddView(face, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        // Pastille tonale Material : glyphe 18 dp dans un disque 28 dp, ancrée en bas à droite.
        var badgeSize = Ui.Dp(c, 28);
        var badge = new FrameLayout(c);
        badge.Background = Ui.Round(c, Ui.Attr(c, Resource.Attribute.colorSecondaryContainer), 14);
        badge.Elevation = Ui.Dp(c, 2);
        var cam = Ui.Icon(c, Resource.Drawable.ms_photo_camera, 16, Ui.Attr(c, Resource.Attribute.colorOnSecondaryContainer));
        badge.AddView(cam, new FrameLayout.LayoutParams(Ui.Dp(c, 16), Ui.Dp(c, 16), GravityFlags.Center));
        var badgeLp = new FrameLayout.LayoutParams(badgeSize, badgeSize, GravityFlags.Bottom | GravityFlags.End);
        badgeLp.SetMargins(0, 0, Ui.Dp(c, -2), Ui.Dp(c, -2));
        frame.AddView(badge, badgeLp);
        frame.SetClipToPadding(false);
        frame.SetClipChildren(false);
        return frame;
    }

    static Bitmap? Decode(string? dataUrl)
    {
        if (string.IsNullOrEmpty(dataUrl)) return null;
        try
        {
            var bytes = Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',', StringComparison.Ordinal) + 1)..]);
            return BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
        }
        catch (FormatException) { return null; }
    }

    /// <summary>Feuille « Photo du profil » ; enregistre le choix dans le profil. True si la photo a changé.</summary>
    public static Task<bool> ChooseAsync(BaseActivity a)
    {
        var tcs = new TaskCompletionSource<bool>();
        var sheet = new BottomSheetDialog(a);
        var group = new Ui.Group(a, Ui.ContainerHigh(a));
        void Add(string title, string? sub, int icon, Func<Task<string?>> pick) =>
            group.Add(Ui.Row(a, title, sub, icon, null, async () =>
            {
                sheet.Dismiss();
                var photo = await pick();
                tcs.TrySetResult(photo != null && Save(a, photo));
            }));
        Add(T("Galerie"), T("Tes photos et Google Photos"), Resource.Drawable.ms_image, () => FromGalleryAsync(a));
        Add(T("Appareil photo"), null, Resource.Drawable.ms_photo_camera, () => FromCameraAsync(a));
        Add(T("Google Drive ou fichiers"), null, Resource.Drawable.ms_folder, () => FromFilesAsync(a));
        if (App.Session?.Data.Profile?.Photo != null)
            group.Add(Ui.Row(a, T("Retirer la photo"), null, Resource.Drawable.ms_delete, null, () =>
            {
                sheet.Dismiss();
                tcs.TrySetResult(Save(a, null));
            }, Ui.Error(a)));
        group.LayoutParameters = Ui.Lp();
        Ui.Margins(group, a, 16, 0, 16, 24);
        var col = Ui.V(a, 0, Ui.Pad(Ui.Text(a, T("Photo du profil"), Resource.Attribute.textAppearanceTitleLarge), 24, 4, 24, 16), group);
        sheet.SetContentView(col);
        sheet.DismissEvent += (_, _) => tcs.TrySetResult(false);
        sheet.Show();
        return tcs.Task;
    }

    static bool Save(BaseActivity a, string? photo)
    {
        if (App.Session is not { } s) return false;
        var p = s.Data.Profile ?? new Profile();
        s.UpdateProfile(new Profile
        {
            FirstName = p.FirstName, LastName = p.LastName, Email = p.Email, Phone = p.Phone, Photo = photo,
            DefaultIdentity = p.DefaultIdentity, DefaultCard = p.DefaultCard, Created = p.Created, Extra = p.Extra,
        });
        App.RaiseChanged();
        return true;
    }

    static async Task<string?> FromGalleryAsync(BaseActivity a)
    {
        // Android 13+ : sélecteur de photos du système (aucune autorisation) ; avant : choix d'image classique.
        var i = OperatingSystem.IsAndroidVersionAtLeast(33)
            ? new Intent(MediaStore.ActionPickImages).SetType("image/*")
            : new Intent(Intent.ActionGetContent).SetType("image/*").AddCategory(Intent.CategoryOpenable);
        var (ok, data) = await a.ForResultAsync(i);
        return ok && data?.Data is { } uri ? Load(a, uri) : null;
    }

    static async Task<string?> FromFilesAsync(BaseActivity a)
    {
        // Sélecteur de documents : Google Drive y figure dès que l'appli Drive est installée.
        var uri = await a.PickFileAsync("image/*");
        return uri != null ? Load(a, uri) : null;
    }

    static async Task<string?> FromCameraAsync(BaseActivity a)
    {
        // L'appli photo écrit dans une copie temporaire du cache privé, effacée tout de suite après.
        var dir = new Java.IO.File(a.CacheDir, "partage");
        dir.Mkdirs();
        var file = new Java.IO.File(dir, "photo-profil.jpg");
        try
        {
            var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(a, "dev.sierrda.asukey.fichiers", file)!;
            var i = new Intent(MediaStore.ActionImageCapture).PutExtra(MediaStore.ExtraOutput, uri)
                .AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantReadUriPermission);
            var (ok, _) = await a.ForResultAsync(i);
            if (!ok || !file.Exists() || file.Length() == 0)
            {
                if (!ok) return null;
                Ui.Snack(a.FindViewById(Android.Resource.Id.Content)!, T("Pas d'appareil photo disponible."));
                return null;
            }
            return Load(a, uri);
        }
        finally { file.Delete(); }
    }

    /// <summary>Décode (orientation de l'appareil photo appliquée), recadre en carré au centre, 256 px, JPEG.</summary>
    static string? Load(BaseActivity a, Android.Net.Uri uri)
    {
        try
        {
            var source = ImageDecoder.CreateSource(a.ContentResolver!, uri);
            using var bmp = ImageDecoder.DecodeBitmap(source, new Header());
            var side = Math.Min(bmp.Width, bmp.Height);
            using var square = Bitmap.CreateBitmap(bmp, (bmp.Width - side) / 2, (bmp.Height - side) / 2, side, side)!;
            using var scaled = Bitmap.CreateScaledBitmap(square, Size, Size, true)!;
            using var ms = new MemoryStream();
            scaled.Compress(Bitmap.CompressFormat.Jpeg!, 85, ms);
            var url = VaultSession.CleanPhoto("data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray()));
            if (url == null) Ui.Snack(a.FindViewById(Android.Resource.Id.Content)!, T("Cette image ne peut pas servir de photo."));
            return url;
        }
        catch (Exception e) when (e is Java.Lang.Exception or IOException)
        {
            Ui.Snack(a.FindViewById(Android.Resource.Id.Content)!, T("Cette image ne peut pas servir de photo."));
            return null;
        }
    }

    /// <summary>Décode directement à une taille raisonnable (pas une photo de 50 Mpx entière en mémoire).</summary>
    sealed class Header : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            var w = info.Size.Width; var h = info.Size.Height;
            var scale = Math.Min(1f, Size * 2f / Math.Min(w, h));
            decoder.SetTargetSize(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            decoder.Allocator = ImageDecoderAllocator.Software;
        }
    }
}
