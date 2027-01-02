using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Entrées de la liste virtualisée (0.1.4) : titres de groupe, éléments, total en bas.</summary>
internal abstract class ListEntry;
internal sealed class HeaderEntry(string text, bool first) : ListEntry { public string Text { get; } = text; public bool First { get; } = first; }
internal sealed class ItemEntry(VaultItem item) : ListEntry { public VaultItem Item { get; set; } = item; }
internal sealed class FooterEntry(string text) : ListEntry { public string Text { get; } = text; }

/// <summary>
/// Ligne de la liste, réutilisée en défilant : seules les lignes visibles existent (une vingtaine), quel que soit le
/// nombre d'éléments : icône, titre en gras, sous-titre, pastille Sentinelle, sélection en trois états (accent plein, survol, gris).
/// </summary>
internal sealed class RowView
{
    private readonly Grid _grid = new() { ColumnSpacing = 12 };
    // Textes de Fluent (0.3.0) : titre en Body 14, sous-titre en Caption 12, comme l'Explorateur et Paramètres. La densité
    // « Compact » (0.1.5.1) serre les marges et les icônes, plus les textes.
    private readonly TextBlock _title = new() { FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }; // nom du site en gras (0.3.1)
    private readonly TextBlock _sub = new() { FontSize = Theme.Caption, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _dot = new() { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _issue = new() { FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Border _flagPill = new() { CornerRadius = Theme.Pill(20), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly StackPanel _quickCopy = new() { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly Button _copyUserBtn;
    private readonly Button _copyPwBtn;
    private UIElement? _icon;
    private (string Category, string Title, string Url) _iconKey;
    public Grid Root { get; }
    public Button Button { get; }
    public string Id { get; private set; } = "";
    public VaultItem? Item { get; private set; }

    // Case à cocher sur l'icône (1.0.0) : grise au survol de l'icône, pleine quand l'élément est coché.
    private readonly Border _check = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly double _iconSize = Theme.Compact ? 28 : 36;
    private bool _picked, _overIcon, _pickClick, _critical;

    public RowView(Action<string> select, Action<string> pick, Action<VaultItem, string>? quickCopy = null)
    {
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // Le mot de problème reste sur la ligne du titre : le sous-titre (identifiant) garde toute sa largeur.
        var titleRow = new Grid { ColumnSpacing = 8 };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(_title);
        _flagPill.Child = Ui.H(5, _dot, _issue);
        Grid.SetColumn(_flagPill, 1); titleRow.Children.Add(_flagPill);
        var meta = Ui.V(2, titleRow, _sub); meta.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(meta, 1); _grid.Children.Add(meta);
        _check.Width = _check.Height = _iconSize; _check.CornerRadius = Theme.Tile(_iconSize);
        _grid.Children.Add(_check);
        // Fond de la ligne dessiné par asukey (0.3.1) et non par les états du bouton de WinUI : ses couleurs de survol et
        // d'appui, fixées une fois pour toutes, laissaient voir un mauvais bleu après un clic. Le bouton reste
        // transparent (clic, clavier, focus, Narrateur) ; ce fond suit survol, appui, sélection et liste active.
        _bg = new Border { Child = _grid, CornerRadius = Theme.RadiusCard, Padding = Theme.Compact ? new Thickness(10, 5, 10, 5) : new Thickness(12, 9, 12, 9) };
        Button = new Button { Content = _bg, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0), CornerRadius = Theme.RadiusCard, BorderThickness = new Thickness(0), Tag = this };
        Ui.Paint(Button, Theme.Transparent, Theme.Transparent, Theme.Ink);
        Button.Click += (_, _) => { var onIcon = _pickClick; _pickClick = false; if (onIcon) pick(Id); else select(Id); };
        // Souris ou doigt sur l'icône, marge comprise : le clic coche au lieu d'ouvrir.
        bool OnIcon(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => e.GetCurrentPoint(_bg).Position.X < _bg!.Padding.Left + _iconSize + 4;
        // Bouton de la souris enfoncé : la ligne prend tout de suite la couleur de sélection, sans attendre le relâchement ;
        // si le clic n'aboutit pas (glissé hors de la ligne), elle reprend son état.
        Button.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
        {
            if (!e.GetCurrentPoint(Button).Properties.IsLeftButtonPressed) return;
            _pickClick = OnIcon(e);
            if (!_pickClick) { _pressed = true; Render(); }
        }), handledEventsToo: true);
        Button.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => { _pressed = false; Render(); }), handledEventsToo: true);
        Button.PointerCaptureLost += (_, _) => { _pressed = false; Render(); };
        Button.PointerMoved += (_, e) => { var over = OnIcon(e); if (over != _overIcon) { _overIcon = over; Render(); } };

        // Actions de copie rapide posées à côté du bouton principal (pas dedans) pour garder deux arrêts clavier distincts.
        _copyUserBtn = MakeQuickButton("\uE77B", T("Copier l'identifiant"), () => { if (Item != null) quickCopy?.Invoke(Item, "user"); });
        _copyPwBtn = MakeQuickButton("\uE8C8", T("Copier le mot de passe"), () => { if (Item != null) quickCopy?.Invoke(Item, "password"); });
        _quickCopy.Children.Add(_copyUserBtn);
        _quickCopy.Children.Add(_copyPwBtn);

        Root = new Grid { Tag = this };
        Root.Children.Add(Button);
        if (quickCopy != null) Root.Children.Add(_quickCopy);
        Root.PointerEntered += (_, _) => { _hovered = true; Render(); };
        Root.PointerExited += (_, _) => { _hovered = _overIcon = _pressed = _pickClick = false; Render(); };
        Root.PointerCanceled += (_, _) => { _hovered = _overIcon = _pressed = _pickClick = false; Render(); };
        _quickCopy.GotFocus += (_, _) => { _quickFocused = true; Render(); };
        _quickCopy.LostFocus += (_, _) => { _quickFocused = false; Render(); };
    }

    private bool _quickFocused;

    private static Button MakeQuickButton(string glyph, string name, Action click)
    {
        var b = new Button
        {
            Content = Ui.Icon(glyph, 13), Width = 28, Height = 28, Padding = new Thickness(0),
            CornerRadius = Theme.Pill(28), BorderThickness = new Thickness(1),
        };
        Ui.Paint(b, Theme.Surface, Theme.TonalHover, Theme.Ink, Theme.LayerStroke);
        AutomationProperties.SetName(b, name);
        ToolTipService.SetToolTip(b, name);
        b.Click += (_, _) => click();
        return b;
    }

    private readonly Border _bg;
    private bool _on, _active, _hovered, _pressed, _onAccent;
    private Brush _dotColor = Theme.Warn;

    public static string SubtitleOf(VaultItem it) =>
        it.Field("username") is { Length: > 0 } u ? u : it.Field("email") is { Length: > 0 } e ? e
        : it.Field("signin") is { Length: > 0 } via ? T("Se connecte avec {0}", via)
        : it.Category == Categories.Card && it.Field("number").Length >= 4 ? "•••• " + it.Field("number")[^4..]
        : it.Category == Categories.Identity ? $"{it.Field("firstName")} {it.Field("lastName")}".Trim()
        : it.Category == Categories.Login ? T("Sans identifiant") : Ui.CategoryLabel(it.Category);

    public void Bind(VaultItem it, bool selected, bool active, bool picked, WatchtowerReport? report, Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase menu)
    {
        Id = it.Id; Item = it;
        var key = (it.Category, it.Title, it.Field("url"));
        if (_icon == null || key != _iconKey)
        {
            if (_icon != null) _grid.Children.Remove(_icon);
            var icon = ShellView.ItemIcon(it, _iconSize); icon.VerticalAlignment = VerticalAlignment.Center;
            _grid.Children.Insert(0, icon); _icon = icon; _iconKey = key;
        }
        _title.Text = it.Title;
        var sub = SubtitleOf(it);
        _sub.Text = sub;
        _copyUserBtn.Visibility = it.Field("username").Length > 0 || it.Field("email").Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _copyPwBtn.Visibility = it.Field("password").Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetIssues(report);
        Button.ContextFlyout = menu;
        _pressed = _overIcon = _hovered = false;
        SetSelected(selected, active, picked);
    }

    public void SetIssues(WatchtowerReport? report)
    {
        // Point seulement pour un vrai problème (0.3.1) : « 2FA disponible » est une suggestion, visible dans la fiche.
        var sev = report?.IssuesFor(Id).Where(x => x != "twofa").ToList() ?? [];
        _critical = sev.Any(x => x is "breached" or "weak" or "reused");
        _dotColor = _critical ? Theme.Bad : Theme.Warn;
        var word = ListIssues.Word(sev);
        _issue.Text = word == null ? "" : T(word);
        _issue.Visibility = word == null ? Visibility.Collapsed : Visibility.Visible;
        _flagPill.Visibility = sev.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PaintFlag();
        NameRow();
    }

    private void PaintFlag()
    {
        if (Theme.HighContrast)
        {
            _flagPill.Background = Theme.Transparent;
            _dot.Background = _onAccent ? Theme.OnAccentFill : _dotColor;
            _issue.Foreground = _onAccent ? Theme.OnAccentFill : _dotColor;
            return;
        }
        if (_onAccent)
        {
            _flagPill.Background = Theme.Soft(Theme.OnAccentFill, 0x2E);
            _dot.Background = Theme.OnAccentFill;
            _issue.Foreground = Theme.OnAccentFill;
        }
        else
        {
            _flagPill.Background = _critical ? Theme.AlertBg : Theme.WarnBg;
            _dot.Background = _dotColor;
            _issue.Foreground = _dotColor;
        }
    }

    /// <summary>
    /// Sélection en trois états (0.3.1), comme les listes de Windows et des autres gestionnaires :
    /// <list type="bullet">
    /// <item>élément ouvert, liste active (clic ou flèches) : fond plein de la couleur des boutons d'accent, texte assorti ;</item>
    /// <item>survol d'une autre ligne (souris ou défilement) : fond d'accent sombre et atténué ;</item>
    /// <item>élément ouvert, focus ailleurs (fiche, recherche…) : fond gris neutre.</item>
    /// </list>
    /// Élément coché (<paramref name="picked"/>) : fond gris et coche à la place de l'icône. Contraste élevé : couleurs du système.
    /// </summary>
    public void SetSelected(bool on, bool active, bool picked)
    {
        _on = on; _active = active; _picked = picked;
        NameRow();
        Render();
    }

    /// <summary>Le lecteur d'écran entend le même mot que celui affiché à côté du point. Aucun secret.</summary>
    private void NameRow()
    {
        var name = _picked ? T("{0}, coché", $"{Item?.Title}, {_sub.Text}") : $"{Item?.Title}, {_sub.Text}";
        if (_issue.Visibility == Visibility.Visible && _issue.Text.Length > 0) name += ", " + _issue.Text;
        AutomationProperties.SetName(Button, name);
    }

    /// <summary>Couleurs de la ligne selon son état : appui ou sélection active (accent plein), survol, sélection inactive (gris).</summary>
    private void Render()
    {
        Brush bg = Theme.Transparent;
        Brush title = Theme.Ink, sub = Theme.Muted;
        if (Theme.HighContrast)
        {
            bg = _on || _pressed ? Theme.AccentFill : _hovered ? Theme.Hover : Theme.Transparent;
            if (_on || _pressed) { title = Theme.OnAccentFill; sub = Theme.OnAccentFill; }
        }
        else if (_pressed || (_on && _active))
        {
            // Même couleur que les boutons « Nouvel élément » et « Modifier », réglable dans Apparence.
            bg = Theme.AccentFill; title = Theme.OnAccentFill; sub = Theme.Soft(Theme.OnAccentFill, 0xC0);
        }
        else if (_hovered) bg = Theme.Soft(Theme.AccentFill, Theme.Dark ? (byte)0x3D : (byte)0x2E);
        else if (_on || _picked) bg = Theme.Dark ? Theme.Soft(Theme.White, 0x1A) : Theme.Soft(new SolidColorBrush(Microsoft.UI.Colors.Black), 0x12);
        _onAccent = _pressed || (_on && _active) || (Theme.HighContrast && _on);
        PaintFlag();
        _bg.Background = bg;
        var canCopy = _copyUserBtn.Visibility == Visibility.Visible || _copyPwBtn.Visibility == Visibility.Visible;
        _quickCopy.Visibility = (_hovered || _quickFocused) && !_picked && canCopy ? Visibility.Visible : Visibility.Collapsed;
        _check.Visibility = _picked || _overIcon ? Visibility.Visible : Visibility.Collapsed;
        if (_picked || _overIcon)
        {
            _check.Background = _picked ? Theme.PillFill : Theme.Dark ? new SolidColorBrush(Theme.Parse("#4A4D55")) : new SolidColorBrush(Theme.Parse("#D5D9E1"));
            var tick = Ui.Icon("\uE73E", 16, _picked ? Theme.PillInk : Theme.Ink); tick.HorizontalAlignment = HorizontalAlignment.Center; tick.VerticalAlignment = VerticalAlignment.Center;
            _check.Child = tick;
        }
        _title.Foreground = title;
        _sub.Foreground = sub;
    }
}

/// <summary>
/// Fabrique d'éléments de l'ItemsRepeater : crée ou recycle les lignes, titres de groupe et total.
/// <see cref="Realized"/> donne les lignes actuellement affichées (pour la sélection et les pastilles).
/// </summary>
internal sealed partial class ItemListFactory(Func<string, bool> isSelected, Func<string, bool> isPicked, Func<WatchtowerReport?> report, Func<VaultItem, Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase> menu, Action<string> select, Action<string> pick, Action<VaultItem, string>? quickCopy = null) : IElementFactory
{
    private readonly Stack<RowView> _rows = new();
    /// <summary>La liste a le focus (0.3.1) : la sélection est en accent plein ; sinon en gris.</summary>
    public bool Active { get; set; }
    private readonly Stack<TextBlock> _labels = new();
    public Dictionary<string, RowView> Realized { get; } = [];

    /// <summary>Rafraîchit les lignes affichées sans recréer la liste (même ordre, contenu modifié).</summary>
    public void Rebind(Func<string, VaultItem?> find)
    {
        foreach (var row in Realized.Values)
            if (find(row.Id) is { } it) row.Bind(it, isSelected(it.Id), Active, isPicked(it.Id), report(), menu(it));
    }

    public UIElement GetElement(ElementFactoryGetArgs args)
    {
        switch (args.Data)
        {
            case ItemEntry e:
                {
                    var r = _rows.Count > 0 ? _rows.Pop() : new RowView(select, pick, quickCopy);
                    r.Bind(e.Item, isSelected(e.Item.Id), Active, isPicked(e.Item.Id), report(), menu(e.Item));
                    Realized[e.Item.Id] = r;
                    return r.Root;
                }
            case HeaderEntry h:
                {
                    var t = Label();
                    t.Text = h.Text; t.FontSize = Theme.Caption; t.FontWeight = Microsoft.UI.Text.FontWeights.Normal; t.CharacterSpacing = 0;
                    t.HorizontalAlignment = HorizontalAlignment.Left; t.Margin = new Thickness(12, h.First ? 6 : 16, 0, 6);
                    AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
                    return t;
                }
            case FooterEntry f:
                {
                    var t = Label();
                    t.Text = f.Text; t.FontSize = Theme.Caption; t.FontWeight = Microsoft.UI.Text.FontWeights.Normal; t.CharacterSpacing = 0;
                    t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 18, 0, 12);
                    AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.None);
                    return t;
                }
            default:
                return new Border();
        }
    }

    private TextBlock Label()
    {
        var t = _labels.Count > 0 ? _labels.Pop() : new TextBlock { Tag = "label" };
        t.Foreground = Theme.Muted;
        return t;
    }

    public void RecycleElement(ElementFactoryRecycleArgs args)
    {
        switch (args.Element)
        {
            case Grid { Tag: RowView r }:
                if (Realized.TryGetValue(r.Id, out var cur) && ReferenceEquals(cur, r)) Realized.Remove(r.Id);
                r.Button.ContextFlyout = null;
                _rows.Push(r);
                break;
            case TextBlock { Tag: "label" } t:
                _labels.Push(t);
                break;
        }
    }
}
