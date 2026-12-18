#if DEBUG
using Android.App;
using Android.Content;
using Android.OS;
using Asukey.Core.Tools;

namespace Asukey.Droid.UI;

/// <summary>
/// Captures d'écran automatiques (APK Debug seulement, jamais dans la version Play Store) : prépare le coffre
/// d'exemple et ouvre l'écran demandé, pour que tools/android/captures.sh le photographie avec adb.
/// <code>adb shell am start -n dev.sierrda.asukey/dev.sierrda.asukey.CaptureActivity -e screen item:Nébula Mail</code>
/// Écrans : setup, list, watchtower, settings, item:&lt;titre&gt;, edit:&lt;titre&gt;, new, new-sheet, generator, unlock.
/// </summary>
[Activity(Name = "dev.sierrda.asukey.CaptureActivity", Exported = true, NoHistory = true, Theme = "@style/Theme.Asukey.Overlay")]
public sealed class CaptureActivity : BaseActivity
{
    protected override bool RequiresUnlock => false;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _ = RunAsync(Intent?.GetStringExtra("screen") ?? "list");
    }

    async Task RunAsync(string screen)
    {
        if (screen == "setup" || !App.HasVault)
        {
            App.Lock();
            if (File.Exists(App.VaultPath)) File.Delete(App.VaultPath);
            App.Open(await Task.Run(() => DemoVault.Create(App.VaultPath)));
            App.Prefs.AllowScreenshots = true;
            App.Prefs.BiometricAsked = App.Prefs.NotificationsAsked = App.Prefs.SwipeHintShown = true;
            App.SavePrefs();
        }
        if (screen == "unlock")
        {
            App.Lock();
            Go(new Intent(this, typeof(UnlockActivity)));
            return;
        }
        if (!App.IsUnlocked) await VaultUnlock.WithPasswordAsync(DemoVault.DefaultPassword, null);

        string? Id(string title) => App.Session?.Items.FirstOrDefault(i => i.IsActive && i.Title == title)?.Id;
        var main = new Intent(this, typeof(MainActivity));
        switch (screen)
        {
            case "watchtower" or "settings": Go(main.PutExtra("page", screen)); break;
            case "new": Go(new Intent(this, typeof(EditActivity)).PutExtra("category", "login")); break;
            case "new-sheet" or "generator": Go(main.PutExtra("sheet", screen)); break;
            case var s when s.StartsWith("item:", StringComparison.Ordinal) && Id(s[5..]) is { } id: Go(main.PutExtra("item", id)); break;
            case var s when s.StartsWith("edit:", StringComparison.Ordinal) && Id(s[5..]) is { } id: Go(new Intent(this, typeof(EditActivity)).PutExtra("id", id)); break;
            default: Go(main); break;
        }
    }

    void Go(Intent i)
    {
        i.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTask);
        StartActivity(i);
        Finish();
    }
}
#endif
