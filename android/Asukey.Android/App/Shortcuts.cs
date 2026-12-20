using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Service.QuickSettings;
using Asukey.Core.Security;
using Asukey.Droid.Security;
using static Asukey.Droid.L10n;

namespace Asukey.Droid;

/// <summary>
/// Accès hors de l'app (0.4.15) : raccourcis de l'appui long sur l'icône (Rechercher, Nouvel élément, Générer,
/// Sentinelle). Ils passent par l'écran de déverrouillage, qui transmet la demande au coffre : rien du coffre
/// n'est accessible sans le déverrouiller. Réécrits au lancement (langue).
/// </summary>
static class Shortcuts
{
    public static void Publish(Context c)
    {
        try
        {
            if (c.GetSystemService(Java.Lang.Class.FromType(typeof(ShortcutManager))) is not ShortcutManager sm) return;
            // Les icônes Material Symbols se teintent avec un attribut du thème : elles sont dessinées ici, avec le thème
            // de l'app, sur une pastille bleue (icône adaptative), plutôt que confiées telles quelles au lanceur.
            var themed = new AndroidX.AppCompat.View.ContextThemeWrapper(c, Resource.Style.Theme_Asukey);
            ShortcutInfo Make(string id, string label, int icon, string key, string value) =>
                new ShortcutInfo.Builder(c, id)
                    .SetShortLabel(label)!
                    .SetIcon(Badge(themed, icon))!
                    .SetIntent(new Intent(c, typeof(UI.UnlockActivity)).SetAction(Intent.ActionView)!
                        .AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTask).PutExtra(key, value))!
                    .Build()!;
            sm.SetDynamicShortcuts(new List<ShortcutInfo>
            {
                Make("search", T("Rechercher"), Resource.Drawable.ms_search, "action", "search"),
                Make("new", T("Nouvel élément"), Resource.Drawable.ms_add, "sheet", "new-sheet"),
                Make("generate", T("Générer un mot de passe"), Resource.Drawable.ms_password_fill, "sheet", "generator"),
                Make("watchtower", T("Sentinelle"), Resource.Drawable.ms_shield_fill, "page", "watchtower"),
            });
        }
        catch (Java.Lang.Exception) { } // lanceur sans raccourcis, limite atteinte : rien de grave
    }

    static Icon Badge(Context c, int res)
    {
        // Icône adaptative : 108 dp dont 72 visibles ; symbole de 40 dp au centre.
        var size = UI.Ui.Dp(c, 108);
        var bmp = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
        var canvas = new Canvas(bmp);
        canvas.DrawColor(new Color(unchecked((int)0xFF0570EB)));
        if (AndroidX.Core.Content.ContextCompat.GetDrawable(c, res) is { } d)
        {
            d.Mutate()!.SetTint(unchecked((int)0xFFFFFFFF));
            var s = UI.Ui.Dp(c, 40);
            var o = (size - s) / 2;
            d.SetBounds(o, o, o + s, o + s);
            d.Draw(canvas);
        }
        return Icon.CreateWithAdaptiveBitmap(bmp)!;
    }
}

/// <summary>
/// Tuile des Réglages rapides « Générer » : un mot de passe neuf, selon les réglages du générateur, copié comme
/// secret (effacé après le délai de Réglages › Sécurité). Elle n'ouvre ni ne lit le coffre.
/// </summary>
[Service(Name = "dev.sierrda.asukey.GenerateTile", Label = "@string/tile_generate", Icon = "@drawable/tile_generate", Exported = true,
    Permission = "android.permission.BIND_QUICK_SETTINGS_TILE")]
[IntentFilter(["android.service.quicksettings.action.QS_TILE"])]
public sealed class GenerateTile : TileService
{
    public override void OnStartListening()
    {
        base.OnStartListening();
        if (QsTile is not { } tile) return;
        tile.State = TileState.Inactive;
        tile.Label = T("Générer");
        if (OperatingSystem.IsAndroidVersionAtLeast(29)) tile.Subtitle = "asukey";
        tile.UpdateTile();
    }

    public override void OnClick()
    {
        base.OnClick();
        var password = Generator.Generate(App.Settings.Generator);
        SecureClipboard.Put(this, T("Mot de passe"), password);
        Android.Widget.Toast.MakeText(this, App.Settings.ClipboardSeconds > 0
            ? T("Mot de passe copié, effacé dans {0} s", App.Settings.ClipboardSeconds)
            : T("Mot de passe copié"), Android.Widget.ToastLength.Short)!.Show();
    }
}
