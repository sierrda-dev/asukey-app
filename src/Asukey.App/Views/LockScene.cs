using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Asukey.App.Views;

/// <summary>
/// En tête de l'écran de verrouillage (1.0.0) : Suki dort derrière la photo du profil (ou derrière le logo). Une vague
/// entoure la photo pendant la saisie du mot de passe. Au déverrouillage, Suki ouvre les yeux, se redresse et sourit ;
/// après une erreur, elle ouvre un œil et se rendort. Rien ne tourne en boucle, et rien ne dépend du nombre de
/// caractères saisis. Sans Suki (Réglages › Apparence), il reste la photo et la vague.
/// </summary>
internal sealed partial class LockScene : Grid
{
    private const double Photo = 96, SukiWidth = 174, SukiHeight = 106, Peak = 62; // Peak : ce qui dépasse au-dessus de la photo
    private const double WakeRise = -22, FaceUp = -25, FaceDown = -3; // visage : haut quand le menton est caché par la photo

    private readonly SukiFace? _face;
    private readonly Border? _body;
    private readonly CompositeTransform _pose = new() { Rotation = -4 };
    private readonly TranslateTransform _look = new() { Y = FaceUp };
    private readonly CompositeTransform _photoScale = new();
    private readonly LockWave _wave;
    private bool _typed, _checking, _failing, _awake;
    private int _sleep; // un nouvel évènement annule le retour au sommeil prévu

    /// <param name="photo">Photo ou logo, carré de 96 px.</param>
    /// <param name="corner">Rayon de ses coins : la vague les suit.</param>
    /// <param name="framed">Liseré autour de la photo, pour la détacher de Suki.</param>
    public LockScene(FrameworkElement photo, double corner, bool suki, bool framed)
    {
        var top = suki ? Peak : 18;
        Width = 260; Height = top + Photo + 14;
        if (suki)
        {
            _face = new SukiFace(159, Mood.Asleep) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = _look };
            _body = new Border
            {
                Width = SukiWidth, Height = SukiHeight, CornerRadius = Theme.Pill(SukiHeight), Background = Theme.PillFill, BorderBrush = Theme.PillLine, BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Child = _face, RenderTransform = _pose, RenderTransformOrigin = new Point(0.5, 0.5), IsHitTestVisible = false,
            };
            AutomationProperties.SetAccessibilityView(_body, AccessibilityView.Raw); // décor : le titre dit que l'app est verrouillée
            Children.Add(_body);
        }
        const double edge = 4;
        var frame = new Border
        {
            Width = Photo + 2 * edge, Height = Photo + 2 * edge, CornerRadius = new CornerRadius(corner + edge), Background = framed ? Theme.Surface : null, Child = photo,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, top - edge, 0, 0),
            RenderTransform = _photoScale, RenderTransformOrigin = new Point(0.5, 0.5),
        };
        photo.HorizontalAlignment = HorizontalAlignment.Center; photo.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(frame);
        _wave = new LockWave(Photo / 2 + 9, corner + 9) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, top + Photo / 2 - LockWave.Size / 2, 0, -40) };
        Children.Add(_wave);
        Unloaded += (_, _) => { _sleep++; _wave.Stop(); };
    }

    /// <summary>Le corps de Suki tel qu'il est à l'écran : elle part de là pour rejoindre sa place. Null si elle est désactivée.</summary>
    public Rect? SukiBounds => _body is { IsLoaded: true } b ? b.TransformToVisual(null).TransformBounds(new Rect(0, 0, b.ActualWidth, b.ActualHeight)) : null;

    /// <summary>Le champ du mot de passe a changé. Seule compte la présence d'une saisie, jamais sa longueur.</summary>
    public void Typing(bool any)
    {
        if (_awake) return;
        _typed = any;
        if (any)
        {
            _failing = false; Sleep();
            _wave.Show(error: false); _wave.Push();
        }
        else if (!_checking && !_failing) _wave.Hide();
    }

    /// <summary>Vérification en cours : une dernière vague, puis l'anneau respire (Windows Hello peut attendre longtemps).</summary>
    public void Checking(bool on)
    {
        if (_awake || on == _checking) return;
        _checking = on;
        if (on) { _failing = false; Sleep(); _wave.Show(error: false); _wave.Push(); _wave.Breathe(true); }
        else { _wave.Breathe(false); if (!_typed && !_failing) _wave.Hide(); }
    }

    /// <summary>Mot de passe refusé : la vague rougit et s'efface, Suki ouvre un œil puis se rendort.</summary>
    public async void Fail()
    {
        if (_awake) return;
        _failing = true; _wave.Breathe(false);
        _wave.Show(error: true); _wave.Push(); _wave.Hide(700);
        if (_face == null) return;
        _face.Set(Mood.Peek); Pose(-6, -1, FaceUp, 260);
        var turn = ++_sleep;
        await Task.Delay(1900);
        if (turn == _sleep) Sleep();
    }

    private void Sleep()
    {
        _sleep++;
        if (_face == null) return;
        _face.Set(Mood.Asleep); Pose(0, -4, FaceUp, 300);
    }

    /// <summary>Déverrouillé : Suki se réveille (environ 0,8 s ; immédiat si Windows coupe les animations).</summary>
    public async Task WakeAsync()
    {
        _awake = true; _sleep++;
        _wave.Burst();
        if (!Motion.Enabled) { _face?.Set(Mood.Happy); Pose(WakeRise, 0, FaceDown, 0); return; }
        var bounce = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 };
        if (_face == null)
        {
            Grow(1.08, 220, bounce); await Task.Delay(220);
            Grow(1, 200, bounce); await Task.Delay(280);
            return;
        }
        _face.Set(Mood.Waking); Pose(-7, -2, FaceUp, 140);
        await Task.Delay(130);
        _face.Set(Mood.Surprised); Pose(WakeRise, 0, FaceDown, 380); Grow(1.05, 260, bounce);
        await Task.Delay(330);
        _face.Set(Mood.Happy); Grow(1, 200, bounce);
        await Task.Delay(340);
    }

    /// <summary>Hauteur et inclinaison du corps, hauteur du visage (il monte quand le menton est caché par la photo).</summary>
    private void Pose(double y, double tilt, double face, double ms)
    {
        if (_body == null) return;
        if (ms <= 0 || !Motion.Enabled) { _pose.TranslateY = y; _pose.Rotation = tilt; _look.Y = face; return; }
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
        Play(Anim(_pose, "TranslateY", y, ms, ease), Anim(_pose, "Rotation", tilt, ms, ease), Anim(_look, "Y", face, ms, ease));
    }

    private void Grow(double to, double ms, EasingFunctionBase ease) => Play(Anim(_photoScale, "ScaleX", to, ms, ease), Anim(_photoScale, "ScaleY", to, ms, ease));

    internal static DoubleAnimation Anim(DependencyObject target, string property, double to, double ms, EasingFunctionBase? ease = null)
    {
        var a = new DoubleAnimation { To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(a, target); Storyboard.SetTargetProperty(a, property);
        return a;
    }

    internal static Storyboard Play(params Timeline[] animations)
    {
        var sb = new Storyboard();
        foreach (var a in animations) sb.Children.Add(a);
        sb.Begin();
        return sb;
    }
}

/// <summary>
/// Cerclage en vague : le contour d'un carré arrondi, ondulé. Chaque appel à <see cref="Push"/> relance la vague ; elle
/// retombe seule en une à deux secondes et le dessin image par image s'arrête alors complètement.
/// </summary>
internal sealed partial class LockWave : Grid
{
    public const double Size = 150;
    private const int Points = 144, Lobes = 12;
    private const double Height0 = 4.2; // hauteur de la vague, en px

    private readonly (double X, double Y, double Nx, double Ny, double Turn)[] _outline;
    private readonly Polygon _front = Line(3.5, 1), _back = Line(2, 0.4);
    private readonly CompositeTransform _scale = new();
    private readonly GradientStop _from = new() { Offset = 0 }, _to = new() { Offset = 1 };
    private Storyboard? _breath;
    private bool _running;
    private double _force, _level, _phase = 0.6;
    private long _last;

    public LockWave(double half, double corner)
    {
        Width = Height = Size; Opacity = 0; IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        RenderTransform = _scale; RenderTransformOrigin = new Point(0.5, 0.5);
        _outline = Outline(half, Math.Min(corner, half));
        var ink = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1), GradientStops = { _from, _to } };
        _front.Stroke = _back.Stroke = ink;
        Children.Add(_back); Children.Add(_front);
        Draw(0);
    }

    private static Polygon Line(double thick, double opacity) => new() { StrokeThickness = thick, StrokeLineJoin = PenLineJoin.Round, Opacity = opacity };

    /// <summary>Contour parcouru à vitesse constante : un quart de tour (un côté puis son coin), tourné quatre fois.</summary>
    private static (double, double, double, double, double)[] Outline(double half, double corner)
    {
        var flat = half - corner;
        var side = 2 * flat + corner * Math.PI / 2;
        var points = new (double, double, double, double, double)[Points];
        for (var i = 0; i < Points; i++)
        {
            var d = (double)i / Points * 4 * side;
            var k = (int)(d / side);
            d -= k * side;
            double x, y, n;
            if (d < 2 * flat) { x = d - flat; y = -half; n = -Math.PI / 2; }
            else { n = -Math.PI / 2 + (d - 2 * flat) / corner; x = flat + corner * Math.Cos(n); y = -flat + corner * Math.Sin(n); }
            var (sin, cos) = Math.SinCos(k * Math.PI / 2);
            points[i] = (Size / 2 + x * cos - y * sin, Size / 2 + x * sin + y * cos, Math.Cos(n + k * Math.PI / 2), Math.Sin(n + k * Math.PI / 2), 2 * Math.PI * i / Points);
        }
        return points;
    }

    private void Draw(double height)
    {
        _front.Points = Shape(height, _phase);
        _back.Points = Shape(height, -0.8 * _phase);
    }

    private PointCollection Shape(double height, double phase)
    {
        var points = new PointCollection();
        foreach (var (x, y, nx, ny, turn) in _outline)
        {
            var w = height * Math.Sin(Lobes * turn + phase);
            points.Add(new Point(x + nx * w, y + ny * w));
        }
        return points;
    }

    public void Show(bool error)
    {
        var bad = ((SolidColorBrush)Theme.Bad).Color;
        _from.Color = error ? bad : Theme.HighContrast ? Theme.Accent.Color : Windows.UI.Color.FromArgb(0xFF, 0x2A, 0x8B, 0xFF); // les deux couleurs du logo
        _to.Color = error ? bad : Theme.HighContrast ? Theme.Accent.Color : Windows.UI.Color.FromArgb(0xFF, 0x6A, 0x45, 0xF5);
        Fade(1, 160);
    }

    public void Hide(double ms = 260) => Fade(0, ms);

    private void Fade(double to, double ms)
    {
        if (Motion.Enabled) LockScene.Play(LockScene.Anim(this, "Opacity", to, ms)); else Opacity = to;
    }

    public void Push()
    {
        _force = 1;
        if (_running || !Motion.Enabled) return;
        _running = true; _last = System.Diagnostics.Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += Step;
    }

    private void Step(object? sender, object e)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = Math.Min(0.05, System.Diagnostics.Stopwatch.GetElapsedTime(_last, now).TotalSeconds);
        _last = now;
        _force *= Math.Exp(-dt / 0.75);
        _level += (_force - _level) * Math.Min(1, dt * 14);
        _phase += dt * (1.5 + 6 * _level);
        if (_force < 0.02 && _level < 0.02) { Stop(); Draw(0); return; }
        Draw(Height0 * _level);
    }

    /// <summary>Plus de dessin image par image (aussi quand l'écran disparaît : l'évènement garderait la vue en mémoire).</summary>
    public void Stop()
    {
        if (!_running) return;
        _running = false; _force = _level = 0;
        CompositionTarget.Rendering -= Step;
    }

    /// <summary>Attente : l'anneau grandit et rétrécit à peine, sur le fil de composition (rien n'est redessiné).</summary>
    public void Breathe(bool on)
    {
        _breath?.Stop(); _breath = null;
        if (!on || !Motion.Enabled) return;
        _breath = new Storyboard();
        foreach (var axis in new[] { "ScaleX", "ScaleY" })
        {
            var pulse = new DoubleAnimation { From = 1, To = 1.04, Duration = TimeSpan.FromMilliseconds(650), AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Storyboard.SetTarget(pulse, _scale); Storyboard.SetTargetProperty(pulse, axis);
            _breath.Children.Add(pulse);
        }
        _breath.Begin();
    }

    /// <summary>Déverrouillé : la vague s'élargit en s'effaçant.</summary>
    public void Burst()
    {
        Breathe(false);
        if (!Motion.Enabled) { Opacity = 0; return; }
        LockScene.Play(LockScene.Anim(_scale, "ScaleX", 1.35, 480), LockScene.Anim(_scale, "ScaleY", 1.35, 480), LockScene.Anim(this, "Opacity", 0, 420));
    }
}
