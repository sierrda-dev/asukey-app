using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Asukey.App.Views;

/// <summary>
/// Suki au premier démarrage (1.0.0) : elle dort en petite pilule, se réveille, puis s'étire pour poser ses questions.
/// À la fin, <see cref="Fly"/> l'emmène à sa place, en bas à droite du coffre. Tout est immédiat quand Windows coupe
/// les animations.
/// </summary>
internal sealed partial class SukiHero : Grid
{
    private const double Tall = 124, WideMax = 640, NapWidth = 196, NapHeight = 119, NapFace = 179, Face = 124, FaceNarrow = 88;

    private readonly Border _pill;
    private readonly SukiFace _face = new(NapFace, Mood.Asleep) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScaleTransform _look = new(); // « Curieuse » regarde à gauche dans l'app ; ici, elle regarde son texte
    private readonly TextBlock _title = Ui.Heading("", 22), _detail = Ui.Styled("", TextKind.Body);
    private readonly StackPanel _text;
    private bool _awake;

    public SukiHero()
    {
        _title.Foreground = _detail.Foreground = Theme.PillInk;
        _title.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        _face.RenderTransform = _look; _face.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        _face.Margin = new Thickness(8, 0, 0, 0);
        _text = Ui.V(5, _title, _detail);
        _text.VerticalAlignment = VerticalAlignment.Center; _text.Margin = new Thickness(12, 10, 36, 10); _text.Visibility = Visibility.Collapsed;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        SetColumn(_text, 1);
        row.Children.Add(_face); row.Children.Add(_text);
        _pill = new Border
        {
            Width = NapWidth, Height = NapHeight, MaxWidth = WideMax, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.PillFill, BorderBrush = Theme.PillLine, BorderThickness = new Thickness(1), CornerRadius = Theme.Pill(NapHeight), Child = row,
        };
        _pill.SizeChanged += (_, e) => _pill.CornerRadius = Theme.Pill(Math.Min(e.NewSize.Height, Tall));
        MinHeight = Tall;
        Children.Add(_pill);
        SizeChanged += (_, _) => { if (_awake) FitFace(); };
    }

    /// <summary>Elle dort un instant, ouvre les yeux, puis s'étire. <paramref name="ready"/> : sa pilule peut parler.</summary>
    public async Task WakeAsync(Action ready)
    {
        if (Motion.Enabled)
        {
            await Task.Delay(900);
            _face.Set(Mood.Calm);
            await Task.Delay(550);
            if (IsLoaded) await StretchAsync();
        }
        _face.Set(Mood.Calm);
        _awake = true;
        _pill.Width = _pill.Height = double.NaN; _pill.MinHeight = Tall; _pill.HorizontalAlignment = HorizontalAlignment.Stretch;
        FitFace();
        _text.Visibility = Visibility.Visible;
        ready();
    }

    /// <summary>Fenêtre étroite : visage plus petit, pour laisser la place au texte.</summary>
    private void FitFace()
    {
        var narrow = ActualWidth is > 0 and < 560;
        _face.Width = narrow ? FaceNarrow : Face; _face.Height = _face.Width * 56 / 96;
        _face.Margin = new Thickness(narrow ? 10 : 16, 0, 0, 0);
        _text.Margin = narrow ? new Thickness(4, 14, 26, 14) : new Thickness(12, 10, 36, 10);
    }

    private Task StretchAsync()
    {
        var done = new TaskCompletionSource();
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };
        var wide = Math.Min(WideMax, Math.Max(NapWidth, ActualWidth));
        var sb = Board(480, ease, (_pill, "Width", NapWidth, wide), (_pill, "Height", NapHeight, Tall), (_face, "Width", NapFace, Face), (_face, "Height", NapFace * 56 / 96, Face * 56 / 96));
        sb.Completed += (_, _) =>
        {
            // Tailles finales posées avant l'arrêt : sinon la petite pilule reviendrait le temps d'une image.
            _pill.Width = wide; _pill.Height = Tall; _face.Width = Face; _face.Height = Face * 56 / 96;
            sb.Stop(); done.TrySetResult();
        };
        // La fenêtre peut se fermer pendant l'étirement : l'animation ne finirait jamais.
        Unloaded += (_, _) => done.TrySetResult();
        sb.Begin();
        return done.Task;
    }

    private static Storyboard Board(int ms, EasingFunctionBase ease, params (DependencyObject Target, string Property, double From, double To)[] parts)
    {
        var sb = new Storyboard();
        foreach (var (target, property, from, to) in parts)
        {
            var a = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = ease, EnableDependentAnimation = true }; // largeur et hauteur : la pilule reste nette et bien ronde
            Storyboard.SetTarget(a, target); Storyboard.SetTargetProperty(a, property);
            sb.Children.Add(a);
        }
        return sb;
    }

    public void Say(Mood mood, string title, string detail)
    {
        Look(mood);
        if (_title.Text == title && _detail.Text == detail) return;
        _title.Text = title; _detail.Text = detail;
        AutomationProperties.SetName(_title, title + " " + detail);
        if (!_awake) return;
        Motion.Enter(_text, 220, 8);
        // Lu par le Narrateur sans prendre le focus.
        DispatcherQueue.TryEnqueue(() => { if (_title.IsLoaded) FrameworkElementAutomationPeer.CreatePeerForElement(_title)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); });
    }

    /// <summary>Change d'expression sans rien dire (elle regarde ailleurs pendant la saisie).</summary>
    public void Look(Mood mood)
    {
        _look.ScaleX = mood == Mood.Curious ? -1 : 1;
        if (_awake) _face.Set(mood);
    }

    /// <summary>
    /// Ouvre le coffre (<paramref name="open"/>) et fait glisser la grande pilule jusqu'à la place de Suki, en bas à
    /// droite, en rétrécissant. La vraie Suki attend la fin du trajet pour se montrer.
    /// </summary>
    public void Fly(MainWindow window, bool hasHome, Action open)
    {
        if (!Motion.Enabled || !hasHome || !_awake || !IsLoaded) { open(); return; }
        var root = window.Root;
        Windows.Foundation.Rect Place(FrameworkElement e) => e.TransformToVisual(root).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        var from = Place(_pill); var eyes = Place(_face);
        var z = Theme.Zoom;
        double coin = 92 * z, coinFace = 84 * z, tall = Theme.DockHeight * z;
        var move = new TranslateTransform { X = from.X, Y = from.Y };
        var slide = new TranslateTransform { X = eyes.X - from.X };
        var face = new SukiFace(eyes.Width, Mood.Happy) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, RenderTransform = slide };
        var traveller = new Border
        {
            Width = from.Width, Height = from.Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Background = Theme.PillFill, CornerRadius = Theme.Pill(Math.Min(from.Height, Tall)), RenderTransform = move, Child = face,
        };
        traveller.SizeChanged += (_, e) => traveller.CornerRadius = Theme.Pill(Math.Min(e.NewSize.Height, Tall));
        void Land() { root.Children.Remove(traveller); window.Suki.Opacity = 1; }
        window.Suki.Opacity = 0;
        root.Children.Add(traveller);
        try
        {
            open();
            var sb = Board(560, new CubicEase { EasingMode = EasingMode.EaseInOut },
                (move, "X", from.X, root.ActualWidth - 22 * z - coin), (move, "Y", from.Y, root.ActualHeight - Theme.DockBottom * z - tall),
                (traveller, "Width", from.Width, coin), (traveller, "Height", from.Height, tall),
                (face, "Width", eyes.Width, coinFace), (face, "Height", eyes.Height, coinFace * 56 / 96), (slide, "X", slide.X, (coin - coinFace) / 2));
            sb.Completed += (_, _) => Land();
            sb.Begin();
        }
        catch (Exception e) { Diagnostics.Log("Suki, trajet : " + e.Message); Land(); throw; }
    }
}
