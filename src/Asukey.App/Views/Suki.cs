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

/// <summary>
/// Ce que Suki a à dire. <paramref name="Key"/> : l'élément concerné, ou <see cref="Suki.Waiting"/>.
/// </summary>
internal sealed record SukiAdvice(Mood Mood, string Title, string Detail, string? Action = null, Action? Go = null, string? Key = null);

/// <summary>
/// Suki, la mascotte d'asukey, en bas à droite. Un clic, et elle donne le conseil du moment ; elle porte aussi les messages
/// courts (« Mot de passe copié », « Annuler »). Un clic sur elle la replie, partout ; repliée, elle attend ici. Un seul visage à la fois (1.0.1) : dans la Sentinelle ou sur
/// une fiche qui a un problème, elle est déjà dans la page. Réglages › Apparence › Suki : là, ou jamais ; dans ce dernier
/// cas les messages restent, sans visage. Tout est calculé sur cet ordinateur.
/// </summary>
internal sealed partial class Suki : Grid
{
    /// <summary>Jusqu'à la 1.0.0 il y avait aussi « click » (sur demande) : elle est là, comme avec « always ».</summary>
    public const string Always = "always", Never = "never";
    private const double CoinWidth = 56, CoinFace = 36, TalkFace = 24;
    private const double Side = 16; // son bord droit s'aligne sur le « s » d'Options et sur les cartes de l'accueil

    private readonly Button _coin;
    private readonly SukiPill _talk = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Border _bubble;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _timer;

    private bool _here = true;    // Réglages › Apparence › Suki
    private Mood _rest = Mood.Calm;
    private bool _hasHome;       // coffre ouvert, sur une page où elle a sa place
    private bool _hero;          // son grand visage est déjà en tête de la page : la bulle parle sans le répéter
    private bool _unlocked;      // coffre ouvert : avant, les messages restent sans visage
    private string? _unsaved;    // enregistrement en attente : elle le dit tant que ce n'est pas fait
    private bool _ducked;        // le menu du compte s'ouvre là où elle est : elle lui laisse la place
    private bool _busy;          // sélection de plusieurs éléments : leur pilule prend le bas de la fenêtre
    private (string Text, Action? Undo, Mood Mood)? _message;
    private SukiAdvice? _open;

    /// <summary>Repliée : un clic la remet dans la page.</summary>
    public Action? Unfold { get; set; }
    private bool _folded;        // la page a sa pilule, repliée : elle attend en bas à droite
    private bool _quiet;         // alerte d'enregistrement repliée

    /// <summary>Un clic sur elle : le message ou le conseil se referme.</summary>
    private void FoldTalk()
    {
        if (_message != null) { _timer.Stop(); _message = null; _undo = null; Refresh(); }
        else if (_unsaved != null) { _quiet = true; Refresh(); }
        else Close();
    }

    /// <summary>Conseil du moment, demandé au clic.</summary>
    public Func<SukiAdvice?>? Ask { get; set; }

    /// <summary>« Demander » : la pilule de Suki partout.</summary>
    public Action? Call { get; set; }

    public Suki()
    {
        HorizontalAlignment = HorizontalAlignment.Right; VerticalAlignment = VerticalAlignment.Bottom; Margin = new Thickness(16, 0, Side, Theme.DockBottom);
        _coin = new Button { Width = CoinWidth, Height = CoinHeight, Padding = new Thickness(0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        _bubble = _talk.Pill; _bubble.MinHeight = Theme.DockHeight; _bubble.CornerRadius = Theme.Pill(Theme.DockHeight);
        _talk.Fold = FoldTalk; _talk.FoldAnywhere = false; // un clic à côté d'« Annuler » ne doit pas la perdre
        _coin.Click += (_, _) => { if (_quiet) { _quiet = false; Refresh(); return; } if (_folded) { Unfold?.Invoke(); return; } _open = Ask?.Invoke(); Refresh(); FocusLast(_bubble); };
        Children.Add(_coin); Children.Add(_talk);
        KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape && _message == null && _open != null) { e.Handled = true; Close(); } };
        _timer = DispatcherQueue.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Next();
    }

    private bool Shown => _here;
    private bool WithFace => Shown && _unlocked && !_hero && !_away;
    private bool Docked => Shown && _unlocked;

    /// <summary>Couleurs du thème et réglage ; à rappeler quand l'apparence change.</summary>
    public void Configure(bool here)
    {
        _here = here;
        RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark; // contour de focus lisible sur la pilule
        _coin.Content = new SukiFace(CoinFace, _rest, bare: true);
        Ui.Paint(_coin, Theme.Transparent, Theme.Transparent, Theme.PillInk);
        NameCoin();
        _talk.Tint();
        if (!Shown) _open = null;
        Refresh();
    }

    private void NameCoin()
    {
        AutomationProperties.SetName(_coin, _folded ? T("Déplier Suki") : T("Suki, demander un conseil"));
        ToolTipService.SetToolTip(_coin, _folded ? T("Déplier Suki") : T("Demander un conseil à Suki"));
    }

    /// <summary>
    /// Place de Suki sur la page affichée. <paramref name="home"/> : visible au repos. <paramref name="rest"/> : son
    /// expression. <paramref name="hero"/> : son visage est déjà dans la page. <paramref name="away"/> : réglages, elle s'en
    /// va jusqu'au retour. <paramref name="folded"/> : la page a sa pilule, repliée.
    /// </summary>
    public void Settle(bool home, Mood rest = Mood.Calm, bool hero = false, bool away = false, bool folded = false)
    {
        _folded = folded; NameCoin();
        _back = away || _back && (home || hero); _away = away;
        _unlocked = true; _hasHome = home; _rest = rest; _hero = hero;
        // Conseil demandé pendant la première analyse : il se met à jour quand elle finit.
        _open = home && _open?.Key == Waiting ? Ask?.Invoke() : null;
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
    public void Unsaved(string? why) { if (why == null || _unsaved == null) _quiet = false; _unsaved = why; Refresh(); }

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
        _talk.Face?.Set(Mood.Away);
    }

    /// <summary>Un menu s'ouvre en bas de la fenêtre : son conseil se referme, et elle s'efface si le menu arrive jusqu'à elle.</summary>
    public void Duck(bool on, bool reached = false) { _ducked = on && reached; if (on) _open = null; Refresh(); }

    /// <summary>La pilule de sélection est là : Suki lui laisse la place, ses messages passent au-dessus.</summary>
    public void Lift(bool up)
    {
        _busy = up;
        Margin = new Thickness(16, 0, Side, up ? 88 : Theme.DockBottom);
        Refresh();
    }

    /// <summary>Coffre verrouillé : elle se tait tout de suite et oublie tout, ses phrases peuvent nommer un élément.</summary>
    public void Forget()
    {
        _timer.Stop(); _message = null; _undo = null; _open = null; _arrival = null;
        _hasHome = false; _busy = false; _ducked = false; _hero = false; _away = false; _back = false; _folded = false; _quiet = false; _rest = Mood.Calm; _unlocked = false; _unsaved = null;
        Ask = null; Unfold = null; Call = null;
        Margin = new Thickness(16, 0, Side, Theme.DockBottom);
        Refresh();
        _shown = null; _bubble.Child = null; _talk.Wear(null, 0);
    }

    /// <summary>Échap depuis n'importe où dans la fenêtre : vrai si un conseil était ouvert.</summary>
    public bool Escape()
    {
        if (_message != null || _unsaved != null || _busy || _open == null) return false;
        Close();
        return true;
    }

    /// <summary>Le conseil se referme, elle reprend sa place.</summary>
    private void Close()
    {
        _open = null; Refresh();
        if (_coin.Visibility == Visibility.Visible) _coin.Focus(FocusState.Programmatic);
    }

    /// <summary>Au clavier, le bouton cliqué vient de disparaître : le focus passe au bouton principal de la bulle.</summary>
    private static void FocusLast(Border bubble) =>
        bubble.DispatcherQueue.TryEnqueue(() => { if ((bubble.Child as Grid)?.Children.LastOrDefault() is StackPanel { Children.Count: > 0 } row) row.Children.OfType<Button>().Take(2).Last().Focus(FocusState.Programmatic); });

    private object? _shown; // ce que la bulle affiche déjà : pas de rebond si rien ne change

    private void Refresh()
    {
        if (_held) return;
        object? now = _message is { } m ? (m.Text, m.Undo, m.Mood == Mood.Worried, WithFace) : _unsaved != null && !_quiet ? (_unsaved, WithFace) : _busy ? null : _open;
        HorizontalAlignment = Docked ? HorizontalAlignment.Right : HorizontalAlignment.Center; // à chaque fois : un message du verrouillage la laissait au milieu
        var coin = now == null && Shown && (_hasHome || _quiet && _unlocked) && !_busy && !_ducked;
        if (coin && !_smiling) (_coin.Content as SukiFace)?.Set(_quiet ? Mood.Worried : _rest);
        var there = _coin.Visibility == Visibility.Visible && !_leaving;
        // Réglages : la pilule, ou le conseil qu'elle donnait, s'en va d'un même mouvement.
        if (_away && now == null && (there || _talk.Face != null)) Leave();
        else if (_leaving && (!_away || now != null)) Gone();
        if (!_leaving) _coin.Visibility = coin ? Visibility.Visible : Visibility.Collapsed;
        if (coin && !there && !Return()) Motion.Pop(_coin, open: true, 38, fromBottom: true);
        if (coin) _back = false;

        if (Equals(now, _shown)) return;
        _shown = now;
        if (now == null) { _talk.Visibility = Visibility.Collapsed; _bubble.Child = null; _talk.Wear(null, 0); return; }

        var message = _message;
        if (message is { } say) Fill(say.Mood, say.Text, null, say.Undo == null ? null : Asukey.Core.L10n.Strings.Undo, () => { _timer.Stop(); _message = null; _undo = null; Refresh(); say.Undo?.Invoke(); }, null);
        else if (_unsaved != null && !_quiet) Fill(Mood.Worried, T("Pas encore enregistré"), T("{0} asukey réessaie tout seul, ne le ferme pas.", _unsaved), null, () => { }, null);
        else if (_open is { } advice)
            Fill(advice.Mood, advice.Title, advice.Detail, advice.Action, () => { _open = null; Refresh(); advice.Go?.Invoke(); }, Close);
        _talk.Visibility = Visibility.Visible;
        if (WithFace) _back = false; // la bulle l'a déjà ramenée
        if (Docked) Motion.Pop(_talk, open: true, 38, fromBottom: true); else Motion.Enter(_talk, 250, 8);
    }

    private void Fill(Mood mood, string title, string? detail, string? action, Action go, Action? close)
    {
        var row = new Grid();
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        _talk.Wear(WithFace ? mood : null, TalkFace, 18);
        var text = Ui.V(1, new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = detail == null ? FontWeights.Medium : FontWeights.SemiBold, Foreground = Theme.PillInk, TextWrapping = TextWrapping.Wrap });
        if (detail != null) text.Children.Add(new TextBlock { Text = detail, FontSize = Theme.Caption, Foreground = Theme.PillInk, TextWrapping = TextWrapping.Wrap });
        text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(0, 0, 12, 1);
        row.Children.Add(text);
        var buttons = Ui.H(2);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        if (close != null && Call is { } call)
        {
            var ask = PillButton(T("Demander"), () => { close(); call(); }, main: false);
            ToolTipService.SetToolTip(ask, T("Demande à Suki"));
            buttons.Children.Add(ask);
        }
        if (action != null) buttons.Children.Add(PillButton(action, go));
        if (close != null) buttons.Children.Add(FoldButton(close));
        SetColumn(buttons, 1); row.Children.Add(buttons);
        _bubble.Child = row;
        _bubble.MaxWidth = WithFace ? 620 : 560;
        _bubble.Padding = new Thickness(WithFace ? _talk.Room : 20, 7, buttons.Children.Count > 0 ? 7 : 20, 7);

        // Lu par le Narrateur sans prendre le focus.
        AutomationProperties.SetName(_bubble, detail == null ? title : title + ". " + detail);
        var live = (TextBlock)text.Children[0];
        AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Polite);
        if (detail != null) AutomationProperties.SetName(live, title + ". " + detail);
        DispatcherQueue.TryEnqueue(() => { if (live.IsLoaded) FrameworkElementAutomationPeer.CreatePeerForElement(live)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged); });
    }

    /// <summary>Le signe visible du repli, au bout de sa pilule (1.0.1).</summary>
    internal static Button FoldButton(Action fold)
    {
        var b = Ui.IconButton("\uE70D", T("Replier Suki"), fold, Theme.PillInk);
        b.CornerRadius = Theme.Pill(32); b.VerticalAlignment = VerticalAlignment.Center; b.RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        Ui.Paint(b, Theme.Transparent, Theme.PillHover, Theme.PillInk);
        return b;
    }

    /// <summary>Bouton posé sur une carte Suki ou message : marges symétriques et rayon Fluent 2.</summary>
    internal static Button PillButton(string label, Action click, bool main = true, double height = 32)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center },
            Height = height, MinHeight = height, Padding = new Thickness(14, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            FontSize = Theme.Body, FontWeight = main ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark,
        };
        var ink = main ? Theme.PillFill : Theme.PillInk;
        Ui.Paint(b, main ? Theme.PillInk : Theme.Transparent, main ? new SolidColorBrush(Theme.Mix(Theme.PillInk.Color, Theme.PillFill.Color, 0.14)) : Theme.PillHover, ink);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>
    /// En-tête de la Sentinelle et du changement pas à pas : le visage (si actif), le titre, et l'action.
    /// <paramref name="step"/> : étape en cours sur trois. En fenêtre étroite, l'action passe sous le texte.
    /// </summary>
    internal static SukiPill Hero(bool face, Mood mood, string title, string detail, Button? action, int step = 0, AutomationHeadingLevel level = AutomationHeadingLevel.Level1, Action? fold = null, bool folded = false, int? rollFrom = null)
    {
        const double wide = 42, small = 36, tall = 80;
        var g = new Grid { ColumnSpacing = 14, VerticalAlignment = VerticalAlignment.Center };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var ink = folded || !face ? Theme.Ink : Theme.PillInk;
        var heading = Ui.Heading(title, Theme.Subtitle); heading.Foreground = ink; heading.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetHeadingLevel(heading, level);
        FrameworkElement top = heading;
        var number = title.TakeWhile(char.IsDigit).Count();
        if (rollFrom is { } from && number > 0) // le score roule jusqu'à sa nouvelle valeur (1.0.1)
        {
            var score = new RollText(() => { var d = Ui.Heading("", Theme.Subtitle); d.Foreground = ink; return d; }) { Text = from.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(number, '0')[^number..] };
            AutomationProperties.SetAccessibilityView(score, AccessibilityView.Raw);
            AutomationProperties.SetName(heading, title);
            heading.Text = title[number..].TrimStart();
            var line = new Grid { ColumnSpacing = 5, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }, Children = { score, heading } };
            SetColumn(heading, 1);
            line.Loaded += async (_, _) => { await Task.Delay(140); score.Text = title[..number]; };
            top = line;
        }
        var text = Ui.V(4, top, new TextBlock { Text = detail, FontSize = Theme.Body, Foreground = !face && !folded ? Theme.Muted : ink, TextWrapping = TextWrapping.Wrap });
        if (step > 0)
        {
            AutomationProperties.SetName(heading, T("Étape {0} sur 3, en cours : {1}", step, title));
            var dots = Ui.H(4); dots.Margin = new Thickness(0, 6, 0, 0);
            for (var i = 1; i <= 3; i++) dots.Children.Add(new Border { Width = i == step ? 28 : 10, Height = 5, CornerRadius = Theme.Pill(5), Background = !face && !folded ? Theme.AccentFill : ink, Opacity = i <= step || Theme.HighContrast ? 1 : 0.35 });
            AutomationProperties.SetAccessibilityView(dots, AccessibilityView.Raw);
            text.Children.Add(dots);
        }
        text.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(text);
        if (action != null) { action.VerticalAlignment = VerticalAlignment.Center; SetColumn(action, 1); g.Children.Add(action); }
        if ((folded || !face) && action != null)
        {
            Ui.Paint(action, Theme.AccentFill, new SolidColorBrush(Theme.Mix(Theme.AccentFill.Color, Theme.OnAccentFill.Color, 0.14)), Theme.OnAccentFill);
            action.RequestedTheme = ElementTheme.Default;
        }
        var hero = new SukiPill { Fold = fold };
        var pill = hero.Pill;
        if (folded) { pill.Background = Theme.Transparent; pill.BorderThickness = new Thickness(0); }
        else if (!face) { pill.Background = Theme.CardBg; pill.BorderBrush = Theme.LayerStroke; pill.BorderThickness = new Thickness(1); }
        pill.MinHeight = folded ? 0 : tall; pill.CornerRadius = folded ? default : Theme.RadiusCard; pill.Child = g;
        void Pad(bool narrow)
        {
            if (face) hero.Fit(narrow ? small : wide, narrow ? 24 : 30);
            pill.Padding = folded ? default : new Thickness(face ? hero.Room + 4 : 20, 14, 20, 14);
        }
        if (face) hero.Wear(mood, wide, 30);
        Pad(false);
        var stacked = false;
        pill.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 560;
            if (narrow == stacked) return;
            stacked = narrow;
            Pad(narrow);
            pill.CornerRadius = folded ? default : Theme.RadiusCard;
            if (action == null) return;
            SetColumn(action, narrow ? 0 : 1); SetRow(action, narrow ? 1 : 0);
            action.Margin = new Thickness(0, narrow ? 14 : 0, 0, 0);
            action.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        };
        return hero;
    }
}
