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
///    Accueil, liste, Sentinelle et la recherche restent visibles ;
///  • moins de 720 px : une seule colonne, la liste ou la fiche ; la fiche a un bouton « ← » pour revenir à la liste
///    (Échap aussi), la barre du haut se resserre (« + » seul, ← masqué).
/// Rien n'est retenu : en élargissant la fenêtre, tout revient comme avant.
/// </summary>
public sealed partial class ShellView
{
    internal const double NarrowWidth = 720;
    private const double SidebarAutoWidth = 1000, CompactTopWidth = 640, ListWidth = 320;

    private readonly ColumnDefinition _listCol = new() { Width = new GridLength(ListWidth) };
    private readonly ColumnDefinition _detailCol = new() { Width = new GridLength(1, GridUnitType.Star) };
    private Grid _listPane = null!;
    private readonly Grid _detailHost = new();
    private readonly Border _detailBack = new() { Padding = new Thickness(8, 6, 8, 0), Visibility = Visibility.Collapsed };
    private Button _newItem = null!;
    private object? _newItemContent;
    private Thickness _newItemPadding;
    private bool _autoHidden, _peek, _narrow, _narrowDetail, _compactTop, _settingsOpen;
    private readonly StackPanel _narrowDest = new() { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(14, 4, 14, 8), Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, Button> _destButtons = [];
    private Border? _destAlerts;

    /// <summary>Quatre destinations en fenêtre étroite : Accueil, liste, Sentinelle, et la recherche déjà dans la barre du haut.</summary>
    private void InitNarrowDest()
    {
        void Dest(string tag, string name, string glyph)
        {
            var b = new Button
            {
                Content = Ui.H(8, Ui.Icon(glyph, 14, Theme.Ink), new TextBlock { Text = name, FontSize = Theme.Body, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center }),
                Padding = new Thickness(12, 0, 12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center,
            };
            Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => Navigate(tag);
            _narrowDest.Children.Add(b);
            _destButtons[tag] = b;
        }
        Dest("home", T("Accueil"), "\uE80F");
        Dest("all", T("Liste"), "\uE8FD");
        Dest("watchtower", T("Sentinelle"), "\uE83D");
        AutomationProperties.SetName(_narrowDest, T("Navigation"));
    }

    /// <summary>Pastille du nombre de mots de passe à changer, comme dans la barre latérale.</summary>
    private void MarkNarrowAlerts(int alerts)
    {
        if (!_destButtons.TryGetValue("watchtower", out var b) || b.Content is not StackPanel row) return;
        if (_destAlerts != null) row.Children.Remove(_destAlerts);
        _destAlerts = alerts > 0 ? AlertBadge(alerts) : null;
        if (_destAlerts != null) row.Children.Add(_destAlerts);
        AutomationProperties.SetName(b, alerts > 0 ? T("Sentinelle") + ", " + (alerts == 1 ? T("1 mot de passe à changer") : T("{0} mots de passe à changer", alerts)) : T("Sentinelle"));
    }

    private void ApplyNarrowDest()
    {
        var show = _autoHidden && !_settingsOpen;
        _narrowDest.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        foreach (var (tag, b) in _destButtons)
        {
            var on = tag == "all" ? _filter is not ("home" or "watchtower" or "settings") : _filter == tag;
            Ui.Paint(b, on ? Theme.Selected : Theme.Transparent, on ? Theme.Selected : Theme.Hover, on ? Theme.AccentText : Theme.Ink);
            if (b.Content is StackPanel row)
                foreach (var child in row.Children)
                    if (child is TextBlock t) { t.Foreground = on ? Theme.AccentText : Theme.Ink; t.FontWeight = on ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal; }
                    else if (child is FontIcon icon) icon.Foreground = on ? Theme.AccentText : Theme.Ink;
        }
    }

    /// <summary>Réglages : la barre du coffre cède la place à la liste des rubriques, sur toute la largeur.</summary>
    private void ApplySettingsChrome(bool on)
    {
        _settingsOpen = on;
        if (on)
        {
            StopPaneAnimation();
            ApplyPaneState(0);
            Grid.SetColumn(_main, 0); Grid.SetColumnSpan(_main, 2);
            if (_mainBg != null) { Grid.SetColumn(_mainBg, 0); Grid.SetColumnSpan(_mainBg, 2); }
            if (_topBar != null) { Grid.SetColumn(_topBar, 0); Grid.SetColumnSpan(_topBar, 2); }
        }
        else
        {
            Grid.SetColumn(_main, 1); Grid.SetColumnSpan(_main, 1);
            if (_mainBg != null) { Grid.SetColumn(_mainBg, 1); Grid.SetColumnSpan(_mainBg, 1); }
            if (_topBar != null) { Grid.SetColumn(_topBar, 1); Grid.SetColumnSpan(_topBar, 1); }
            ApplyPaneState(PaneHidden ? 0 : SideWidth);
        }
        ApplyNarrowDest();
        _window.RefreshRegions();
    }

    private Grid BuildDetailHost()
    {
        _detailHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _detailHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var back = new Button
        {
            Content = Ui.H(8, Ui.Icon("", 14, Theme.AccentText), new TextBlock { Text = T("Liste"), FontSize = Theme.Body, Foreground = Theme.AccentText, VerticalAlignment = VerticalAlignment.Center }),
            Height = 32, MinHeight = 32, Padding = new Thickness(10, 0, 12, 0), VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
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
            e.Handled = true;
            if (!_window.Suki.Escape()) ShowNarrowList();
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
        ApplyNarrowDest();
        var narrow = width < NarrowWidth;
        if (narrow != _narrow) { _narrow = narrow; if (!narrow) _narrowDetail = false; ApplyBrowseLayout(); }
        var compact = width < CompactTopWidth;
        if (compact != _compactTop)
        {
            _compactTop = compact;
            _newItem.Content = compact ? Ui.Icon("", 14, Theme.White) : _newItemContent;
            _newItem.Padding = compact ? new Thickness(9, 0, 9, 0) : _newItemPadding;
            AutomationProperties.SetName(_newItem, T("Nouvel élément"));
            _back.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Search.MinWidth = compact ? 120 : 220;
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
        UpdateSuki();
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
