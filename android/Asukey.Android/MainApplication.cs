using Android.App;
using Android.OS;
using Android.Runtime;
using AndroidX.AppCompat.App;
using AndroidX.Window.Embedding;
using Google.Android.Material.Color;

namespace Asukey.Droid;

[Application(
    Label = "@string/app_name", Icon = "@mipmap/ic_launcher", RoundIcon = "@mipmap/ic_launcher", Theme = "@style/Theme.Asukey",
    AllowBackup = false, FullBackupContent = false, DataExtractionRules = "@xml/data_extraction_rules", SupportsRtl = true,
    Name = "dev.sierrda.asukey.MainApplication")]
public sealed class MainApplication : Application
{
    public MainApplication(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    public override void OnCreate()
    {
        base.OnCreate();
        App.Init(this);
        ApplyTheme();
        RegisterActivityLifecycleCallbacks(new AutoLock());
        Notifications.CreateChannels(this);
        EnableSplits();
    }

    /// <summary>Liste et fiche côte à côte sur grand écran (Resources/xml/split_rules.xml), si l'appareil le permet.</summary>
    void EnableSplits()
    {
        try
        {
            var rules = RuleController.GetInstance(this);
            rules.ClearRules();
            foreach (var rule in RuleController.ParseRules(this, Resource.Xml.split_rules)) rules.AddRule(rule);
        }
        catch (Java.Lang.Exception) { }
    }

    /// <summary>
    /// Clair, sombre ou selon le système ; couleurs Material 3 calculées depuis le bleu d'asukey (#0570EB), ou depuis
    /// le fond d'écran (Material You) si tu le choisis. Android 11 : palette fixe de colors.xml.
    /// </summary>
    public void ApplyTheme()
    {
        AppCompatDelegate.DefaultNightMode = App.Settings.Theme switch
        {
            "light" => AppCompatDelegate.ModeNightNo,
            "dark" => AppCompatDelegate.ModeNightYes,
            _ => AppCompatDelegate.ModeNightFollowSystem,
        };
        if (Build.VERSION.SdkInt < BuildVersionCodes.S) return;
        var options = new DynamicColorsOptions.Builder();
        if (App.Prefs.Colors != "wallpaper")
            options.SetContentBasedSource(Droid.UI.Ui.ParseColor(App.Settings.AccentColor, unchecked((int)0xFF0570EB)));
        DynamicColors.ApplyToActivitiesIfAvailable(this, options.Build());
    }

    /// <summary>
    /// Verrouille le coffre quand asukey reste en arrière-plan plus longtemps que le délai choisi
    /// (Réglages › Sécurité). Vérifié au retour, avant que l'écran ne s'affiche.
    /// </summary>
    sealed class AutoLock : Java.Lang.Object, IActivityLifecycleCallbacks
    {
        int started;
        long backgroundSince;

        public void OnActivityStarted(Activity activity)
        {
            if (started++ == 0)
            {
                var delay = App.Prefs.LockAfterSeconds;
                if (backgroundSince != 0 && delay >= 0 && SystemClock.ElapsedRealtime() - backgroundSince >= delay * 1000L) App.Lock();
                backgroundSince = 0;
                App.Cloud.Tick();
            }
        }

        public void OnActivityStopped(Activity activity)
        {
            if (--started == 0 && !activity.IsChangingConfigurations)
            {
                backgroundSince = SystemClock.ElapsedRealtime();
                if (App.Prefs.LockAfterSeconds == 0) App.Lock();
            }
        }

        public void OnActivityCreated(Activity activity, Bundle? savedInstanceState) { }
        public void OnActivityDestroyed(Activity activity) { }
        public void OnActivityPaused(Activity activity) { }
        public void OnActivityResumed(Activity activity) { }
        public void OnActivitySaveInstanceState(Activity activity, Bundle outState) { }
    }
}
