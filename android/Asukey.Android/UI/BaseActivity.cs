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
        if (this is MainActivity && App.Cloud is { } cloud)
        {
            cloud.StatusChanged += AskConflict;
            AskConflict();
        }
    }

    protected override void OnPause()
    {
        if (this is MainActivity && App.Cloud is { } cloud) cloud.StatusChanged -= AskConflict;
        base.OnPause();
    }

    /// <summary>La synchro automatique a trouvé un changement de Mode voyage : on demande quel état garder.</summary>
    async void AskConflict()
    {
        var cloud = App.Cloud;
        if (cloud.Busy || !cloud.ConflictPending || IsFinishing || App.Session is not { TravelConflict: true } s || ReferenceEquals(cloud.ConflictAsked, s)) return;
        if (await Flows.ResolveTravelConflictAsync(this)) _ = cloud.SyncNowAsync(quiet: true);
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
        SwitchTo(i);
    }

    /// <summary>
    /// Passe d'un écran racine à un autre (verrou ↔ coffre, accueil → coffre) en « fondu enchaîné » Material 3,
    /// au lieu de l'animation du système (ou d'aucune, avec ClearTask) qui faisait apparaître l'écran d'un coup.
    /// </summary>
    public void SwitchTo(Intent i)
    {
        StartActivity(i);
        Finish();
        if (Ui.ReduceMotion(this)) return;
#pragma warning disable CA1422 // Encore pris en compte sur Android 14+ ; OverrideActivityTransition ne vise que cet écran.
        OverridePendingTransition(Resource.Animation.m3_fade_enter, Resource.Animation.m3_fade_exit);
#pragma warning restore CA1422
    }

    /* ---------- Reconstruction en fondu (thème, couleurs, langue) ---------- */
    static Android.Graphics.Bitmap? snapshot;
    static long snapshotAt;

    /// <summary>
    /// Photographie l'écran juste avant une reconstruction : le nouvel écran apparaît sous l'ancien qui s'efface
    /// (300 ms), au lieu d'un écran qui clignote. À appeler aussi avant un changement clair/sombre, qu'AppCompat
    /// reconstruit lui-même.
    /// </summary>
    public void TakeSnapshot()
    {
        snapshot?.Recycle();
        snapshot = null;
        if (Ui.ReduceMotion(this) || Window?.DecorView is not { Width: > 0, Height: > 0 } decor) return;
        try
        {
            var bmp = Android.Graphics.Bitmap.CreateBitmap(decor.Width, decor.Height, Android.Graphics.Bitmap.Config.Argb8888!)!;
            decor.Draw(new Android.Graphics.Canvas(bmp));
            snapshot = bmp;
            snapshotAt = SystemClock.ElapsedRealtime();
        }
        catch (Java.Lang.Throwable) { } // image matérielle dans l'écran, mémoire : pas de fondu, rien de grave
    }

    /// <summary><see cref="Activity.Recreate"/> en fondu.</summary>
    public void RecreateSmoothly()
    {
        TakeSnapshot();
        Recreate();
    }

    protected override void OnPostCreate(Bundle? savedInstanceState)
    {
        base.OnPostCreate(savedInstanceState);
        var bmp = snapshot;
        snapshot = null;
        // Photo trop ancienne : le changement n'a pas reconstruit l'écran (thème « système » déjà actif, par exemple).
        if (bmp == null || SystemClock.ElapsedRealtime() - snapshotAt > 2000 || Window?.DecorView is not { } decor) { bmp?.Recycle(); return; }
        var shot = new Android.Graphics.Drawables.BitmapDrawable(Resources, bmp);
        shot.SetBounds(0, 0, bmp.Width, bmp.Height);
        decor.Overlay!.Add(shot);
        var fade = Android.Animation.ValueAnimator.OfInt(255, 0)!;
        fade.SetDuration(300);
        fade.StartDelay = 50; // laisse le temps à la première image du nouvel écran
        fade.SetInterpolator(new Android.Views.Animations.PathInterpolator(0.2f, 0f, 0f, 1f));
        fade.Update += (_, e) =>
        {
            if (e.Animation?.AnimatedValue is Java.Lang.Number n) shot.SetAlpha(n.IntValue());
        };
        fade.AnimationEnd += (_, _) => { decor.Overlay.Remove(shot); bmp.Recycle(); };
        fade.Start();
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
