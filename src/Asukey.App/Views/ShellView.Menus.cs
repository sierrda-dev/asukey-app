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
    /// Menu de l'application (0.4.4) : un seul menu, ouvert par le profil en bas de la barre latérale, ou par ⋮ quand
    /// elle est masquée. Rempli à chaque ouverture (thème, mode présentation et page ouverte à jour).
    /// </summary>
    private MenuFlyout AppMenu()
    {
        var m = new MenuFlyout();
        FillAppMenu(m); // un menu vide ne s'ouvrirait pas
        m.Opening += (_, _) => FillAppMenu(m);
        return m;
    }

    private void FillAppMenu(MenuFlyout m)
    {
        m.Items.Clear();
        if (_host.Session == null) return;
        static MenuFlyoutItem Item(string text, string glyph, Action a, string? keys = null)
        {
            var mi = new MenuFlyoutItem { Text = text, Icon = Ui.Icon(glyph) };
            if (keys != null) mi.KeyboardAcceleratorTextOverride = keys; // raccourci affiché à droite
            mi.Click += (_, _) => a();
            return mi;
        }
        void Sep() => m.Items.Add(new MenuFlyoutSeparator());

        m.Items.Add(Item(T("Archives"), "\uE7B8", () => Navigate("archived")));
        m.Items.Add(Item(T("Corbeille"), "\uE74D", () => Navigate("trash")));
        Sep();
        var account = new MenuFlyoutSubItem { Text = T("Compte"), Icon = Ui.Icon("\uE77B") };
        account.Items.Add(Item(T("Gérer le compte…"), "\uE77B", () => _ = AccountDialogs.ManageAsync(_host, this)));
        account.Items.Add(Item(T("Infos de remplissage (identité, carte)…"), "\uE8D4", () => Navigate("profile")));
        account.Items.Add(new MenuFlyoutSeparator());
        account.Items.Add(Item(T("Configurer un autre appareil…"), "\uE8EA", () => _ = AccountDialogs.OtherDeviceAsync(_host)));
        account.Items.Add(Item(T("Changer de compte…"), "\uE716", () => _ = AccountDialogs.AccountsAsync(_host, this)));
        m.Items.Add(account);
        if (S.Policy.AllowSharing || S.Vaults.Any(v => v.Shared))
        {
            var share = new MenuFlyoutSubItem { Text = T("Coffres partagés"), Icon = Ui.Icon("\uE716") };
            share.Items.Add(Item(T("Gérer le partage"), "\uE716", () => Navigate("sharing")));
            if (S.Policy.AllowSharing)
            {
                share.Items.Add(new MenuFlyoutSeparator());
                share.Items.Add(Item(T("Nouveau coffre partagé…"), "\uE710", () => _ = ShareFlows.CreateAsync(_host, this)));
                share.Items.Add(Item(T("J'ai reçu une invitation…"), "\uE715", () => _ = ShareFlows.JoinAsync(_host, this)));
                if (S.Data.Identity != null) share.Items.Add(Item(T("Mon code de partage…"), "\uE8C8", () => _ = VaultDialogs.ShowMyCodeAsync(_host)));
            }
            m.Items.Add(share);
        }
        m.Items.Add(Item(T("Installer l'extension de navigateur…"), "\uEA86", () => _ = ExtensionsDialog.ShowAsync(_host)));
        Sep();
        // Thème clair ou sombre directement depuis le menu (0.1.8).
        var theme = new MenuFlyoutSubItem { Text = T("Thème"), Icon = Ui.Icon("\uE790") };
        foreach (var (value, label) in new[] { ("system", T("Comme Windows")), ("light", T("Clair")), ("dark", T("Sombre")) })
        {
            var v = value;
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "asukey-theme", IsChecked = _host.Settings.Theme == v };
            item.Click += (_, _) =>
            {
                if (_host.Settings.Theme == v) return;
                _host.Settings.Theme = v; _host.SaveSettings();
                // Après la fermeture du menu : la fenêtre est reconstruite avec le nouveau thème.
                DispatcherQueue.TryEnqueue(() => _window.ReloadAppearance(null));
            };
            theme.Items.Add(item);
        }
        m.Items.Add(theme);
        var present = new ToggleMenuFlyoutItem { Text = T("Mode présentation"), Icon = Ui.Icon("\uE7F4"), IsChecked = _host.Presenting, KeyboardAcceleratorTextOverride = "Ctrl+Maj+P" };
        present.Click += (_, _) => _host.SetPresenting(present.IsChecked);
        ToolTipService.SetToolTip(present, T("Masque les secrets et rend asukey visible dans les partages d'écran."));
        m.Items.Add(present);
        m.Items.Add(Item(T("Réglages"), "\uE713", ShowSettings, "Ctrl+,"));
        var help = new MenuFlyoutSubItem { Text = T("Aide"), Icon = Ui.Icon("\uE897") };
        help.Items.Add(Item(T("Guide de démarrage"), "\uE897", () => _ = GuideDialog.ShowAsync(), "F1"));
        help.Items.Add(Item(T("Rechercher une mise à jour"), "\uE895", () => _ = Updates.CheckAsync(_host)));
        help.Items.Add(Item(T("À propos"), "\uE946", () => ShowSettings(T("À propos"))));
        m.Items.Add(help);
        Sep();
        m.Items.Add(Item(T("Verrouiller"), "\uE72E", () => _host.Lock(), "Ctrl+L"));
        m.Items.Add(Item(T("Quitter asukey"), "\uE7E8", Quit, "Ctrl+Q"));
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

    /// <summary>
    /// « Filtrer » (0.4.4) : un seul bouton pour les catégories, les tags et le tri. Il porte le nom de la catégorie ou
    /// du tag choisi, dans la couleur d'accent, pour qu'un filtre actif se voie.
    /// </summary>
    private void UpdateFilterButton()
    {
        var tag = _filter.StartsWith("tag:", StringComparison.Ordinal) ? _filter[4..] : null;
        var active = _category != null || tag != null;
        var label = _category != null ? Ui.CategoryLabel(_category) : tag ?? T("Filtrer");
        var ink = active ? Theme.AccentText : Theme.Ink2;
        _filterButton.Content = Ui.H(6, new TextBlock { Text = label, FontSize = Theme.Body, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis }, Ui.Icon("\uE70D", 12, ink));
        AutomationProperties.SetName(_filterButton, active ? T("Filtre : {0}", label) : T("Filtrer et trier"));
    }

    /// <summary>
    /// Contenu du menu « Filtrer », recalculé à chaque ouverture : seulement les catégories présentes dans la vue, avec
    /// leur nombre à droite (0.2.0), les tags, puis l'ordre de la liste.
    /// </summary>
    private void FillFilterMenu(MenuFlyout m)
    {
        m.Items.Clear();
        if (_host.Session == null) return;
        var scope = Scope().ToList();
        RadioMenuFlyoutItem Choice(string text, string? cat, IconElement icon, int n)
        {
            var mi = new RadioMenuFlyoutItem { Text = text, Icon = icon, GroupName = "categorie", IsChecked = _category == cat, KeyboardAcceleratorTextOverride = n.ToString(Culture) };
            mi.Click += (_, _) => { _category = cat; UpdateFilterButton(); RefreshList(); };
            return mi;
        }
        m.Items.Add(Choice(T("Toutes les catégories"), null, Ui.Icon("\uE8A9", 16), scope.Count));
        foreach (var c in Categories.All)
        {
            var n = scope.Count(i => i.Category == c);
            if (n > 0) m.Items.Add(Choice(Ui.CategoryLabel(c), c, Ui.Icon(Ui.CategoryGlyph(c), 16), n));
        }
        var tags = AllTags();
        if (tags.Count > 0)
        {
            m.Items.Add(new MenuFlyoutSeparator());
            var sub = new MenuFlyoutSubItem { Text = T("Tags"), Icon = Ui.Icon("\uE8EC", 16) };
            RadioMenuFlyoutItem TagChoice(string text, string target, bool on)
            {
                var mi = new RadioMenuFlyoutItem { Text = text, GroupName = "tag", IsChecked = on };
                mi.Click += (_, _) => Navigate(target);
                return mi;
            }
            sub.Items.Add(TagChoice(T("Tous les tags"), "all", !_filter.StartsWith("tag:", StringComparison.Ordinal)));
            foreach (var t in tags) sub.Items.Add(TagChoice(t, "tag:" + t, string.Equals(_filter, "tag:" + t, StringComparison.CurrentCultureIgnoreCase)));
            m.Items.Add(sub);
        }
        m.Items.Add(new MenuFlyoutSeparator());
        foreach (var (key, label) in new[] { ("updated", T("Trier par date de modification")), ("created", T("Trier par date de création")), ("title", T("Trier par titre")) })
        {
            var k = key;
            var mi = new RadioMenuFlyoutItem { Text = label, GroupName = "tri", IsChecked = _sort == k };
            mi.Click += (_, _) => { _sort = k; RefreshList(); };
            m.Items.Add(mi);
        }
    }

    private void Navigate(string tag, bool record = true)
    {
        ResetNarrowOnNavigate();
        _filter = tag;
        // La catégorie choisie reste d'une rubrique à l'autre (0.4.2) ; on la retire d'un clic dans la liste.
        BuildSidebar();
        StopOtpTimers();
        Search.PlaceholderText = tag.StartsWith("vault:", StringComparison.Ordinal) ? T("Rechercher dans {0}", S.Vaults.FirstOrDefault(v => v.Id == tag[6..])?.Name ?? "")
            : T("Rechercher");
        if (tag == "watchtower") { ShowMain(new WatchtowerView(_host, this, Report())); Record(record); return; }
        if (tag == "profile") { ShowMain(new ProfileView(_host, this)); Record(record); return; }
        if (tag == "sharing") { ShowMain(new SharingView(_host, this)); Record(record); return; } // page Partage (0.1.5.2) // page Profil (0.0.9), plus une rubrique des réglages
        ShowMain(_browse);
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
        ResetNarrowOnNavigate();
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
