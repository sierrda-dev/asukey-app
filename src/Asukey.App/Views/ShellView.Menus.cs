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
        var menu = ActionPill.Floating(FillAppMenu, placement);
        if (placement == Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft) { ClearOfSuki(menu); return menu; }
        // Ouvert vers le haut, il peut arriver jusqu'à Suki, en bas à droite.
        menu.Opened += (_, _) => _window.Suki.Duck(true, reached: menu.Content is FrameworkElement pill && pill.ActualWidth + 150 > ActualWidth);
        menu.Closed += (_, _) => _window.Suki.Duck(false);
        return menu;
    }

    /// <summary>
    /// Un menu qui s'ouvre vers le bas ne recouvre jamais Suki (1.0.1) : si elle est en haut de la page, la page descend juste
    /// assez pour lui faire place, et remonte quand il se ferme.
    /// </summary>
    private void ClearOfSuki(Flyout menu)
    {
        menu.Opening += (_, _) =>
        {
            FrameworkElement place = ReferenceEquals(_main.Child, _browse) ? _detail : _main;
            place.UpdateLayout(); // page à peine affichée : sa mise en page n'est pas encore faite
            if (menu.Target is not { } button || FindSuki(place) is not { ActualHeight: > 0 } suki) return;
            var below = button.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, button.ActualHeight)).Y + ActionPill.Outer + 14;
            var at = suki.TransformToVisual(this).TransformPoint(default).Y;
            if (at < below && at + suki.ActualHeight > below - ActionPill.Outer) MovePage(place, below - at);
        };
        menu.Closing += (_, _) => { MovePage(_main, 0); MovePage(_detail, 0); };
    }

    private static SukiPill? FindSuki(DependencyObject root)
    {
        if (root is SukiPill hit) return hit;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindSuki(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    private static void MovePage(FrameworkElement page, double y)
    {
        if (page.RenderTransform is not TranslateTransform move)
        {
            if (y == 0) return;
            page.RenderTransform = move = new TranslateTransform();
        }
        if (!Motion.Enabled) { move.Y = y; return; }
        LockScene.Play(LockScene.Anim(move, "Y", y, Motion.UnrollMs));
    }

    private void FillAppMenu(ActionPill m)
    {
        if (_host.Session == null) return;
        // Rien ici qui soit déjà dans la barre latérale ou dans les Réglages (thème, extension, mises à jour) : une seule
        // place par action.
        m.Add(T("Compte"), T("Gérer le compte…"), "\uE77B", () => _host.Run(AccountDialogs.ManageAsync(_host, this)));
        m.Add(T("Remplissage"), T("Infos de remplissage (identité, carte)…"), "\uE8D4", () => Navigate("profile"));
        if (S.Policy.AllowSharing || S.Vaults.Any(v => v.Shared)) m.Add(T("Partage"), T("Coffres partagés"), "\uE72D", () => Navigate("sharing"));
        m.Add(T("Changer"), T("Changer de compte…"), "\uE716", () => _host.Run(AccountDialogs.AccountsAsync(_host, this)));
        m.Separator();
        m.Add(T("Réglages"), T("Réglages") + " (Ctrl+,)", "\uE713", ShowSettings);
        m.Add(T("Aide"), T("Aide et à propos"), "\uE897", () => ShowSettings(T("À propos")));
        m.Separator();
        m.Add(T("Verrouiller"), T("Verrouiller") + " (Ctrl+L)", "\uE72E", () => _host.Lock());
        m.Add(Language == "en" ? "Quit" : "Quitter", T("Quitter asukey") + " (Ctrl+Q)", "\uE7E8", Quit); // « Quitter » est déjà traduit par « Leave » (coffre partagé)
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

    /// <summary>Pilule de « Nouvel élément » (1.0.0) : les catégories courantes ; « Autre » ouvre la recherche complète.</summary>
    private void FillNewItemPill(ActionPill m)
    {
        if (_host.Session == null) return;
        foreach (var c in new[] { Categories.Login, Categories.Card, Categories.Identity, Categories.Note, Categories.Wifi })
        {
            var category = c;
            m.Add(ShortLabel(c), Ui.CategoryLabel(c), Ui.CategoryGlyph(c), () => _host.Run(NewFromPillAsync(category)));
        }
        m.Add(T("Autre"), T("Autres catégories, sites connus et import"), "\uE8A9", () => _host.Run(NewItemPickerAsync()));
    }

    private void OpenNewItemPill() => _newItem.Flyout.ShowAt(_newItem);

    private async Task NewFromPillAsync(string category)
    {
        if (await NewItemAsync(category, canGoBack: true) == EditorResult.Back) await NewItemPickerAsync();
    }

    /// <summary>Nom d'une catégorie en un mot, pour les pilules.</summary>
    private static string ShortLabel(string c) => c switch
    {
        Categories.Card => T("Carte"), Categories.Note => T("Note"), Categories.Bank => T("Banque"), _ => Ui.CategoryLabel(c),
    };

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
    /// « Filtrer » (1.0.0) : un seul bouton pour les catégories et le tri. Il porte le nom de la catégorie
    /// choisie, dans la couleur d'accent, pour qu'un filtre actif se voie.
    /// </summary>
    private void UpdateFilterButton()
    {
        var active = _category != null;
        var label = _category != null ? Ui.CategoryLabel(_category) : T("Filtrer");
        var ink = active ? Theme.AccentText : Theme.Ink2;
        _filterButton.Content = new TextBlock { Text = label, FontSize = Theme.Body, Foreground = ink, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis };
        AutomationProperties.SetName(_filterButton, active ? T("Filtre : {0}", label) : T("Filtrer et trier"));
    }

    /// <summary>
    /// Pilule « Filtrer » (1.0.0), remplie à chaque ouverture : les catégories présentes dans la vue, les plus fournies
    /// d'abord dans la limite de cinq (le reste derrière « Autres », dans la même pilule), puis l'ordre de la liste.
    /// </summary>
    private void FillFilterPill(ActionPill m)
    {
        if (_host.Session == null) return;
        var counts = Scope().GroupBy(i => i.Category).ToDictionary(g => g.Key, g => g.Count());
        void Choose(string? cat) { _category = cat; UpdateFilterButton(); RefreshList(); if (BulkActive) ShowBulk(); }
        m.Add(T("Tout"), T("Toutes les catégories") + $" ({counts.Values.Sum()})", "\uE8A9", () => Choose(null), on: _category == null);
        var present = Categories.All.Where(counts.ContainsKey).ToList();
        var shown = present.Count <= 6 ? present
            : present.OrderByDescending(c => c == _category).ThenByDescending(c => counts[c]).Take(5).ToList();
        foreach (var c in present.Where(shown.Contains))
        {
            var category = c;
            m.Add(ShortLabel(c), $"{Ui.CategoryLabel(c)} ({counts[c]})", Ui.CategoryGlyph(c), () => Choose(category), on: _category == c);
        }
        if (shown.Count < present.Count)
        {
            m.Add(T("Autres"), T("Autres catégories"), "\uE712", () => m.Refill(p =>
            {
                p.Add(T("Retour"), T("Retour"), "\uE72B", () => p.Refill(FillFilterPill), stay: true);
                p.Separator();
                foreach (var c in present.Except(shown)) p.Add(ShortLabel(c), $"{Ui.CategoryLabel(c)} ({counts[c]})", Ui.CategoryGlyph(c), () => Choose(c));
            }), stay: true);
        }
        m.Separator();
        foreach (var (key, label, tip, glyph) in new[]
        {
            ("updated", T("Modifié"), T("Trier par date de modification"), "\uE81C"), ("created", T("Créé"), T("Trier par date de création"), "\uE823"),
            ("title", T("Titre"), T("Trier par titre"), "\uE8D2"),
        })
        {
            var k = key;
            m.Add(label, tip, glyph, () => { _sort = k; RefreshList(); }, on: _sort == k);
        }
    }

    private void Navigate(string tag, bool record = true)
    {
        ResetNarrowOnNavigate(); EndBulk();
        _filter = tag;
        // La catégorie choisie reste d'une rubrique à l'autre (0.4.2) ; on la retire d'un clic dans la liste.
        BuildSidebar();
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
        ShowMain(new SettingsView(_host, _window, this, section));
        Record(true);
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
