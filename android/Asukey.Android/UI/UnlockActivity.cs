using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace Asukey.Droid.UI;

/// <summary>Écran de verrouillage, point d'entrée de l'app (premier lancement : écran de démarrage).</summary>
[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTop,
    Theme = "@style/Theme.Asukey.Starting", WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class UnlockActivity : BaseActivity
{
    protected override bool RequiresUnlock => false;
    UnlockPanel? panel;
    bool prompted;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        SetTheme(Resource.Style.Theme_Asukey);
        base.OnCreate(savedInstanceState);
        if (!App.HasVault) { StartActivity(new Intent(this, typeof(OnboardingActivity))); Finish(); return; }
        if (App.IsUnlocked) { OpenVault(); return; }

        panel = new UnlockPanel(this, OpenVault);
        var scroll = new ScrollView(this) { FillViewport = true };
        var frame = new FrameLayout(this);
        var column = panel.View;
        column.LayoutParameters = new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap, GravityFlags.Center);
        Ui.Pad(column, 24, 24, 24, 24);
        // Colonne centrée, 440 dp au plus (tablettes, téléphones pliables ouverts).
        frame.AddView(column, new FrameLayout.LayoutParams(Math.Min(Ui.Dp(this, 440), Resources!.DisplayMetrics!.WidthPixels), Ui.Wrap, GravityFlags.Center));
        scroll.AddView(frame, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        Ui.Insets(scroll, top: true, bottom: true, ime: true);
        SetContentView(scroll);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (panel != null && !prompted && HasWindowFocus) { prompted = true; panel.AutoPrompt(); }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus && panel != null && !prompted) { prompted = true; panel.AutoPrompt(); }
    }

    void OpenVault()
    {
        var i = new Intent(this, typeof(MainActivity));
        if (Intent?.Extras is { } extras) i.PutExtras(extras);
        StartActivity(i);
        Finish();
    }
}
