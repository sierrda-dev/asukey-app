using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using AndroidX.Activity;
using AndroidX.AppCompat.App;

namespace Asukey.Droid.UI;

/// <summary>
/// Base des écrans : affichage bord à bord, captures d'écran bloquées (sauf réglage contraire), retour à l'écran de
/// verrouillage dès que le coffre se verrouille.
/// </summary>
public abstract class BaseActivity : AppCompatActivity
{
    protected virtual bool RequiresUnlock => true;
    /// <summary>Écran secondaire (fiche, éditeur) : il arrive et repart sur l'axe partagé horizontal de Material 3.</summary>
    protected virtual bool SharedAxis => false;
    bool watching, slides;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        EdgeToEdge.Enable(this);
        base.OnCreate(savedInstanceState);
        ApplyScreenshotPolicy();
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q) Window!.NavigationBarContrastEnforced = false;
        if (SharedAxis) SetUpSharedAxis();
        if (RequiresUnlock && !App.IsUnlocked) { GoToUnlock(); return; }
        App.Locked += OnLocked;
        watching = true;
    }

    protected override void OnDestroy()
    {
        if (watching) App.Locked -= OnLocked;
        base.OnDestroy();
    }

    protected override void OnStart()
    {
        base.OnStart();
        if (RequiresUnlock && !App.IsUnlocked) GoToUnlock();
    }

    /// <summary>
    /// Transitions « axe partagé » (Material 3) : l'écran glisse de 8 % en apparaissant, l'ancien part dans l'autre
    /// sens. Désactivées si l'utilisateur a réduit les animations du système.
    /// </summary>
    void SetUpSharedAxis()
    {
        if (Ui.ReduceMotion(this)) return;
        slides = true;
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
        {
            OverrideActivityTransition(OverrideTransition.Open, Resource.Animation.m3_open_enter, Resource.Animation.m3_open_exit);
            OverrideActivityTransition(OverrideTransition.Close, Resource.Animation.m3_close_enter, Resource.Animation.m3_close_exit);
        }
#pragma warning disable CA1422 // Android 11 à 13 : seule API disponible.
        else OverridePendingTransition(Resource.Animation.m3_open_enter, Resource.Animation.m3_open_exit);
    }

    public override void Finish()
    {
        base.Finish();
        if (slides && !OperatingSystem.IsAndroidVersionAtLeast(34))
            OverridePendingTransition(Resource.Animation.m3_close_enter, Resource.Animation.m3_close_exit);
#pragma warning restore CA1422
    }

    protected override void OnResume()
    {
        base.OnResume();
        ApplyScreenshotPolicy();
    }

    /// <summary>Applique FLAG_SECURE selon les préférences (toutes les activités, pas seulement Réglages).</summary>
    public void ApplyScreenshotPolicy()
    {
        if (Window == null) return;
        if (App.Prefs.AllowScreenshots) Window.ClearFlags(WindowManagerFlags.Secure);
        else Window.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
    }

    void OnLocked() { if (RequiresUnlock) GoToUnlock(); }

    protected void GoToUnlock()
    {
        if (IsFinishing) return;
        var i = new Intent(this, typeof(UnlockActivity));
        i.AddFlags(ActivityFlags.ClearTask | ActivityFlags.NewTask);
        StartActivity(i);
        Finish();
    }

    /// <summary>Intercepte le retour (geste prédictif compris) tant que le rappel renvoyé est actif.</summary>
    /// <param name="progress">Suit le geste de retour prédictif (0 → 1, true si le geste part du bord gauche).</param>
    /// <param name="cancelled">Geste abandonné : remettre l'écran en place.</param>
    protected OnBackPressedCallback OnBack(Action handle, bool enabled = true, Action<float, bool>? progress = null, Action? cancelled = null)
    {
        var cb = new BackCallback(handle, progress, cancelled) { Enabled = enabled };
        OnBackPressedDispatcher.AddCallback(this, cb);
        return cb;
    }

    /* ---------- Fichiers (sélecteur du système, Storage Access Framework) ---------- */
    TaskCompletionSource<Android.Net.Uri?>? fileRequest;
    const int PickCode = 4711, CreateCode = 4712;

    /// <summary>Choisir un fichier à ouvrir (import, pièce jointe, coffre).</summary>
    public Task<Android.Net.Uri?> PickFileAsync(params string[] mimeTypes)
    {
        fileRequest?.TrySetResult(null);
        fileRequest = new();
        var i = new Intent(Intent.ActionOpenDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType(mimeTypes.Length == 1 ? mimeTypes[0] : "*/*");
        if (mimeTypes.Length > 1) i.PutExtra(Intent.ExtraMimeTypes, mimeTypes);
        StartActivityForResult(i, PickCode);
        return fileRequest.Task;
    }

    /// <summary>Choisir où enregistrer un fichier (export, kit d'urgence).</summary>
    public Task<Android.Net.Uri?> CreateFileAsync(string name, string mimeType)
    {
        fileRequest?.TrySetResult(null);
        fileRequest = new();
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType(mimeType);
        i.PutExtra(Intent.ExtraTitle, name);
        StartActivityForResult(i, CreateCode);
        return fileRequest.Task;
    }

    TaskCompletionSource<(bool Ok, Intent? Data)>? genericRequest;
    const int GenericCode = 4713;

    /// <summary>Lance une activité système (appareil photo, sélecteur de photos…) et attend son résultat.</summary>
    public Task<(bool Ok, Intent? Data)> ForResultAsync(Intent i)
    {
        genericRequest?.TrySetResult((false, null));
        genericRequest = new();
        try { StartActivityForResult(i, GenericCode); }
        catch (ActivityNotFoundException) { genericRequest.TrySetResult((false, null)); }
        return genericRequest.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == GenericCode)
        {
            var g = genericRequest;
            genericRequest = null;
            g?.TrySetResult((resultCode == Result.Ok, data));
        }
        if (requestCode is PickCode or CreateCode)
        {
            var tcs = fileRequest;
            fileRequest = null;
            tcs?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
        }
    }

    public byte[] ReadAll(Android.Net.Uri uri)
    {
        using var input = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Fichier illisible");
        using var ms = new MemoryStream();
        input.CopyTo(ms);
        return ms.ToArray();
    }

    public void WriteAll(Android.Net.Uri uri, byte[] bytes)
    {
        using var output = ContentResolver!.OpenOutputStream(uri, "wt") ?? throw new IOException("Écriture impossible");
        output.Write(bytes);
    }

    /// <summary>Nom affiché d'un fichier choisi.</summary>
    public string DisplayName(Android.Net.Uri uri)
    {
        try
        {
            using var cursor = ContentResolver!.Query(uri, [Android.Provider.IOpenableColumns.DisplayName], null, null, null);
            if (cursor != null && cursor.MoveToFirst()) return cursor.GetString(0) ?? "fichier";
        }
        catch (Java.Lang.Exception) { }
        return uri.LastPathSegment ?? "fichier";
    }

    sealed class BackCallback(Action handle, Action<float, bool>? progress, Action? cancelled) : OnBackPressedCallback(true)
    {
        public override void HandleOnBackPressed() => handle();
        public override void HandleOnBackProgressed(BackEventCompat e) => progress?.Invoke(e.Progress, e.SwipeEdge == BackEventCompat.EdgeLeft);
        public override void HandleOnBackCancelled() => cancelled?.Invoke();
    }
}
