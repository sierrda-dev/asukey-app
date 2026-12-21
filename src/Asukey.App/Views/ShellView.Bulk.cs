using Asukey.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Sélection multiple et actions groupées (0.1.9) : Ctrl+clic ajoute ou retire un élément, Maj+clic sélectionne une
/// plage, Ctrl+A tout, Échap annule. Dès deux éléments, la fiche laisse place aux actions groupées : favoris, tag,
/// déplacement vers un coffre, archives, corbeille (ou restauration et suppression définitive dans la corbeille).
/// </summary>
public sealed partial class ShellView
{
    private readonly HashSet<string> _multi = [];
    private string? _anchor;

    private bool BulkActive => _multi.Count > 1;
    private bool IsRowSelected(string id) => BulkActive ? _multi.Contains(id) : id == _selected;

    private static bool IsKeyDown(VirtualKey k) =>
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
            AfterMultiChange(id);
            return;
        }
        if (IsKeyDown(VirtualKey.Control))
        {
            if (_multi.Count == 0 && _selected != null) _multi.Add(_selected);
            if (!_multi.Remove(id)) _multi.Add(id);
            _anchor = id;
            AfterMultiChange(id);
            return;
        }
        _anchor = id;
        Select(id);
        if (_narrow) { ShowNarrowDetail(); return; } // fenêtre étroite (0.4.1) : la fiche remplace la liste
        if (_factory.Realized.TryGetValue(id, out var row)) row.Button.Focus(FocusState.Pointer);
    }

    private void AfterMultiChange(string last)
    {
        if (_multi.Count == 0) { ShowEmptyDetail(); return; }
        if (_multi.Count == 1) { var only = _multi.First(); _multi.Clear(); Select(only); return; }
        _selected = last;
        HighlightSelection();
        ShowBulk();
    }

    /// <summary>Ctrl+A : tous les éléments de la liste affichée.</summary>
    private void SelectAll()
    {
        if (_itemIds.Count == 0) return;
        _multi.Clear();
        foreach (var id in _itemIds) _multi.Add(id);
        AfterMultiChange(_itemIds[0]);
    }

    private void ClearMulti()
    {
        if (_multi.Count == 0) return;
        _multi.Clear();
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

    private void ShowBulk()
    {
        StopOtpTimers();
        PruneMulti(); // seulement les éléments encore affichés (après une recherche, par exemple)
        var items = MultiItems();
        var editable = items.Where(i => S.CanEdit(i.VaultId)).ToList();
        var inTrash = items.All(i => i.DeletedAt != null);
        var allArchived = items.All(i => i.Archived == true);
        var allFav = items.All(i => i.Fav);

        var panel = new StackPanel { Spacing = 4, Padding = new Thickness(32, 28, 32, 32), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(Ui.Heading(T("{0} éléments sélectionnés", items.Count), Theme.TitleSize));
        var hint = Ui.Text(T("Ctrl+clic : ajouter ou retirer · Maj+clic : plage · Ctrl+A : tout · Échap : annuler"), Theme.Caption, muted: true);
        hint.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(hint);
        if (editable.Count < items.Count)
            panel.Children.Add(new InfoBar
            {
                IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Margin = new Thickness(0, 0, 0, 8),
                Message = T("{0} élément(s) en lecture seule (coffre partagé) ne seront pas modifiés.", items.Count - editable.Count),
            });

        Grid BulkRow(string title, string desc, string glyph, string button, Func<Task> run, bool danger = false)
            => Ui.SettingRow(title, desc, Ui.Button(button, () => _ = run(), danger: danger), glyph);

        if (inTrash)
        {
            panel.Children.Add(BulkRow(T("Restaurer"), T("Les éléments reviennent dans leur coffre."), "", T("Restaurer"), async () => { await _host.VaultAsync(() => { foreach (var i in editable) S.Restore(i.Id); }); return await AfterBulk(T("{0} éléments restaurés.", editable.Count)); }));
            panel.Children.Add(BulkRow(T("Supprimer définitivement"), T("Impossible à annuler."), "", T("Supprimer…"), async () =>
            {
                if (!await Dialogs.ConfirmAsync(null, T("Supprimer {0} éléments définitivement ?", editable.Count), T("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible."), T("Supprimer"), destructive: true)) return;
                await _host.VaultAsync(() => { foreach (var i in editable) S.Purge(i.Id); });
                await AfterBulk(T("{0} éléments supprimés.", editable.Count));
            }, danger: true));
        }
        else
        {
            panel.Children.Add(BulkRow(allFav ? T("Retirer des favoris") : T("Ajouter aux favoris"), T("Ils apparaîtront dans Favoris."), allFav ? "" : "",
                allFav ? T("Retirer") : T("Ajouter"), async () => { await _host.VaultAsync(() => { foreach (var i in editable) S.SetFavorite(i.Id, !allFav); }); return await AfterBulk(null); }));
            panel.Children.Add(BulkRow(T("Ajouter un tag"), T("Le même tag sur tous les éléments sélectionnés."), "", T("Ajouter…"), async () =>
            {
                var tag = (await Dialogs.PromptAsync(T("Ajouter un tag"), T("Tag"), action: T("Ajouter")))?.Trim();
                if (string.IsNullOrEmpty(tag)) return;
                foreach (var i in editable.Where(i => !i.Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase)))
                {
                    var c = i.Clone(); c.Tags.Add(tag); await _host.VaultAsync(() => S.Upsert(c));
                }
                await AfterBulk(T("Tag « {0} » ajouté à {1} éléments.", tag, editable.Count));
            }));
            var targets = S.Vaults.Where(v => S.CanEdit(v.Id)).ToList();
            if (targets.Count > 1)
                panel.Children.Add(BulkRow(T("Déplacer vers un autre coffre"), T("Tous les éléments sélectionnés changent de coffre."), "", T("Choisir…"), () => MoveBulkAsync(editable, targets)));
            panel.Children.Add(BulkRow(allArchived ? T("Désarchiver") : T("Archiver"), T("Les éléments archivés restent dans le coffre, mais n'apparaissent plus dans la liste ni dans le remplissage."), "",
                allArchived ? T("Désarchiver") : T("Archiver"), async () => { await _host.VaultAsync(() => { foreach (var i in editable) S.Archive(i.Id, !allArchived); }); return await AfterBulk(null); }));
            panel.Children.Add(BulkRow(T("Mettre à la corbeille"), T("Récupérables dans la corbeille."), "", T("Supprimer"), async () =>
            {
                var ids = editable.Select(i => i.Id).ToList();
                await _host.VaultAsync(() => { foreach (var id in ids) S.Trash(id); });
                _host.NotifyUndo(T("{0} éléments dans la corbeille.", ids.Count), () => _ = UndoBulkTrashAsync(ids));
                return await AfterBulk(null);
            }, danger: true));
        }
        var clear = Ui.Subtle(T("Tout désélectionner"), () => { ClearMulti(); if (_selected != null) Select(_selected); else ShowEmptyDetail(); }, "");
        clear.Margin = new Thickness(0, 12, 0, 0); clear.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(clear);
        // Fondu à l'entrée dans la sélection multiple seulement, pas à chaque élément ajouté.
        var entering = (_detail.Content as FrameworkElement)?.Tag as string != "bulk";
        var host = SlimScroll.Wrap(new ScrollViewer { Content = panel });
        host.Tag = "bulk";
        _detail.Content = host;
        if (entering) Motion.Enter(host, Motion.SwapMs, 4);
    }

    private async Task MoveBulkAsync(List<VaultItem> items, List<Asukey.Core.Vault.VaultView> targets)
    {
        // Même fenêtre que pour un seul élément (0.3.1) : recherche, coffre actuel grisé quand tous viennent du même.
        var sources = items.Select(i => i.VaultId).Distinct().ToList();
        if (await VaultPicker.ShowAsync(_host, T("Déplacer {0} éléments dans :", items.Count), sources.Count == 1 ? sources[0] : null) is not { } target
            || !targets.Any(v => v.Id == target.Id)) return;
        if (target.Shared && !await Dialogs.ConfirmAsync(null, T("Déplacer vers « {0} » ?", target.Name), T("Les membres de ce coffre partagé pourront voir ces {0} éléments.", items.Count), T("Déplacer"))) return;
        var moved = new List<(string Id, string From)>();
        foreach (var i in items.Where(i => i.VaultId != target.Id))
        {
            moved.Add((i.Id, i.VaultId));
            var c = i.Clone(); c.VaultId = target.Id; await _host.VaultAsync(() => S.Upsert(c));
        }
        _host.NotifyUndo(T("{0} éléments déplacés vers {1}.", moved.Count, target.Name), () => _ = UndoBulkMoveAsync(moved));
        await AfterBulk(null);
    }

    private async Task UndoBulkTrashAsync(List<string> ids)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => { foreach (var id in ids) s.Restore(id); });
        AfterRemoval();
    }

    private async Task UndoBulkMoveAsync(List<(string Id, string From)> moved)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() =>
        {
            foreach (var (id, from) in moved)
                if (s.Get(id) is { } now && s.CanEdit(from)) { var back = now.Clone(); back.VaultId = from; s.Upsert(back); }
        });
        AfterRemoval();
    }

    /// <summary>Après une action groupée : liste et barre latérale à jour, sélection gardée si les éléments sont encore affichés.</summary>
    private Task AfterBulk(string? message)
    {
        MarkReportDirty(); _expiring = null;
        BuildSidebar(); RefreshList(); PruneMulti();
        if (message != null) _host.Notify(message);
        if (BulkActive) { HighlightSelection(); ShowBulk(); }
        else if (_multi.Count == 1) { var only = _multi.First(); _multi.Clear(); Select(only); }
        else { _multi.Clear(); if (_itemIds.Count > 0) Select(_itemIds[0], record: false); else ShowEmptyDetail(); }
        return Task.CompletedTask;
    }
}
