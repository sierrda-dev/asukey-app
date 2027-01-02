using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Changer un mot de passe pas à pas (1.0.0, avant : « Réparer les alertes » 0.4.2) : copier le nouveau, le changer sur le
/// site, confirmer. L'ancien reste dans la fiche jusqu'à la confirmation, et le nouveau est enregistré à côté dès qu'il est
/// copié (<see cref="VaultItem.Pending"/>) : on peut s'arrêter à tout moment et reprendre, même sur un autre appareil.
/// </summary>
public sealed partial class WatchtowerView
{
    private async Task StartRepairAsync()
    {
        if (_host.Session is not { } s) return;
        var queue = Watchtower.RepairQueue(_report, s.Get, s.CanEdit);
        if (queue.Count == 0)
        {
            await Dialogs.InfoAsync(T("Rien à changer"), T("Aucun mot de passe compromis, réutilisé ou faible."));
            return;
        }
        Begin(queue, null);
    }

    /// <summary>Commence par un élément précis (ligne d'une alerte, fiche), puis propose les autres.</summary>
    public void StartRepairFor(string id)
    {
        if (_host.Session is not { } s || s.Get(id) is not { } it || !s.CanEdit(it.VaultId)) return;
        var queue = Watchtower.RepairQueue(_report, s.Get, s.CanEdit);
        var at = queue.FindIndex(q => q.Id == id);
        var step = at >= 0 ? queue[at] : new RepairStep(id, _report.Old.Contains(id) ? "old" : "");
        if (at >= 0) queue.RemoveAt(at);
        queue.Insert(0, step);
        Begin(queue, id);
    }

    private void Begin(List<RepairStep> queue, string? forced)
    {
        _repairQueue = queue;
        _listShown = null; // au retour, la Sentinelle s'ouvre sans ancienne liste
        _repairIndex = 0;
        _repairFixed = 0;
        _forcedRepair = forced;
        _proposed = "";
        Build();
    }

    private void StopRepair(bool notify)
    {
        var fixedCount = _repairFixed;
        _repairQueue = null;
        _repairIndex = 0;
        _forcedRepair = null;
        _proposed = "";
        Rebuild();
        if (notify && fixedCount > 0)
            _host.Notify(fixedCount == 1 ? T("1 mot de passe changé.") : T("{0} mots de passe changés.", fixedCount));
    }

    /// <summary>Saute les éléments déjà réglés (ex. un jumeau réutilisé changé juste avant) et prépare le suivant.</summary>
    private void AdvanceToNextOpen()
    {
        if (_repairQueue == null || _host.Session is not { } s) return;
        WatchtowerReport? live = null;
        while (_repairIndex < _repairQueue.Count)
        {
            var id = _repairQueue[_repairIndex].Id;
            if (s.Get(id) is { DeletedAt: null } it
                && (id == _forcedRepair || it.Pending != null
                    || Watchtower.StillNeedsRepair(live ??= Watchtower.Analyse(s.Items.Where(x => x.IsActive), _host.Breaches, _host.SavedBreaches), id)))
            {
                if (_proposed.Length == 0) Prepare(it);
                return;
            }
            NextStep();
        }
    }

    private void NextStep()
    {
        _repairIndex++;
        _forcedRepair = null;
        _proposed = "";
    }

    /// <summary>Mot de passe déjà en attente (changement commencé), sinon un nouveau.</summary>
    private void Prepare(VaultItem it)
    {
        _siteOpened = it.Pending != null; // repris : on ne sait pas si le site a été changé, on demande de confirmer
        if (it.Pending != null) _proposed = it.Pending.V;
        else ProposePassword(it);
    }

    private void ProposePassword(VaultItem it) => _proposed = ChangePassword.Propose(_host, it);

    /// <summary>
    /// Le coffre a changé ailleurs (1.0.1) : si la pilule de Suki, à côté du site, vient de confirmer le changement en cours,
    /// on passe au suivant.
    /// </summary>
    public void OnDataChanged()
    {
        if (_confirming || _repairQueue == null || _repairIndex >= _repairQueue.Count || _proposed.Length == 0 || _host.Session is not { } s) return;
        if (s.Get(_repairQueue[_repairIndex].Id) is not { Pending: null } it || it.Field("password") != _proposed) return;
        _repairFixed++;
        RefreshReport();
        NextStep();
        Build();
    }

    private bool _confirming;

    private string Why(VaultItem it, string kind, VaultSession s)
    {
        switch (kind)
        {
            case "breached": return T("Ce mot de passe est apparu dans une fuite de données. Change-le avant les autres.");
            case "reused":
                var same = Watchtower.SamePassword(s.Items, it);
                return same.Count switch
                {
                    0 => T("Ce mot de passe a servi sur plusieurs sites. Donne à celui-ci le sien."),
                    1 => T("{0} utilise le même mot de passe. Si l'un des deux fuit, l'autre tombe aussi.", same[0].Title),
                    _ => Plural(same.Count - 1, "{0} et {1} autre utilisent le même mot de passe. Si l'un fuit, tous tombent.", "{0} et {1} autres utilisent le même mot de passe. Si l'un fuit, tous tombent.", same[0].Title, same.Count - 1),
                };
            case "weak": return T("Ce mot de passe est facile à deviner.");
            case "predictable":
                var tok = Watchtower.PredictableToken(it, it.Field("password"));
                return tok != null
                    ? T("Ce mot de passe contient « {0} », issu du site ou de ton identifiant.", tok)
                    : T("Ce mot de passe reprend le nom du site ou ton identifiant.");
            case "similar":
                var sim = Watchtower.SimilarPasswords(s.Items, it);
                return sim.Count switch
                {
                    0 => T("Ce mot de passe est très proche d'un autre mot de passe de ton coffre."),
                    1 => T("Ce mot de passe est presque identique à celui de {0}.", sim[0].Title),
                    _ => Plural(sim.Count - 1, "Ce mot de passe est presque identique à celui de {0} et {1} autre.", "Ce mot de passe est presque identique à celui de {0} et {1} autres.", sim[0].Title, sim.Count - 1),
                };
            case "old": return T("Ce mot de passe n'a pas changé depuis plus d'un an.");
            default: return T("Donne un nouveau mot de passe à ce compte.");
        }
    }

    private void BuildRepair()
    {
        if (_repairQueue == null || _host.Session is not { } s)
        {
            StopRepair(notify: false);
            return;
        }
        AdvanceToNextOpen();
        if (_repairIndex >= _repairQueue.Count)
        {
            BuildRepairDone();
            return;
        }

        var step = _repairQueue[_repairIndex];
        var it = s.Get(step.Id)!;
        var hasSite = ChangePassword.Available(it);
        var copied = it.Pending?.V == _proposed;
        var stage = !copied ? 1 : hasSite && !_siteOpened ? 2 : 3;

        var root = new StackPanel { Spacing = 18, Padding = new Thickness(32, 14, 32, 48), MaxWidth = 684, HorizontalAlignment = HorizontalAlignment.Stretch };

        /* ---------- Retour · reste ---------- */
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stop = BackButton(() => StopRepair(notify: true));
        AutomationProperties.SetName(stop, T("Arrêter et revenir à la Sentinelle"));
        head.Children.Add(stop);
        var left = _repairQueue.Count - _repairIndex;
        var remaining = Ui.Text(left == 1 ? T("Le dernier") : T("Encore {0}", left), 13, muted: true);
        remaining.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(remaining, 1); head.Children.Add(remaining);
        root.Children.Add(head);

        /* ---------- Compte et raison ---------- */
        var account = new Grid { ColumnSpacing = 14 };
        account.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        account.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        account.Children.Add(ShellView.ItemIcon(it, 48));
        var title = Ui.Heading(it.Title, 24);
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var sub = it.Field("username").Length > 0 ? it.Field("username")
            : it.Field("email").Length > 0 ? it.Field("email")
            : Watchtower.HostOf(it.Field("url")) is { Length: > 0 } h ? h : Ui.CategoryLabel(it.Category);
        var names = Ui.V(2, title, Ui.Text(sub, 13, muted: true, wrap: false));
        names.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(names, 1); account.Children.Add(names);
        root.Children.Add(account);
        root.Children.Add(Ui.Text(Why(it, step.Kind, s), 14));

        /* ---------- Nouveau mot de passe, visible du début à la fin ---------- */
        var preview = new TextBlock { FontFamily = Theme.Mono, FontSize = 16, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetName(preview, T("Nouveau mot de passe"));
        foreach (var ch in _proposed)
        {
            var run = new Run { Text = ch.ToString() };
            if (char.IsAsciiDigit(ch)) run.Foreground = Theme.Accent;
            else if (!char.IsLetter(ch)) run.Foreground = Theme.Bad;
            preview.Inlines.Add(run);
        }
        var again = Ui.IconButton("\uE8C8", copied ? T("Copier à nouveau") : T("Copier"), () => _host.Run(CopyProposedAsync(it)), Theme.Ink2);
        again.VerticalAlignment = VerticalAlignment.Top; again.Margin = new Thickness(8, -4, -6, -4);
        preview.VerticalAlignment = VerticalAlignment.Center;
        var previewRow = new Grid();
        previewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        previewRow.Children.Add(preview); Grid.SetColumn(again, 1); previewRow.Children.Add(again);
        var previewBox = new Border { CornerRadius = Theme.RadiusCard, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1), Background = Theme.CardBg, Padding = new Thickness(16, 12, 14, 12), Child = previewRow };

        /* ---------- L'étape en cours ---------- */
        var old = Ui.Subtle(T("Copier l'ancien"), () => _host.Copy(it.Field("password"), it, "password", T("Ancien mot de passe")));
        Button main; string heading, help;
        var others = new List<Button>();
        if (stage == 1)
        {
            heading = T("Copie le nouveau mot de passe");
            help = hasSite ? T("asukey le garde de côté dans la fiche. Tu le colleras ensuite sur le site.") : T("asukey le garde de côté dans la fiche. Tu le colleras ensuite là où il sert.");
            main = Ui.Button(T("Copier"), () => _host.Run(CopyProposedAsync(it)), accent: true);
            others.Add(Ui.Subtle(T("En proposer un autre"), () => { ProposePassword(it); Build(); }));
        }
        else if (stage == 2)
        {
            heading = T("Change-le sur le site");
            help = T("asukey ouvre la page de changement. Le site te demandera sans doute l'ancien.");
            main = Ui.Button(T("Ouvrir le site"), () => _host.Run(OpenSiteAsync(it)), accent: true);
            others.Add(old);
            others.Add(Ui.Subtle(T("C'est déjà fait"), () => { _siteOpened = true; Build(); }));
        }
        else
        {
            heading = hasSite ? T("C'est changé sur le site ?") : T("Change-le là où il sert, puis confirme");
            help = hasSite ? T("Confirme seulement quand le site a accepté le nouveau mot de passe.")
                : T("Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site.");
            main = Ui.Button(hasSite ? T("Oui, c'est changé") : T("C'est changé"), () => _host.Run(ConfirmAsync(it)), accent: true);
            others.Add(old);
            if (hasSite) others.Add(Ui.Subtle(T("Rouvrir le site"), () => _host.Run(OpenSiteAsync(it))));
        }
        if (it.Pending != null) others.Add(Ui.Subtle(T("Je ne l'ai pas changé"), () => _host.Run(AbandonAsync(it))));
        // Suki porte l'étape en cours : ce qu'il faut faire, où on en est, et le bouton. La page ne montre qu'une étape à la fois.
        root.Children.Add(Top(stage == 3 ? Mood.Curious : Mood.Focused, heading, help, main, stage, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2));
        root.Children.Add(previewBox);
        var more = Ui.H(4, others.ToArray());
        more.Margin = new Thickness(-10, -8, 0, 0);
        root.Children.Add(more);
        var safe = Ui.Text(T("Tant que tu n'as pas confirmé, ta fiche garde l'ancien mot de passe : tu ne peux pas te retrouver bloqué dehors."), 13, muted: true);
        safe.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(safe);
        root.Children.Add(Ui.Rule());

        var links = Ui.H(4,
            Ui.Subtle(T("Plus tard"), () => { NextStep(); Build(); }),
            Ui.Subtle(T("Modifier la fiche…"), () => _host.Run(EditThenResumeAsync(it))));
        if (step.Kind.Length > 0) links.Children.Add(Ui.Subtle(T("Ignorer cette alerte"), () => _host.Run(IgnoreCurrent(it, step.Kind))));
        links.Margin = new Thickness(-10, -8, 0, 0);
        root.Children.Add(links);

        Content = Scrolled(root);
        _ = DispatcherQueue.TryEnqueue(() => main.Focus(FocusState.Programmatic));
    }

    private void BuildRepairDone()
    {
        if (_host.Session is not { } s) return;
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _host.Breaches, _host.SavedBreaches);
        var root = new StackPanel { Spacing = 16, Padding = new Thickness(32, 40, 32, 48), MaxWidth = 684, HorizontalAlignment = HorizontalAlignment.Stretch };
        var clear = _report.Alerts == 0;
        var changed = _repairFixed switch { 0 => T("Aucun mot de passe n'a été changé."), 1 => T("1 mot de passe changé."), _ => T("{0} mots de passe changés.", _repairFixed) };
        var back = Ui.Button(T("Retour à la Sentinelle"), () => StopRepair(notify: false), accent: true);
        root.Children.Add(Top(clear || _repairFixed > 0 ? Mood.Happy : Mood.Calm, clear ? T("Tout est en ordre") : T("C'est tout pour cette fois"), changed, back));
        var ok = _report.Total - _report.Alerts;
        var breached = _report.Breached.Count(id => s.Get(id) != null);
        var warned = Math.Max(0, _report.Alerts - breached);
        root.Children.Add(Blocks(ok, warned, breached, _report.Total, _shell.SafeShown));
        Content = Scrolled(root);
        _ = DispatcherQueue.TryEnqueue(() => back.Focus(FocusState.Programmatic));
    }

    /// <summary>Écrit dans le coffre ; faux si le coffre a refusé (l'erreur est affichée).</summary>
    private async Task<bool> WriteAsync(Action<VaultSession> change)
    {
        if (_host.Session is not { } s) return false;
        try { await _host.VaultAsync(() => change(s), strict: true); }
        catch (Exception e) when (e is VaultException || SaveErrors.IsFileProblem(e)) { await Dialogs.ErrorAsync(SaveErrors.Explain(e)); return false; }
        return _host.Session != null && _repairQueue != null;
    }

    /// <summary>Le nouveau mot de passe est enregistré avant d'être copié : rien n'arrive sur un site sans être dans le coffre.</summary>
    private async Task CopyProposedAsync(VaultItem it)
    {
        var password = _proposed;
        if (!await WriteAsync(s => s.SetPendingPassword(it.Id, password))) return;
        _host.Copy(password, it, "password", T("Nouveau mot de passe"));
        Build();
    }

    private async Task OpenSiteAsync(VaultItem it)
    {
        // Ouvrir le site sans avoir copié : on enregistre et on copie d'abord.
        var password = _proposed;
        if (_host.Session?.Get(it.Id)?.Pending?.V != password || _host.Session is { Unsaved: true })
        {
            if (!await WriteAsync(s => s.SetPendingPassword(it.Id, password))) return;
            _host.Copy(password, it, "password", T("Nouveau mot de passe"));
        }
        _siteOpened = true;
        Build();
        await ChangePassword.OpenAsync(_host, it);
        _host.Accompany(it.Id, password); // le navigateur recouvre asukey : la pilule de Suki reste à côté du site
    }

    private async Task ConfirmAsync(VaultItem it)
    {
        _confirming = true;
        try { if (!await WriteAsync(s => s.ConfirmPendingPassword(it.Id))) return; }
        finally { _confirming = false; }
        _repairFixed++;
        _host.Notify(T("{0} est à jour. L'ancien mot de passe reste dans l'historique de la fiche.", it.Title));
        RefreshReport();
        NextStep();
        Build();
    }

    private async Task AbandonAsync(VaultItem it)
    {
        if (!await WriteAsync(s => s.SetPendingPassword(it.Id, null))) return;
        _proposed = ""; _siteOpened = false;
        _forcedRepair = it.Id; // on reste sur cet élément, avec un nouveau mot de passe
        Build();
    }

    private void RefreshReport()
    {
        if (_host.Session is not { } s) return;
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _host.Breaches, _host.SavedBreaches);
        _shell.InvalidateReport();
    }

    private async Task EditThenResumeAsync(VaultItem it)
    {
        var before = it.Field("password");
        await _shell.EditAsync(it);
        if (_host.Session is not { } s || _repairQueue == null) return;
        RefreshReport();
        // Mot de passe changé dans l'éditeur : l'élément est traité.
        if (s.Get(it.Id) is not { } now || now.Field("password") != before) { if (s.Get(it.Id) != null) _repairFixed++; NextStep(); }
        Build();
    }

    private async Task IgnoreCurrent(VaultItem it, string kind)
    {
        if (!await WriteAsync(s => s.SetAlertIgnored(it.Id, kind, true))) return;
        RefreshReport();
        NextStep();
        _host.Notify(T("Alerte ignorée pour « {0} ».", it.Title));
        Build();
    }

    private static HyperlinkButton Link(string label, Action click)
    {
        var b = new HyperlinkButton { Content = label, FontSize = Theme.Body, Padding = new Thickness(0, 4, 0, 4), Foreground = Theme.AccentText };
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click();
        return b;
    }
}
