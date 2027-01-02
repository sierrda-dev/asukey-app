using Asukey.App.Services;
using Asukey.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Asukey.App.Views;

/// <summary>
/// La question du premier démarrage, sur sa pilule. Sans Suki (1.0.1), le logo d'asukey est à sa place, sans réveil.
/// Avec elle : elle dort en petite pilule, ouvre les yeux, puis s'étire pour poser ses questions. À la
/// fin elle rejoint la pilule de l'accueil (<see cref="FaceBounds"/>). Tout est immédiat quand Windows coupe les animations.
/// </summary>
internal sealed partial class SukiHero : Grid
{
    private const double Tall = 124, WideMax = 640, NapWidth = 196, NapHeight = 112, NapFace = 46, Face = 56, FaceNarrow = 40;
    private static double Middle(double pill, double face) => (pill - SukiFace.HeightOf(face)) / 2;

    private readonly Grid _stage; // la pilule, et elle dedans
    private readonly Border _pill;
    private readonly SukiFace _face = new(NapFace, Mood.Asleep) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly TranslateTransform _at = new() { X = (NapWidth - NapFace) / 2, Y = Middle(NapHeight, NapFace) };
    private readonly TextBlock _title = Ui.Heading("", 22), _detail = Ui.Styled("", TextKind.Body);
    private readonly StackPanel _text;
    private readonly Image? _logo; // sans Suki
    private bool _awake;

    public SukiHero()
    {
        var card = !AppSettings.SukiAvailable;
        _title.Foreground = card ? Theme.Ink : Theme.PillInk;
        _detail.Foreground = card ? Theme.Muted : Theme.PillInk;
        _title.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetHeadingLevel(_title, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLiveSetting(_title, AutomationLiveSetting.Polite);
        _face.RenderTransform = _at;
        _text = Ui.V(5, _title, _detail);
        _text.VerticalAlignment = VerticalAlignment.Center; _text.Visibility = Visibility.Collapsed;
        _pill = new Border
        {
            Height = NapHeight, VerticalAlignment = VerticalAlignment.Top,
            Background = card ? Theme.CardBg : Theme.PillFill, BorderBrush = card ? Theme.LayerStroke : Theme.PillLine, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusCard, Child = _text,
        };
        if (!card) _pill.SizeChanged += (_, e) => _pill.CornerRadius = Theme.Pill(Math.Min(e.NewSize.Height, Tall));
        _stage = new Grid { Width = NapWidth, MaxWidth = WideMax, HorizontalAlignment = HorizontalAlignment.Center, Children = { _pill, _face } };
        if (card)
        {
            _logo = new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-256.png"))), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            AutomationProperties.SetAccessibilityView(_logo, AccessibilityView.Raw);
            _face.Visibility = Visibility.Collapsed; _stage.Children.Add(_logo);
        }
        MinHeight = Tall;
        Children.Add(_stage);
        SizeChanged += (_, _) => { if (_awake) FitFace(); };
    }

    /// <summary>Elle dort un instant, ouvre les yeux, puis s'étire. <paramref name="ready"/> : sa pilule peut parler.</summary>
    public async Task WakeAsync(Action ready)
    {
        if (_logo == null && Motion.Enabled)
        {
            await Task.Delay(900);
            _face.Set(Mood.Calm);
            await Task.Delay(550);
            if (IsLoaded) await StretchAsync();
        }
        _face.Set(Mood.Calm);
        _awake = true;
        _stage.Width = double.NaN; _stage.HorizontalAlignment = HorizontalAlignment.Stretch;
        _pill.Height = double.NaN; _pill.MinHeight = Tall;
        FitFace();
        _text.Visibility = Visibility.Visible;
        ready();
        if (_logo != null) Motion.Enter(this, 320, 12);
    }

    /// <summary>Fenêtre étroite : visage plus petit, pour laisser la place au texte.</summary>
    private void FitFace()
    {
        var narrow = ActualWidth is > 0 and < 560;
        var size = narrow ? FaceNarrow : Face;
        _face.Resize(size);
        if (_logo != null) { _logo.Width = _logo.Height = size; _logo.Margin = new Thickness(narrow ? 24 : FaceLeft, (Tall - size) / 2, 0, 0); }
        _at.X = narrow ? 24 : FaceLeft; _at.Y = Middle(Tall, size);
        _text.Margin = narrow ? new Thickness(24 + size + 18, 14, 26, 14) : new Thickness(FaceLeft + size + 24, 10, 36, 10);
    }

    private const double FaceLeft = 38;

    private Task StretchAsync()
    {
        var done = new TaskCompletionSource();
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 };
        var wide = Math.Min(WideMax, Math.Max(NapWidth, ActualWidth));
        var sb = Board(480, ease, (_stage, "Width", NapWidth, wide), (_pill, "Height", NapHeight, Tall),
            (_face, "Width", NapFace, Face), (_face, "Height", SukiFace.HeightOf(NapFace), SukiFace.HeightOf(Face)), (_at, "X", _at.X, FaceLeft), (_at, "Y", _at.Y, Middle(Tall, Face)));
        sb.Completed += (_, _) =>
        {
            // Tailles finales posées avant l'arrêt : sinon la petite pilule reviendrait le temps d'une image.
            _stage.Width = wide; _pill.Height = Tall; _face.Resize(Face); _at.X = FaceLeft; _at.Y = Middle(Tall, Face);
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
        if (_awake) _face.Set(mood);
    }

    /// <summary>Son visage tel qu'il est à l'écran : elle part de là pour rejoindre l'accueil.</summary>
    public Windows.Foundation.Rect? FaceBounds => _awake && _face.IsLoaded ? _face.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, _face.ActualWidth, _face.ActualHeight)) : null;
}
