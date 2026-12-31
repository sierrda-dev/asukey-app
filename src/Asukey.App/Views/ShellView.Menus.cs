using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Coffre ouvert : menus, zoom, tri, navigation et historique (découpé de ShellView.cs en 0.1.8).</summary>
public sealed partial class ShellView
{
    /* ======================= Menus ======================= */
    /// <summary>
    /// Menu de l'application (1.0.0) : un seul menu, ouvert par le profil en bas de la barre latérale, ou par ⋮ quand
    /// elle est masquée. Rempli à chaque ouverture.
    /// </summary>
    private Flyout AppMenu(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode placement)
    {
        var menu = ActionList.Floating(FillAppMenu, placement);
        if (placement == Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft) return menu;
        // Ouvert vers le haut, il peut arriver jusqu'à Suki, en bas à droite.
        menu.Opened += (_, _) => _window.Suki.Duck(true, reached: menu.Content is FrameworkElement pill && pill.ActualWidth + 150 > ActualWidth);
        menu.Closed += (_, _) => _window.Suki.Duck(false);
        return menu;
    }

    private void FillAppMenu(ActionList m)
    {
        if (_host.Session == null) return;
        // Rien ici qui soit déjà dans la barre latérale ou dans les Réglages (thème, extension, mises à jour) : une seule
        // place par action.
        m.Add(T("Gérer le compte…"), "\uE77B", () => _host.Run(AccountDialogs.ManageAsync(_host, this)));
        m.Add(T("Infos de remplissage (identité, carte)…"), "\uE8D4", () => Navigate("profile"));
        if (S.Policy.AllowSharing || S.Vaults.Any(v => v.Shared)) m.Add(T("Coffres partagés"), "\uE72D", () => Navigate("sharing"));
        m.Add(T("Changer de compte…"), "\uE716", () => _host.Run(AccountDialogs.AccountsAsync(_host, this)));
        m.Separator();
        m.Add(T("Réglages") + " (Ctrl+,)", "\uE713", ShowSettings);
        m.Add(T("Aide et à propos"), "\uE897", () => ShowSettings(T("À propos")));
        m.Separator();
        m.Add(T("Verrouiller") + " (Ctrl+L)", "\uE72E", () => _host.Lock());
        m.Add(T("Quitter asukey") + " (Ctrl+Q)", "\uE7E8", Quit);
    }

    private Grid? _topBar;

    /// <summary>Change la taille de l'interface de <paramref name="delta"/> points (0 : retour à 100 %).</summary>
    private void Zoom(int delta)
    {
        var st = _host.Settings;
        var z = delta == 0 ? 100 : Math.Clamp(st.Zoom + delta, 80, 150);
        if (z == st.Zoom) return;
        st.Zoom = z; _host.SaveSettings();
        Theme.Configure(st);
        _window.ApplyZoom();
        _host.Notify(T("Taille de l'interface : {0} %", z));
    }

    /// <summary>Garde la place des boutons de la fenêtre (en haut à droite) quand la taille de l'interface change.</summary>
    public void OnZoomChanged()
    {
        if (_topBar != null) _topBar.Padding = new Thickness(14, 0, MainWindow.CaptionWidth / Theme.Zoom, 0);
    }

    /// <summary>Quitte Coffre (0.1.5.1) : le coffre est verrouillé, la fenêtre fermée et l'application arrêtée.</summary>
    private void Quit() => _window.Quit();

    /// <summary>Menu « Nouvel élément » (1.0.0) : les catégories courantes ; « Autre » ouvre la recherche complète.</summary>
    private void FillNewItemMenu(ActionList m)
    {
        if (_host.Session == null) return;
        foreach (var c in new[] { Categories.Login, Categories.Card, Categories.Identity, Categories.Note, Categories.Wifi })
        {
            var category = c;
            m.Add(Ui.CategoryLabel(c), Ui.CategoryGlyph(c), () => _host.Run(NewFromMenuAsync(category)));
        }
        m.Add(T("Autre"), "\uE8A9", () => _host.Run(NewItemPickerAsync()));
    }

    private void OpenNewItemMenu() => _newItem.Flyout.ShowAt(_newItem);

    private async Task NewFromMenuAsync(string category)
    {
        if (await NewItemAsync(category, canGoBack: true) == EditorResult.Back) await NewItemPickerAsync();
    }

    /// <summary>Toutes les catégories, la recherche d'un site et l'import, puis l'éditeur (la flèche ← de l'éditeur revient au choix).</summary>
    public async Task NewItemPickerAsync()
    {
        while (true)
        {
            var choice = await NewItemDialog.PickAsync();
            if (choice == null) return;
            if (choice.Import) { ShowSettings(T("Importer et exporter")); return; }
            var r = await NewItemAsync(choice.Category, service: choice.Service, canGoBack: true);
            if (r != EditorResult.Back) return;
        }
    }

    /// <summary>
    /// « Filtrer » (1.0.0) : les catégories, et ce que les éléments ont ou demandent (1.0.1). Il porte le nom de la catégorie
    /// choisie, dans la couleur d'accent, pour qu'un filtre actif se voie.
    /// </summary>
    private void UpdateFilterButton()
    {
        var active = _category != null || _only != null;
        var label = !active ? T("Filtrer") : string.Join(", ", new[] { _category != null ? Ui.CategoryLabel(_category) : null, _only != null ? OnlyLabel(_only) : null }.Where(x => x != null));
        NameSort();
        var ink = active ? Theme.AccentText : Theme.Ink2;
        // Sur le bouton, un mot court qui tient à côté du titre ; le nom complet est dans l'infobulle et pour le lecteur d'écran.
        var brief = _category != null && _only != null ? T("{0} filtres", 2) : _only switch { "twofa" => "2FA", "passkey" => T("Clé d'accès"), _ => label };
        _filterLabel = new TextBlock { Text = brief, FontSize = Theme.Body, Foreground = ink, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        _filterButton.Content = _filterLabel;
        AutomationProperties.SetName(_filterButton, active ? T("Filtre : {0}", label) : T("Filtrer"));
        ToolTipService.SetToolTip(_filterButton, active ? label : null);
        FitListHead();
    }

    /// <summary>Le titre de la liste reste entier ; le libellé du filtre prend ce qui reste, avec points de suspension.</summary>
    private void FitListHead()
    {
        if (_filterLabel == null || _listHead.ActualWidth <= 0) return;
        _listTitle.Measure(new Windows.Foundation.Size(double.PositiveInfinity, Theme.HeaderHeight));
        var titleW = _listTitle.DesiredSize.Width;
        var sortW = _sortButton.ActualWidth > 0 ? _sortButton.ActualWidth : 32;
        var room = _listHead.ActualWidth - _listHead.Padding.Left - _listHead.Padding.Right - titleW - sortW - 16;
        _filterLabel.MaxWidth = Math.Max(40, Math.Min(130, room - 20));
        _listTitle.MaxWidth = Math.Max(80, _listHead.ActualWidth - _listHead.Padding.Left - _listHead.Padding.Right - sortW - 48);
    }

    /// <summary>
    /// Menu « Filtrer » (1.0.0), rempli à chaque ouverture : les catégories présentes dans la vue, les plus fournies
    /// d'abord dans la limite de cinq (le reste derrière « Autres », dans le même menu), puis « Seulement ».
    /// </summary>
    private void FillFilterMenu(ActionList m)
    {
        if (_host.Session == null) return;
        var counts = Scope().GroupBy(i => i.Category).ToDictionary(g => g.Key, g => g.Count());
        void Choose(string? cat) { _category = cat; UpdateFilterButton(); RefreshList(); if (BulkActive) ShowBulk(); }
        m.Add(T("Toutes les catégories") + $" ({counts.Values.Sum()})", "\uE8A9", () => Choose(null), on: _category == null);
        var present = Categories.All.Where(counts.ContainsKey).ToList();
        var shown = present.Count <= 6 ? present
            : present.OrderByDescending(c => c == _category).ThenByDescending(c => counts[c]).Take(5).ToList();
        foreach (var c in present.Where(shown.Contains))
        {
            var category = c;
            m.Add($"{Ui.CategoryLabel(c)} ({counts[c]})", Ui.CategoryGlyph(c), () => Choose(category), on: _category == c);
        }
        if (shown.Count < present.Count)
        {
            m.Add(T("Autres catégories"), "\uE712", () => m.Refill(p =>
            {
                p.Add(T("Retour"), "\uE72B", () => p.Refill(FillFilterMenu), stay: true);
                p.Separator();
                foreach (var c in present.Except(shown)) p.Add($"{Ui.CategoryLabel(c)} ({counts[c]})", Ui.CategoryGlyph(c), () => Choose(c));
            }), stay: true);
        }
        // Seulement ce qui existe dans la vue, avec son nombre.
        var scope = Scope().Where(i => _category == null || i.Category == _category).ToList();
        var only = new[] { ("passkey", "\uE8D7"), ("twofa", "\uE916"), ("change", "\uE7BA") }.Select(o => (Key: o.Item1, Glyph: o.Item2, Count: scope.Count(i => Fits(i, o.Item1)))).Where(o => o.Count > 0 || o.Key == _only).ToList();
        if (only.Count == 0) return;
        m.Header(T("Seulement"));
        foreach (var o in only)
            m.Add($"{OnlyLabel(o.Key)} ({o.Count})", o.Glyph, () => { _only = _only == o.Key ? null : o.Key; UpdateFilterButton(); RefreshList(); if (BulkActive) ShowBulk(); }, on: _only == o.Key);
    }

    private static string OnlyLabel(string key) => key switch { "passkey" => T("Avec une clé d'accès"), "twofa" => T("Avec un code 2FA"), _ => T("À changer") };

    /// <summary>Menu du tri (1.0.1) : le critère, puis son sens. Il reste ouvert, la liste se range derrière lui.</summary>
    private void FillSortMenu(ActionList m)
    {
        if (_host.Session == null) return;
        void Choose(string sort, bool reversed)
        {
            (_sort, _reversed) = (sort, reversed);
            (_host.Settings.ListSort, _host.Settings.ListReversed) = (sort, reversed);
            _host.SaveSettings(); RefreshList(); NameSort();
            m.Refill(FillSortMenu, quiet: true);
        }
        var n = Filtered().Count;
        m.Header(n == 1 ? T("1 élément classé par") : T("{0} éléments classés par", n));
        foreach (var (key, glyph) in new[] { (ItemSort.Title, "\uE8D2"), (ItemSort.Created, "\uE823"), (ItemSort.Updated, "\uE70F"), (ItemSort.Frequent, "\uE945"), (ItemSort.Recent, "\uE81C") })
            m.Add(SortLabel(key), glyph, () => { if (_sort != key) Choose(key, false); }, on: _sort == key, stay: true);
        m.Separator();
        var (first, last) = _sort switch
        {
            ItemSort.Title => (T("De A à Z"), T("De Z à A")),
            ItemSort.Frequent => (T("Le plus utilisé en premier"), T("Le moins utilisé en premier")),
            _ => (T("Le plus récent en premier"), T("Le plus ancien en premier")),
        };
        m.Add(first, "\uE70D", () => { if (_reversed) Choose(_sort, false); }, on: !_reversed, stay: true);
        m.Add(last, "\uE70E", () => { if (!_reversed) Choose(_sort, true); }, on: _reversed, stay: true);
    }

    private static string SortLabel(string key) => key switch
    {
        ItemSort.Title => T("Titre"), ItemSort.Created => T("Date de création"), ItemSort.Frequent => T("Fréquemment utilisé"),
        ItemSort.Recent => T("Récemment utilisé"), _ => T("Date de modification"),
    };

    private void NameSort()
    {
        var name = T("Trier : {0}", SortLabel(_sort));
        AutomationProperties.SetName(_sortButton, name); ToolTipService.SetToolTip(_sortButton, name);
    }

    private void Navigate(string tag, bool record = true)
    {
        ResetNarrowOnNavigate(); EndBulk();
        if (_settingsOpen) ApplySettingsChrome(false);
        _filter = tag;
        // La catégorie choisie reste d'une rubrique à l'autre (0.4.2) ; on la retire d'un clic dans la liste.
        BuildSidebar();
        ApplyNarrowDest();
        StopOtpTimers();
        Search.PlaceholderText = tag.StartsWith("vault:", StringComparison.Ordinal) ? T("Rechercher dans {0}", S.Vaults.FirstOrDefault(v => v.Id == tag[6..])?.Name ?? "")
            : T("Rechercher");
        if (tag == "home") { _viewing = null; ShowMain(new HomeView(_host, this, _window)); Record(record); return; }
        if (tag == "watchtower") { ShowMain(new WatchtowerView(_host, this, Report())); Record(record); return; }
        if (tag == "profile") { ShowMain(new ProfileView(_host, this)); Record(record); return; }
        if (tag == "sharing") { ShowMain(new SharingView(_host, this)); Record(record); return; } // page Partage (0.1.5.2) // page Profil (0.0.9), plus une rubrique des réglages
        ShowMain(_browse);
        if (!_host.Settings.NavTipsShown) _host.Run(TipsSoonAsync());
        UpdateFilterButton();
        RefreshList();
        if (_selected == null || !_entryIndex.ContainsKey(_selected)) ShowEmptyDetail(); // rien d'ouvert d'office
        else Select(_selected, record: false);
        Record(record);
    }

    private void Record(bool record)
    {
        if (!record || _navigating) return;
        if (_historyIndex >= 0 && _history[_historyIndex] == (_filter, _selected)) return;
        if (_historyIndex < _history.Count - 1) _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        _history.Add((_filter, _selected));
        if (_history.Count > 100) _history.RemoveAt(0);
        _historyIndex = _history.Count - 1;
        _back.IsEnabled = _historyIndex > 0;
    }

    private void GoHistory(int delta)
    {
        var i = _historyIndex + delta;
        if (i < 0 || i >= _history.Count) return;
        _historyIndex = i;
        var (filter, sel) = _history[i];
        _navigating = true;
        try
        {
            if (filter == "settings") ShowSettings();
            else { _selected = sel; Navigate(filter, record: false); if (sel != null) { Select(sel, record: false); ShowNarrowDetail(); } }
        }
        finally { _navigating = false; }
        _back.IsEnabled = _historyIndex > 0;
    }

    private void ShowSettings() => ShowSettings(null);

    public void ShowSettings(string? section)
    {
        ResetNarrowOnNavigate(); EndBulk();
        _filter = "settings";
        BuildSidebar();
        StopOtpTimers();
        ApplySettingsChrome(true);
        ShowMain(new SettingsView(_host, _window, this, section));
        Record(true);
    }

    /// <summary>Quitte les Réglages et revient au coffre.</summary>
    public void LeaveSettings()
    {
        var back = _history.Take(_historyIndex).LastOrDefault(h => h.Filter != "settings");
        if (back.Filter is { Length: > 0 } tag) { _selected = back.Selected; Navigate(tag); if (back.Selected != null) { Select(back.Selected, record: false); ShowNarrowDetail(); } }
        else Navigate("home");
    }

    public void OpenItem(string id)
    {
        Search.Text = "";
        _selected = id;
        Navigate("all");
        Select(id);
        ShowNarrowDetail();
    }
}
