using Asukey.Core.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Raccourcis de la fiche ouverte (1.0.1), les mêmes que dans les autres gestionnaires : Ctrl+C l'identifiant, Ctrl+Maj+C le
/// mot de passe, Ctrl+Alt+C le code 2FA, Ctrl+E pour modifier. Un texte sélectionné, ou un champ de saisie, garde son Ctrl+C.
/// </summary>
public sealed partial class ShellView
{
    private static readonly string[] MainFields = ["number", "iban", "credential"]; // carte, banque, clé d'API : pas d'identifiant

    private void InitItemKeys()
    {
        void Key(VirtualKey key, VirtualKeyModifiers mods, Func<bool> run)
        {
            var k = new KeyboardAccelerator { Key = key, Modifiers = mods };
            k.Invoked += (_, e) => e.Handled = run();
            KeyboardAccelerators.Add(k);
        }
        Key(VirtualKey.C, VirtualKeyModifiers.Control, () => !OwnsCopy() && CopyOpen(T("Pas d'identifiant à copier dans cette fiche."), ["username", "email", .. MainFields]));
        Key(VirtualKey.C, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => CopyOpen(T("Pas de mot de passe à copier dans cette fiche."), ["password", .. MainFields]));
        Key(VirtualKey.C, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu, () => CopyOpen(T("Pas de code 2FA dans cette fiche."),
            ["totp", .. OpenDetail()?.Item.Custom.Where(c => c.Type == "totp" && c.Value.Length > 0).Select(c => c.Id) ?? []]));
        Key(VirtualKey.E, VirtualKeyModifiers.Control, () =>
        {
            if (OpenDetail()?.Item is not { DeletedAt: null } it || !S.CanEdit(it.VaultId)) return false;
            _host.Run(EditAsync(it));
            return true;
        });
        Key(VirtualKey.F1, VirtualKeyModifiers.Shift, () => { if (!Dialogs.IsOpen) _ = ShortcutsDialog.ShowAsync(_host); return true; });
    }

    /// <summary>La fiche affichée, si c'est bien d'elle qu'on parle : pas sous une fenêtre, ni pendant une sélection.</summary>
    private ItemDetail? OpenDetail() =>
        _host.Session != null && ReferenceEquals(_main.Child, _browse) && !BulkActive && !Dialogs.IsOpen ? _detail.Content as ItemDetail : null;

    private bool CopyOpen(string nothing, string[] fields)
    {
        if (OpenDetail() is not { } open) return false;
        if (!open.CopyField(fields)) _host.Notify(nothing);
        return true;
    }

    /// <summary>Le contrôle actif a son propre Ctrl+C : une saisie, ou du texte sélectionné.</summary>
    private bool OwnsCopy() => FocusManager.GetFocusedElement(XamlRoot) switch
    {
        TextBox box => !ReferenceEquals(box, Search) || box.Text.Length > 0,
        PasswordBox or RichEditBox => true,
        TextBlock text => text.SelectedText.Length > 0,
        RichTextBlock rich => rich.SelectedText.Length > 0,
        _ => false,
    };

    /// <summary>Après Entrée dans la recherche : le clavier passe à la fiche ouverte, prêt pour Ctrl+C.</summary>
    private void FocusOpened()
    {
        if (!ReferenceEquals(_main.Child, _browse) || _selected == null || Dialogs.IsOpen) return;
        if (_narrow) { FocusDetail(); return; }
        if (_entryIndex.TryGetValue(_selected, out var i) && _repeater.GetOrCreateElement(i) is Control row)
        {
            row.UpdateLayout();
            row.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.5, AnimationDesired = false });
            row.Focus(FocusState.Keyboard);
        }
    }
}
