using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using AndroidX.Core.Content.Resources;
using Asukey.Core.Model;
using Asukey.Core.Security;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Objectif de la semaine de la Sentinelle (0.4.15, l'objectif hebdomadaire de Google Health) : réparer 3 alertes
/// (compromis, réutilisés, faibles) d'ici dimanche. Une alerte compte comme réparée quand l'élément, toujours dans le
/// coffre, sort des alertes : par le parcours « Réparer » ou par une modification faite ailleurs. Tout repart le lundi.
/// </summary>
static class WeeklyGoal
{
    const int Target = 3;

    static string WeekKey(DateTime d) => $"{System.Globalization.ISOWeek.GetYear(d)}-W{System.Globalization.ISOWeek.GetWeekOfYear(d):00}";

    /// <summary>Met à jour les alertes vues et réparées de la semaine ; renvoie (réparées, objectif), objectif 0 = rien à viser.</summary>
    public static (int Fixed, int Goal) Update(WatchtowerReport r, Func<string, VaultItem?> get)
    {
        var p = App.Prefs;
        var current = r.Weak.Union(r.Reused).Union(r.Breached).ToHashSet(StringComparer.Ordinal);
        var key = WeekKey(DateTime.Today);
        var changed = false;
        if (p.WeekKey != key)
        {
            p.WeekKey = key;
            p.WeekSeen = [.. current];
            p.WeekFixed = [];
            changed = true;
        }
        else
        {
            var seen = p.WeekSeen ??= [];
            var done = p.WeekFixed ??= [];
            foreach (var id in seen.Where(id => !current.Contains(id) && !done.Contains(id) && get(id) is { DeletedAt: null }).ToList())
            {
                done.Add(id);
                changed = true;
            }
            foreach (var id in current.Where(id => !seen.Contains(id)).ToList())
            {
                seen.Add(id);
                changed = true;
            }
        }
        if (changed) App.SavePrefs();
        var fixedCount = p.WeekFixed?.Count ?? 0;
        return (fixedCount, Math.Min(Target, Math.Max(fixedCount, p.WeekSeen?.Count ?? 0)));
    }

    /// <summary>Carte : anneau de progression, objectif et prochain élément proposé (null quand il n'y a rien à viser).</summary>
    public static View? Card(Context c, WatchtowerReport r, Func<string, VaultItem?> get, RepairStep? next, bool animate, Action repair)
    {
        var (done, goal) = Update(r, get);
        if (goal == 0) return null;
        var reached = done >= goal;
        var ring = new GoalRing(c, Math.Min(done, goal), goal, animate);
        ring.LayoutParameters = new Android.Widget.LinearLayout.LayoutParams(Ui.Dp(c, 84), Ui.Dp(c, 84));

        var label = Ui.Label(c, T("Objectif de la semaine"));
        var title = Ui.Title(c, reached ? T("Objectif atteint, bravo !") : goal == 1 ? T("1 réparation d'ici dimanche") : T("{0} réparations d'ici dimanche", goal));
        var col = Ui.V(c, 4, label, title);
        if (!reached && next is { } n && get(n.Id) is { } it)
        {
            var why = n.Kind switch { "breached" => T("mot de passe compromis"), "reused" => T("mot de passe réutilisé"), _ => T("mot de passe faible") };
            col.AddView(Ui.Small(c, T("Prochaine : {0}, {1}", it.Title, why)));
            var btn = Ui.Button(c, T("Réparer"), ButtonKind.Filled, Resource.Drawable.ms_restart_alt, repair);
            btn.LayoutParameters = new Android.Widget.LinearLayout.LayoutParams(Ui.Wrap, Ui.Wrap) { TopMargin = Ui.Dp(c, 4) };
            col.AddView(btn);
        }
        else if (reached)
            col.AddView(Ui.Small(c, T("Tu peux continuer : chaque réparation fait monter ton score.")));
        col.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var row = Ui.H(c, 16, ring, col);
        row.SetGravity(GravityFlags.CenterVertical);
        var card = Ui.Card(c, Ui.Pad(row, 16, 16, 16, 16), reached ? Ui.Pastel(c, Ui.Good(c)) : null, 28);
        card.ContentDescription = $"{T("Objectif de la semaine")}. {T("{0} sur {1}", done, goal)}. {title.Text}";
        return card;
    }

    /// <summary>Anneau « 2/3 » : se remplit à l'arrivée sur l'onglet.</summary>
    sealed class GoalRing : View
    {
        readonly int done, goal;
        float value;
        ValueAnimator? anim;
        readonly Paint track = new(PaintFlags.AntiAlias), arc = new(PaintFlags.AntiAlias), text = new(PaintFlags.AntiAlias);
        readonly RectF oval = new();

        public GoalRing(Context c, int done, int goal, bool animate) : base(c)
        {
            this.done = done;
            this.goal = goal;
            value = animate && !Ui.ReduceMotion(c) ? 0f : done;
            foreach (var p in new[] { track, arc }) { p.SetStyle(Paint.Style.Stroke); p.StrokeCap = Paint.Cap.Round; }
            track.Color = new Color(Ui.WithAlpha(Ui.Muted(c), Ui.Dark(c) ? 0x40 : 0x2E));
            arc.Color = new Color(done >= goal ? Ui.Good(c) : Ui.Primary(c));
            text.SetTypeface(ResourcesCompat.GetFont(c, Resource.Font.google_sans_flex_semibold));
            text.TextAlign = Paint.Align.Center;
            text.Color = new Color(Ui.OnSurface(c));
            ImportantForAccessibility = ImportantForAccessibility.No; // la carte porte la description
        }

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();
            if (value >= done || anim != null) return;
            anim = ValueAnimator.OfFloat(0f, done)!;
            anim.SetDuration(700);
            anim.StartDelay = 250;
            anim.SetInterpolator(new PathInterpolator(0.05f, 0.7f, 0.1f, 1f));
            anim.Update += (_, e) => { if (e.Animation?.AnimatedValue is Java.Lang.Number n) { value = n.FloatValue(); Invalidate(); } };
            anim.Start();
        }

        protected override void OnDetachedFromWindow()
        {
            anim?.Cancel();
            base.OnDetachedFromWindow();
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float s = Math.Min(Width, Height), stroke = s * 0.12f, r = s / 2f - stroke;
            float cx = Width / 2f, cy = Height / 2f;
            oval.Set(cx - r, cy - r, cx + r, cy + r);
            track.StrokeWidth = arc.StrokeWidth = stroke;
            canvas.DrawArc(oval, 0, 360, false, track);
            if (value > 0.01f) canvas.DrawArc(oval, -90, 360f * value / goal, false, arc);
            text.TextSize = s * 0.26f;
            canvas.DrawText($"{done}/{goal}", cx, cy + text.TextSize * 0.35f, text);
        }
    }
}
