using Android.App;
using Android.OS;
using Android.Views;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Volet de droite sur grand écran, tant qu'aucun élément n'est ouvert : logo et invitation à choisir un élément.
/// Lancé et refermé par Activity Embedding (Resources/xml/split_rules.xml), jamais directement.
/// </summary>
[Activity(Name = "dev.sierrda.asukey.DetailPlaceholderActivity", Label = "", Theme = "@style/Theme.Asukey", Exported = false)]
public sealed class DetailPlaceholderActivity : BaseActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (!App.IsUnlocked) return;
        var logo = new Android.Widget.ImageView(this) { LayoutParameters = new Android.Widget.LinearLayout.LayoutParams(Ui.Dp(this, 120), Ui.Dp(this, 120)) };
        logo.SetImageResource(Resource.Drawable.ic_launcher_foreground);
        logo.Alpha = 0.9f;
        var title = Ui.Headline(this, T("Aucun élément sélectionné"));
        var sub = Ui.Body(this, T("Choisis un élément dans la liste pour l'afficher ici."), muted: true);
        title.Gravity = sub.Gravity = GravityFlags.CenterHorizontal;
        var col = Ui.V(this, 12, logo, title, sub);
        col.SetGravity(GravityFlags.Center);
        Ui.Pad(col, 32, 32, 32, 32);
        // Panneau arrondi posé sur la surface, comme le volet de détail des apps Google sur tablette.
        var panel = new Android.Widget.FrameLayout(this);
        panel.AddView(col, new Android.Widget.FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        panel.Background = Ui.Round(this, Ui.Attr(this, Resource.Attribute.colorSurfaceContainerLow), 28);
        var root = new Android.Widget.FrameLayout(this);
        root.SetBackgroundColor(Ui.C(Ui.Surface(this)));
        root.AddView(panel, new Android.Widget.FrameLayout.LayoutParams(Ui.Match, Ui.Match) { TopMargin = Ui.Dp(this, 16), BottomMargin = Ui.Dp(this, 16), RightMargin = Ui.Dp(this, 16) });
        Ui.Insets(root, top: true, bottom: true);
        SetContentView(root);
        // La fiche s'ouvre à côté : ce volet n'a pas de retour propre (le retour quitte la liste, comme sur téléphone).
        OnBack(() => MoveTaskToBack(true));
    }
}
