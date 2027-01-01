using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Fiche modifiée sur deux appareils en même temps (1.0.2) : ce qui change entre les deux versions, côte à côte, et trois
/// choix. « Plus tard » laisse les deux.
/// </summary>
internal static class ConflictDialog
{
    private sealed record Line(string Label, string Mine, string Other, bool Secret);

    /// <summary>« Modifiée le 1 janv. 2027, 08:12 par Camille ».</summary>
    public static string When(long t, string? by) => string.IsNullOrEmpty(by) ? T("Modifiée le {0}", Ui.Date(t)) : T("Modifiée le {0} par {1}", Ui.Date(t), by);

    private static List<Line> Differences(VaultItem a, VaultItem b)
    {
        var lines = new List<Line>();
        void Add(string label, string x, string y, bool secret = false) { if (x != y) lines.Add(new(label, x, y, secret)); }
        Add(T("Titre"), a.Title, b.Title);
        Add(T("Catégorie"), Ui.CategoryLabel(a.Category), Ui.CategoryLabel(b.Category));
        var defs = FieldDefs.For(a.Category);
        foreach (var d in defs) Add(d.Label, a.Field(d.Key), b.Field(d.Key), FieldDefs.IsSecret(d));
        foreach (var k in a.Fields.Keys.Union(b.Fields.Keys).Where(k => defs.All(d => d.Key != k)).Order(StringComparer.Ordinal)) Add(k, a.Field(k), b.Field(k), true);
        foreach (var c in a.Custom.Concat(b.Custom).DistinctBy(c => c.Id))
        {
            CustomField? x = a.Custom.FirstOrDefault(f => f.Id == c.Id), y = b.Custom.FirstOrDefault(f => f.Id == c.Id);
            Add(c.Label.Length > 0 ? c.Label : T("Champ"), x?.Value ?? "", y?.Value ?? "", x?.Type is "secret" or "totp" || y?.Type is "secret" or "totp");
        }
        Add(T("Nouveau mot de passe proposé"), a.Pending?.V ?? "", b.Pending?.V ?? "", true);
        Add(T("Notes"), a.Notes, b.Notes);
        Add(T("Tags"), string.Join(", ", a.Tags), string.Join(", ", b.Tags));
        Add(T("Clés d'accès"), string.Join(", ", (a.Passkeys ?? []).Select(p => p.RpId)), string.Join(", ", (b.Passkeys ?? []).Select(p => p.RpId)));
        Add(T("Pièces jointes"), string.Join(", ", (a.Attachments ?? []).Select(p => p.Name)), string.Join(", ", (b.Attachments ?? []).Select(p => p.Name)));
        return lines;
    }

    public static async Task ShowAsync(AppHost host, string itemId)
    {
        if (host.Session is not { } s || s.Get(itemId) is not { Conflicts: { Count: > 0 } conflicts } it) return;
        var conflict = conflicts[^1];
        VaultItem other;
        try { other = VaultSession.ConflictItem(conflict); }
        catch (VaultException e) { await Dialogs.ErrorAsync(e.Message); return; }

        var d = new ContentDialog
        {
            Title = T("Deux versions de « {0} »", it.Title),
            PrimaryButtonText = T("Garder la version actuelle"), SecondaryButtonText = T("Prendre l'autre"), CloseButtonText = T("Plus tard"),
        };
        var body = new StackPanel { MinWidth = 420 };
        body.Children.Add(Ui.Text(T("Cette fiche a été modifiée sur deux appareils avant leur synchronisation. La version que tu ne gardes pas reste dans l'historique."), Theme.Body, muted: true));
        if (conflicts.Count > 1) body.Children.Add(Ui.Text(T("Il restera {0} à comparer ensuite.", Plural(conflicts.Count - 1, "{0} autre version", "{0} autres versions")), Theme.Body, muted: true));

        var table = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        body.Children.Add(table);
        var lines = Differences(it, other);
        var reveal = false;
        void Fill()
        {
            table.Children.Clear();
            table.Children.Add(Row(null, Head(T("Version actuelle"), When(it.Updated, it.By)), Head(T("Autre version"), When(conflict.T, conflict.By))));
            foreach (var l in lines) { table.Children.Add(Ui.Rule()); table.Children.Add(Row(l.Label, Value(l, l.Mine, reveal), Value(l, l.Other, reveal))); }
            table.Children.Add(Ui.Rule());
        }
        Fill();

        var actions = Ui.H(4); actions.Margin = new Thickness(-10, 10, 0, 0);
        if (lines.Any(l => l.Secret))
        {
            Button show = null!;
            show = Ui.Subtle(T("Afficher les valeurs masquées"), () => { reveal = !reveal; show.Content = reveal ? T("Masquer les valeurs") : T("Afficher les valeurs masquées"); Fill(); });
            actions.Children.Add(show);
        }
        var both = false;
        actions.Children.Add(Ui.Subtle(T("Garder les deux fiches"), () => { both = true; d.Hide(); }));
        body.Children.Add(actions);
        d.Content = Ui.DialogScroll(body);

        var choice = await Dialogs.ShowAsync(d);
        if (host.Session is not { } now || !ReferenceEquals(now, s)) return;
        if (both)
        {
            await host.VaultAsync(() => s.KeepBothVersions(itemId, conflict.T, T("{0} (autre version)", other.Title)));
            host.Notify(T("Les deux fiches sont gardées."));
        }
        else if (choice == ContentDialogResult.Primary)
        {
            await host.VaultAsync(() => s.KeepCurrentVersion(itemId, conflict.T));
            host.Notify(T("Version actuelle gardée."));
        }
        else if (choice == ContentDialogResult.Secondary)
        {
            await host.VaultAsync(() => s.UseOtherVersion(itemId, conflict.T));
            host.Notify(T("L'autre version est en place."));
        }
    }

    private static StackPanel Head(string title, string when)
    {
        var t = Ui.Text(title, Theme.Body, bold: true);
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        return Ui.V(1, t, Ui.Text(when, Theme.Caption, muted: true));
    }

    private static TextBlock Value(Line l, string value, bool reveal)
    {
        var empty = value.Length == 0;
        var hidden = l.Secret && !reveal && !empty;
        var t = Ui.Text(empty ? T("vide") : hidden ? "••••••••" : value, Theme.Body, muted: empty, select: !empty && !hidden);
        t.MaxLines = 8; t.TextTrimming = TextTrimming.CharacterEllipsis;
        if (hidden) AutomationProperties.SetName(t, T("masqué"));
        return t;
    }

    private static StackPanel Row(string? label, FrameworkElement mine, FrameworkElement other)
    {
        var g = new Grid { ColumnSpacing = 24 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(mine); Grid.SetColumn(other, 1); g.Children.Add(other);
        var row = label == null ? Ui.V(0, g) : Ui.V(3, Ui.Text(label, Theme.Caption, muted: true), g);
        row.Margin = new Thickness(0, 10, 0, 10);
        return row;
    }
}
