using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Menu du clic droit dans la liste (0.0.9) : copier, afficher en grand,
/// ouvrir le site, favori, modifier, corbeille.
/// </summary>
internal static class ItemMenus
{
    /// <summary>Champs non vides d'un élément, avec leur libellé (champs de la catégorie puis champs personnalisés).</summary>
    public static List<(string Key, string Label, string Value, bool Secret)> Fields(VaultItem it)
    {
        var list = new List<(string, string, string, bool)>();
        foreach (var d in FieldDefs.For(it.Category))
            if (it.Field(d.Key) is { Length: > 0 } v) list.Add((d.Key, d.Label, v, FieldDefs.IsSecret(d)));
        foreach (var c in it.Custom.Where(c => c.Value.Length > 0 && c.Label.Length > 0))
            list.Add((c.Label, c.Label, c.Value, c.Type is "secret" or "totp"));
        return list;
    }

    /// <summary>« Afficher en grand › » : champs secrets ou courts à recopier à la main.</summary>
    public static MenuFlyoutSubItem? LargeType(AppHost host, VaultItem it, Action<Action>? run = null)
    {
        run ??= a => a();
        var fields = Fields(it).Where(f => f.Key != "totp" && f.Key != "privateKey" && f.Value.Length <= 64).ToList();
        if (fields.Count == 0) return null;
        var sub = new MenuFlyoutSubItem { Text = T("Afficher en grand"), Icon = Ui.Icon("") };
        foreach (var f in fields)
        {
            var mi = new MenuFlyoutItem { Text = f.Label };
            var field = f;
            mi.Click += (_, _) => run(() => { host.Session?.LogAccess("large_type", it, field.Key); LargeTypeWindow.Show(host, $"{it.Title} · {field.Label}", field.Value); });
            sub.Items.Add(mi);
        }
        return sub;
    }

    /// <summary>
    /// Menu du clic droit sur une ligne de la liste (0.1.9, comme l'Explorateur de Windows 11) : actions rapides en
    /// icônes en haut (copier l'identifiant, le mot de passe, le code 2FA, favori, modifier, corbeille), le reste en
    /// liste dessous. Construit à l'ouverture, avec l'état à jour de l'élément.
    /// </summary>
    public static CommandBarFlyout ForRow(AppHost host, ShellView shell, VaultItem it)
    {
        var f = new CommandBarFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedTop };
        // Actions rapides : icône seule, nom en info-bulle et pour le lecteur d'écran.
        // Ferme le menu puis exécute l'action au tour suivant : copier peut rafraîchir la liste, et la ligne qui porte
        // le menu ne doit pas disparaître pendant que le menu est encore ouvert (COMException).
        void Run(Action a)
        {
            f.Hide();
            if (shell.DispatcherQueue?.TryEnqueue(() => { try { a(); } catch (Exception ex) { host.NotifyError(ex.Message); } }) != true) a();
        }
        AppBarButton Quick(string label, string glyph, Action a)
        {
            var b = new AppBarButton { Icon = Ui.Icon(glyph) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, label);
            ToolTipService.SetToolTip(b, label);
            b.Click += (_, _) => Run(a);
            return b;
        }
        AppBarButton Button(string label, string glyph, Action a, string? keys = null)
        {
            var b = new AppBarButton { Label = label, Icon = Ui.Icon(glyph) };
            if (keys != null) b.KeyboardAcceleratorTextOverride = keys;
            ToolTipService.SetToolTip(b, label);
            b.Click += (_, _) => Run(a);
            return b;
        }
        // Sous-menu (Afficher en grand, Copier la référence) : bouton de la liste qui ouvre ses entrées.
        static AppBarButton Sub(MenuFlyoutSubItem sub)
        {
            var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.RightEdgeAlignedTop };
            foreach (var item in sub.Items.ToList()) { sub.Items.Remove(item); menu.Items.Add(item); }
            return new AppBarButton { Label = sub.Text, Icon = sub.Icon is FontIcon fi ? Ui.Icon(fi.Glyph) : null, Flyout = menu };
        }
        f.Opening += (_, _) =>
        {
            f.PrimaryCommands.Clear(); f.SecondaryCommands.Clear();
            var s = host.Session;
            if (s == null) return;
            var cur = s.Items.FirstOrDefault(x => x.Id == it.Id) ?? it;
            var canEdit = s.CanEdit(cur.VaultId);

            // Actions rapides (icônes)
            if (cur.Field("username") is { Length: > 0 } user) f.PrimaryCommands.Add(Quick(T("Copier l'identifiant") + " (Ctrl+C)", "\uE77B", () => host.Copy(user, cur, "username")));
            if (cur.Field("password") is { Length: > 0 } pw) f.PrimaryCommands.Add(Quick(T("Copier le mot de passe") + $" ({T("Ctrl+Maj+C")})", "\uE8C8", () => host.Copy(pw, cur, "password")));
            if (cur.Field("totp") is { Length: > 0 } otp)
                f.PrimaryCommands.Add(Quick(T("Copier le code 2FA") + " (Ctrl+Alt+C)", "\uE916", () => { try { host.Copy(Totp.Generate(otp).Code, cur, "totp"); } catch (FormatException) { host.NotifyError(T("Clé 2FA non reconnue.")); } }));
            if (canEdit)
            {
                f.PrimaryCommands.Add(Quick(cur.Fav ? T("Retirer des favoris") : T("Ajouter aux favoris"), cur.Fav ? "\uE735" : "\uE734", () => host.Run(ToggleFavoriteAsync(host, s, cur))));
                f.PrimaryCommands.Add(Quick(T("Mettre à la corbeille"), "\uE74D", () => host.Run(TrashFromMenuAsync(host, shell, cur))));
            }

            // Liste
            f.SecondaryCommands.Add(Button(T("Ouvrir"), "\uE8A7", () => shell.OpenItem(cur.Id)));
            if (canEdit) f.SecondaryCommands.Add(Button(T("Modifier"), "\uE70F", () => host.Run(shell.EditAsync(cur)), "Ctrl+E"));
            if (cur.Field("url") is { Length: > 0 } url && Uri.TryCreate(url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
                f.SecondaryCommands.Add(Button(T("Ouvrir le site"), "\uE774", () => _ = Windows.System.Launcher.LaunchUriAsync(u)));
            if (canEdit && cur.Field("password").Length > 0) f.SecondaryCommands.Add(Button(T("Changer le mot de passe"), "\uE8D7", () => shell.ChangePasswordGuided(cur.Id))); // même parcours que la fiche
            if (LargeType(host, cur, Run) is { } lt)
            {
                f.SecondaryCommands.Add(new AppBarSeparator());
                f.SecondaryCommands.Add(Sub(lt));
            }
        };
        f.PrimaryCommands.Add(new AppBarButton { Label = T("Ouvrir") }); // contenu réel construit à l'ouverture
        return f;
    }

    private static async Task ToggleFavoriteAsync(AppHost host, VaultSession s, VaultItem cur)
    {
        try { await host.VaultAsync(() => s.SetFavorite(cur.Id, !cur.Fav)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException)
        {
            Diagnostics.Log("Favori : " + e.Message);
            host.NotifyError(SaveErrors.Explain(e));
        }
    }

    internal static async Task TrashFromMenuAsync(AppHost host, ShellView shell, VaultItem cur)
    {
        if (host.Session is not { } s) return;
        var id = cur.Id;
        var at = shell.PlaceOf(id);
        await host.VaultAsync(() => s.Trash(id));
        shell.AfterRemoval(at);
        host.NotifyUndo(T("« {0} » est dans la corbeille.", cur.Title), () => host.Run(RestoreFromMenuAsync(host, shell, id)));
    }

    private static async Task RestoreFromMenuAsync(AppHost host, ShellView shell, string id)
    {
        if (host.Session is not { } s) return;
        await host.VaultAsync(() => s.Restore(id));
        shell.OpenItem(id);
    }
}
