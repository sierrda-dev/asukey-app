using Android.App;
using Android.OS;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Fiche d'un élément en plein écran (téléphone). Sur tablette / pliable, le Coffre ouvre la même
/// fiche dans le volet détail (<see cref="ItemDetailPage"/> via <see cref="ItemsPage"/>).
/// </summary>
[Activity(Label = "", Theme = "@style/Theme.Asukey")]
public sealed class ItemActivity : BaseActivity
{
    protected override bool SharedAxis => true;
    ItemDetailPage? detail;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (!App.IsUnlocked) return;
        var id = Intent?.GetStringExtra("id") ?? "";
        detail = new ItemDetailPage(this, id, Finish);
        Ui.Insets(detail.View, top: true, bottom: true);
        SetContentView(detail.View);
    }

    protected override void OnDestroy()
    {
        detail?.Detach();
        detail = null;
        base.OnDestroy();
    }

    protected override void OnResume()
    {
        base.OnResume();
        detail?.StartTicker();
    }

    protected override void OnPause()
    {
        detail?.StopTicker();
        base.OnPause();
    }
}
