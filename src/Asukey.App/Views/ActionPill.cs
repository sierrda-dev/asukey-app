using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Pilule d'actions (1.0.0) : des icônes avec un mot dessous, sur une ligne, noire en clair et blanche en sombre. Sert aux
/// options de la fiche, au menu du compte, aux filtres, à « Nouvel élément » et à la sélection de plusieurs éléments.
/// </summary>
internal sealed partial class ActionPill : Grid
{
    private const double Inner = 52;
    public const double Outer = 62;

    private readonly Grid _row = new() { Height = Inner, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled }; // flèches ← → entre les actions
    private readonly List<TextBlock> _labels = [];
    private double _wanted = 18; // marges et contour
    private double? _first; // largeur à l'ouverture

    /// <summary>Une action a été choisie : la pilule doit se refermer avant de l'exécuter.</summary>
    public Action? Picked { get; set; }

    public int Count => _labels.Count;

    /// <summary>Largeur où chaque libellé tient à l'aise.</summary>
    public double Wanted => _wanted;

    public ActionPill()
    {
        Background = Theme.MenuFill; BorderBrush = Theme.PillLine; BorderThickness = new Thickness(1); CornerRadius = Theme.Pill(Outer); Padding = new Thickness(8, 4, 8, 4);
        RequestedTheme = ElementTheme.Dark; // contour de focus lisible sur la pilule
        Children.Add(_row);
        SizeChanged += (_, e) => FitLabels(e.NewSize.Width);
    }

    /// <summary>
    /// Remplace les actions par d'autres, dans la même pilule (« Autres » catégories, puis « Retour »). Elle ne s'élargit
    /// jamais au-delà de sa première largeur : elle resterait sinon coupée au bord de la fenêtre.
    /// </summary>
    public void Refill(Action<ActionPill> fill)
    {
        var max = _first ??= Width;
        _row.Children.Clear(); _row.ColumnDefinitions.Clear(); _labels.Clear(); _wanted = 18;
        fill(this);
        if (!double.IsNaN(max)) Width = Math.Min(_wanted, max);
        FitLabels(double.IsNaN(Width) ? ActualWidth : Width);
        Motion.Enter(_row, Motion.SwapMs, 4);
        // Le bouton cliqué n'existe plus : le clavier repart de la première action.
        DispatcherQueue.TryEnqueue(() => _row.Children.OfType<Button>().FirstOrDefault()?.Focus(FocusState.Programmatic));
    }

    /// <summary>Place réduite : texte plus petit, puis les icônes seules (le libellé reste dans l'infobulle).</summary>
    private void FitLabels(double width)
    {
        var ratio = width / _wanted;
        foreach (var l in _labels)
        {
            l.FontSize = ratio < 0.85 ? 12 : Theme.Caption;
            l.Visibility = ratio < 0.68 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>
    /// <paramref name="on"/> : choix en vigueur (catégorie, tri), en gras sur un fond à peine teinté.
    /// <paramref name="stay"/> : la pilule reste ouverte.
    /// </summary>
    public void Add(string label, string tip, string glyph, Action run, bool danger = false, MenuFlyout? menu = null, bool on = false, bool stay = false)
    {
        var ink = Theme.MenuInk;
        var text = new TextBlock { Text = label, FontSize = Theme.Caption, FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center };
        _labels.Add(text);
        var icon = Ui.Icon(glyph, 18, ink); icon.HorizontalAlignment = HorizontalAlignment.Center;
        var b = new Button
        {
            Content = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { icon, text } },
            Height = Inner, MinWidth = 0, Padding = new Thickness(0), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(0), // 16 : un arrondi plus grand coupait la première lettre
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        Ui.Paint(b, on ? Theme.MenuOn : Theme.Transparent, on ? Theme.MenuOn : Theme.MenuHover, ink);
        AutomationProperties.SetName(b, on ? T("{0} (choisi)", tip) : tip); ToolTipService.SetToolTip(b, tip);
        if (menu != null) b.Flyout = menu;
        else b.Click += (_, _) => { if (!stay) Picked?.Invoke(); run(); };
        // Largeur selon le libellé : « Remplissage » a besoin de plus de place que « Aide ».
        var weight = label.Length + 5;
        _wanted += weight * 6;
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
        SetColumn(b, _row.ColumnDefinitions.Count - 1); _row.Children.Add(b);
    }

    /// <summary>Texte à gauche des actions (« 3 éléments »), avec une précision facultative dessous.</summary>
    public void Caption(string text, string? detail = null)
    {
        var s = Ui.V(0, new TextBlock { Text = text, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.MenuInk });
        if (detail != null) s.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = Theme.MenuInk, Opacity = 0.75 });
        s.Margin = new Thickness(12, 0, 10, 0); s.VerticalAlignment = VerticalAlignment.Center;
        s.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        _wanted += Math.Max(s.DesiredSize.Width, 40);
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(s, _row.ColumnDefinitions.Count - 1); _row.Children.Add(s);
    }

#if CAPTURES
    /// <summary>Clic simulé pour les captures d'écran.</summary>
    internal bool TryPress(string tip)
    {
        if (_row.Children.OfType<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == tip) is not { } b) return false;
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(b)).Invoke();
        return true;
    }
#endif

    /// <summary>Trait fin entre deux groupes d'actions.</summary>
    public void Separator()
    {
        _wanted += 9;
        var line = new Border { Width = 1, Height = 32, Margin = new Thickness(4, 0, 4, 0), Background = Theme.MenuRule, VerticalAlignment = VerticalAlignment.Center };
        _row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(line, _row.ColumnDefinitions.Count - 1); _row.Children.Add(line);
    }

    /// <summary>
    /// Pilule flottante au-dessus d'un bouton ou, dans une barre, à côté de lui (1.0.1) : elle sort du bouton, sur la barre
    /// elle-même, et ne recouvre ni ne déplace la page. <paramref name="fill"/> la remplit à chaque ouverture. Un clic
    /// ailleurs, sur le bouton, ou Échap la referme.
    /// </summary>
    public static Flyout Floating(Action<ActionPill> fill, FlyoutPlacementMode placement)
    {
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Theme.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, Theme.Pill(Outer)));
        style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 1000d));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0d));
        style.Setters.Add(new Setter(ScrollViewer.HorizontalScrollModeProperty, ScrollMode.Disabled));
        style.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        style.Setters.Add(new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        var f = new Flyout { Placement = placement, FlyoutPresenterStyle = style, AreOpenCloseAnimationsEnabled = false, Content = new Border() };
        var up = placement is FlyoutPlacementMode.Top or FlyoutPlacementMode.TopEdgeAlignedLeft or FlyoutPlacementMode.TopEdgeAlignedRight;
        var left = placement == FlyoutPlacementMode.Left;
        var beside = left || placement == FlyoutPlacementMode.Right;
        f.Opening += (_, _) =>
        {
            var pill = new ActionPill { Picked = f.Hide };
            fill(pill);
            var room = (f.Target?.XamlRoot ?? f.XamlRoot)?.Size.Width / Theme.Zoom ?? pill.Wanted + 24;
            if (beside && f.Target is FrameworkElement target)
            {
                // La place de ce côté du bouton ; trop étroite, la pilule passe dessous.
                var at = target.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, target.ActualWidth, target.ActualHeight));
                // En haut à droite, les boutons de la fenêtre passent devant tout : la pilule s'arrête avant eux.
                var end = at.Top / Theme.Zoom < Theme.HeaderHeight / 2 ? room - MainWindow.CaptionWidth / Theme.Zoom : room;
                var free = (left ? at.Left / Theme.Zoom : end - at.Right / Theme.Zoom) - 16;
                f.Placement = free >= pill.Wanted * 0.6 ? placement : FlyoutPlacementMode.Bottom;
                if (f.Placement == placement) room = free + 36;
            }
            // Pas de marge sur la pilule : l'ombre suivrait la marge et non son contour.
            pill.Width = Math.Min(pill.Wanted, room - 36);
            f.Content = pill;
            Motion.Pop(pill, open: true, beside ? 0 : 32, fromLeft: !left, fromBottom: up, fromMiddle: beside);
        };
        // Sur la barre de titre, Windows prendrait les clics entre deux boutons pour un déplacement de la fenêtre.
        f.Opened += (_, _) => App.Window.Cover(f.Content as FrameworkElement);
        f.Closed += (_, _) => App.Window.Cover(null);
        return f;
    }
}
