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
    /// Menu ⋯ (réorganisé en 0.1.8) : coffres, navigateur, réglages, aide, puis verrouiller et quitter. Le partage est
    /// regroupé dans un sous-menu ; la Sentinelle et la page Partage restent dans la barre latérale.
    /// </summary>
    private MenuFlyout AppMenu()
    {
        var m = new MenuFlyout();
        MenuFlyoutItem Item(string text, string glyph, Action a, VirtualKey key = VirtualKey.None)
        {
            var mi = new MenuFlyoutItem { Text = text, Icon = Ui.Icon(glyph) };
            if (key != VirtualKey.None) mi.KeyboardAcceleratorTextOverride = "Ctrl+" + key; // raccourci affiché à droite
            mi.Click += (_, _) => a();
            return mi;
        }
        void Sep() => m.Items.Add(new MenuFlyoutSeparator());

        // Coffres
        m.Items.Add(Item(T("Nouveau coffre…"), "", () => _ = VaultDialogs.CreateAsync(_host)));
        if (S.Policy.AllowSharing)
        {
            var share = new MenuFlyoutSubItem { Text = T("Coffres partagés"), Icon = Ui.Icon("\uE716") };
            share.Items.Add(Item(T("Nouveau coffre partagé…"), "\uE710", () => _ = ShareFlows.CreateAsync(_host, this)));
            share.Items.Add(Item(T("J'ai reçu une invitation…"), "\uE715", () => _ = ShareFlows.JoinAsync(_host, this)));
            if (S.Data.Identity != null) share.Items.Add(Item(T("Mon code de partage…"), "\uE8C8", () => _ = VaultDialogs.ShowMyCodeAsync(_host)));
            share.Items.Add(new MenuFlyoutSeparator());
            share.Items.Add(Item(T("Gérer le partage"), "\uE716", () => Navigate("sharing")));
            m.Items.Add(share);
        }
        Sep();
        m.Items.Add(Item(T("Installer l'extension de navigateur…"), "\uEA86", () => _ = ExtensionsDialog.ShowAsync(_host)));
        m.Items.Add(Item(T("Réglages"), "", ShowSettings));
        Sep();
        var help = new MenuFlyoutSubItem { Text = T("Aide"), Icon = Ui.Icon("\uE897") };
        help.Items.Add(Item(T("Guide de démarrage"), "\uE897", () => _ = GuideDialog.ShowAsync()));
        help.Items.Add(Item(T("Rechercher une mise à jour"), "\uE895", () => _ = Updates.CheckAsync(_host)));
        help.Items.Add(Item(T("À propos"), "\uE946", () => ShowSettings(T("À propos"))));
        m.Items.Add(help);
        Sep();
        m.Items.Add(Item(T("Verrouiller"), "", () => _host.Lock(), VirtualKey.L));
        m.Items.Add(Item(T("Quitter asukey"), "\uE7E8", Quit, VirtualKey.Q));
        return m;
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
    private void Quit()
    {
        _host.Lock();
        _window.Close();
        Application.Current.Exit();
    }

    /// <summary>« Nouvel élément » : choix de la catégorie, puis éditeur (la flèche ← de l'éditeur revient au choix).</summary>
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

    private MenuFlyout SortMenu()
    {
        var m = new MenuFlyout();
        foreach (var (key, label) in new[] { ("title", T("Titre")), ("updated", T("Date de modification")), ("created", T("Date de création")) })
        {
            var mi = new ToggleMenuFlyoutItem { Text = label, IsChecked = _sort == key };
            var k = key;
            mi.Click += (_, _) => { _sort = k; foreach (var o in m.Items.OfType<ToggleMenuFlyoutItem>()) o.IsChecked = o == mi; RefreshList(); };
            m.Items.Add(mi);
        }
        return m;
    }

    private void UpdateCategoryButton()
    {
        var label = _category == null ? T("Toutes les catégories") : Ui.CategoryLabel(_category);
        UIElement icon = _category == null ? AllCategoriesIcon() : Ui.Icon(Ui.CategoryGlyph(_category), 16, new SolidColorBrush(Theme.CategoryColor(_category)));
        _categoryButton.Content = Ui.H(10, icon, new TextBlock { Text = label, FontSize = Theme.Body, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center }, Ui.Icon("", 11, Theme.Ink2));
        // Seulement les catégories présentes dans la vue (0.2.0), avec leur nombre aligné à droite et une coche sur
        // la catégorie choisie ; recalculé à chaque ouverture pour rester juste après un ajout ou une suppression.
        var m = new MenuFlyout();
        void Fill()
        {
            m.Items.Clear();
            var scope = Scope().ToList();
            RadioMenuFlyoutItem Choice(string text, string? cat, IconElement icon, int n)
            {
                var mi = new RadioMenuFlyoutItem { Text = text, Icon = icon, GroupName = "categorie", IsChecked = _category == cat, KeyboardAcceleratorTextOverride = n.ToString(Culture) };
                mi.Click += (_, _) => { _category = cat; UpdateCategoryButton(); RefreshList(); };
                return mi;
            }
            m.Items.Add(Choice(T("Toutes les catégories"), null, Ui.Icon("\uF0E2", 16), scope.Count));
            m.Items.Add(new MenuFlyoutSeparator());
            foreach (var c in Categories.All)
            {
                var n = scope.Count(i => i.Category == c);
                if (n > 0) m.Items.Add(Choice(Ui.CategoryLabel(c), c, Ui.Icon(Ui.CategoryGlyph(c), 16, new SolidColorBrush(Theme.CategoryColor(c))), n));
            }
        }
        Fill(); // un menu vide ne s'ouvrirait pas
        m.Opening += (_, _) => Fill();
        _categoryButton.Flyout = m;
        AutomationProperties.SetName(_categoryButton, T("Catégorie : {0}", label));
    }

    /// <summary>
    /// Coffre ouvert en puce (0.4.2) : pastille de sa couleur, son nom et une croix ; un clic montre tous les
    /// coffres en gardant la recherche et la catégorie. Masquée hors d'un coffre.
    /// </summary>
    private void UpdateVaultChip()
    {
        if (!_filter.StartsWith("vault:", StringComparison.Ordinal) || S.Vaults.FirstOrDefault(v => v.Id == _filter[6..]) is not { } v)
        {
            _vaultChip.Visibility = Visibility.Collapsed;
            return;
        }
        var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Theme.Parse(v.Color)), VerticalAlignment = VerticalAlignment.Center };
        _vaultChip.Content = Ui.H(6, dot, new TextBlock { Text = v.Name, FontSize = Theme.Caption, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 140, TextTrimming = TextTrimming.CharacterEllipsis }, Ui.Icon("\uE711", 10, Theme.Ink2));
        Ui.Paint(_vaultChip, Theme.Transparent, Theme.Hover, Theme.Ink, border: Theme.Line2);
        var name = T("Afficher tous les coffres");
        AutomationProperties.SetName(_vaultChip, T("Coffre : {0}", v.Name) + ". " + name);
        ToolTipService.SetToolTip(_vaultChip, name);
        _vaultChip.Visibility = Visibility.Visible;
    }

    private void Navigate(string tag, bool record = true)
    {
        ResetNarrowOnNavigate();
        _filter = tag;
        // La catégorie choisie reste d'une rubrique à l'autre (0.4.2) ; on la retire d'un clic dans la liste.
        BuildSidebar();
        StopOtpTimers();
        Search.PlaceholderText = tag.StartsWith("vault:", StringComparison.Ordinal) ? T("Rechercher dans {0}", S.Vaults.FirstOrDefault(v => v.Id == tag[6..])?.Name ?? "")
            : T("Rechercher dans tous les coffres");
        if (_searchIcon != null)
            _searchIcon.Foreground = tag.StartsWith("vault:", StringComparison.Ordinal) && !Theme.HighContrast && S.Vaults.FirstOrDefault(v => v.Id == tag[6..]) is { } sv
                ? new SolidColorBrush(Theme.Parse(sv.Color)) : Theme.Ink2;
        if (tag == "watchtower") { _main.Child = new WatchtowerView(_host, this, Report()); Record(record); return; }
        if (tag == "profile") { _main.Child = new ProfileView(_host, this); Record(record); return; }
        if (tag == "sharing") { _main.Child = new SharingView(_host, this); Record(record); return; } // page Partage (0.1.5.2) // page Profil (0.0.9), plus une rubrique des réglages
        _main.Child = _browse;
        UpdateCategoryButton();
        UpdateVaultChip();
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
        _back.IsEnabled = _historyIndex > 0; _forward.IsEnabled = false;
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
        _back.IsEnabled = _historyIndex > 0; _forward.IsEnabled = _historyIndex < _history.Count - 1;
    }

    private void ShowSettings() => ShowSettings(null);

    public void ShowSettings(string? section)
    {
        ResetNarrowOnNavigate();
        _filter = "settings";
        BuildSidebar();
        StopOtpTimers();
        _main.Child = new SettingsView(_host, _window, this, section);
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
