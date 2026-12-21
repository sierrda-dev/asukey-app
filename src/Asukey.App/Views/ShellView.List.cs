using Asukey.App.Services;
using Asukey.Core.Model;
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
        else if (_filter == "expiring") { var ids = Expiring().Select(x => x.Item.Id).ToHashSet(); items = items.Where(i => ids.Contains(i.Id)); }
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
        if (q.Length > 0) items = items.Where(i => _itemSearch.Matches(i, q)); // sans accents ni majuscules, tous les mots (0.4.2)
        return (_sort switch
        {
            "updated" => items.OrderByDescending(i => i.Updated),
            "created" => items.OrderByDescending(i => i.Created),
            _ => items.OrderBy(i => i.Title, StringComparer.Create(Culture, true)),
        }).ToList();
    }

    /// <summary>Brouillons laissés par un verrouillage pendant une saisie (0.0.6), et bandeau d'association navigateur.</summary>
    private void BuildDrafts()
    {
        _drafts.Children.Clear();
        // Association navigateur : visible tant qu'aucun navigateur n'est lié (remplissage = parcours critique).
        if (!_browserHintDismissed && _host.Settings.BrowserBridge && _host.Settings.Browsers.Count == 0)
        {
            var connect = Ui.Button(T("Connecter…"), () => _ = ConnectBrowserAsync(), accent: true);
            var later = Ui.Subtle(T("Plus tard"), () => { _browserHintDismissed = true; BuildDrafts(); });
            _drafts.Children.Add(Ui.Banner(T("Connecte ton navigateur pour remplir tes identifiants automatiquement."), "info", Ui.H(8, connect, later)));
        }
        foreach (var d in S.Drafts.ToList())
        {
            var draft = d;
            var name = draft.Title.Length > 0 ? draft.Title : Ui.CategoryLabel(draft.Category);
            var actions = Ui.H(4,
                Ui.Button(T("Reprendre"), async () =>
                {
                    var isNew = S.Get(draft.Id) == null;
                    if (await ItemEditor.EditAsync(_host, draft.Clone(), isNew)) { MarkReportDirty(); _expiring = null; OpenItem(draft.Id); }
                }, accent: true),
                Ui.Subtle(T("Supprimer"), () => _ = DiscardDraftAsync(draft.Id)));

            _drafts.Children.Add(Ui.Banner(T("Brouillon non enregistré : {0}", name), "info", actions));
        }
    }

    private async Task DiscardDraftAsync(string id)
    {
        await _host.VaultAsync(() => S.DiscardDraft(id));
        BuildDrafts();
    }

    private async Task ConnectBrowserAsync()
    {
        await ExtensionsDialog.ShowAsync(_host);
        BuildDrafts();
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
                Ui.Icon(Query.Length > 0 ? "" : _filter == "trash" ? "" : "", 40, Theme.Line2),
                Ui.Heading(Query.Length > 0 ? T("Aucun résultat") : _filter == "trash" ? T("La corbeille est vide") : T("Aucun élément"), 16),
                Ui.Text(Query.Length > 0 ? T("Rien ne correspond à « {0} ».", Query) : _filter == "trash" ? "" : T("Crée un élément ou importe tes mots de passe depuis un autre gestionnaire."), 13, muted: true));
            // Liste vide (0.3.1) : les deux actions sous la main, plutôt qu'un renvoi vers les réglages.
            if (Query.Length == 0 && _filter is not ("trash" or "archived"))
            {
                var create = Ui.Button(T("Nouvel élément"), () => _ = NewItemPickerAsync(), accent: true, glyph: "\uE710");
                var import = Ui.Button(T("Importer"), () => ShowSettings(T("Importer et exporter")), glyph: "\uE896");
                var buttons = Ui.H(8, create, import);
                buttons.Margin = new Thickness(0, 10, 0, 0);
                empty.Children.Add(buttons);
            }
            // Filtres qui restent (0.4.2) : de quoi élargir d'un clic quand ils ne laissent plus rien.
            var widen = new List<UIElement>();
            if (_category != null)
                widen.Add(Ui.Subtle(T("Toutes les catégories"), () => { _category = null; UpdateCategoryButton(); RefreshList(); }));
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
                // Groupes : par mois (« NOVEMBRE 2026 ») pour les tris par date, par lettre pour le tri par titre.
                var g = _sort == "title"
                    ? (it.Title.Length > 0 && char.IsLetter(it.Title[0]) ? it.Title[..1].ToUpper(Culture) : "#")
                    : DateTimeOffset.FromUnixTimeMilliseconds(_sort == "created" ? it.Created : it.Updated).ToLocalTime().ToString("MMMM yyyy", Culture).ToUpper(Culture);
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
        _entries = entries;
        _repeater.ItemsSource = _entries;
        if (watch.ElapsedMilliseconds > 100) Diagnostics.Log($"Performance : liste de {items.Count} éléments en {watch.ElapsedMilliseconds} ms");
    }

    /// <summary>Icône d'élément avec, pour les favoris, une petite étoile en bas à droite.</summary>
    /// <summary>Couleur du coffre à montrer sur la ligne : seulement si la vue mélange plusieurs coffres.</summary>
    private Windows.UI.Color? RowVaultColor(VaultItem it)
    {
        if (_filter.StartsWith("vault:", StringComparison.Ordinal) || S.Vaults.Count < 2) return null;
        return S.Vaults.FirstOrDefault(v => v.Id == it.VaultId) is { } v ? Theme.Parse(v.Color) : null;
    }

    internal static Grid ItemIcon(VaultItem it, double size, Windows.UI.Color? vault = null)
    {
        var g = new Grid { Width = size + size * 0.12, Height = size + size * 0.12 };
        var tile = Ui.Tile(it.Category, it.Title, size);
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
        if (it.Fav)
        {
            var star = new FontIcon { Glyph = "", FontSize = Math.Round(size * 0.42), Foreground = Theme.Star, FontFamily = Theme.Icons, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            g.Children.Add(star);
        }
        // Coffre de l'élément (0.2.0) : pastille de sa couleur en haut à droite, quand la liste mélange plusieurs coffres.
        if (vault is { } vc && !Theme.HighContrast)
        {
            var d = Math.Round(size * 0.34);
            g.Children.Add(new Border
            {
                Width = d, Height = d, CornerRadius = new CornerRadius(d / 2), Background = new SolidColorBrush(vc),
                BorderBrush = Theme.Bg, BorderThickness = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, -2, 0),
            });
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
        foreach (var (id, row) in _factory.Realized) row.SetSelected(IsRowSelected(id), _factory.Active);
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

    /// <summary>Flèches haut et bas dans la liste : sélection, focus et défilement jusqu'à la ligne.</summary>
    private void OnListKey(object sender, KeyRoutedEventArgs e)
    {
        // Sélection multiple (0.1.9) : Ctrl+A tout, Échap annule.
        if (e.Key == VirtualKey.A && IsKeyDown(VirtualKey.Control)) { SelectAll(); e.Handled = true; return; }
        if (e.Key == VirtualKey.Escape && BulkActive) { ClearMulti(); if (_selected != null) Select(_selected); e.Handled = true; return; }
        if (e.Key is not (VirtualKey.Down or VirtualKey.Up) || _itemIds.Count == 0) return;
        var i = _selected != null ? _itemIds.IndexOf(_selected) : -1;
        i = Math.Clamp(i + (e.Key == VirtualKey.Down ? 1 : -1), 0, _itemIds.Count - 1);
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
