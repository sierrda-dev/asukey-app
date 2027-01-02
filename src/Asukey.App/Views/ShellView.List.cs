using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Coffre ouvert : liste des éléments, filtre, recherche, sélection au clavier (découpé de ShellView.cs en 0.1.8).</summary>
public sealed partial class ShellView
{
    /* ======================= Liste ======================= */
    private IEnumerable<VaultItem> Scope()
    {
        IEnumerable<VaultItem> items = _filter switch
        {
            "trash" => S.Items.Where(i => i.DeletedAt != null),
            "archived" => S.Items.Where(i => i.Archived == true && i.DeletedAt == null),
            _ => S.Items.Where(i => i.IsActive),
        };
        if (_filter == "fav") items = items.Where(i => i.Fav);
        else if (_filter.StartsWith("vault:", StringComparison.Ordinal)) items = items.Where(i => i.VaultId == _filter[6..]);
        else if (_filter.StartsWith("tag:", StringComparison.Ordinal)) items = items.Where(i => i.Tags.Contains(_filter[4..], StringComparer.CurrentCultureIgnoreCase));
        else if (_filter.StartsWith("cat:", StringComparison.Ordinal)) items = items.Where(i => i.Category == _filter[4..]); // barre latérale (0.1.5.1)
        return items;
    }

    private List<VaultItem> Filtered()
    {
        var q = Query;
        var items = Scope();
        if (_category != null) items = items.Where(i => i.Category == _category);
        var list = items.ToList();
        if (q.Length > 0 && !q.StartsWith('>'))
        {
            var exact = list.Where(i => _itemSearch.Matches(i, q)).ToList();
            list = exact.Count > 0 ? exact : list.Where(i => _itemSearch.MatchesFuzzy(i, q)).ToList();
        }
        if (_only != null) list = list.Where(Fits).ToList();
        return ItemSort.Apply(list, _sort, _reversed, _host.Settings.Home, Culture);
    }

    /// <summary>« Seulement » (1.0.1) : ce que le mot de passe a, ou ce qu'il lui faut.</summary>
    private bool Fits(VaultItem it) => Fits(it, _only);
    private bool Fits(VaultItem it, string? only) => only switch
    {
        "passkey" => it.Passkeys is { Count: > 0 },
        "twofa" => it.Field("totp").Length > 0 || it.Custom.Any(c => c.Type == "totp" && c.Value.Length > 0),
        "change" => it.IsActive && (it.Pending != null || ProblemsOf(it).Any(p => p is "breached" or "reused" or "weak")),
        _ => true,
    };

    private void BuildDrafts()
    {
        _drafts.Children.Clear();
        foreach (var draft in DraftBanners()) _drafts.Children.Add(draft);
    }

    /// <summary>Brouillons laissés par un verrouillage pendant une saisie (0.0.6), en haut de la liste et de l'accueil.</summary>
    internal IEnumerable<InfoBar> DraftBanners()
    {
        foreach (var d in S.Drafts.ToList())
        {
            var draft = d;
            var name = draft.Title.Length > 0 ? draft.Title : Ui.CategoryLabel(draft.Category);
            var actions = Ui.H(4,
                Ui.Button(T("Reprendre"), async () =>
                {
                    var isNew = S.Get(draft.Id) == null;
                    if (await ItemEditor.EditAsync(_host, draft.Clone(), isNew)) { MarkReportDirty(); OpenItem(draft.Id); }
                }, accent: true),
                Ui.Subtle(T("Supprimer"), () => _host.Run(DiscardDraftAsync(draft.Id))));

            yield return Ui.Banner(T("Brouillon non enregistré : {0}", name), "info", actions);
        }
    }

    /// <summary>Les lignes s'effacent en fondu sous l'en-tête quand la liste défile (1.0.1), au lieu d'être coupées net.</summary>
    private void FadeUnderHeader(Grid rows)
    {
        if (Theme.HighContrast) return;
        var c = Theme.Layer.Color;
        // La couche est translucide : le fondu prend la couleur qu'elle a posée sur Mica, sinon une bande se verrait en sombre.
        byte Over(byte v) => (byte)Math.Round((v * c.A + (Theme.Dark ? 0x20 : 0xF3) * (255 - c.A)) / 255.0);
        c = Windows.UI.Color.FromArgb(255, Over(c.R), Over(c.G), Over(c.B));
        var fade = new Border
        {
            Height = 22, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Opacity = 0,
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(0, 1),
                GradientStops = { new GradientStop { Color = c, Offset = 0 }, new GradientStop { Color = Windows.UI.Color.FromArgb(0, c.R, c.G, c.B), Offset = 1 } },
            },
        };
        rows.Children.Insert(1, fade); // sous la barre de défilement
        _rowsScroll.ViewChanged += (_, _) => fade.Opacity = Math.Clamp(_rowsScroll.VerticalOffset / 22, 0, 1);
    }

    private async Task DiscardDraftAsync(string id)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.DiscardDraft(id));
        BuildDrafts();
        (_main.Child as HomeView)?.Refresh();
    }

    private void RefreshList()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        BuildDrafts();
        var items = Filtered();
        var entries = new List<object>(items.Count + 40);
        _itemIds = new List<string>(items.Count); _entryIndex.Clear();
        if (items.Count == 0)
        {
            var empty = Ui.V(8,
                Ui.Icon(Query.Length > 0 ? "" : _filter == "trash" ? "" : _filter == "archived" ? "\uE7B8" : "", 40, Theme.Muted),
                Ui.Heading(Query.Length > 0 ? T("Aucun résultat") : _filter == "trash" ? T("La corbeille est vide") : _filter == "archived" ? T("Aucun élément archivé") : T("Aucun élément"), 16),
                Ui.Text(Query.Length > 0 ? T("Rien ne correspond à « {0} ».", Query) : _filter is "trash" or "archived" ? "" : T("Crée un élément ou importe tes mots de passe depuis un autre gestionnaire."), 13, muted: true));
            // Liste vide (0.3.1) : les deux actions sous la main, plutôt qu'un renvoi vers les réglages.
            if (Query.Length == 0 && _filter is not ("trash" or "archived"))
            {
                var create = Ui.Button(T("Nouvel élément"), () => _host.Run(NewItemPickerAsync()), accent: true, glyph: "\uE710");
                var import = Ui.Button(T("Importer"), () => ShowSettings(T("Importer et exporter")), glyph: "\uE896");
                var buttons = Ui.H(8, create, import);
                buttons.Margin = new Thickness(0, 10, 0, 0);
                empty.Children.Add(buttons);
            }
            // Filtres qui restent (0.4.2) : de quoi élargir d'un clic quand ils ne laissent plus rien.
            var widen = new List<UIElement>();
            if (_category != null)
                widen.Add(Ui.Subtle(T("Toutes les catégories"), () => { _category = null; UpdateFilterButton(); RefreshList(); }));
            if (Query.Length > 0 && _filter.StartsWith("vault:", StringComparison.Ordinal) && S.Vaults.Count > 1)
                widen.Add(Ui.Subtle(T("Chercher dans tous les coffres"), () => Navigate("all")));
            if (widen.Count > 0)
            {
                var row = Ui.H(8, widen.ToArray());
                row.Margin = new Thickness(0, 10, 0, 0);
                empty.Children.Add(row);
            }
            foreach (var c in empty.Children) if (c is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)empty.Children[2]).TextAlignment = TextAlignment.Center;
            empty.Margin = new Thickness(24, 60, 24, 24);
            _emptyList.Content = empty;
            _emptyList.Visibility = Visibility.Visible;
        }
        else
        {
            _emptyList.Content = null;
            _emptyList.Visibility = Visibility.Collapsed;
            string? group = null;
            foreach (var it in items)
            {
                // Groupes : par mois (« Novembre 2026 ») pour les tris par date, par lettre pour le tri par titre, ouverts ou non pour l'usage.
                var g = _sort is ItemSort.Frequent or ItemSort.Recent
                    ? !ItemSort.Opened(it, _sort, _host.Settings.Home) ? T("Jamais ouverts sur cet ordinateur") : _sort == ItemSort.Recent ? T("Récemment utilisés") : T("Fréquemment utilisés")
                    : _sort == ItemSort.Title
                    ? (it.Title.Length > 0 && char.IsLetter(it.Title[0]) ? it.Title[..1].ToUpper(Culture) : "#")
                    : Sentence(DateTimeOffset.FromUnixTimeMilliseconds(_sort == "created" ? it.Created : it.Updated).ToLocalTime().ToString("MMMM yyyy", Culture));
                if (g != group) { group = g; entries.Add(new HeaderEntry(g, entries.Count == 0)); }
                _entryIndex[it.Id] = entries.Count;
                _itemIds.Add(it.Id);
                entries.Add(new ItemEntry(it));
            }
            entries.Add(new FooterEntry(items.Count == 1 ? T("1 élément") : T("{0} éléments", items.Count)));
        }
        // Même liste qu'avant (mêmes éléments, mêmes groupes, même ordre) : on garde l'affichage et on ne
        // redessine que les lignes visibles (0.1.5) — cas d'un favori, d'un renommage sans changement d'ordre…
        if (SameShape(_entries, entries))
        {
            for (var k = 0; k < entries.Count; k++)
                if (entries[k] is ItemEntry ne && _entries[k] is ItemEntry oe) oe.Item = ne.Item;
            var byId = items.ToDictionary(i => i.Id);
            _factory.Rebind(id => byId.GetValueOrDefault(id));
            if (watch.ElapsedMilliseconds > 100) Diagnostics.Log($"Performance : liste de {items.Count} éléments en {watch.ElapsedMilliseconds} ms");
            return;
        }
        var before = Places();
        _entries = entries;
        _repeater.ItemsSource = _entries;
        if (before != null) Settle(before);
        if (watch.ElapsedMilliseconds > 100) Diagnostics.Log($"Performance : liste de {items.Count} éléments en {watch.ElapsedMilliseconds} ms");
        // Liste vide, ou qui ne l'est plus (recherche corrigée, filtre retiré) : le panneau de droite suit.
        if ((items.Count == 0 || (_emptyListShown && _selected == null)) && ReferenceEquals(_main.Child, _browse) && !BulkActive) ShowEmptyDetail();
    }

    private string? _glideScope;

    /// <summary>
    /// Où sont les lignes et les titres affichés, avant que la liste change (1.0.1). Rien quand la liste n'est pas à l'écran, ou
    /// passe à une autre rubrique : là, c'est toute la page qui change.
    /// </summary>
    private Dictionary<string, float>? Places()
    {
        var same = _glideScope == _filter;
        _glideScope = _filter;
        if (!same || !Motion.Enabled || !_repeater.IsLoaded || !ReferenceEquals(_main.Child, _browse) || _entries.Count == 0) return null;
        return Shown().ToDictionary(r => r.Key, r => r.Y);
    }

    /// <summary>Lignes et titres visibles, avec leur hauteur dans la fenêtre de défilement.</summary>
    private List<(string Key, UIElement Row, float Y)> Shown()
    {
        var shown = new List<(string, UIElement, float)>();
        void Add(string key, UIElement? row)
        {
            if (row == null) return;
            var y = row.ActualOffset.Y - (float)_rowsScroll.VerticalOffset;
            if (y > -80 && y < _rowsScroll.ActualHeight) shown.Add((key, row, y));
        }
        foreach (var (id, row) in _factory.Realized) Add(id, row.Root);
        for (var i = 0; i < _entries.Count; i++) if (_entries[i] is HeaderEntry h) Add("titre:" + h.Text, _repeater.TryGetElement(i));
        return shown;
    }

    /// <summary>Tri, filtre, recherche, suppression : les lignes glissent jusqu'à leur nouvelle place, les nouvelles apparaissent.</summary>
    private void Settle(Dictionary<string, float> before)
    {
        _repeater.UpdateLayout();
        foreach (var (key, row, y) in Shown())
        {
            if (!before.TryGetValue(key, out var old)) Motion.Enter(row, Motion.PageMs, 0, 60);
            else if (Math.Abs(old - y) > 1) Motion.Move(row, new System.Numerics.Vector3(0, Math.Clamp(old - y, -220, 220), 0)); // une ligne venue de loin ne traverse pas tout l'écran
        }
    }

    private static string Sentence(string s) => s.Length > 0 ? char.ToUpper(s[0], Culture) + s[1..] : s;

    /// <summary>Icône d'un élément : logo du site, ou tuile neutre (1.0.0, sans étoile ni pastille du coffre).</summary>
    internal static Grid ItemIcon(VaultItem it, double size)
    {
        var g = new Grid { Width = size, Height = size };
        var tile = Ui.QuietTile(it.Category, it.Title, size);
        tile.HorizontalAlignment = HorizontalAlignment.Left; tile.VerticalAlignment = VerticalAlignment.Top;
        g.Children.Add(tile);
        // Logo du site (0.1.6) : remplace la tuile colorée dès qu'il est chargé (téléchargé depuis le site lui-même).
        if (it.Category is Categories.Login or Categories.Password && Watchtower.HostOf(it.Field("url")) is { Length: > 0 } host)
        {
            // Le logo occupe toute la tuile (coins arrondis), sans cadre ni fond : un logo transparent garde sa forme.
            var logo = new Border
            {
                Width = size, Height = size, CornerRadius = Theme.Tile(size), Visibility = Visibility.Collapsed,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            g.Children.Add(logo);
            SiteLogos.Request(host, bmp => { logo.Background = new ImageBrush { ImageSource = bmp, Stretch = Stretch.UniformToFill }; logo.Visibility = Visibility.Visible; tile.Visibility = Visibility.Collapsed; });
        }
        return g;
    }

    private static bool SameShape(List<object> a, List<object> b)
    {
        if (a.Count != b.Count || a.Count == 0) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var same = (a[i], b[i]) switch
            {
                (ItemEntry x, ItemEntry y) => x.Item.Id == y.Item.Id,
                (HeaderEntry x, HeaderEntry y) => x.Text == y.Text && x.First == y.First,
                (FooterEntry x, FooterEntry y) => x.Text == y.Text,
                _ => false,
            };
            if (!same) return false;
        }
        return true;
    }

    /// <summary>Met à jour la sélection des seules lignes affichées.</summary>
    private void HighlightSelection()
    {
        foreach (var (id, row) in _factory.Realized) row.SetSelected(IsRowSelected(id), _factory.Active, _multi.Contains(id));
    }

    /// <summary>
    /// Liste active ou non (0.3.1) : la sélection passe en accent plein dès qu'on clique dans la liste ou qu'on s'y
    /// déplace au clavier, et en gris dès qu'on clique ou qu'on tabule ailleurs (fiche, recherche, barre latérale) ou
    /// qu'on passe à une autre fenêtre. Un focus donné par le code (fiche reconstruite…) ne compte pas.
    /// </summary>
    private void WatchListFocus(FrameworkElement pane)
    {
        pane.GotFocus += (_, _) => SetListActive(true);
        GotFocus += (_, e) =>
        {
            if (Inside(pane, e.OriginalSource as DependencyObject)) return;
            if (e.OriginalSource is Control { FocusState: FocusState.Programmatic }) return;
            SetListActive(false);
        };
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) => SetListActive(Inside(pane, e.OriginalSource as DependencyObject))), handledEventsToo: true);
        void OnActivated(object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) SetListActive(false);
            else if (XamlRoot != null) SetListActive(FocusInside(pane));
        }
        _window.Activated += OnActivated;
        Unloaded += (_, _) => _window.Activated -= OnActivated;
    }

    private static bool Inside(DependencyObject pane, DependencyObject? d)
    {
        for (; d != null; d = VisualTreeHelper.GetParent(d))
            if (ReferenceEquals(d, pane)) return true;
        return false;
    }

    private bool FocusInside(DependencyObject pane)
    {
        if (XamlRoot == null) return false;
        return Inside(pane, FocusManager.GetFocusedElement(XamlRoot) as DependencyObject);
    }

    private void SetListActive(bool on)
    {
        if (_factory.Active == on) return;
        _factory.Active = on;
        HighlightSelection();
    }

    /// <summary>Flèches, Début et Fin dans la liste : sélection, focus et défilement jusqu'à la ligne. Suppr : corbeille.</summary>
    private void OnListKey(object sender, KeyRoutedEventArgs e)
    {
        // Sélection multiple (0.1.9) : Ctrl+A tout, Échap annule.
        if (e.Key == VirtualKey.A && IsKeyDown(VirtualKey.Control)) { SelectAll(); e.Handled = true; return; }
        if (e.Key == VirtualKey.Escape && BulkActive) { EndBulk(); e.Handled = true; return; }
        // Suppr (1.0.1) : à la corbeille, avec « Annuler », comme dans l'Explorateur. Pas dans la corbeille elle-même : là, c'est définitif.
        if (e.Key == VirtualKey.Delete && !BulkActive && _selected != null && S.Get(_selected) is { DeletedAt: null } doomed && S.CanEdit(doomed.VaultId)
            && _factory.Realized.TryGetValue(_selected, out var open) && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), open.Button)) // la ligne ouverte, pas une autre
        {
            e.Handled = true;
            _host.Run(ItemMenus.TrashFromMenuAsync(_host, this, doomed));
            return;
        }
        if (e.Key is not (VirtualKey.Down or VirtualKey.Up or VirtualKey.Home or VirtualKey.End) || _itemIds.Count == 0) return;
        var i = _selected != null ? _itemIds.IndexOf(_selected) : -1;
        i = e.Key switch { VirtualKey.Home => 0, VirtualKey.End => _itemIds.Count - 1, VirtualKey.Down => i + 1, _ => i - 1 };
        i = Math.Clamp(i, 0, _itemIds.Count - 1);
        var id = _itemIds[i];
        Select(id);
        if (_repeater.GetOrCreateElement(_entryIndex[id]) is Control row)
        {
            row.UpdateLayout();
            row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
            row.Focus(FocusState.Keyboard);
        }
        e.Handled = true;
    }
}
