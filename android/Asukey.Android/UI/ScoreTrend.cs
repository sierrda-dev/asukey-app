using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views.Animations;

namespace Asukey.Droid.UI;

/// <summary>
/// Courbe du score de la Sentinelle sur les derniers jours (un point par jour où l'app a calculé le score), dans
/// l'esprit des graphiques de Google Health : trait lissé, aire en dégradé, dernier point marqué. La courbe se
/// dessine de gauche à droite à l'arrivée sur l'onglet. On la parcourt du doigt (Google Health 5.14) : un repère
/// suit le doigt, le point le plus proche est mis en avant et <see cref="Scrubbed"/> donne son rang (null au lâcher).
/// </summary>
sealed class ScoreTrend : Android.Views.View
{
    readonly IReadOnlyList<(DateTime Day, int Score)> points;
    readonly DateTime first;
    readonly double span;
    float progress;
    ValueAnimator? anim;
    readonly Paint line = new(PaintFlags.AntiAlias), fill = new(PaintFlags.AntiAlias), dot = new(PaintFlags.AntiAlias),
        ring = new(PaintFlags.AntiAlias), grid = new(PaintFlags.AntiAlias);
    readonly Android.Graphics.Path path = new(), area = new();
    readonly int lo, hi;
    int shaderFor = -1;
    /// <summary>Point montré pendant le glissement du doigt ; null = aucun (dernier point marqué).</summary>
    int? selected;
    readonly Paint cursor = new(PaintFlags.AntiAlias);

    /// <summary>Rang du point sous le doigt, ou null quand le doigt se lève.</summary>
    public event Action<int?>? Scrubbed;

    /// <param name="animate">True à l'arrivée sur l'onglet : la courbe se trace ; sinon elle est déjà là.</param>
    public ScoreTrend(Context c, IReadOnlyList<(DateTime Day, int Score)> points, bool animate) : base(c)
    {
        this.points = points;
        first = points[0].Day;
        span = Math.Max(1, (points[^1].Day - first).TotalDays);
        // Échelle resserrée autour des valeurs (par dizaines), pour qu'un progrès de quelques points se voie.
        lo = Math.Max(0, (points.Min(p => p.Score) - 5) / 10 * 10);
        hi = Math.Min(100, (points.Max(p => p.Score) + 14) / 10 * 10);
        if (hi - lo < 20) { if (lo >= 20) lo -= 20 - (hi - lo); else hi = lo + 20; }
        progress = animate && !Ui.ReduceMotion(c) ? 0f : 1f;
        var primary = Ui.Primary(c);
        line.SetStyle(Paint.Style.Stroke);
        line.StrokeWidth = Ui.Dp(c, 3);
        line.StrokeCap = Paint.Cap.Round;
        line.StrokeJoin = Paint.Join.Round;
        line.Color = new Color(primary);
        dot.Color = new Color(primary);
        ring.Color = new Color(Ui.Raised(c));
        grid.SetStyle(Paint.Style.Stroke);
        grid.StrokeWidth = Math.Max(1f, Ui.Dp(c, 1) / 2f);
        grid.Color = new Color(Ui.WithAlpha(Ui.Muted(c), 0x30));
        grid.SetPathEffect(new DashPathEffect([Ui.Dp(c, 4), Ui.Dp(c, 4)], 0));
        cursor.SetStyle(Paint.Style.Stroke);
        cursor.StrokeWidth = Math.Max(1f, Ui.Dp(c, 1));
        cursor.Color = new Color(Ui.WithAlpha(Ui.OnSurface(c), 0x66));
        cursor.SetPathEffect(new DashPathEffect([Ui.Dp(c, 3), Ui.Dp(c, 3)], 0));
        ImportantForAccessibility = Android.Views.ImportantForAccessibility.No; // la carte porte la description
    }

    float Pad => Ui.Dp(Context!, 8);
    float XOf(int i) => points.Count == 1 ? Width - Pad : Pad + (float)((points[i].Day - first).TotalDays / span) * (Width - 2 * Pad);

    public override bool OnTouchEvent(Android.Views.MotionEvent? e)
    {
        if (e == null || points.Count == 0) return false;
        switch (e.ActionMasked)
        {
            case Android.Views.MotionEventActions.Down:
            case Android.Views.MotionEventActions.Move:
                // Le glissement horizontal appartient à la courbe, pas au défilement de la page.
                Parent?.RequestDisallowInterceptTouchEvent(true);
                var best = 0;
                for (var i = 1; i < points.Count; i++)
                    if (Math.Abs(XOf(i) - e.GetX()) < Math.Abs(XOf(best) - e.GetX())) best = i;
                if (selected != best)
                {
                    selected = best;
                    PerformHapticFeedback(Android.Views.FeedbackConstants.ClockTick);
                    Scrubbed?.Invoke(best);
                    Invalidate();
                }
                return true;
            case Android.Views.MotionEventActions.Up:
            case Android.Views.MotionEventActions.Cancel:
                Parent?.RequestDisallowInterceptTouchEvent(false);
                selected = null;
                Scrubbed?.Invoke(null);
                Invalidate();
                return true;
        }
        return base.OnTouchEvent(e);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        => SetMeasuredDimension(GetDefaultSize(SuggestedMinimumWidth, widthMeasureSpec), Ui.Dp(Context!, 120));

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (progress >= 1f || anim != null) return;
        anim = ValueAnimator.OfFloat(0f, 1f)!;
        anim.SetDuration(900);
        anim.StartDelay = 200;
        anim.SetInterpolator(new PathInterpolator(0.2f, 0f, 0f, 1f));
        anim.Update += (_, e) =>
        {
            if (e.Animation?.AnimatedValue is Java.Lang.Number n) { progress = n.FloatValue(); Invalidate(); }
        };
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
        float pad = Ui.Dp(Context!, 8), w = Width - 2 * pad, h = Height - 2 * pad;
        float X(DateTime d) => pad + (float)((d - first).TotalDays / span) * w;
        float Y(int s) => pad + h - (s - lo) / (float)(hi - lo) * h;

        // Repères : haut et bas de l'échelle.
        canvas.DrawLine(pad, Y(hi), pad + w, Y(hi), grid);
        canvas.DrawLine(pad, Y(lo), pad + w, Y(lo), grid);

        path.Reset();
        if (points.Count == 1) path.MoveTo(pad, Y(points[0].Score));
        else path.MoveTo(X(points[0].Day), Y(points[0].Score));
        for (var i = 1; i < points.Count; i++)
        {
            // Courbe de Bézier à mi-chemin : trait lissé sans dépasser les valeurs réelles.
            float x0 = X(points[i - 1].Day), y0 = Y(points[i - 1].Score), x1 = X(points[i].Day), y1 = Y(points[i].Score), mx = (x0 + x1) / 2f;
            path.CubicTo(mx, y0, mx, y1, x1, y1);
        }
        if (points.Count == 1) path.LineTo(pad + w, Y(points[0].Score));

        if (shaderFor != Height)
        {
            var c = Ui.Primary(Context!);
            // Couleurs passées en Color, pas en int : en C#, un int choisit la surcharge « long » (ColorLong, API 29) ;
            // Android lit alors les 6 bits bas du bleu comme un identifiant d'espace colorimétrique et lève
            // IllegalArgumentException (« Invalid ID ») au premier dessin : la Sentinelle plantait à l'ouverture.
            fill.SetShader(new LinearGradient(0, pad, 0, Height, new Color(Ui.WithAlpha(c, 0x44)), new Color(Ui.WithAlpha(c, 0x00)), Shader.TileMode.Clamp!));
            shaderFor = Height;
        }
        area.Set(path);
        area.LineTo(points.Count == 1 ? pad + w : X(points[^1].Day), Height);
        area.LineTo(points.Count == 1 ? pad : X(points[0].Day), Height);
        area.Close();

        canvas.Save();
        canvas.ClipRect(0, 0, pad + w * progress + line.StrokeWidth, Height);
        canvas.DrawPath(area, fill);
        canvas.DrawPath(path, line);
        canvas.Restore();

        if (selected is { } sel)
        {
            var sx = XOf(sel);
            canvas.DrawLine(sx, 0, sx, Height, cursor);
            float sy = Y(points[sel].Score);
            canvas.DrawCircle(sx, sy, Ui.Dp(Context!, 8), ring);
            canvas.DrawCircle(sx, sy, Ui.Dp(Context!, 5.5f), dot);
        }
        else if (progress >= 0.98f)
        {
            float lx = points.Count == 1 ? pad + w : X(points[^1].Day), ly = Y(points[^1].Score);
            canvas.DrawCircle(lx, ly, Ui.Dp(Context!, 7), ring);
            canvas.DrawCircle(lx, ly, Ui.Dp(Context!, 4.5f), dot);
        }
    }
}
