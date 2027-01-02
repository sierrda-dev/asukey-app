using System.Globalization;
using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Suggestions de la recherche du haut (0.1.9, comme la recherche de Paramètres de Windows 11) : sous le champ, les
/// éléments récents (champ vide) ou ceux qui correspondent, les rubriques des réglages, et « Créer un identifiant ».
/// La liste de gauche continue de se filtrer pendant la saisie ; les suggestions servent à ouvrir directement.
/// À droite d'un élément, deux boutons copient l'identifiant ou le mot de passe sans ouvrir la fiche (1.0.0).
/// Le premier résultat est déjà choisi (1.0.1) : Entrée l'ouvre. Flèches ↑ ↓ pour en choisir un autre, Maj+Entrée pour copier l'identifiant (comme la recherche rapide),
/// Ctrl+Maj+C pour copier le mot de passe, Échap pour fermer. Les lignes ne prennent pas le focus : la saisie
/// continue dans le champ.
/// </summary>
public sealed partial class ShellView
{
    private const int MaxItemSuggestions = 5;
    private readonly Popup _suggest = new() { IsLightDismissEnabled = false, ShouldConstrainToRootBounds = true };
    private readonly StackPanel _suggestRows = new() { Spacing = 1 };
    private readonly List<(Button Row, Action Go, Action? CopyUser, Action? CopySecret)> _suggestItems = [];
    private int _suggestIndex = -1;
    private bool _suggestMuted; // pendant une action choisie : vider le champ ne doit pas rouvrir la liste
    private FrameworkElement? _suggestAnchor;

    private void InitSuggestions(FrameworkElement anchor)
    {
        _suggestAnchor = anchor;
        var panel = new Border
        {
            Background = Theme.Surface, BorderBrush = Theme.Line2, BorderThickness = new Thickness(1),
            CornerRadius = Theme.RadiusCard, Padding = new Thickness(6), Child = _suggestRows,
            Translation = new System.Numerics.Vector3(0, 0, 32), Shadow = new ThemeShadow(),
        };
        _suggest.Child = panel;
        Search.GotFocus += (_, _) => { if (!_suggestMuted) UpdateSuggestions(); };
        Search.TextChanged += (_, _) => { if (!_suggestMuted && Search.FocusState != FocusState.Unfocused) UpdateSuggestions(); };
        Unloaded += (_, _) => HideSuggestions(); // verrouillage : la fenêtre change de contenu
        // Fermeture différée : un clic sur une suggestion (qui ne prend pas le focus) passe avant.
        Search.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(() => { if (Search.FocusState == FocusState.Unfocused) HideSuggestions(); });
        Search.PreviewKeyDown += OnSearchKey;
        anchor.SizeChanged += (_, _) => { if (_suggest.IsOpen) PlaceSuggestions(); };
        // Clic ailleurs dans la fenêtre, même sur une zone qui ne prend pas le focus : on ferme.
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (_suggest.IsOpen && !IsInside(e.OriginalSource as DependencyObject, anchor)) HideSuggestions();
        }), true);
    }

    private void OnSearchKey(object sender, KeyRoutedEventArgs e)
    {
        if (!_suggest.IsOpen || _suggestItems.Count == 0) return;
        switch (e.Key)
        {
            case VirtualKey.Down: HighlightSuggestion(Math.Min(_suggestIndex + 1, _suggestItems.Count - 1)); e.Handled = true; break;
            case VirtualKey.Up: HighlightSuggestion(Math.Max(_suggestIndex - 1, -1)); e.Handled = true; break;
            case VirtualKey.Enter when _suggestIndex >= 0 && IsDown(VirtualKey.Shift):
                if (_suggestItems[_suggestIndex].CopyUser is { } copyUser) RunSuggestion(copyUser);
                e.Handled = true; break;
            case VirtualKey.C when _suggestIndex >= 0 && IsDown(VirtualKey.Control) && IsDown(VirtualKey.Shift):
                if (_suggestItems[_suggestIndex].CopySecret is { } copySecret) RunSuggestion(copySecret);
                e.Handled = true; break;
            case VirtualKey.Enter when _suggestIndex >= 0:
                var open = _suggestItems[_suggestIndex].Go;
                RunSuggestion(() => { open(); DispatcherQueue.TryEnqueue(FocusOpened); }); // le clavier suit, pour copier aussitôt
                e.Handled = true; break;
            case VirtualKey.Escape: HideSuggestions(); ClearCommandQuery(); e.Handled = true; break;
        }
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private static bool IsInside(DependencyObject? d, DependencyObject root)
    {
        for (; d != null; d = VisualTreeHelper.GetParent(d)) if (ReferenceEquals(d, root)) return true;
        return false;
    }

    private void HideSuggestions()
    {
        _suggest.IsOpen = false;
        _suggestIndex = -1;
    }

    private void RunSuggestion(Action go)
    {
        HideSuggestions();
        // Au tour suivant : l'action peut reconstruire la vue (ouvrir une fiche, les réglages, une fenêtre).
        DispatcherQueue.TryEnqueue(() =>
        {
            _suggestMuted = true;
            try { go(); }
            catch (Exception ex) { Diagnostics.Log("Suggestion : " + ex.GetType().Name); }
            finally { _suggestMuted = false; }
        });
    }

    private void HighlightSuggestion(int index)
    {
        _suggestIndex = index;
        for (var i = 0; i < _suggestItems.Count; i++)
            _suggestItems[i].Row.Background = i == index ? Theme.Hover : Theme.Transparent;
        if (index >= 0) _suggestItems[index].Row.StartBringIntoView();
    }

    private void PlaceSuggestions()
    {
        if (_suggestAnchor is not { } a || a.XamlRoot == null) return;
        var origin = a.TransformToVisual(null).TransformPoint(new Windows.Foundation.Point(0, 0));
        _suggest.XamlRoot = a.XamlRoot;
        _suggest.HorizontalOffset = origin.X;
        _suggest.VerticalOffset = origin.Y + a.ActualHeight + 6;
        if (_suggest.Child is FrameworkElement c) c.Width = Math.Max(a.ActualWidth, 320);
    }

    private void UpdateSuggestions()
    {
        if (_host.Session == null) { HideSuggestions(); return; }
        _suggestRows.Children.Clear();
        _suggestItems.Clear();
        _suggestIndex = -1;
        var q = Query;

        if (q.StartsWith('>'))
        {
            var cmd = q[1..].Trim();
            var cmp = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            bool MatchCmd(string label) => cmd.Length == 0 || cmp.IndexOf(label, cmd, loose) >= 0;
            var commands = new List<(string Glyph, Brush Color, string Title, string Sub, Action Run)>
            {
                ("\uE710", Theme.Accent, T("Nouvel élément"), "Ctrl+N", () => { ClearCommandQuery(); OpenNewItemMenu(); }),
                ("\uE72E", Theme.Ink2, T("Verrouiller"), "Ctrl+L", () => { ClearCommandQuery(); _host.Lock(); }),
                ("\uEA18", Theme.Ink2, T("Sentinelle"), T("Alertes et sécurité des mots de passe"), () => { ClearCommandQuery(); Navigate("watchtower"); }),
                ("\uE895", Theme.Ink2, T("Synchroniser maintenant"), T("Cloud et dossiers partagés"), () => { ClearCommandQuery(); _host.Run(_host.Cloud.SyncNowAsync()); }),
                ("\uE713", Theme.Ink2, T("Réglages"), "Ctrl+,", () => { ClearCommandQuery(); ShowSettings(); }),
                ("\uE709", Theme.Ink2, T("Mode voyage"), T("Protéger les coffres avant un déplacement"), () => { ClearCommandQuery(); ShowSettings(T("Mode voyage")); }),
                ("\uE8D7", Theme.AccentText, T("Filtrer : avec clé d'accès"), T("Afficher uniquement les comptes avec une clé d'accès"), () => ApplyQuickOnly("passkey")),
                ("\uE916", Theme.AccentText, T("Filtrer : avec 2FA"), T("Afficher uniquement les comptes protégés par code"), () => ApplyQuickOnly("twofa")),
                ("\uE7BA", Theme.Warn, T("Filtrer : à changer"), T("Comptes signalés par la Sentinelle"), () => ApplyQuickOnly("change")),
                ("\uE894", Theme.Muted, T("Effacer les filtres"), T("Afficher tous les éléments"), () => { _category = null; _only = null; ClearCommandQuery(); UpdateFilterButton(); Navigate("all"); }),
            };
            if (S.Policy.AllowSharing || S.Vaults.Any(v => v.Shared))
                commands.Insert(3, ("\uE72D", Theme.Ink2, T("Coffres partagés"), T("Invitations et accès partagés"), () => { ClearCommandQuery(); Navigate("sharing"); }));

            var shown = commands.Where(c => MatchCmd(c.Title) || MatchCmd(c.Sub)).ToList();
            if (shown.Count > 0)
            {
                SuggestHeader(T("Commandes"));
                foreach (var c in shown) SuggestRow(SuggestGlyph(c.Glyph, c.Color), c.Title, c.Sub, c.Run);
            }
        }
        else if (q.Length == 0)
        {
            // Champ vide : les fiches ouvertes récemment (historique de navigation).
            var recent = _history.Select(h => h.Selected).Where(id => id != null).Reverse().Distinct()
                .Select(id => S.Items.FirstOrDefault(i => i.Id == id && i.IsActive)).OfType<VaultItem>().Take(MaxItemSuggestions).ToList();
            if (recent.Count > 0)
            {
                SuggestHeader(T("Récents"));
                foreach (var it in recent) SuggestItem(it);
            }
        }
        else
        {
            var cmp = CultureInfo.CurrentCulture.CompareInfo;
            const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
            bool Has(string text, string part) => text.Length > 0 && cmp.IndexOf(text, part, loose) >= 0;
            bool Starts(string text, string part) => text.Length > 0 && cmp.IsPrefix(text, part, loose);

            // Éléments : le titre qui commence par la saisie d'abord, puis le titre qui la contient, puis tolérance aux fautes de frappe.
            var items = S.Items.Where(i => i.IsActive && _itemSearch.Matches(i, q))
                .OrderBy(i => Starts(i.Title, q) ? 0 : Has(i.Title, q) ? 1 : 2)
                .ThenBy(i => i.Title, StringComparer.Create(CultureInfo.CurrentCulture, true))
                .Take(MaxItemSuggestions).ToList();
            if (items.Count == 0)
            {
                items = S.Items.Where(i => i.IsActive && _itemSearch.MatchesFuzzy(i, q))
                    .OrderBy(i => i.Title, StringComparer.Create(CultureInfo.CurrentCulture, true))
                    .Take(MaxItemSuggestions).ToList();
            }
            if (items.Count > 0)
            {
                SuggestHeader(T("Éléments"));
                foreach (var it in items) SuggestItem(it);
            }

            var sections = SettingsView.Sections().Where(s => Has(s.Name, q)).Take(3).ToList();
            if (sections.Count > 0)
            {
                SuggestHeader(T("Réglages"));
                foreach (var s in sections)
                {
                    var name = s.Name;
                    SuggestRow(SuggestGlyph(s.Glyph, Theme.Ink2), name, T("Réglages"), () => ShowSettings(name));
                }
            }

            // Créer un identifiant : service connu (« netflix ») ou adresse tapée (« exemple.fr »), sinon le texte tel quel.
            var service = ServiceCatalog.FromAddress(q) ?? ServiceCatalog.Search(q, 1).FirstOrDefault() ?? new CatalogEntry(q, "", false, false);
            SuggestHeader(T("Actions"));
            SuggestRow(SuggestGlyph("", Theme.Accent), T("Créer un identifiant « {0} »", service.Name), service.Url.Length > 0 ? service.Url : T("Nouvel élément"),
                () => _host.Run(NewItemAsync(Categories.Login, service: service)));
        }

        if (_suggestItems.Count == 0) { HideSuggestions(); return; }
        PlaceSuggestions();
        _suggest.IsOpen = true;
        // Entrée ouvre le premier résultat (1.0.1). « Créer un identifiant », seul dans la liste, se choisit toujours à la main.
        if (q.Length > 0 && (_suggestItems.Count > 1 || q.StartsWith('>'))) { _suggestIndex = 0; _suggestItems[0].Row.Background = Theme.Hover; }
    }

    private void OpenCommandPalette()
    {
        _searchWanted = true;
        try
        {
            if (!Search.Text.TrimStart().StartsWith('>')) Search.Text = "> ";
            Search.Focus(FocusState.Keyboard);
            Search.SelectionStart = Search.Text.Length;
            Search.SelectionLength = 0;
            UpdateSuggestions();
        }
        finally { _searchWanted = false; }
    }

    private void ClearCommandQuery()
    {
        if (!Search.Text.TrimStart().StartsWith('>')) return;
        _suggestMuted = true;
        try { Search.Text = ""; } finally { _suggestMuted = false; }
    }

    private void ApplyQuickOnly(string only)
    {
        _only = _only == only ? null : only;
        ClearCommandQuery();
        UpdateFilterButton();
        if (!ReferenceEquals(_main.Child, _browse)) Navigate("all");
        else RefreshList();
    }

    private void SuggestHeader(string text)
    {
        _suggestRows.Children.Add(new TextBlock
        {
            Text = text, FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(10, _suggestRows.Children.Count == 0 ? 4 : 8, 10, 2),
        });
    }

    private void SuggestItem(VaultItem it)
    {
        var id = it.Id;
        var sub = it.Field("username") is { Length: > 0 } u ? u : it.Field("email") is { Length: > 0 } m ? m : Watchtower.HostOf(it.Field("url")) is { Length: > 0 } h ? h : Ui.CategoryLabel(it.Category);
        SuggestRow(ItemIcon(it, 24), it.Title.Length > 0 ? it.Title : Ui.CategoryLabel(it.Category), sub, () => OpenItem(id),
            CopyAction(it, it.Field("username") is { Length: > 0 } name ? name : it.Field("email"), "username", T("Identifiant")), Secret(it), SecretLabel(it.Category));
    }

    /// <summary>Copie du secret principal : mot de passe, ou numéro de carte, IBAN, clé d'API selon la catégorie.</summary>
    private Action? Secret(VaultItem it) => it.Category switch
    {
        Categories.Card => CopyAction(it, it.Field("number"), "number", T("Numéro")),
        Categories.Bank => CopyAction(it, it.Field("iban"), "iban", T("IBAN")),
        Categories.ApiKey => CopyAction(it, it.Field("credential"), "credential", T("Clé d'API")),
        _ => CopyAction(it, it.Field("password"), "password", T("Mot de passe")),
    };

    private static string SecretLabel(string category) => category switch
    {
        Categories.Card => T("Copier le numéro"),
        Categories.Bank => T("Copier l'IBAN"),
        Categories.ApiKey => T("Copier la clé d'API"),
        _ => T("Copier le mot de passe"),
    };

    private Action? CopyAction(VaultItem it, string value, string what, string label) =>
        value.Length > 0 ? () => _host.Copy(value, it, what, label) : null;

    private static Border SuggestGlyph(string glyph, Brush color) => new()
    {
        Width = 24, Height = 24, CornerRadius = Theme.Tile(24),
        Child = Ui.Icon(glyph, 15, color),
    };

    private void SuggestRow(FrameworkElement icon, string title, string sub, Action go, Action? copyUser = null, Action? copySecret = null, string secretLabel = "")
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var text = Ui.V(0,
            new TextBlock { Text = title, FontSize = Theme.Body, Foreground = Theme.Ink, TextTrimming = TextTrimming.CharacterEllipsis },
            new TextBlock { Text = sub, FontSize = Theme.Caption, Foreground = Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1); g.Children.Add(text);
        var b = new Button
        {
            Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(10, 6, 10, 6), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            // La saisie reste dans le champ de recherche pendant le clic.
            AllowFocusOnInteraction = false, IsTabStop = false,
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, title + ", " + sub);
        b.Click += (_, _) => RunSuggestion(go);
        // Boutons de copie posés sur la ligne : toujours visibles, sans prendre le focus du champ.
        var copies = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        void CopyButton(string glyph, string label, string keys, Action copy)
        {
            var c = Ui.IconButton(glyph, label, () => RunSuggestion(copy), Theme.Ink2);
            c.AllowFocusOnInteraction = false; c.IsTabStop = false;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(c, label + " · " + title);
            ToolTipService.SetToolTip(c, $"{label} ({keys})");
            copies.Children.Add(c);
        }
        if (copyUser != null) CopyButton("\uE77B", T("Copier l'identifiant"), T("Maj+Entrée"), copyUser);
        if (copySecret != null) CopyButton("\uE8D7", secretLabel, T("Ctrl+Maj+C"), copySecret);
        g.Padding = new Thickness(0, 0, copies.Children.Count * 34, 0);
        _suggestRows.Children.Add(new Grid { Children = { b, copies } });
        _suggestItems.Add((b, go, copyUser, copySecret));
    }
}
