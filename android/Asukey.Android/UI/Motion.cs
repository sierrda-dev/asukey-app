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
}
