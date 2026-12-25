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
                    || Watchtower.StillNeedsRepair(live ??= Watchtower.Analyse(s.Items.Where(x => x.IsActive), _host.Breaches), id)))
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

    private void ProposePassword(VaultItem it)
    {
        var host = Watchtower.HostOf(it.Field("url"));
        var rules = PasswordRules.For(host.Length > 0 ? host : null, null);
        _proposed = rules != null
            ? PasswordRules.Generate(rules, _host.Settings.Generator)
            : Generator.Generate(_host.Settings.Generator);
    }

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
                    _ => T("{0} et {1} autre(s) utilisent le même mot de passe. Si l'un fuit, tous tombent.", same[0].Title, same.Count - 1),
                };
            case "weak": return T("Ce mot de passe est facile à deviner.");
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

        /* ---------- Étapes : une pilule dit où on en est, et la page ne montre que l'étape en cours (1.0.0) ---------- */
        root.Children.Add(new Grid { ColumnDefinitions = { new ColumnDefinition { MaxWidth = 460 } }, Children = { StepPill(stage) } }); // alignée à gauche, comme le reste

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
        var again = Ui.IconButton("\uE8C8", copied ? T("Copier à nouveau") : T("Copier"), () => _ = CopyProposedAsync(it), Theme.Ink2);
        again.VerticalAlignment = VerticalAlignment.Top; again.Margin = new Thickness(8, -4, -6, -4);
        preview.VerticalAlignment = VerticalAlignment.Center;
        var previewRow = new Grid();
        previewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        previewRow.Children.Add(preview); Grid.SetColumn(again, 1); previewRow.Children.Add(again);
        var previewBox = new Border { CornerRadius = new CornerRadius(24), Background = Theme.Tonal, Padding = new Thickness(20, 13, 14, 13), Child = previewRow };

        /* ---------- L'étape en cours ---------- */
        var old = Ui.Subtle(T("Copier l'ancien"), () => _host.Copy(it.Field("password"), it, "password", T("Ancien mot de passe")));
        Button main; string heading, help;
        var others = new List<Button>();
        if (stage == 1)
        {
            heading = T("Copie le nouveau mot de passe");
            help = hasSite ? T("asukey le garde de côté dans la fiche. Tu le colleras ensuite sur le site.") : T("asukey le garde de côté dans la fiche. Tu le colleras ensuite là où il sert.");
            main = Ui.Button(T("Copier"), () => _ = CopyProposedAsync(it), accent: true, glyph: "\uE8C8");
            others.Add(Ui.Subtle(T("En proposer un autre"), () => { ProposePassword(it); Build(); }));
        }
        else if (stage == 2)
        {
            heading = T("Change-le sur le site");
            help = T("asukey ouvre la page de changement. Le site te demandera sans doute l'ancien.");
            main = Ui.Button(T("Ouvrir le site"), () => _ = OpenSiteAsync(it), accent: true, glyph: "\uE8A7");
            others.Add(old);
            others.Add(Ui.Subtle(T("C'est déjà fait"), () => { _siteOpened = true; Build(); }));
        }
        else
        {
            heading = hasSite ? T("C'est changé sur le site ?") : T("Change-le là où il sert, puis confirme");
            help = hasSite ? T("Confirme seulement quand le site a accepté le nouveau mot de passe.")
                : T("Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site.");
            main = Ui.Button(hasSite ? T("Oui, c'est changé") : T("C'est changé"), () => _ = ConfirmAsync(it), accent: true, glyph: "\uE73E");
            others.Add(old);
            if (hasSite) others.Add(Ui.Subtle(T("Rouvrir le site"), () => _ = OpenSiteAsync(it)));
        }
        if (it.Pending != null) others.Add(Ui.Subtle(T("Je ne l'ai pas changé"), () => _ = AbandonAsync(it)));
        main.Height = 40; main.CornerRadius = Theme.Pill(40); main.Padding = new Thickness(22, 0, 22, 1); main.HorizontalAlignment = HorizontalAlignment.Left;
        var now = Ui.Heading(heading, Theme.Subtitle);
        AutomationProperties.SetHeadingLevel(now, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        AutomationProperties.SetName(now, T("Étape {0} sur 3, en cours : {1}", stage, heading));
        root.Children.Add(Ui.V(4, now, Ui.Text(help, 14, muted: true)));
        root.Children.Add(previewBox);
        var more = Ui.H(4, others.ToArray());
        more.Margin = new Thickness(-10, 0, 0, 0);
        root.Children.Add(Ui.V(8, main, more));
        var safe = Ui.Text(T("Tant que tu n'as pas confirmé, ta fiche garde l'ancien mot de passe : tu ne peux pas te retrouver bloqué dehors."), 13, muted: true);
        safe.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(safe);
        root.Children.Add(Ui.Rule());

        var links = Ui.H(4,
            Ui.Subtle(T("Plus tard"), () => { NextStep(); Build(); }),
            Ui.Subtle(T("Modifier la fiche…"), () => _ = EditThenResumeAsync(it)));
        if (step.Kind.Length > 0) links.Children.Add(Ui.Subtle(T("Ignorer cette alerte"), () => _ = IgnoreCurrent(it, step.Kind)));
        links.Margin = new Thickness(-10, -8, 0, 0);
        root.Children.Add(links);

        Content = Scrolled(root);
        _ = DispatcherQueue.TryEnqueue(() => main.Focus(FocusState.Programmatic));
    }

    /// <summary>Les trois étapes dans une pilule : faites (coche), en cours (inversée), à venir (atténuées).</summary>
    private static Border StepPill(int stage)
    {
        var g = new Grid { ColumnSpacing = 4 };
        var names = new[] { T("Copier"), T("Changer"), T("Confirmer") };
        for (var i = 0; i < names.Length; i++)
        {
            var (n, now, done) = (i + 1, i + 1 == stage, i + 1 < stage);
            var ink = now ? Theme.PillFill : Theme.PillInk;
            FrameworkElement mark = done ? Ui.Icon("\uE73E", 14, ink) : new TextBlock { Text = n.ToString(Culture), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = ink };
            var step = Ui.H(8, mark, new TextBlock { Text = names[i], FontSize = Theme.Body, FontWeight = now ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = ink });
            step.HorizontalAlignment = HorizontalAlignment.Center; step.VerticalAlignment = VerticalAlignment.Center;
            step.Opacity = now || done || Theme.HighContrast ? 1 : 0.65;
            var part = new Border { Height = 40, CornerRadius = Theme.Pill(40), Background = now ? Theme.PillInk : Theme.Transparent, Child = step };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(part, i); g.Children.Add(part);
        }
        var pill = new Border { Height = 52, CornerRadius = Theme.Pill(52), Background = Theme.PillFill, BorderBrush = Theme.PillLine, BorderThickness = new Thickness(1), Padding = new Thickness(5), MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Stretch, Child = g };
        AutomationProperties.SetName(pill, T("Étape {0} sur 3 : {1}", stage, names[stage - 1]));
        return pill;
    }

    private void BuildRepairDone()
    {
        if (_host.Session is not { } s) return;
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _host.Breaches);
        var root = new StackPanel { Spacing = 16, Padding = new Thickness(32, 40, 32, 48), MaxWidth = 684, HorizontalAlignment = HorizontalAlignment.Stretch };
        var clear = _report.Alerts == 0;
        var doneTitle = Ui.Heading(clear ? T("Tout est en ordre") : T("C'est tout pour cette fois"), 24);
        AutomationProperties.SetHeadingLevel(doneTitle, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        root.Children.Add(Ui.H(12, Ui.Icon("\uE73E", 28, Theme.Good), doneTitle));
        var changed = _repairFixed switch { 0 => T("Aucun mot de passe n'a été changé."), 1 => T("1 mot de passe changé."), _ => T("{0} mots de passe changés.", _repairFixed) };
        var summary = Ui.Text(changed + " " + T("Comptes en ordre : {0} sur {1}.", _report.Total - _report.Alerts, _report.Total), 14, muted: true);
        AutomationProperties.SetLiveSetting(summary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        root.Children.Add(summary);
        var back = Ui.Button(T("Retour à la Sentinelle"), () => StopRepair(notify: false), accent: true);
        root.Children.Add(back);
        Content = Scrolled(root);
        _ = DispatcherQueue.TryEnqueue(() => back.Focus(FocusState.Programmatic));
    }

    /// <summary>Écrit dans le coffre ; faux si le coffre a refusé (l'erreur est affichée).</summary>
    private async Task<bool> WriteAsync(Action<VaultSession> change)
    {
        if (_host.Session is not { } s) return false;
        try { await _host.VaultAsync(() => change(s)); }
        catch (VaultException e) { await Dialogs.ErrorAsync(e.Message); return false; }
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
        if (_host.Session?.Get(it.Id)?.Pending?.V != password)
        {
            if (!await WriteAsync(s => s.SetPendingPassword(it.Id, password))) return;
            _host.Copy(password, it, "password", T("Nouveau mot de passe"));
        }
        _siteOpened = true;
        Build();
        await ChangePassword.OpenAsync(_host, it);
    }

    private async Task ConfirmAsync(VaultItem it)
    {
        if (!await WriteAsync(s => s.ConfirmPendingPassword(it.Id))) return;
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
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _host.Breaches);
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
