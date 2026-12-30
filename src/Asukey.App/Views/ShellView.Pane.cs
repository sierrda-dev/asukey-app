using Asukey.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Barre latérale repliable (0.3.1) : le bouton de volet, en haut de la barre, la masque en la faisant glisser vers la gauche ;
/// la liste prend alors toute la place, et ⋮ + volet passent en haut à gauche.
/// L'état est retenu d'un lancement à l'autre. Sans animation quand Windows les coupe.
/// </summary>
public sealed partial class ShellView
{
    private const double SideWidth = 248;
    private const double PaneAnimationMs = 220;

    private readonly ColumnDefinition _sideCol;
    private readonly List<FrameworkElement> _sideParts = [];
    private readonly StackPanel _paneTools = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _listTitle = new()
    {
        FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = Theme.BodyLarge, Foreground = Theme.Ink,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };
    private Border? _glassLayer; // couche claire de la liste : coin arrondi seulement à côté de la barre latérale
    private Border? _mainBg;
    private bool _sideCollapsed;
    private EventHandler<object>? _paneTick;

    /// <summary>État de départ, sans animation : celui retenu au dernier lancement.</summary>
    private void InitSidebarPane()
    {
        _sideCollapsed = _host.Settings.SidebarCollapsed;
        // Fondus facultatifs : une erreur d'animation ne doit jamais empêcher l'ouverture du coffre.
        try
        {
            _paneTools.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
        }
        catch (Exception e) { Diagnostics.Log("Volet, fondu : " + e.Message); }
        ApplyPaneState(PaneHidden ? 0 : SideWidth);
        Unloaded += (_, _) => StopPaneAnimation();
    }

    /// <summary>
    /// Barre latérale masquée à l'écran ? Fenêtre étroite (0.4.1) : masquée d'office, le bouton du volet l'affiche le
    /// temps de choisir une rubrique, sans toucher au choix retenu pour une fenêtre large.
    /// </summary>
    private bool PaneHidden => _autoHidden ? !_peek : _sideCollapsed;

    /// <summary>Masque ou affiche la barre latérale, avec un glissement de 220 ms (accélération douce en sortie).</summary>
    private void SetSidebarCollapsed(bool collapsed)
    {
        if (_autoHidden)
        {
            if (_peek == !collapsed) return;
            _peek = !collapsed; // fenêtre étroite : affichage passager, non retenu
        }
        else
        {
            if (collapsed == _sideCollapsed) return;
            _sideCollapsed = collapsed;
            _host.Settings.SidebarCollapsed = collapsed;
            _host.SaveSettings();
        }
        AnimatePane(collapsed);
    }

    private void AnimatePane(bool collapsed)
    {
        StopPaneAnimation();

        var from = _sideCol.Width.Value;
        var to = collapsed ? 0 : SideWidth;
        if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled || Math.Abs(from - to) < 1)
        {
            ApplyPaneState(to);
            return;
        }
        // Pendant le glissement : la barre reste visible (elle sort par la gauche) ; ⋮ + volet n'apparaissent qu'une fois repliée.
        foreach (var p in _sideParts) p.Visibility = Visibility.Visible;
        if (!collapsed) { _paneTools.Opacity = 0; _paneTools.Visibility = Visibility.Collapsed; }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _paneTick = (_, _) =>
        {
            var t = Math.Min(1, clock.Elapsed.TotalMilliseconds / PaneAnimationMs);
            var eased = 1 - Math.Pow(1 - t, 3);
            _sideCol.Width = new GridLength(from + (to - from) * eased);
            if (t >= 1) { StopPaneAnimation(); ApplyPaneState(to); }
        };
        CompositionTarget.Rendering += _paneTick;
    }

    private void StopPaneAnimation()
    {
        if (_paneTick == null) return;
        CompositionTarget.Rendering -= _paneTick;
        _paneTick = null;
    }

    /// <summary>Pose l'état final : largeur de colonne, éléments masqués (hors tabulation), zones cliquables.</summary>
    private void ApplyPaneState(double width)
    {
        if (_settingsOpen) width = 0; // Réglages : la colonne de gauche est la liste des rubriques
        _sideCol.Width = new GridLength(width);
        var hidden = width <= 0;
        foreach (var p in _sideParts) p.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        _paneTools.Visibility = hidden && !_settingsOpen ? Visibility.Visible : Visibility.Collapsed;
        _paneTools.Opacity = hidden && !_settingsOpen ? 1 : 0;
        if (_glassLayer != null)
        {
            _glassLayer.CornerRadius = hidden ? new CornerRadius(0) : Theme.RadiusLayer;
            _glassLayer.BorderThickness = new Thickness(hidden ? 0 : 1, 1, 0, 0);
        }
        _window.RefreshRegions();
    }

    /// <summary>Titre de la vue en haut de la liste (« Tous les éléments », nom du coffre…), toujours affiché depuis la 1.0.0.</summary>
    private void UpdateListTitle()
    {
        if (_host.Session == null) return;
        var title = _filter switch
        {
            "all" => T("Tous les éléments"),
            "fav" => T("Favoris"),
            "archived" => T("Archives"),
            "trash" => T("Corbeille"), // même nom sur toutes les apps (0.4.2)
            _ when _filter.StartsWith("vault:", StringComparison.Ordinal) => S.Vaults.FirstOrDefault(v => v.Id == _filter[6..])?.Name ?? "",
            _ when _filter.StartsWith("tag:", StringComparison.Ordinal) => _filter[4..],
            _ when _filter.StartsWith("cat:", StringComparison.Ordinal) => Ui.CategoryLabel(_filter[4..]),
            _ => "",
        };
        _listTitle.Text = title;
    }
}
