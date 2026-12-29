using System.Numerics;
using Asukey.App.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Asukey.App.Views;

/// <summary>Expressions de Suki.</summary>
internal enum Mood { Calm, Curious, Worried, Focused, Away, Wink, Happy, Asleep, Peek, Waking, Surprised }

/// <summary>
/// Suki (1.0.1, la même que sur iPhone et iPad) : deux gros yeux ronds et une bouche avec une dent, dans un dessin de 120 de
/// large mis à l'échelle. Dans une pilule noire, la pilule est son corps et ses yeux dépassent du bord (<see cref="SukiPill"/>) ;
/// <c>whole</c> : elle est là en entier, avec son corps et ses pieds. En sombre tout s'inverse, ses yeux sont cerclés de noir.
/// Elle cligne une fois quand son expression change, et ses yeux suivent la souris (<see cref="FollowMouse"/>) : rien en boucle.
/// </summary>
internal sealed partial class SukiFace : Grid
{
    private const double Wide = 120, Tall = 104, Short = 88;

    /// <summary>Du haut du dessin au bord de la pilule d'où elle regarde ; ce qui en dépasse vraiment.</summary>
    public static double Edge(double width) => width * 24.7 / Wide;
    public static double Overhang(double width) => width * 14.7 / Wide;

    private readonly bool _whole, _left;
    private readonly Canvas _canvas;
    private readonly List<Canvas> _eyes = [];   // les deux yeux, pour cligner
    private readonly List<Canvas> _pupils = []; // celles qui peuvent suivre la souris
    private Mood? _mood;
    private Point _gaze;

    /// <param name="left">Curieuse, elle regarde vers la gauche : la page, quand elle est en bas à droite.</param>
    public SukiFace(double width, Mood mood, bool whole = false, bool left = false)
    {
        _whole = whole; _left = left;
        _canvas = new Canvas { Width = Wide, Height = whole ? Tall : Short };
        Resize(width);
        Children.Add(new Viewbox { Child = _canvas }); IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw); // décor : le texte à côté dit tout
        Set(mood);
        Loaded += (_, _) => { Mouse -= OnMouse; Mouse += OnMouse; };
        Unloaded += (_, _) => Mouse -= OnMouse;
    }

    public void Resize(double width) { Width = width; Height = HeightOf(width, _whole); }

    public static double HeightOf(double width, bool whole) => width * (whole ? Tall : Short) / Wide;

    public void Set(Mood mood)
    {
        if (mood == _mood) return;
        var first = _mood == null;
        _mood = mood;
        _canvas.Children.Clear(); _eyes.Clear(); _pupils.Clear();
        if (_whole) Body(mood == Mood.Happy);
        foreach (var side in new[] { -1, 1 }) Disc(_canvas, 60 + 19 * side, 30, 20, Theme.PillFill);
        foreach (var side in new[] { -1, 1 }) Eye(mood, side);
        Mouth(mood);
        if (!first) Blink();
    }

    /* ================= Corps ================= */

    private void Body(bool raised)
    {
        var body = new Rectangle { Width = 104, Height = 58, RadiusX = 29, RadiusY = 29, Fill = Theme.PillFill };
        Place(_canvas, body, 8, 34);
        foreach (var x in new[] { 30, 66 }) Place(_canvas, new Ellipse { Width = 24, Height = 12, Fill = Theme.PillFill }, x, 87);
        if (!raised) return;
        Line(_canvas, Theme.PillFill, 8, new(12, 58), Quad(2, 50, 4, 36));
        Line(_canvas, Theme.PillFill, 8, new(108, 58), Quad(118, 50, 116, 36));
    }

    /* ================= Yeux ================= */

    private void Eye(Mood mood, int side)
    {
        var eye = new Canvas { Width = 40, Height = 40 };
        Place(_canvas, eye, 40 + 19 * side, 9);
        _eyes.Add(eye);
        var laughing = mood == Mood.Happy || (mood == Mood.Wink && side > 0);
        var asleep = mood == Mood.Asleep || (mood == Mood.Peek && side < 0);
        if (laughing) Line(eye, Theme.PillInk, 4.2, new(8.4, 25.4), Quad(20, 7.6, 31.6, 25.4));
        else if (asleep) Line(eye, Theme.PillInk, 4.2, new(8.4, 20), Quad(20, 32.4, 31.6, 20));
        else Open(eye, mood, side);
    }

    /// <summary>Un œil ouvert : le blanc, la pupille et son reflet, et la paupière de certaines expressions.</summary>
    private void Open(Canvas eye, Mood mood, int side)
    {
        double r = mood == Mood.Surprised ? 17 : 15.5, pupil = r * mood switch { Mood.Surprised => 0.3, Mood.Worried => 0.42, _ => 0.54 };
        double ring = Theme.Dark || Theme.HighContrast ? 3 : 0;
        var (dx, dy) = mood switch
        {
            Mood.Curious => (_left ? -0.28 : 0.28, -0.36),
            Mood.Away => (_left ? 0.42 : -0.42, -0.12), // loin de ce qu'elle a à côté d'elle
            Mood.Worried => (0, 0.2), Mood.Focused or Mood.Waking => (0, 0.3), Mood.Surprised => (0, 0), _ => (-0.12 * side, 0.1),
        };
        Disc(eye, 20, 20, r + ring / 2, Theme.White, ring);
        var look = new Canvas { Width = 40, Height = 40 };
        Disc(look, 20 + dx * r, 20 + dy * r, pupil, Theme.Black);
        Disc(look, 20 + dx * r + pupil * 0.35, 20 + dy * r - pupil * 0.38, pupil * 0.3, Theme.White);
        eye.Children.Add(look);
        if (mood is Mood.Calm or Mood.Curious or Mood.Peek or Mood.Wink)
        {
            _pupils.Add(look);
            if (Motion.Enabled) look.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(140) };
            Turn(look);
        }
        if (mood is Mood.Worried or Mood.Focused or Mood.Waking) Lid(eye, mood, side, r, ring);
    }

    /// <summary>Paupière : à plat quand elle se concentre ou s'éveille, tombante vers l'extérieur quand elle s'inquiète.</summary>
    private static void Lid(Canvas eye, Mood mood, int side, double r, double ring)
    {
        double low = 20 - r * 0.05, high = 20 - r * 0.85, big = r + 1.6;
        var (left, right) = mood switch { Mood.Focused => (20 - r * 0.25, 20 - r * 0.25), Mood.Waking => (22.0, 22.0), _ => side < 0 ? (low, high) : (high, low) };
        // Le morceau du rond au-dessus de la ligne qui va du bord gauche (left) au bord droit (right).
        double slope = (right - left) / 42, at0 = left + 21 * slope - 20;           // hauteur de la ligne au centre de l'œil
        double a = 1 + slope * slope, b = slope * at0, c = at0 * at0 - big * big, d = Math.Sqrt(Math.Max(0, b * b - a * c));
        Point On(double x) => new(20 + x, 20 + at0 + slope * x);
        Point from = On((-b - d) / a), to = On((-b + d) / a);
        eye.Children.Add(new Path
        {
            Fill = Theme.PillFill, Stroke = ring > 0 ? Theme.Black : null, StrokeThickness = ring, StrokeLineJoin = PenLineJoin.Round,
            Data = Figure(from, closed: true, new ArcSegment { Point = to, Size = new Size(big, big), SweepDirection = SweepDirection.Clockwise, IsLargeArc = at0 > 0 }),
        });
    }

    /* ================= Bouche ================= */

    private void Mouth(Mood mood)
    {
        var ink = Theme.PillInk;
        switch (mood)
        {
            case Mood.Happy:
                Fill(ink, new(42, 61), new LineSegment { Point = new(78, 61) }, Quad(76, 77, 60, 77), Quad(44, 77, 42, 61));
                // La langue suit le bas de la bouche.
                Fill(Tongue, new(49.4, 74.4), new ArcSegment { Point = new(70.6, 74.4), Size = new Size(12.6, 6.5), SweepDirection = SweepDirection.Clockwise }, Quad(66.4, 77, 60, 77), Quad(53.6, 77, 49.4, 74.4));
                break;
            case Mood.Worried: Line(_canvas, ink, 3.6, new(42, 65), Quad(46.5, 60, 51, 65), Quad(55.5, 70, 60, 65), Quad(64.5, 60, 69, 65), Quad(73.5, 70, 78, 65)); break;
            case Mood.Surprised: Place(_canvas, new Ellipse { Width = 10, Height = 13, Fill = ink }, 55, 58.5); break;
            case Mood.Asleep or Mood.Peek or Mood.Waking: Disc(_canvas, 60, 65, 3.4, ink); break;
            case Mood.Focused: Line(_canvas, ink, 3.6, new(49, 65), new LineSegment { Point = new(71, 65) }); break;
            default:
                Line(_canvas, ink, 3.6, new(42, 61), Quad(60, 76, 78, 61));
                Place(_canvas, new Border { Width = 8, Height = 8, Background = ink, CornerRadius = new CornerRadius(0, 0, 2.5, 2.5) }, 62.9, 67.7); // sa dent
                break;
        }
    }

    private static readonly Windows.UI.Color TonguePink = Windows.UI.Color.FromArgb(0xFF, 0xFF, 0x7A, 0x9A);
    private static Brush Tongue => new SolidColorBrush(TonguePink);

    /* ================= Regard ================= */

    private static event Action<UIElement, Point?>? Mouse;

    /// <summary>Dans la fenêtre dont <paramref name="root"/> est la racine, les Suki éveillées suivent la souris des yeux.</summary>
    public static void FollowMouse(UIElement root)
    {
        root.AddHandler(PointerMovedEvent, new PointerEventHandler((_, e) => Mouse?.Invoke(root, e.GetCurrentPoint(null).Position)), handledEventsToo: true);
        root.AddHandler(PointerExitedEvent, new PointerEventHandler((_, e) => { if (ReferenceEquals(e.OriginalSource, root)) Mouse?.Invoke(root, null); }), handledEventsToo: true);
    }

    private void OnMouse(UIElement root, Point? at) { if (_pupils.Count > 0 && ReferenceEquals(root.XamlRoot, XamlRoot)) LookAt(at); }

    /// <summary>Ses yeux suivent ce point de la fenêtre ; null : ils reviennent à leur place.</summary>
    private void LookAt(Point? window)
    {
        if (ActualWidth <= 0 || !IsLoaded) return;
        var gaze = new Point(0, 0);
        if (window is { } p && Motion.Enabled)
        {
            var at = TransformToVisual(null).TransformPoint(new Point(ActualWidth / 2, Edge(ActualWidth)));
            double x = p.X - at.X, y = p.Y - at.Y, far = Math.Sqrt(x * x + y * y);
            // À peine quand la souris est sur elle, à fond à partir de 260 px.
            if (far > 1) { var pull = 4.6 * Math.Min(1, far / 260); gaze = new Point(Math.Round(x / far * pull, 1), Math.Round(y / far * pull, 1)); }
        }
        if (gaze == _gaze) return;
        _gaze = gaze;
        foreach (var look in _pupils) Turn(look);
    }

    private void Turn(Canvas look) => look.Translation = new Vector3((float)_gaze.X, (float)_gaze.Y, 0);

    private void Blink()
    {
        if (!Motion.Enabled) return;
        try
        {
            foreach (var eye in _eyes)
            {
                var visual = ElementCompositionPreview.GetElementVisual(eye);
                visual.CenterPoint = new Vector3(20, 20, 0);
                var open = visual.Compositor.CreateVector3KeyFrameAnimation();
                open.InsertKeyFrame(0f, new Vector3(1, 0.1f, 1)); open.InsertKeyFrame(1f, Vector3.One);
                open.Duration = TimeSpan.FromMilliseconds(180);
                visual.StartAnimation("Scale", open);
            }
        }
        catch (Exception e) { Diagnostics.Log("Suki : " + e.Message); }
    }

    /* ================= Tracés ================= */

    private static QuadraticBezierSegment Quad(double cx, double cy, double x, double y) => new() { Point1 = new Point(cx, cy), Point2 = new Point(x, y) };

    private static PathGeometry Figure(Point from, bool closed, params PathSegment[] parts)
    {
        var figure = new PathFigure { StartPoint = from, IsClosed = closed };
        foreach (var part in parts) figure.Segments.Add(part);
        return new PathGeometry { Figures = { figure } };
    }

    private static void Line(Canvas on, Brush ink, double thick, Point from, params PathSegment[] parts) => on.Children.Add(new Path
    {
        Stroke = ink, StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Data = Figure(from, closed: false, parts),
    });

    private void Fill(Brush brush, Point from, params PathSegment[] parts) => _canvas.Children.Add(new Path { Fill = brush, Data = Figure(from, closed: true, parts) });

    private static void Disc(Canvas on, double x, double y, double r, Brush fill, double ring = 0) =>
        Place(on, new Ellipse { Width = 2 * r, Height = 2 * r, Fill = fill, Stroke = ring > 0 ? Theme.Black : null, StrokeThickness = ring }, x - r, y - r);

    private static void Place(Canvas on, FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); on.Children.Add(e); }
}

/// <summary>
/// Pilule d'où Suki regarde (1.0.1) : la pilule est son corps, ses yeux dépassent du bord du haut. Sans elle
/// (<see cref="Wear"/> avec null), c'est une pilule simple, sans place perdue au-dessus.
/// </summary>
internal sealed partial class SukiPill : Grid
{
    public Border Pill { get; } = new() { BorderThickness = new Thickness(1) };
    public SukiFace? Face { get; private set; }
    private double _left;

    public SukiPill() { Tint(); Children.Add(Pill); }

    /// <summary>Couleurs du thème ; à rappeler quand l'apparence change.</summary>
    public void Tint() { Pill.Background = Theme.PillFill; Pill.BorderBrush = Theme.PillLine; }

    /// <summary>Place à laisser à gauche dans la pilule pour que le texte commence après son visage.</summary>
    public double Room => Face == null ? 0 : _left + Face.Width * 0.92;

    /// <summary>Lui met un visage à <paramref name="left"/> px du bord gauche, ou le retire.</summary>
    public SukiFace? Wear(Mood? mood, double width, double left = 8)
    {
        if (Face != null) Children.Remove(Face);
        Face = null; Pill.Margin = default;
        if (mood is not { } m) return null;
        Face = new SukiFace(width, m) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        Children.Add(Face);
        Fit(width, left);
        return Face;
    }

    public void Fit(double width, double left)
    {
        if (Face == null) return;
        _left = left;
        Face.Resize(width);
        Face.Margin = new Thickness(left, SukiFace.Overhang(width) - SukiFace.Edge(width), 0, 0);
        Pill.Margin = new Thickness(0, SukiFace.Overhang(width), 0, 0);
    }
}
