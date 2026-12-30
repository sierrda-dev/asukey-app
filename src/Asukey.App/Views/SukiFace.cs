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
internal enum Mood { Calm, Curious, Worried, Focused, Away, Wink, Happy, Asleep, Waking, Surprised }

/// <summary>
/// Suki (1.0.1) : la serrure d'asukey en noir et blanc, deux petits yeux et un filet entre la tête et le corps. Ni bouche ni mouvement : seule la forme des
/// yeux change selon son humeur. Dessin de 34 × 46,5 mis à l'échelle. Dans une pilule
/// elle a la couleur du texte ; <c>bare</c>, posée sur la page, celle de la pilule. Le logo, lui, n'a jamais d'yeux.
/// </summary>
internal sealed partial class SukiFace : Grid
{
    private const double Wide = 34, Tall = 46.5;

    private readonly Canvas _canvas = new() { Width = Wide, Height = Tall };
    private readonly bool _bare;
    private Mood? _mood;

    public SukiFace(double width, Mood mood, bool bare = false)
    {
        _bare = bare;
        Resize(width);
        Children.Add(new Viewbox { Child = _canvas }); IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw); // décor : le texte à côté dit tout
        Set(mood);
    }

    public void Resize(double width) { Width = width; Height = HeightOf(width); }

    public static double HeightOf(double width) => width * Tall / Wide;

    public void Set(Mood mood)
    {
        if (mood == _mood) return;
        _mood = mood;
        _canvas.Children.Clear();
        var (skin, ink) = _bare && !Theme.HighContrast ? (Theme.PillFill, Theme.PillInk) : (Theme.PillInk, Theme.PillFill);
        _canvas.Children.Add(new Path { Fill = skin, Data = Body() });
        Place(new Ellipse { Width = 30, Height = 30, Fill = skin }, 2, 0);
        foreach (var side in new[] { -1, 1 }) Eye(mood, side, ink);
    }

    /// <summary>Un œil, à gauche (-1) ou à droite (1) : une pastille debout, un trait ou un arc.</summary>
    private void Eye(Mood mood, int side, Brush ink)
    {
        const double cy = 15;
        // Un secret vient d'être copié : elle regarde de côté.
        var cx = 17 + 5.4 * side + (mood == Mood.Away ? 3.6 : 0);
        if (mood == Mood.Happy || mood == Mood.Wink && side > 0) Line(ink, new(cx - 2.9, cy + 1.3), new(cx, cy - 3.8), new(cx + 2.9, cy + 1.3));
        else if (mood == Mood.Worried) Line(ink, new(cx - 2.5, cy - 1.75 * side), new(cx, cy), new(cx + 2.5, cy + 1.75 * side));
        else if (mood == Mood.Asleep) Line(ink, new(cx - 2.7, cy + 0.5), new(cx, cy + 0.5), new(cx + 2.7, cy + 0.5));
        else
        {
            var tall = mood switch { Mood.Curious or Mood.Surprised => 8.4, Mood.Focused or Mood.Waking => 4.1, _ => 6.75 };
            Place(new Rectangle { Width = 4.1, Height = tall, RadiusX = 2.05, RadiusY = 2.05, Fill = ink }, cx - 2.05, cy - tall / 2);
        }
    }

    /* ================= Tracés ================= */

    /// <summary>Le bas de la serrure, mêmes mesures que le logo ; son haut suit la tête, à 1,8 d'elle.</summary>
    private static PathGeometry Body()
    {
        var round = new Size(2.4, 2.4);
        return Figure(new(8.69, 29.6), closed: true, new ArcSegment { Point = new(25.31, 29.6), Size = new Size(16.8, 16.8), SweepDirection = SweepDirection.Counterclockwise },
            new LineSegment { Point = new(28.6, 43.6) }, new ArcSegment { Point = new(26.2, 46.5), Size = round, SweepDirection = SweepDirection.Clockwise },
            new LineSegment { Point = new(7.8, 46.5) }, new ArcSegment { Point = new(5.4, 43.6), Size = round, SweepDirection = SweepDirection.Clockwise });
    }

    private static PathGeometry Figure(Point from, bool closed, params PathSegment[] parts)
    {
        var figure = new PathFigure { StartPoint = from, IsClosed = closed };
        foreach (var part in parts) figure.Segments.Add(part);
        return new PathGeometry { Figures = { figure } };
    }

    private void Line(Brush ink, Point from, Point bend, Point to) => _canvas.Children.Add(new Path
    {
        Stroke = ink, StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Data = Figure(from, closed: false, new QuadraticBezierSegment { Point1 = bend, Point2 = to }),
    });

    private void Place(FrameworkElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); _canvas.Children.Add(e); }
}

/// <summary>
/// Pilule que Suki porte (1.0.1) : elle est dedans, à gauche. Un clic sur elle la replie (<see cref="Fold"/>). Sans elle
/// (<see cref="Wear"/> avec null), c'est une pilule simple.
/// </summary>
internal sealed partial class SukiPill : Grid
{
    private const double Reach = 8; // la zone à cliquer dépasse un peu son dessin

    public Border Pill { get; } = new() { BorderThickness = new Thickness(1) };
    public SukiFace? Face { get; private set; }
    /// <summary>Ce que fait un clic sur elle. À donner avant <see cref="Wear"/>.</summary>
    public Action? Fold { get; set; }
    /// <summary>Toute la pilule la replie, ou seulement son dessin.</summary>
    public bool FoldAnywhere { get; set; } = true;
    private FrameworkElement? _holder;
    private double _left;

    public SukiPill()
    {
        Tint(); Children.Add(Pill);
        // Toute la pilule la replie, pas seulement son dessin (1.0.1) ; ses boutons gardent leur action.
        Pill.Tapped += (_, e) =>
        {
            if (!FoldAnywhere || Fold == null || Face == null || e.Handled) return;
            for (var d = e.OriginalSource as DependencyObject; d != null && !ReferenceEquals(d, Pill); d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
                if (d is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase) return;
            e.Handled = true; Fold();
        };
    }

    /// <summary>Couleurs du thème ; à rappeler quand l'apparence change.</summary>
    public void Tint() { Pill.Background = Theme.PillFill; Pill.BorderBrush = Theme.PillLine; }

    /// <summary>Place à laisser à gauche dans la pilule pour que le texte commence après elle.</summary>
    public double Room => Face == null ? 0 : _left + Face.Width + 16;

    /// <summary>La pose à <paramref name="left"/> px du bord gauche, ou la retire. <paramref name="top"/> : du haut ; sinon au milieu.</summary>
    public SukiFace? Wear(Mood? mood, double width, double left = 20, double? top = null)
    {
        if (_holder != null) Children.Remove(_holder);
        Face = null; _holder = null;
        if (mood is not { } m) return null;
        Face = new SukiFace(width, m);
        if (Fold is { } fold)
        {
            var b = new Button { Content = Face, Padding = new Thickness(Reach), MinWidth = 0, MinHeight = 0, BorderThickness = new Thickness(0), CornerRadius = Theme.RadiusControl, RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark };
            Ui.Paint(b, Theme.Transparent, Theme.PillHover, Theme.PillInk);
            AutomationProperties.SetName(b, Asukey.Core.L10n.Strings.T("Replier Suki")); ToolTipService.SetToolTip(b, Asukey.Core.L10n.Strings.T("Replier Suki"));
            b.Click += (_, _) => fold();
            _holder = b;
        }
        else _holder = new Grid { Padding = new Thickness(Reach), Children = { Face }, IsHitTestVisible = false };
        _holder.HorizontalAlignment = HorizontalAlignment.Left;
        _holder.VerticalAlignment = top == null ? VerticalAlignment.Center : VerticalAlignment.Top;
        Children.Add(_holder);
        _top = top ?? 0;
        Fit(width, left);
        return Face;
    }

    private double _top;

    public void Fit(double width, double left)
    {
        if (Face == null || _holder == null) return;
        _left = left;
        Face.Resize(width);
        _holder.Margin = new Thickness(left - Reach, _holder.VerticalAlignment == VerticalAlignment.Top ? _top - Reach : 0, 0, 0);
    }
}
