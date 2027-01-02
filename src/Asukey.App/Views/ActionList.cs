using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Menu en liste (1.0.1) : une action par ligne, son icône en couleur, son raccourci à droite. Il s'ouvre sous son bouton,
/// par-dessus la page, sans la déplacer et sans toucher le haut de la fenêtre. Sert à « Nouvel élément », aux options de la
/// fiche, à « Filtrer » et au menu du compte ; la sélection de plusieurs éléments garde <see cref="ActionPill"/>.
/// </summary>
internal sealed partial class ActionList : Grid
{
    private const double RowHeight = 40;

    private readonly StackPanel _rows = new() { Spacing = 1, XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled }; // flèches ↑ ↓ entre les actions

    /// <summary>Une action a été choisie : le menu doit se refermer avant de l'exécuter.</summary>
    public Action? Picked { get; set; }

    public int Count { get; private set; }

    public ActionList()
    {
        Background = Theme.MenuPlate; BorderBrush = Theme.MenuLine; BorderThickness = new Thickness(1); CornerRadius = Theme.RadiusCard; Padding = new Thickness(6);
        MinWidth = 232; MaxWidth = 380;
        Children.Add(_rows);
    }

    /// <summary>Remplace les actions par d'autres, dans le même menu (« Autres » catégories, puis « Retour »).</summary>
    /// <param name="quiet">Mêmes lignes, seule la coche change : ni mouvement, ni retour du clavier en haut.</param>
    public void Refill(Action<ActionList> fill, bool quiet = false)
    {
        var at = quiet ? _rows.Children.OfType<Button>().ToList().FindIndex(b => b.FocusState != FocusState.Unfocused) : 0;
        MinWidth = Math.Max(MinWidth, ActualWidth); // la largeur ne saute pas d'une liste à l'autre
        _rows.Children.Clear(); Count = 0;
        fill(this);
        if (!quiet) Motion.Enter(_rows, Motion.SwapMs, 4);
        // Le bouton cliqué n'existe plus : le clavier repart de la première action.
        DispatcherQueue.TryEnqueue(() => _rows.Children.OfType<Button>().ElementAtOrDefault(Math.Max(0, at))?.Focus(FocusState.Programmatic));
    }

    /// <summary>
    /// <paramref name="label"/> : le nom de l'action, avec son raccourci ou un nombre entre parenthèses à la fin (affiché à
    /// droite). <paramref name="on"/> : choix en vigueur, coché. <paramref name="stay"/> : le menu reste ouvert.
    /// </summary>
    public void Add(string label, string glyph, Action run, bool danger = false, MenuFlyout? menu = null, bool on = false, bool stay = false)
    {
        Count++;
        var end = Tail().Match(label);
        var name = end.Success ? label[..end.Index] : label;
        var ink = danger ? Theme.Bad : Theme.Ink;
        var g = new Grid { ColumnSpacing = 12 };
        foreach (var w in new[] { new GridLength(20), new GridLength(1, GridUnitType.Star), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var icon = Ui.Icon(glyph, 16, danger ? Theme.Bad : (on ? Theme.AccentText : Theme.Ink2)); icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var text = new TextBlock { Text = name, FontSize = Theme.Body, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(text, 1); g.Children.Add(text);
        FrameworkElement? side = menu != null ? Ui.Icon("\uE76C", 12, Theme.Muted) : end.Success
            ? new TextBlock { Text = end.Groups[1].Value, FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(12, 0, 0, 0) }
            : on ? Ui.Icon("\uE73E", 14, Theme.AccentText) : null;
        if (side != null) { side.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(side, 2); g.Children.Add(side); }
        var b = new Button
        {
            Content = g, Height = RowHeight, Padding = new Thickness(12, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Paint(b, on ? Theme.Selected : Theme.Transparent, Theme.Hover, ink);
        AutomationProperties.SetName(b, on ? T("{0} (choisi)", label) : label);
        if (menu != null) b.Flyout = menu;
        else b.Click += (_, _) => { if (!stay) Picked?.Invoke(); run(); };
        _rows.Children.Add(b);
    }

    /// <summary>Titre gris d'un groupe d'actions, précédé d'un trait s'il n'est pas le premier.</summary>
    public void Header(string text)
    {
        if (Count > 0) Separator();
        var t = new TextBlock { Text = text, FontSize = Theme.Caption, FontWeight = FontWeights.SemiBold, Foreground = Theme.Muted, Margin = new Thickness(12, Count > 0 ? 4 : 8, 12, 5) };
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        _rows.Children.Add(t);
    }

    /// <summary>Trait fin entre deux groupes d'actions.</summary>
    public void Separator() => _rows.Children.Add(new Border { Height = 1, Margin = new Thickness(12, 5, 12, 5), Background = Theme.Hairline });

    [GeneratedRegex(@" \(([^()]+)\)$")]
    private static partial Regex Tail();

#if CAPTURES
    /// <summary>Clic simulé pour les captures d'écran.</summary>
    internal bool TryPress(string label)
    {
        if (_rows.Children.OfType<Button>().FirstOrDefault(b => AutomationProperties.GetName(b) == label) is not { } b) return false;
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(b)).Invoke();
        return true;
    }
#endif

    /// <summary>
    /// Le menu flottant d'un bouton. <paramref name="fill"/> le remplit à chaque ouverture. Un clic ailleurs, sur le
    /// bouton, ou Échap le referme.
    /// </summary>
    public static Flyout Floating(Action<ActionList> fill, FlyoutPlacementMode placement)
    {
        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Theme.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, Theme.RadiusCard));
        style.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0d));
        style.Setters.Add(new Setter(ScrollViewer.HorizontalScrollModeProperty, ScrollMode.Disabled));
        style.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
        var f = new Flyout { Placement = placement, FlyoutPresenterStyle = style, AreOpenCloseAnimationsEnabled = false, Content = new Border() };
        var up = placement is FlyoutPlacementMode.TopEdgeAlignedLeft or FlyoutPlacementMode.TopEdgeAlignedRight;
        var left = placement is FlyoutPlacementMode.TopEdgeAlignedLeft or FlyoutPlacementMode.BottomEdgeAlignedLeft;
        f.Opening += (_, _) =>
        {
            var list = new ActionList { Picked = f.Hide };
            fill(list);
            f.Content = list;
            Motion.Drop(list, fromLeft: left, fromBottom: up);
        };
        // Le haut du menu frôle la barre de titre : Windows y prendrait les clics pour un déplacement de la fenêtre.
        f.Opened += (_, _) => App.Window.Cover(f.Content as FrameworkElement);
        f.Closed += (_, _) => App.Window.Cover(null);
        return f;
    }
}
