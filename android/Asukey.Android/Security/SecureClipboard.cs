using Android.Content;
using Android.OS;
using Android.Views;
using Google.Android.Material.Snackbar;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.Security;

/// <summary>
/// Copie marquée « sensible » (Android masque alors l'aperçu du presse-papiers et ne la propose pas au clavier),
/// effacée après le délai de Réglages › Sécurité (30 s par défaut, comme sur Windows) et au verrouillage.
/// </summary>
static class SecureClipboard
{
    static readonly Handler handler = new(Looper.MainLooper!);
    static Java.Lang.Runnable? pendingClear;
    static string? lastSecret;

    public static void Copy(View anchor, string label, string text, bool sensitive = true)
    {
        Put(anchor.Context!, label, text, sensitive);
        anchor.PerformHapticFeedback(FeedbackConstants.Confirm);

        // Depuis Android 13, le système confirme lui-même la copie.
        if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu)
            Snackbar.Make(anchor, T("{0} copié", label), Snackbar.LengthShort).Show();
    }

    /// <summary>
    /// Même copie, sans vue (tuile des Réglages rapides) : effacement programmé de la même façon. Le processus peut
    /// être arrêté avant ; Android 13+ efface aussi lui-même les copies sensibles de l'aperçu.
    /// </summary>
    public static void Put(Context context, string label, string text, bool sensitive = true)
    {
        var clipboard = (ClipboardManager)context.GetSystemService(Context.ClipboardService)!;
        var clip = ClipData.NewPlainText(label, text)!;
        if (sensitive)
        {
            var extras = new PersistableBundle();
            extras.PutBoolean("android.content.extra.IS_SENSITIVE", true);
            clip.Description!.Extras = extras;
        }
        clipboard.PrimaryClip = clip;

        if (pendingClear is not null) handler.RemoveCallbacks(pendingClear);
        pendingClear = null;
        lastSecret = sensitive ? text : null;
        var seconds = App.Settings.ClipboardSeconds;
        if (!sensitive || seconds <= 0) return;
        pendingClear = new Java.Lang.Runnable(ClearIfOurs);
        handler.PostDelayed(pendingClear, seconds * 1000L);
    }

    /// <summary>Efface le presse-papiers s'il contient encore le dernier secret copié par asukey.</summary>
    public static void ClearIfOurs()
    {
        if (lastSecret is null) return;
        try
        {
            var clipboard = (ClipboardManager)App.Context.GetSystemService(Context.ClipboardService)!;
            var current = clipboard.PrimaryClip?.ItemCount > 0 ? clipboard.PrimaryClip.GetItemAt(0)?.Text : null;
            // Android 10+ ne laisse lire le presse-papiers qu'au premier plan : sinon, on l'efface sans vérifier.
            if (current is null || current == lastSecret) clipboard.ClearPrimaryClip();
        }
        catch (Java.Lang.Exception) { }
        lastSecret = null;
        pendingClear = null;
    }
}
