using Android.Views;
using Android.Widget;

namespace Asukey.Droid.UI;

/// <summary>
/// Petits mouvements « vivants » repris des apps Google récentes (Google Health) : chiffres qui comptent jusqu'à
/// leur valeur, cartes qui arrivent l'une après l'autre. Tout est coupé si les animations du système le sont.
/// </summary>
static class Motion
{
    /// <summary>Le nombre monte de <paramref name="from"/> à <paramref name="to"/> (600 ms, décélération marquée).</summary>
    public static void CountUp(TextView tv, int to, int from = 0, Func<int, string>? format = null)
    {
        format ??= n => n.ToString(L10n.Culture);
        if (from == to || Ui.ReduceMotion(tv.Context!)) { tv.Text = format(to); return; }
        tv.Text = format(from);
        var anim = Android.Animation.ValueAnimator.OfInt(from, to)!;
        anim.SetDuration(600);
        anim.SetInterpolator(new Android.Views.Animations.PathInterpolator(0.05f, 0.7f, 0.1f, 1f));
        anim.Update += (_, e) =>
        {
            // AnimatedValue est un Java.Lang.Integer : un cast (int) sur Object null plante.
            if (e.Animation?.AnimatedValue is Java.Lang.Number n) tv.Text = format(n.IntValue());
        };
        // Lancé à l'affichage : sinon le compteur a fini avant que l'écran soit visible.
        tv.Post(() => { if (tv.IsAttachedToWindow) anim.Start(); });
    }

    /// <summary>
    /// Les enfants de <paramref name="col"/> apparaissent en cascade : chacun monte de 24 dp en fondu, 40 ms après
    /// le précédent (les huit premiers seulement, la suite est hors de l'écran).
    /// </summary>
    public static void Stagger(ViewGroup col)
    {
        if (Ui.ReduceMotion(col.Context!)) return;
        var lift = Ui.Dp(col.Context!, 24);
        var interp = new Android.Views.Animations.PathInterpolator(0.05f, 0.7f, 0.1f, 1f);
        for (var i = 0; i < col.ChildCount && i < 8; i++)
        {
            var v = col.GetChildAt(i)!;
            v.Animate()!.Cancel();
            v.Alpha = 0f;
            v.TranslationY = lift;
            v.Animate()!.Alpha(1f).TranslationY(0f).SetStartDelay(i * 40L).SetDuration(400).SetInterpolator(interp).Start();
        }
    }

    /// <summary>
    /// Ouverture de la recherche : le panneau de contenu monte un peu et s'éclaire (en plus du morph SearchBar → SearchView).
    /// </summary>
    public static void SearchReveal(ViewGroup content)
    {
        if (Ui.ReduceMotion(content.Context!)) return;
        var lift = Ui.Dp(content.Context!, 12);
        var interp = new Android.Views.Animations.PathInterpolator(0.05f, 0.7f, 0.1f, 1f);
        content.Animate()!.Cancel();
        content.Alpha = 0f;
        content.TranslationY = lift;
        content.Animate()!.Alpha(1f).TranslationY(0f).SetDuration(280).SetInterpolator(interp).Start();
        Stagger(content);
    }

    /// <summary>Fiche plein écran (téléphone) : glisse depuis la droite et s'éclaire, barre de navigation restante visible.</summary>
    public static void OpenSheet(View overlay, Action? shown = null)
    {
        overlay.Visibility = ViewStates.Visible;
        if (Ui.ReduceMotion(overlay.Context!)) { shown?.Invoke(); return; }
        overlay.Animate()!.Cancel();
        overlay.Alpha = 0f;
        // Post : Width est 0 avant la première mesure.
        overlay.Post(() =>
        {
            if (!overlay.IsAttachedToWindow) return;
            var shift = overlay.Width > 0 ? overlay.Width * 0.08f : Ui.Dp(overlay.Context!, 32);
            overlay.TranslationX = shift;
            overlay.Animate()!.Alpha(1f).TranslationX(0f).SetDuration(280)
                .SetInterpolator(new Android.Views.Animations.PathInterpolator(0.05f, 0.7f, 0.1f, 1f))
                .WithEndAction(shown == null ? null : new Java.Lang.Runnable(shown))!.Start();
        });
    }

    /// <summary>Referme la fiche plein écran (téléphone) puis exécute <paramref name="done"/>.</summary>
    public static void CloseSheet(View overlay, Action done)
    {
        if (Ui.ReduceMotion(overlay.Context!) || !overlay.IsAttachedToWindow)
        {
            done();
            return;
        }
        var shift = overlay.Width > 0 ? overlay.Width * 0.08f : Ui.Dp(overlay.Context!, 32);
        overlay.Animate()!.Cancel();
        overlay.Animate()!.Alpha(0f).TranslationX(shift).SetDuration(200)
            .SetInterpolator(new Android.Views.Animations.PathInterpolator(0.3f, 0f, 0.8f, 0.15f))
            .WithEndAction(new Java.Lang.Runnable(done))!.Start();
    }
}
