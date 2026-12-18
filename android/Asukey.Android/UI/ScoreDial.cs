using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using AndroidX.Core.Content.Resources;

namespace Asukey.Droid.UI;

/// <summary>
/// Cadran de la Sentinelle, repris de Windows (WatchtowerView.Gauge) : arc de 270°, graduations, arc dégradé bleu
/// jusqu'au score, repère triangulaire, score et appréciation au centre. L'aiguille part de la valeur « from »
/// et monte jusqu'au score comme un compteur de vitesse (sauf animations réduites).
/// </summary>
sealed class ScoreDial : View
{
    const float Start = 135f, Sweep = 270f;
    readonly int score;
    readonly string label;
    readonly int from;
    float value;
    ValueAnimator? anim;
    readonly Paint track = Stroke(), arc = Stroke(), tick = new(PaintFlags.AntiAlias), marker = new(PaintFlags.AntiAlias),
        big = new(PaintFlags.AntiAlias), small = new(PaintFlags.AntiAlias);
    readonly RectF oval = new();
    readonly Android.Graphics.Path tri = new();
    int gradientFor = -1;

    static Paint Stroke() => new(PaintFlags.AntiAlias) { StrokeCap = Paint.Cap.Round };

    /// <summary>Valeur affichée après l'animation : la page la reprend pour ne pas repartir de 0 à chaque mise à jour.</summary>
    public int Score => score;

    public ScoreDial(Context c, int score, string label, int from = 0) : base(c)
    {
        this.score = Math.Clamp(score, 0, 100);
        this.label = label;
        this.from = Math.Clamp(from, 0, 100);
        value = Ui.ReduceMotion(c) ? this.score : this.from;
        var dark = Ui.Dark(c);
        track.SetStyle(Paint.Style.Stroke);
        track.Color = new Color(Ui.WithAlpha(Ui.Muted(c), dark ? 0x40 : 0x2E));
        arc.SetStyle(Paint.Style.Stroke);
        tick.SetStyle(Paint.Style.Stroke);
        tick.Color = new Color(unchecked((int)0x55FFFFFF));
        marker.Color = new Color(Ui.Primary(c));
        var semibold = ResourcesCompat.GetFont(c, Resource.Font.google_sans_flex_semibold);
        big.SetTypeface(semibold); big.TextAlign = Paint.Align.Center; big.Color = new Color(Ui.OnSurface(c));
        small.SetTypeface(semibold); small.TextAlign = Paint.Align.Center; small.Color = new Color(Ui.Muted(c));
        small.LetterSpacing = 0.08f;
        ContentDescription = L10n.T("Score de sécurité : {0} sur 100, {1}", this.score, label);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        var size = ResolveSize(Ui.Dp(Context!, 200), widthMeasureSpec);
        SetMeasuredDimension(size, size);
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        if (value >= score || anim != null) return;
        anim = ValueAnimator.OfFloat(value, score)!;
        // Plus l'écart est grand, plus l'aiguille prend son temps (0,6 à 1,4 s), courbe « emphasized decelerate ».
        anim.SetDuration(600 + (long)(8 * (score - value)));
        anim.StartDelay = 120;
        anim.SetInterpolator(new PathInterpolator(0.05f, 0.7f, 0.1f, 1f));
        anim.Update += (_, e) =>
        {
            if (e.Animation?.AnimatedValue is Java.Lang.Number n) { value = n.FloatValue(); Invalidate(); }
        };
        anim.Start();
    }

    protected override void OnDetachedFromWindow()
    {
        anim?.Cancel();
        base.OnDetachedFromWindow();
    }

    static float Rad(float deg) => deg * MathF.PI / 180f;

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float s = Math.Min(Width, Height), k = s / 190f, cx = Width / 2f, cy = Height / 2f, r = 80 * k, stroke = 14 * k;
        oval.Set(cx - r, cy - r, cx + r, cy + r);
        track.StrokeWidth = stroke;
        canvas.DrawArc(oval, Start, Sweep, false, track);

        if (gradientFor != Width)
        {
            // Dégradé de Windows (bleu ciel → bleu asukey → bleu nuit) le long de l'arc. Il commence 10° avant l'arc
            // pour que le bout arrondi du début reste bleu ciel.
            const float lead = 10f;
            var g = new SweepGradient(cx, cy,
                [unchecked((int)0xFF7CC4F7), unchecked((int)0xFF7CC4F7), unchecked((int)0xFF0B6CF2), unchecked((int)0xFF2A3B8F), unchecked((int)0xFF2A3B8F)],
                [0f, lead / 360f, (lead + Sweep * 0.6f) / 360f, (lead + Sweep) / 360f, 1f]);
            var m = new Matrix();
            m.SetRotate(Start - lead, cx, cy);
            g.SetLocalMatrix(m);
            arc.SetShader(g);
            gradientFor = Width;
        }
        arc.StrokeWidth = stroke;
        if (value > 0.5f) canvas.DrawArc(oval, Start, Sweep * Math.Max(value, 1f) / 100f, false, arc);

        tick.StrokeWidth = Math.Max(1f, k);
        for (var i = 0; i <= 30; i++)
        {
            var a = Rad(Start + Sweep * i / 30f);
            canvas.DrawLine(cx + (r - 3 * k) * MathF.Cos(a), cy + (r - 3 * k) * MathF.Sin(a),
                cx + (r + 3 * k) * MathF.Cos(a), cy + (r + 3 * k) * MathF.Sin(a), tick);
        }

        var d = Start + Sweep * value / 100f;
        float tipR = r - 16 * k, baseR = r - 30 * k;
        tri.Reset();
        tri.MoveTo(cx + tipR * MathF.Cos(Rad(d)), cy + tipR * MathF.Sin(Rad(d)));
        tri.LineTo(cx + baseR * MathF.Cos(Rad(d - 6)), cy + baseR * MathF.Sin(Rad(d - 6)));
        tri.LineTo(cx + baseR * MathF.Cos(Rad(d + 6)), cy + baseR * MathF.Sin(Rad(d + 6)));
        tri.Close();
        canvas.DrawPath(tri, marker);

        big.TextSize = 44 * k;
        small.TextSize = 11 * k;
        var shown = ((int)MathF.Round(value)).ToString(L10n.Culture);
        canvas.DrawText(shown, cx, cy + 10 * k, big);
        canvas.DrawText(label, cx, cy + 32 * k, small);
    }
}
