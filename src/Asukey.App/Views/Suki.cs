using System.Numerics;
using Asukey.App.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Expressions de Suki.</summary>
internal enum Mood { Calm, Curious, Worried, Focused, Away, Wink, Happy, Asleep, Peek, Waking, Surprised }

/// <summary>
/// Visage de Suki (1.0.0) : deux yeux et une bouche, en traits ronds, dans un dessin de 96 × 56 mis à l'échelle. Elle
/// cligne une fois quand son expression change, jamais en boucle.
/// </summary>
internal sealed partial class SukiFace : Grid
{
    private readonly Canvas _canvas = new() { Width = 96, Height = 56 };
    private readonly Brush _ink;
    private Mood? _mood;

    public SukiFace(double width, Mood mood, Brush? ink = null)
    {
        _ink = ink ?? Theme.PillInk;
        Width = width; Height = width * 56 / 96;
        Children.Add(new Viewbox { Child = _canvas }); IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw); // décor : le texte à côté dit tout
        Set(mood);
    }

    public void Set(Mood mood)
    {
        if (mood == _mood) return;
        var first = _mood == null;
        _mood = mood;
        _canvas.Children.Clear();
        switch (mood)
        {
            case Mood.Curious: Eyes(-8, 1, 4.5, 8); Curve(40, 39, 4, 0, 3.5, 2.8); break;
            case Mood.Worried: Eyes(0, -1, 6, 9); Curve(48, 39, 3.5, 1.5, -2, 2.8); break;
            case Mood.Focused: Eyes(5, 1, 1.8, 8); Curve(53, 39, 3, 0, 0, 2.8); break;
            case Mood.Away: Eyes(12, -5, 4.5, 8); Dot(60, 35, 5.5); break;
            case Mood.Wink: Eye(36, 25, 4.5, 8); Curve(60, 25, 5.5, 2.5, -6, 4); Curve(48, 38, 5.5, -1, 5.5, 3); break;
            case Mood.Happy: Curve(36, 25, 5.5, 2.5, -6, 4); Curve(60, 25, 5.5, 2.5, -6, 4); Curve(48, 38, 5.5, -1, 5.5, 3); break;
            case Mood.Asleep: Curve(36, 28, 5, -1, 4, 3.6); Curve(60, 28, 5, -1, 4, 3.6); break;
            case Mood.Peek: Curve(36, 26, 5, -1, 4, 3.6); Eye(60, 26, 4.5, 8); break;
            case Mood.Waking: Eyes(0, 1, 1.5, 8); break;
            case Mood.Surprised: Eyes(0, 0, 6, 9); Dot(48, 38, 5.5); break;
            default: Eyes(0, 0, 4.5, 8); Curve(48, 38, 4, 0, 3.5, 2.8); break;
        }
        if (!first) Blink();
    }

    private void Eyes(double dx, double dy, double half, double thick) { Eye(36 + dx, 25 + dy, half, thick); Eye(60 + dx, 25 + dy, half, thick); }

    private void Eye(double x, double y, double half, double thick) => Add(new Point(x, y - half), new LineSegment { Point = new Point(x, y + half) }, thick);

    /// <summary>Arc de largeur 2 × <paramref name="half"/> : ses bouts à <paramref name="ends"/>, son point de contrôle à <paramref name="bend"/>.</summary>
    private void Curve(double x, double y, double half, double ends, double bend, double thick) =>
        Add(new Point(x - half, y + ends), new QuadraticBezierSegment { Point1 = new Point(x, y + bend), Point2 = new Point(x + half, y + ends) }, thick);

    private void Dot(double x, double y, double size)
    {
        var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = size, Height = size, Fill = _ink };
        Canvas.SetLeft(dot, x - size / 2); Canvas.SetTop(dot, y - size / 2);
        _canvas.Children.Add(dot);
    }

    private void Add(Point from, PathSegment segment, double thick) => _canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
    {
        Stroke = _ink, StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        Data = new PathGeometry { Figures = { new PathFigure { StartPoint = from, IsClosed = false, Segments = { segment } } } },
    });

    private void Blink()
    {
        if (!Motion.Enabled) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(_canvas);
            visual.CenterPoint = new Vector3(48, 27, 0);
            var open = visual.Compositor.CreateVector3KeyFrameAnimation();
            open.InsertKeyFrame(0f, new Vector3(1, 0.08f, 1)); open.InsertKeyFrame(1f, Vector3.One);
            open.Duration = TimeSpan.FromMilliseconds(180);
            visual.StartAnimation("Scale", open);
        }
        catch (Exception e) { Diagnostics.Log("Suki : " + e.Message); }
    }
}

/// <summary>
/// Ce que Suki a à dire. <paramref name="Key"/> : ce que « Plus tard » met de côté (l'élément concerné).
/// </summary>
internal sealed record SukiAdvice(Mood Mood, string Title, string Detail, string? Action = null, Action? Go = null, string? Key = null);

/// <summary>
/// Suki, la mascotte d'asukey (1.0.0) : une pilule avec un visage, en bas à droite. Au repos elle ne montre que ses yeux ;
/// un clic, et elle donne le conseil du moment. Elle ne parle d'elle-même que pour un mot de passe trouvé dans une fuite.
/// Elle porte aussi les messages courts (« Mot de passe copié », « Annuler »). Réglages › Apparence : toujours, seulement
/// au clic, ou jamais ; dans ce dernier cas les messages restent, sans visage. Tout est calculé sur cet ordinateur.
/// </summary>
internal sealed partial class Suki : Grid
{
    public const string Always = "always", OnClick = "click", Never = "never";

    private readonly Button _coin;
    private readonly SukiFace _coinFace;
    private readonly Border _bubble;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;
    private readonly HashSet<string> _later = [];

    private string _mode = Always;
    private Mood _rest = Mood.Calm;
    private bool _hasHome;       // coffre ouvert, sur une page où elle a sa place
    private bool _hero;          // son grand visage est déjà en tête de la page : la bulle parle sans le répéter
    private bool _unlocked;      // coffre ouvert : avant, les messages restent sans visage
    private string? _unsaved;    // enregistrement en attente : elle le dit tant que ce n'est pas fait
    private bool _busy;          // sélection de plusieurs éléments : leur pilule prend le bas de la fenêtre
    private (string Text, Action? Undo, Mood Mood)? _message;
    private SukiAdvice? _open;
    private SukiFace? _bubbleFace;

    /// <summary>Conseil du moment, demandé au clic.</summary>
    public Func<SukiAdvice?>? Ask { get; set; }
    /// <summary>« Plus tard » : la fiche peut remettre son bouton.</summary>
    public Action? Dismissed { get; set; }

    public Suki()
    {
        HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Bottom; Margin = new Thickness(16, 0, 22, Theme.DockBottom);
        _coinFace = new SukiFace(84, Mood.Calm);
        _coin = new Button { Width = 92, Height = Theme.DockHeight, Padding = new Thickness(0), CornerRadius = Theme.Pill(Theme.DockHeight), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        _coin.Click += (_, _) => { _open = Ask?.Invoke(); Refresh(); FocusLast(_bubble); };
        _bubble = new Border { MinHeight = Theme.DockHeight, CornerRadius = Theme.Pill(Theme.DockHeight), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        Children.Add(_coin); Children.Add(_bubble);
        // Échap depuis la bulle : comme « Plus tard ».
        KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape && _message == null && _open != null) { e.Handled = true; Later(); } };
        _timer = DispatcherQueue.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Next();
    }

    private bool Shown => _mode != Never;
    private bool WithFace => Shown && _unlocked && !_hero && !_away;
    private bool Docked => Shown && _unlocked;

    /// <summary>Couleurs du thème et réglage ; à rappeler quand l'apparence change.</summary>
    public void Configure(string mode)
    {
        _mode = mode is OnClick or Never ? mode : Always;
        RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark; // contour de focus lisible sur la pilule
        _coin.Content = new SukiFace(84, _rest);
        _coin.BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0);
        Ui.Paint(_coin, Theme.PillFill, new SolidColorBrush(Theme.Mix(Theme.PillFill.Color, Theme.PillInk.Color, 0.18)), Theme.PillInk, Theme.HighContrast ? Theme.PillLine : null);
        AutomationProperties.SetName(_coin, T("Suki, demander un conseil"));
        ToolTipService.SetToolTip(_coin, T("Demander un conseil à Suki"));
        _bubble.Background = Theme.PillFill; _bubble.BorderBrush = Theme.PillLine;
        if (!Shown) _open = null;
        Refresh();
    }

    /// <summary>Suki donnerait-elle ce conseil d'elle-même ? La fiche ne répète alors pas le bouton.</summary>
    public bool Speaks(string key) => _mode == Always && !_later.Contains(key);

    /// <summary>
    /// Place de Suki sur la page affichée. <paramref name="home"/> : visible au repos. <paramref name="rest"/> : son
    /// expression. <paramref name="urgent"/> : conseil qu'elle donne sans attendre un clic. <paramref name="hero"/> : son
    /// grand visage est déjà sur la page. <paramref name="away"/> : réglages, elle s'en va jusqu'au retour.
    /// </summary>
    public void Settle(bool home, Mood rest = Mood.Calm, SukiAdvice? urgent = null, bool hero = false, bool away = false)
    {
        _back = away || _back && home; _away = away;
        _unlocked = true; _hasHome = home; _rest = rest; _hero = hero;
        // Conseil demandé pendant la première analyse : il se met à jour quand elle finit.
        var waiting = home && _open?.Key == Waiting ? Ask?.Invoke() : null;
        _open = home && urgent?.Key is { } key && Speaks(key) ? urgent : waiting;
        Refresh();
    }

    /// <summary>
    /// Message éphémère : le temps de le lire, selon sa longueur (1.0.1). Avec <paramref name="undo"/>, « Annuler » reste 10
    /// secondes ; un autre message entre-temps (« Copié ») passe devant, puis « Annuler » revient.
    /// </summary>
    public void Say(string text, Action? undo = null)
    {
        if (undo != null) _undo = (text, undo, DateTime.UtcNow.AddSeconds(10));
        Show(text, undo, undo != null ? 10 : Math.Clamp(1.4 + text.Length * 0.055, 2.6, 9));
    }

    /// <summary>Clé du conseil « analyse en cours ».</summary>
    public const string Waiting = "suki-waiting";

    /// <summary>Échec : même message, avec un visage inquiet.</summary>
    public void Warn(string text) => Show(text, null, Math.Clamp(2 + text.Length * 0.055, 3.5, 10), Mood.Worried);

    /// <summary>Enregistrement en attente : l'alerte reste jusqu'à ce qu'il soit fait.</summary>
    public void Unsaved(string? why) { _unsaved = why; Refresh(); }

    private (string Text, Action Run, DateTime Until)? _undo;

    private void Show(string text, Action? undo, double seconds, Mood mood = Mood.Calm)
    {
        _message = (text, undo, mood);
        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        _timer.Start();
        Refresh();
    }

    /// <summary>Fin d'un message : l'« Annuler » qu'il avait recouvert revient s'il lui reste du temps.</summary>
    private void Next()
    {
        var covered = _message is { Undo: null };
        if (covered && _undo is { } u && (u.Until - DateTime.UtcNow).TotalSeconds is > 1 and var left) { Show(u.Text, u.Run, left); return; }
        _message = null; _undo = null; Refresh();
    }

    /// <summary>Un secret vient d'être copié : elle regarde ailleurs, le temps du message.</summary>
    public void LookAway()
    {
        if (_message is not { } m) return;
        _message = m with { Mood = Mood.Away };
        _bubbleFace?.Set(Mood.Away);
    }

    /// <summary>La pilule de sélection est là : Suki lui laisse la place, ses messages passent au-dessus.</summary>
    public void Lift(bool up)
    {
        _busy = up;
        Margin = new Thickness(16, 0, 22, up ? 88 : Theme.DockBottom);
        Refresh();
    }

    /// <summary>Coffre verrouillé : elle se tait tout de suite et oublie tout, ses phrases peuvent nommer un élément.</summary>
    public void Forget()
    {
        _timer.Stop(); _message = null; _undo = null; _open = null; _arrival = null; _later.Clear();
        _hasHome = false; _busy = false; _hero = false; _away = false; _back = false; _rest = Mood.Calm; _unlocked = false; _unsaved = null;
        Ask = null; Dismissed = null;
        Margin = new Thickness(16, 0, 22, Theme.DockBottom);
        Refresh();
        _shown = null; _bubble.Child = null; _bubbleFace = null;
    }

    /// <summary>Échap depuis n'importe où dans la fenêtre : vrai si un conseil était ouvert.</summary>
    public bool Escape()
    {
        if (_message != null || _unsaved != null || _busy || _open == null) return false;
        Later();
        return true;
    }

    /// <summary>« Plus tard » : elle se replie et ne reparle plus d'elle-même de cet élément jusqu'au verrouillage.</summary>
    private void Later()
    {
        if (_open?.Key is { } key) _later.Add(key);
        _open = null; Refresh();
        if (_coin.Visibility == Visibility.Visible) _coin.Focus(FocusState.Programmatic);
        Dismissed?.Invoke();
    }

    /// <summary>Au clavier, le bouton cliqué vient de disparaître : le focus passe au dernier bouton de la bulle, le principal.</summary>
    private static void FocusLast(Border bubble) =>
        bubble.DispatcherQueue.TryEnqueue(() => { if ((bubble.Child as Grid)?.Children.LastOrDefault() is StackPanel { Children.Count: > 0 } row) (row.Children[^1] as Button)?.Focus(FocusState.Programmatic); });

    private object? _shown; // ce que la bulle affiche déjà : pas de rebond si rien ne change

    private void Refresh()
    {
        if (_held) return;
        object? now = _message is { } m ? (m.Text, m.Undo, m.Mood == Mood.Worried, WithFace) : _unsaved != null ? (_unsaved, WithFace) : _busy ? null : _open;
        var coin = now == null && Shown && _hasHome && !_busy;
        if (coin && !_arriving) (_coin.Content as SukiFace)?.Set(_rest);
        var there = _coin.Visibility == Visibility.Visible && !_leaving;
        // Réglages : la pilule, ou le conseil qu'elle donnait, s'en va d'un même mouvement.
        if (_away && now == null && (there || _bubbleFace != null)) Leave();
        else if (_leaving && (!_away || now != null)) Gone();
        if (!_leaving) _coin.Visibility = coin ? Visibility.Visible : Visibility.Collapsed;
        if (coin && !there && !Arrive() && !Return()) Motion.Pop(_coin, open: true, 38, fromBottom: true);
        if (coin) _back = false;

        if (Equals(now, _shown)) return;
        _shown = now;
        if (now == null) { _bubble.Visibility = Visibility.Collapsed; _bubble.Child = null; _bubbleFace = null; return; }

        HorizontalAlignment = Docked ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        var message = _message;
        if (message is { } say) Fill(say.Mood, say.Text, null, say.Undo == null ? null : T("Annuler"), () => { _timer.Stop(); _message = null; _undo = null; Refresh(); say.Undo?.Invoke(); }, null);
        else if (_unsaved != null) Fill(Mood.Worried, T("Pas encore enregistré"), T("{0} asukey réessaie tout seul, ne le ferme pas.", _unsaved), null, () => { }, null);
        else if (_open is { } advice)
            Fill(advice.Mood, advice.Title, advice.Detail, advice.Action, () => { _open = null; Refresh(); advice.Go?.Invoke(); },
                Later, postpones: advice.Key != null && advice.Action != null);
        _bubble.IsHitTestVisible = message is { } shown ? shown.Undo != null : _unsaved == null; // un simple message ne gêne pas les clics
        _bubble.Visibility = Visibility.Visible;
        if (WithFace) _back = false; // la bulle l'a déjà ramenée
        if (Docked) Motion.Pop(_bubble, open: true, 38, fromBottom: true); else Motion.Enter(_bubble, 250, 8);
    }

    private void Fill(Mood mood, string title, string? detail, string? action, Action go, Action? later, bool postpones = false)
    {
        var row = new Grid();
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        _bubbleFace = null;
        if (WithFace)
        {
            _bubbleFace = new SukiFace(68, mood);
            _bubbleFace.VerticalAlignment = VerticalAlignment.Center; _bubbleFace.Margin = new Thickness(0, 0, 4, 0);
            row.Children.Add(_bubbleFace);
        }
        var text = Ui.V(1, new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = detail == null ? FontWeights.Medium : FontWeights.SemiBold, Foreground = Theme.PillInk, TextWrapping = TextWrapping.Wrap });
        if (detail != null) text.Children.Add(new TextBlock { Text = detail, FontSize = Theme.Caption, Foreground = Theme.PillInk, TextWrapping = TextWrapping.Wrap });
        text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(0, 0, 12, 1);
        SetColumn(text, 1); row.Children.Add(text);
        var buttons = Ui.H(2);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        if (later != null) buttons.Children.Add(PillButton(postpones ? T("Plus tard") : T("Fermer"), later, main: false));
        if (action != null) buttons.Children.Add(PillButton(action, go));
        SetColumn(buttons, 2); row.Children.Add(buttons);
        _bubble.Child = row;
        _bubble.MaxWidth = WithFace ? 620 : 560;
        _bubble.Padding = new Thickness(WithFace ? 8 : 20, 7, buttons.Children.Count > 0 ? 7 : 20, 7);

        // Lu par le Narrateur sans prendre le focus.
        AutomationProperties.SetName(_bubble, detail == null ? title : title + ". " + detail);
        var live = (TextBlock)text.Children[0];
        AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Polite);
        if (detail != null) AutomationProperties.SetName(live, title + ". " + detail);
        DispatcherQueue.TryEnqueue(() => { if (live.IsLoaded) FrameworkElementAutomationPeer.CreatePeerForElement(live)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); });
    }

    /// <summary>Bouton posé sur une pilule : plein en couleurs inversées, ou texte seul.</summary>
    internal static Button PillButton(string label, Action click, bool main = true, double height = 40)
    {
        var b = new Button
        {
            Content = label, Height = height, Padding = new Thickness(main ? 18 : 14, 0, main ? 18 : 14, 1), CornerRadius = Theme.Pill(height), BorderThickness = new Thickness(0),
            FontSize = Theme.Body, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark,
        };
        var ink = main ? Theme.PillFill : Theme.PillInk;
        Ui.Paint(b, main ? Theme.PillInk : Theme.Transparent, main ? new SolidColorBrush(Theme.Mix(Theme.PillInk.Color, Theme.PillFill.Color, 0.14)) : Theme.PillHover, ink);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>
    /// Grande pilule en tête de la Sentinelle et du changement pas à pas : le visage, le titre de la page, et l'action.
    /// <paramref name="step"/> : étape en cours sur trois. En fenêtre étroite, l'action passe sous le texte.
    /// </summary>
    internal static Border Hero(bool face, Mood mood, string title, string detail, Button? action, int step = 0, AutomationHeadingLevel level = AutomationHeadingLevel.Level1)
    {
        var g = new Grid { ColumnSpacing = 14 };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        SukiFace? look = null;
        if (face) { look = new SukiFace(124, mood) { VerticalAlignment = VerticalAlignment.Center }; g.Children.Add(look); }
        var heading = Ui.Heading(title, Theme.Subtitle); heading.Foreground = Theme.PillInk; heading.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetHeadingLevel(heading, level);
        var text = Ui.V(4, heading, new TextBlock { Text = detail, FontSize = Theme.Body, Foreground = Theme.PillInk, TextWrapping = TextWrapping.Wrap });
        if (step > 0)
        {
            AutomationProperties.SetName(heading, T("Étape {0} sur 3, en cours : {1}", step, title));
            var dots = Ui.H(4); dots.Margin = new Thickness(0, 6, 0, 0);
            for (var i = 1; i <= 3; i++) dots.Children.Add(new Border { Width = i == step ? 28 : 10, Height = 5, CornerRadius = Theme.Pill(5), Background = Theme.PillInk, Opacity = i <= step || Theme.HighContrast ? 1 : 0.35 });
            AutomationProperties.SetAccessibilityView(dots, AccessibilityView.Raw);
            text.Children.Add(dots);
        }
        text.VerticalAlignment = VerticalAlignment.Center;
        SetColumn(text, 1); g.Children.Add(text);
        if (action != null) { action.VerticalAlignment = VerticalAlignment.Center; SetColumn(action, 2); g.Children.Add(action); }
        var pill = new Border { MinHeight = 116, CornerRadius = Theme.Pill(116), Background = Theme.PillFill, BorderBrush = Theme.PillLine, BorderThickness = new Thickness(1), Padding = new Thickness(face ? 8 : 40, 18, 30, 18), Child = g };
        var stacked = false;
        pill.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 560;
            if (narrow == stacked) return;
            stacked = narrow;
            if (look != null) { look.Width = narrow ? 96 : 124; look.Height = look.Width * 56 / 96; }
            pill.CornerRadius = Theme.Pill(narrow ? 72 : 116);
            if (action == null) return;
            SetColumn(action, narrow ? 1 : 2); SetRow(action, narrow ? 1 : 0);
            action.Margin = new Thickness(0, narrow ? 14 : 0, 0, 0);
            action.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };
        return pill;
    }
}
