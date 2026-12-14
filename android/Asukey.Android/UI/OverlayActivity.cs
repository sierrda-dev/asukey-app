using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Card;

namespace Asukey.Droid.UI;

/// <summary>
/// Feuille posée en bas de l'écran, par-dessus l'app ou la page en cours : remplissage automatique (déverrouiller,
/// choisir, enregistrer) et clés d'accès. Toucher à côté ou revenir en arrière annule.
/// </summary>
public abstract class OverlayActivity : BaseActivity
{
    protected override bool RequiresUnlock => false;
    FrameLayout? host;
    MaterialCardView? card;
    UnlockPanel? panel;
    bool prompted;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var root = new FrameLayout(this);
        root.SetBackgroundColor(new Android.Graphics.Color(Ui.WithAlpha(unchecked((int)0xFF000000), 0x66)));
        root.Click += (_, _) => Cancel();
        card = new MaterialCardView(this) { Radius = Ui.Dp(this, 28), CardElevation = 0, Clickable = true };
        card.SetCardBackgroundColor(Ui.Attr(this, Resource.Attribute.colorSurfaceContainerLow));
        card.StrokeWidth = 0;
        host = new FrameLayout(this);
        var scroll = new ScrollView(this) { FillViewport = false };
        scroll.AddView(host);
        card.AddView(scroll);
        var w = Math.Min(Ui.Dp(this, 560), Resources!.DisplayMetrics!.WidthPixels - Ui.Dp(this, 16));
        root.AddView(card, new FrameLayout.LayoutParams(w, Ui.Wrap, GravityFlags.Bottom | GravityFlags.CenterHorizontal) { BottomMargin = Ui.Dp(this, 8) });
        Ui.Insets(root, top: true, bottom: true, ime: true);
        SetContentView(root);
        OnBack(Cancel);
        card.TranslationY = Ui.Dp(this, 48); card.Alpha = 0;
        card.Animate()!.TranslationY(0).Alpha(1).SetDuration(220).Start();
    }

    /// <summary>Remplace le contenu de la feuille.</summary>
    protected void Show(View content)
    {
        host!.RemoveAllViews();
        Ui.Pad(content, 24, 24, 24, 20);
        host.AddView(content, new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap));
    }

    /// <summary>Coffre verrouillé : déverrouillage compact (biométrie proposée tout de suite), puis <paramref name="then"/>.</summary>
    protected void RequireUnlock(Action then)
    {
        if (App.IsUnlocked) { then(); return; }
        if (!App.HasVault) { Cancel(); return; }
        panel = new UnlockPanel(this, () => { panel = null; then(); }, compact: true);
        Show(panel.View);
        if (HasWindowFocus) { prompted = true; panel.AutoPrompt(); }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus && panel != null && !prompted) { prompted = true; panel.AutoPrompt(); }
    }

    protected virtual void Cancel()
    {
        SetResult(Android.App.Result.Canceled);
        Finish();
    }

    protected void Done(Intent? data)
    {
        SetResult(Android.App.Result.Ok, data);
        Finish();
    }

    public override void Finish()
    {
        base.Finish();
        if (OperatingSystem.IsAndroidVersionAtLeast(34)) OverrideActivityTransition(OverrideTransition.Close, 0, 0);
    }

    /// <summary>En-tête de feuille : icône, titre, sous-titre.</summary>
    protected LinearLayout Header(int icon, string title, string? subtitle, int? iconColor = null)
    {
        var col = Ui.V(this, 4);
        var ic = Ui.Icon(this, icon, 32, iconColor ?? Ui.Primary(this));
        col.AddView(ic);
        col.AddView(Ui.Margins(Ui.Headline(this, title), this, 0, 12, 0, 0));
        if (!string.IsNullOrEmpty(subtitle)) col.AddView(Ui.Body(this, subtitle, muted: true));
        return col;
    }
}
