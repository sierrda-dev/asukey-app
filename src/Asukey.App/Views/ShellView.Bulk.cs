using Asukey.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Sélection de plusieurs éléments : un clic sur l'icône d'un élément le coche (1.0.0) ; Ctrl+clic ajoute ou retire,
/// Maj+clic prend une plage, Ctrl+A tout, Échap annule. Une pilule en bas propose les actions : déplacer, tag, favoris,
/// archiver, corbeille (ou restaurer et supprimer dans la corbeille). La fiche ouverte reste en place.
/// </summary>
public sealed partial class ShellView
{
    private readonly HashSet<string> _multi = [];
    private string? _anchor;

    // Pilule posée en bas de la liste et de la fiche.
    private readonly Grid _bulkHost = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, Theme.DockBottom), Visibility = Visibility.Collapsed };

    private bool BulkActive => _multi.Count > 0;
    private bool IsRowSelected(string id) => !BulkActive && id == _selected;

    private void InitBulk()
    {
        Grid.SetColumnSpan(_bulkHost, 2);
        _browse.Children.Add(_bulkHost);
        _browse.SizeChanged += (_, _) => FitBulk();
        _bulkHost.KeyDown += (_, e) => { if (e.Key == VirtualKey.Escape && BulkActive) { EndBulk(); e.Handled = true; } };
    }

    private void FitBulk()
    {
        if (_bulkHost.Children.FirstOrDefault() is ActionPill pill && _browse.ActualWidth > 0) pill.Width = Math.Min(pill.Wanted, _browse.ActualWidth - 24);
    }

    /// <summary>Icône d'un élément cliquée : coché ou décoché.</summary>
    private void TogglePick(string id)
    {
        if (!_multi.Remove(id)) _multi.Add(id);
        _anchor = id;
        AfterMultiChange();
    }

    internal static bool IsKeyDown(VirtualKey k) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>Clic sur une ligne : simple, Ctrl (ajouter / retirer) ou Maj (plage).</summary>
    private void OnRowClick(string id)
    {
        _factory.Active = true; // couleur d'accent pleine dès le clic (0.3.1)
        if (IsKeyDown(VirtualKey.Shift) && (_anchor ?? _selected) is { } from && _itemIds.Contains(from))
        {
            var a = _itemIds.IndexOf(from); var b = _itemIds.IndexOf(id);
            _multi.Clear();
            for (var i = Math.Min(a, b); i <= Math.Max(a, b); i++) _multi.Add(_itemIds[i]);
            AfterMultiChange();
            return;
        }
        if (IsKeyDown(VirtualKey.Control))
        {
            if (_multi.Count == 0 && _selected != null) _multi.Add(_selected);
            if (!_multi.Remove(id)) _multi.Add(id);
            _anchor = id;
            AfterMultiChange();
            return;
        }
        _anchor = id;
        Select(id);
        if (_narrow) { ShowNarrowDetail(); return; } // fenêtre étroite (0.4.1) : la fiche remplace la liste
        if (_factory.Realized.TryGetValue(id, out var row)) row.Button.Focus(FocusState.Pointer);
    }

    private void AfterMultiChange()
    {
        if (!BulkActive) { EndBulk(); return; }
        HighlightSelection();
        ShowBulk();
    }

    /// <summary>Ctrl+A : tous les éléments de la liste affichée.</summary>
    private void SelectAll()
    {
        if (_itemIds.Count == 0) return;
        _multi.Clear();
        foreach (var id in _itemIds) _multi.Add(id);
        AfterMultiChange();
    }

    /// <summary>Fin de la sélection : tout est décoché et la pilule disparaît.</summary>
    private void EndBulk()
    {
        _multi.Clear();
        if (_bulkHost.Visibility == Visibility.Collapsed) return;
        _bulkHost.Visibility = Visibility.Collapsed; _bulkHost.Children.Clear();
        _repeater.Margin = new Thickness(10, 0, 10, 8);
        _window.Suki.Lift(false);
        HighlightSelection();
    }

    /// <summary>Après un rafraîchissement : on ne garde que les éléments encore affichés.</summary>
    private void PruneMulti()
    {
        if (_multi.Count == 0) return;
        var shown = _itemIds.ToHashSet();
        _multi.RemoveWhere(id => !shown.Contains(id));
    }

    private List<VaultItem> MultiItems() => [.. _multi.Select(id => S.Get(id)).OfType<VaultItem>()];

    private static string Many(int n, string one, string many) => n == 1 ? one : T(many, n);

    private void ShowBulk()
    {
        PruneMulti(); // seulement les éléments encore affichés (après une recherche, par exemple)
        if (!BulkActive) { EndBulk(); return; }
        var items = MultiItems();
        var editable = items.Where(i => S.CanEdit(i.VaultId)).ToList();
        var locked = items.Count - editable.Count; // coffre partagé en lecture seule
        // Le coffre peut se verrouiller pendant une question (tag, coffre de destination) : on garde celui de départ, et une
        // action groupée s'écrit en une seule fois (1.0.1).
        var s = S;
        var m = new ActionPill();
        m.Caption(items.Count == 1 ? T("1 élément") : T("{0} éléments", items.Count), locked > 0 ? T("dont {0} en lecture seule", locked) : null);
        void Do(string label, string tip, string glyph, Func<Task> run, bool danger = false) => m.Add(label, tip, glyph, () => _host.Run(run()), danger: danger);

        if (editable.Count == 0) { } // rien à modifier : seulement « Fermer »
        else if (items.All(i => i.DeletedAt != null))
        {
            Do(T("Restaurer"), T("Les éléments reviennent dans leur coffre."), "\uE777", async () =>
            {
                await _host.VaultAsync(() => s.Batch(() => { foreach (var i in editable) s.Restore(i.Id); }));
                AfterBulk(Many(editable.Count, T("1 élément restauré."), "{0} éléments restaurés."));
            });
            Do(T("Supprimer"), T("Supprimer définitivement"), "\uE74D", async () =>
            {
                if (!await Dialogs.ConfirmAsync(null, Many(editable.Count, T("Supprimer 1 élément définitivement ?"), "Supprimer {0} éléments définitivement ?"), T("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible."), T("Supprimer"), destructive: true)) return;
                await _host.VaultAsync(() => s.Batch(() => { foreach (var i in editable) s.Purge(i.Id); }));
                AfterBulk(Many(editable.Count, T("1 élément supprimé."), "{0} éléments supprimés."));
            }, danger: true);
        }
        else
        {
            var allArchived = items.All(i => i.Archived == true);
            var allFav = items.All(i => i.Fav);
            var targets = S.Vaults.Where(v => S.CanEdit(v.Id)).ToList();
            if (targets.Count > 1) Do(T("Déplacer"), T("Déplacer vers un autre coffre"), "\uE8DE", () => MoveBulkAsync(editable, targets));
            Do(T("Tag"), T("Ajouter un tag"), "\uE8EC", async () =>
            {
                var tag = (await Dialogs.PromptAsync(T("Ajouter un tag"), T("Tag"), action: T("Ajouter")))?.Trim();
                if (string.IsNullOrEmpty(tag) || !ReferenceEquals(_host.Session, s)) return;
                var ids = editable.Select(i => i.Id).ToList();
                await _host.VaultAsync(() => s.Batch(() =>
                {
                    foreach (var id in ids)
                        if (s.Get(id) is { } now && !now.Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase)) { var c = now.Clone(); c.Tags.Add(tag); s.Upsert(c); }
                }));
                AfterBulk(editable.Count == 1 ? T("Tag « {0} » ajouté.", tag) : T("Tag « {0} » ajouté à {1} éléments.", tag, editable.Count));
            });
            Do(T("Favoris"), allFav ? T("Retirer des favoris") : T("Ajouter aux favoris"), "\uE734", async () =>
            {
                await _host.VaultAsync(() => s.Batch(() => { foreach (var i in editable) s.SetFavorite(i.Id, !allFav); }));
                AfterBulk(allFav ? T("Retirés des favoris.") : T("Ajoutés aux favoris."));
            });
            Do(allArchived ? T("Désarchiver") : T("Archiver"), T("Les éléments archivés restent dans le coffre, mais n'apparaissent plus dans la liste ni dans le remplissage."), "\uE7B8", async () =>
            {
                var ids = editable.Select(i => i.Id).ToList();
                await _host.VaultAsync(() => s.Batch(() => { foreach (var id in ids) s.Archive(id, !allArchived); }));
                if (!allArchived) _host.NotifyUndo(Many(ids.Count, T("1 élément archivé."), "{0} éléments archivés."), () => _host.Run(UndoBulkArchiveAsync(ids)));
                AfterBulk(null);
            });
            Do(T("Corbeille"), T("Mettre à la corbeille"), "\uE74D", async () =>
            {
                var ids = editable.Select(i => i.Id).ToList();
                await _host.VaultAsync(() => s.Batch(() => { foreach (var id in ids) s.Trash(id); }));
                _host.NotifyUndo(Many(ids.Count, T("1 élément dans la corbeille."), "{0} éléments dans la corbeille."), () => _host.Run(UndoBulkTrashAsync(ids)));
                AfterBulk(null);
            }, danger: true);
        }
        m.Separator();
        m.Add(T("Fermer"), T("Tout désélectionner") + " (" + T("Échap") + ")", "\uE711", EndBulk);

        var entering = _bulkHost.Visibility == Visibility.Collapsed;
        _bulkHost.Children.Clear(); _bulkHost.Children.Add(m);
        FitBulk();
        if (!entering) return;
        _bulkHost.Visibility = Visibility.Visible;
        _repeater.Margin = new Thickness(10, 0, 10, 92); // la dernière ligne reste accessible au-dessus de la pilule
        _window.Suki.Lift(true);
        Motion.Pop(m, open: true, (float)((double.IsNaN(m.Width) ? m.Wanted : m.Width) / 2), fromLeft: true, fromBottom: true);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RevealPicked);
    }

    /// <summary>Ligne cochée tout en bas : la liste remonte juste assez pour qu'elle reste visible au-dessus de la pilule.</summary>
    private void RevealPicked()
    {
        if (!BulkActive || _anchor is not { } id) return;
        if (!_factory.Realized.TryGetValue(id, out var line)) return;
        var row = line.Button;
        var hidden = row.TransformToVisual(_rowsScroll).TransformPoint(default).Y + row.ActualHeight - (_rowsScroll.ActualHeight - 92);
        if (hidden > 0) _rowsScroll.ChangeView(null, _rowsScroll.VerticalOffset + hidden, null);
    }

    private async Task UndoBulkArchiveAsync(List<string> ids)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.Batch(() => { foreach (var id in ids) s.Archive(id, false); }));
        AfterRemoval();
    }

    private async Task MoveBulkAsync(List<VaultItem> items, List<Asukey.Core.Vault.VaultView> targets)
    {
        if (_host.Session is not { } s) return;
        // Même fenêtre que pour un seul élément (0.3.1) : recherche, coffre actuel grisé quand tous viennent du même.
        var sources = items.Select(i => i.VaultId).Distinct().ToList();
        if (await VaultPicker.ShowAsync(_host, Many(items.Count, T("Déplacer 1 élément dans :"), "Déplacer {0} éléments dans :"), sources.Count == 1 ? sources[0] : null) is not { } target
            || !targets.Any(v => v.Id == target.Id)) return;
        if (target.Shared && !await Dialogs.ConfirmAsync(null, T("Déplacer vers « {0} » ?", target.Name), Many(items.Count, T("Les membres de ce coffre partagé pourront voir cet élément."), "Les membres de ce coffre partagé pourront voir ces {0} éléments."), T("Déplacer"))) return;
        if (!ReferenceEquals(_host.Session, s)) return;
        var moved = items.Where(i => i.VaultId != target.Id).Select(i => (i.Id, From: i.VaultId)).ToList();
        if (moved.Count == 0) return;
        await _host.VaultAsync(() => s.Batch(() =>
        {
            foreach (var (id, _) in moved)
                if (s.Get(id) is { } now) { var c = now.Clone(); c.VaultId = target.Id; s.Upsert(c); }
        }));
        _host.NotifyUndo(moved.Count == 1 ? T("1 élément déplacé vers {0}.", target.Name) : T("{0} éléments déplacés vers {1}.", moved.Count, target.Name), () => _host.Run(UndoBulkMoveAsync(moved)));
        AfterBulk(null);
    }

    private async Task UndoBulkTrashAsync(List<string> ids)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.Batch(() => { foreach (var id in ids) s.Restore(id); }));
        AfterRemoval();
    }

    private async Task UndoBulkMoveAsync(List<(string Id, string From)> moved)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.Batch(() =>
        {
            foreach (var (id, from) in moved)
                if (s.Get(id) is { } now && s.CanEdit(from)) { var back = now.Clone(); back.VaultId = from; s.Upsert(back); }
        }));
        AfterRemoval();
    }

    /// <summary>Après une action groupée : liste et barre latérale à jour, sélection gardée si les éléments sont encore affichés.</summary>
    private void AfterBulk(string? message)
    {
        if (_host.Session == null) return;
        MarkReportDirty();
        BuildSidebar(); RefreshList(); PruneMulti();
        if (message != null) _host.Notify(message);
        if (BulkActive) { HighlightSelection(); ShowBulk(); RefreshDetail(); return; }
        EndBulk();
        if (_selected != null && _entryIndex.ContainsKey(_selected)) Select(_selected, record: false); else ShowEmptyDetail();
    }
}
