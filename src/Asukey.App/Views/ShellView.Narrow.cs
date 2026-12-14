using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Fenêtre étroite (0.4.1), comme les apps de Windows 11 quand on les ancre sur un côté de l'écran :
///  • moins de 1 000 px : la barre latérale se masque d'elle-même (le bouton du volet l'affiche le temps de choisir) ;
///  • moins de 720 px : une seule colonne, la liste ou la fiche ; la fiche a un bouton « ← » pour revenir à la liste
///    (Échap aussi), la barre du haut se resserre (« + » seul, Aide et ← → masqués).
/// Rien n'est retenu : en élargissant la fenêtre, tout revient comme avant.
/// </summary>
public sealed partial class ShellView
{
    private const double SidebarAutoWidth = 1000, NarrowWidth = 720, CompactTopWidth = 640, ListWidth = 300;

    private readonly ColumnDefinition _listCol = new() { Width = new GridLength(ListWidth) };
    private readonly ColumnDefinition _detailCol = new() { Width = new GridLength(1, GridUnitType.Star) };
    private Grid _listPane = null!;
    private readonly Grid _detailHost = new();
    private readonly Border _detailBack = new() { Padding = new Thickness(8, 6, 8, 0), Visibility = Visibility.Collapsed };
    private Button _newItem = null!;
    private Button _help = null!;
    private object? _newItemContent;
    private Thickness _newItemPadding;
    private bool _autoHidden, _peek, _narrow, _narrowDetail, _compactTop;

    private Grid BuildDetailHost()
    {
        _detailHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _detailHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var back = new Button
        {
            Content = Ui.H(8, Ui.Icon("", 14, Theme.AccentText), new TextBlock { Text = T("Liste"), FontSize = Theme.Body, Foreground = Theme.AccentText }),
            Padding = new Thickness(10, 6, 12, 7), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
        };
        Ui.Paint(back, Theme.Transparent, Theme.Hover, Theme.AccentText);
        back.Click += (_, _) => ShowNarrowList();
        AutomationProperties.SetName(back, T("Revenir à la liste"));
        ToolTipService.SetToolTip(back, T("Revenir à la liste (Échap)"));
        _detailBack.Child = back;
        _detailHost.Children.Add(_detailBack);
        Grid.SetRow(_detail, 1); _detailHost.Children.Add(_detail);
        _detailHost.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || !_narrow || !_narrowDetail || e.Handled) return;
            e.Handled = true; ShowNarrowList();
        };
        return _detailHost;
    }

    private void InitNarrow()
    {
        _newItemContent = _newItem.Content; _newItemPadding = _newItem.Padding;
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);
        _repeater.KeyDown += (_, e) =>
        {
            // Entrée sur une ligne : ouvre la fiche en fenêtre étroite (les flèches restent dans la liste).
            if (e.Key == VirtualKey.Enter && _narrow && _selected != null && !BulkActive) { e.Handled = true; ShowNarrowDetail(); FocusDetail(); }
        };
    }

    private void ApplyWidth(double width)
    {
        if (width <= 0) return;
        var auto = width < SidebarAutoWidth;
        if (auto != _autoHidden)
        {
            _autoHidden = auto; _peek = false;
            StopPaneAnimation();
            ApplyPaneState(PaneHidden ? 0 : SideWidth);
        }
        var narrow = width < NarrowWidth;
        if (narrow != _narrow) { _narrow = narrow; if (!narrow) _narrowDetail = false; ApplyBrowseLayout(); }
        var compact = width < CompactTopWidth;
        if (compact != _compactTop)
        {
            _compactTop = compact;
            _newItem.Content = compact ? Ui.Icon("", 14, Theme.White) : _newItemContent;
            _newItem.Padding = compact ? new Thickness(9, 0, 9, 0) : _newItemPadding;
            AutomationProperties.SetName(_newItem, T("Nouvel élément"));
            _help.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            _back.Visibility = _forward.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Search.MinWidth = compact ? 120 : 260;
            _window.RefreshRegions();
        }
    }

    /// <summary>Colonnes de la liste et de la fiche selon la largeur : côte à côte, ou l'une ou l'autre.</summary>
    private void ApplyBrowseLayout()
    {
        if (!_narrow)
        {
            _listCol.Width = new GridLength(ListWidth); _detailCol.Width = new GridLength(1, GridUnitType.Star);
            _listPane.Visibility = Visibility.Visible; _detailHost.Visibility = Visibility.Visible;
            _listPane.BorderThickness = new Thickness(0, 0, 1, 0);
            _detailBack.Visibility = Visibility.Collapsed;
        }
        else if (_narrowDetail)
        {
            _listCol.Width = new GridLength(0); _detailCol.Width = new GridLength(1, GridUnitType.Star);
            _listPane.Visibility = Visibility.Collapsed; _detailHost.Visibility = Visibility.Visible;
            _detailBack.Visibility = Visibility.Visible;
        }
        else
        {
            _listCol.Width = new GridLength(1, GridUnitType.Star); _detailCol.Width = new GridLength(0);
            _listPane.Visibility = Visibility.Visible; _detailHost.Visibility = Visibility.Collapsed;
            _listPane.BorderThickness = new Thickness(0);
        }
    }

    /// <summary>Un élément vient d'être ouvert : en fenêtre étroite, la fiche prend la place de la liste.</summary>
    private void ShowNarrowDetail()
    {
        if (!_narrow || _narrowDetail) return;
        _narrowDetail = true;
        ApplyBrowseLayout();
    }

    private void ShowNarrowList()
    {
        if (!_narrowDetail) return;
        _narrowDetail = false;
        ApplyBrowseLayout();
        // Retour sur la ligne de l'élément qui était ouvert, au clavier comme à la souris.
        if (_selected != null && _entryIndex.TryGetValue(_selected, out var i) && _repeater.GetOrCreateElement(i) is Control row)
        {
            row.UpdateLayout();
            row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
            row.Focus(FocusState.Programmatic);
        }
    }

    /// <summary>Rubrique changée : la liste revient, et la barre latérale affichée en passant se referme.</summary>
    private void ResetNarrowOnNavigate()
    {
        if (_narrowDetail) { _narrowDetail = false; ApplyBrowseLayout(); }
        if (_autoHidden && _peek) { _peek = false; AnimatePane(collapsed: true); }
    }

    private void FocusDetail()
    {
        if (_detail.Content is UIElement e) _ = FocusManager.TryFocusAsync(e, FocusState.Keyboard);
    }
}
