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
/// Parcours guidé « Réparer les alertes » (0.4.2) : file compromis → réutilisés → faibles, avec générateur
/// intégré, copie, ouverture de la page du site, et marquage traité / ignoré / passé — dans la Sentinelle,
/// sans enchaîner l'éditeur complet.
/// </summary>
public sealed partial class WatchtowerView
{
    private async Task StartRepairAsync()
    {
        if (_host.Session is not { } s) return;
        var queue = Watchtower.RepairQueue(_report, s.Get, s.CanEdit);
        if (queue.Count == 0)
        {
            await Dialogs.InfoAsync(T("Rien à réparer"), T("Aucun mot de passe compromis, réutilisé ou faible à corriger."));
            return;
        }
        _repairQueue = queue;
        _detailShown = null; // au retour, la Sentinelle s'ouvre sans ancienne liste
        _repairIndex = 0;
        _repairFixed = 0;
        _proposed = "";
        AdvanceToNextOpen();
        Build();
    }

    private void StopRepair(bool notify)
    {
        var fixedCount = _repairFixed;
        _repairQueue = null;
        _repairIndex = 0;
        _proposed = "";
        Rebuild();
        if (notify && fixedCount > 0)
            _host.Notify(T("{0} mot(s) de passe réparé(s).", fixedCount));
        else if (notify)
            _host.Notify(T("Réparation terminée."));
    }

    /// <summary>Saute les éléments déjà résolus (ex. un jumeau réutilisé réparé juste avant).</summary>
    private void AdvanceToNextOpen()
    {
        if (_repairQueue == null || _host.Session is not { } s) return;
        while (_repairIndex < _repairQueue.Count)
        {
            var step = _repairQueue[_repairIndex];
            if (s.Get(step.Id) == null) { _repairIndex++; continue; }
            var live = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _breaches);
            if (!Watchtower.StillNeedsRepair(live, step.Id)) { _repairIndex++; continue; }
            ProposePassword(s.Get(step.Id)!);
            return;
        }
    }

    private void ProposePassword(VaultItem it)
    {
        var host = Watchtower.HostOf(it.Field("url"));
        var rules = PasswordRules.For(host.Length > 0 ? host : null, null);
        _proposed = rules != null
            ? PasswordRules.Generate(rules, _host.Settings.Generator)
            : Generator.Generate(_host.Settings.Generator);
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
        var it = s.Get(step.Id);
        if (it == null) { AdvanceToNextOpen(); Build(); return; }

        var root = new StackPanel { Spacing = 16, Padding = new Thickness(32, 22, 32, 48), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Stretch };
        var total = _repairQueue.Count;
        var current = _repairIndex + 1;

        /* ---------- En-tête : arrêt · titre · progression ---------- */
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var stop = Ui.Subtle(T("Arrêter"), () => StopRepair(notify: true), "\uE72B");
        AutomationProperties.SetName(stop, T("Arrêter la réparation"));
        ToolTipService.SetToolTip(stop, T("Arrêter et revenir à la Sentinelle"));
        head.Children.Add(stop);
        var title = Ui.Heading(T("Réparer ma sécurité"), 24);
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var titles = Ui.V(2,
            title,
            Ui.Text(T("Compromis, puis réutilisés, puis faibles — un par un."), 13, muted: true));
        Grid.SetColumn(titles, 1); head.Children.Add(titles);
        var progressLabel = Ui.Text(T("{0} sur {1}", current, total), 14, bold: true);
        progressLabel.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(progressLabel, T("Étape {0} sur {1}", current, total));
        Grid.SetColumn(progressLabel, 2); head.Children.Add(progressLabel);
        root.Children.Add(head);

        var bar = new ProgressBar
        {
            Minimum = 0, Maximum = total, Value = _repairFixed,
            Height = 6, Foreground = Theme.Accent, Background = Theme.Line2,
        };
        AutomationProperties.SetName(bar, T("Progression : {0} réparé(s) sur {1}", _repairFixed, total));
        AutomationProperties.SetLiveSetting(bar, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        root.Children.Add(bar);

        /* ---------- Carte de l'étape ---------- */
        var red = Windows.UI.Color.FromArgb(0xFF, 0xE5, 0x48, 0x4D);
        var amber = Windows.UI.Color.FromArgb(0xFF, 0xE0, 0x8A, 0x1E);
        var (kindTitle, kindDesc, tint) = step.Kind switch
        {
            "breached" => (T("Mot de passe compromis"), T("Apparu dans une fuite de données. Change-le en priorité, puis mets à jour le site."), red),
            "reused" => (T("Mot de passe réutilisé"), T("Le même mot de passe sert ailleurs. Remplace-le par un mot de passe unique."), red),
            _ => (T("Mot de passe faible"), T("Facile à deviner. Remplace-le par un mot de passe robuste."), amber),
        };
        var tintBrush = new SolidColorBrush(tint);
        var chip = Ui.Chip(kindTitle, Theme.HighContrast ? Theme.Ink : tintBrush, Theme.HighContrast ? Theme.Transparent : Theme.Soft(tintBrush, 0x26));

        var itemRow = new Grid { ColumnSpacing = 12 };
        itemRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        itemRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        itemRow.Children.Add(ShellView.ItemIcon(it, 40));
        var sub = it.Field("username").Length > 0 ? it.Field("username")
            : it.Field("email").Length > 0 ? it.Field("email")
            : Watchtower.HostOf(it.Field("url")) is { Length: > 0 } h ? h : Ui.CategoryLabel(it.Category);
        var meta = Ui.V(2, Ui.Text(it.Title, 16, bold: true, wrap: false), Ui.Text(sub, 13, muted: true, wrap: false));
        meta.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(meta, 1); itemRow.Children.Add(meta);

        /* ---------- Générateur intégré ---------- */
        var preview = new TextBlock { FontFamily = Theme.Mono, FontSize = 16, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        AutomationProperties.SetName(preview, T("Nouveau mot de passe"));
        var strengthText = Ui.Text("", 12, muted: true);
        void PaintProposed()
        {
            preview.Inlines.Clear();
            foreach (var ch in _proposed)
            {
                var run = new Run { Text = ch.ToString() };
                if (char.IsAsciiDigit(ch)) run.Foreground = Theme.Accent;
                else if (!char.IsLetter(ch)) run.Foreground = Theme.Bad;
                preview.Inlines.Add(run);
            }
            var st = Strength.Evaluate(_proposed);
            strengthText.Text = $"{T(st.Label)} · {st.Bits} bits · {T(Strength.CrackTime(st.Bits))}";
        }
        PaintProposed();

        var previewBox = new Border
        {
            BorderBrush = Theme.Line2, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusControl,
            Background = Theme.Surface, Padding = new Thickness(14, 12, 14, 12), Child = preview,
        };
        var regen = Ui.Button(T("Nouveau"), () => { ProposePassword(it); PaintProposed(); }, glyph: "\uE72C");
        var copy = Ui.Button(T("Copier"), () => _host.Copy(_proposed, it, "password", T("Nouveau mot de passe")), glyph: "\uE8C8");
        var genRow = Ui.H(8, regen, copy);

        var save = Ui.Button(T("Enregistrer et suivant"), () => _ = SaveAndNext(it), accent: true, glyph: "\uE73E");
        AutomationProperties.SetName(save, T("Enregistrer le nouveau mot de passe et passer au suivant"));
        var actions = new StackPanel { Spacing = 10, Orientation = Orientation.Horizontal };
        actions.Children.Add(save);
        if (ChangePassword.Available(it))
            actions.Children.Add(Ui.Button(T("Changer sur le site"), () => _ = ChangePassword.OpenAsync(_host, it), glyph: "\uE8A7"));
        actions.Children.Add(Ui.Button(T("Modifier…"), () => _ = EditThenResumeAsync(it), glyph: "\uE70F"));

        var secondary = Ui.H(16,
            Link(T("Passer"), SkipCurrent),
            Link(T("Ignorer cette alerte"), () => _ = IgnoreCurrent(it, step.Kind)));

        var status = new TextBlock
        {
            Text = T("{0} · {1}", kindTitle, it.Title),
            FontSize = 1, Opacity = 0, Height = 0,
            IsTextSelectionEnabled = false,
        };
        AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(status, T("{0}. {1}. Élément « {2} ».", kindTitle, kindDesc, it.Title));

        var card = Ui.Card(Ui.V(14,
            status,
            chip,
            Ui.Text(kindDesc, 13, muted: true),
            itemRow,
            Ui.Text(T("Nouveau mot de passe"), 13, bold: true),
            previewBox,
            strengthText,
            genRow,
            actions,
            secondary), 20);
        root.Children.Add(card);

        /* ---------- Aperçu de la file ---------- */
        var queueHeading = Ui.Text(T("File d'attente"), 13, bold: true);
        AutomationProperties.SetHeadingLevel(queueHeading, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        var upcoming = Ui.V(6, queueHeading);
        var list = new StackPanel { Spacing = 4 };
        AutomationProperties.SetName(list, T("File d'attente, {0} élément(s) restant(s)", total - _repairIndex));
        for (var i = _repairIndex; i < Math.Min(_repairIndex + 6, _repairQueue.Count); i++)
        {
            var q = _repairQueue[i];
            var qi = s.Get(q.Id);
            if (qi == null) continue;
            var currentStep = i == _repairIndex;
            var mark = currentStep ? "●" : "○";
            var label = $"{mark}  {qi.Title}  ·  {KindShort(q.Kind)}";
            var row = Ui.Text(label, 12.5, muted: !currentStep, wrap: false);
            AutomationProperties.SetName(row, currentStep
                ? T("En cours : {0}, {1}", qi.Title, KindShort(q.Kind))
                : T("À venir : {0}, {1}", qi.Title, KindShort(q.Kind)));
            list.Children.Add(row);
        }
        if (_repairQueue.Count - _repairIndex > 6)
            list.Children.Add(Ui.Text(T("… et {0} de plus", _repairQueue.Count - _repairIndex - 6), 12, muted: true));
        upcoming.Children.Add(list);
        root.Children.Add(upcoming);

        Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
        _ = DispatcherQueue.TryEnqueue(() => save.Focus(FocusState.Programmatic));
    }

    private void BuildRepairDone()
    {
        var root = new StackPanel { Spacing = 16, Padding = new Thickness(32, 22, 32, 48), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Stretch };
        var doneTitle = Ui.Heading(T("Réparation terminée"), 24);
        AutomationProperties.SetHeadingLevel(doneTitle, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        root.Children.Add(Ui.H(12, Ui.Icon("\uE73E", 28, Theme.Good), doneTitle));
        var summary = Ui.Text(
            _repairFixed == 0
                ? T("Aucun mot de passe n'a été modifié. Tu peux reprendre quand tu veux.")
                : T("{0} mot(s) de passe réparé(s). Score actuel : {1}/100.", _repairFixed, _report.Score),
            14, muted: true);
        AutomationProperties.SetLiveSetting(summary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        root.Children.Add(summary);
        var back = Ui.Button(T("Retour à la Sentinelle"), () => StopRepair(notify: false), accent: true);
        root.Children.Add(back);
        Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
        _ = DispatcherQueue.TryEnqueue(() => back.Focus(FocusState.Programmatic));
    }

    private async Task SaveAndNext(VaultItem it)
    {
        if (_host.Session is not { } s || _proposed.Length == 0) return;
        if (_proposed == it.Field("password"))
        {
            _host.Notify(T("Génère un nouveau mot de passe avant d'enregistrer."));
            return;
        }
        var copy = it.Clone();
        copy.Fields["password"] = _proposed;
        try { await _host.VaultAsync(() => s.Upsert(copy)); }
        catch (VaultException e) { _ = Dialogs.ErrorAsync(e.Message); return; }
        _repairFixed++;
        _host.Copy(_proposed, copy, "password", T("Nouveau mot de passe"));
        _host.Notify(T("« {0} » mis à jour. Mot de passe copié.", copy.Title));
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _breaches);
        _shell.InvalidateReport();
        _repairIndex++;
        _proposed = "";
        Build();
    }

    private async Task EditThenResumeAsync(VaultItem it)
    {
        await _shell.EditAsync(it);
        if (_host.Session is not { } s || _repairQueue == null) return;
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _breaches);
        _shell.InvalidateReport();
        // Si l'édition a résolu l'alerte, on compte comme traité et on avance.
        if (!Watchtower.StillNeedsRepair(_report, it.Id))
        {
            _repairFixed++;
            _repairIndex++;
            _proposed = "";
        }
        else
            ProposePassword(s.Get(it.Id) ?? it);
        Build();
    }

    private void SkipCurrent()
    {
        _repairIndex++;
        _proposed = "";
        Build();
    }

    private async Task IgnoreCurrent(VaultItem it, string kind)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.SetAlertIgnored(it.Id, kind, true));
        _report = Watchtower.Analyse(s.Items.Where(x => x.IsActive), _breaches);
        _shell.InvalidateReport();
        _repairIndex++;
        _proposed = "";
        _host.Notify(T("Alerte ignorée pour « {0} ».", it.Title));
        Build();
    }

    private static string KindShort(string kind) => kind switch
    {
        "breached" => T("compromis"),
        "reused" => T("réutilisé"),
        "weak" => T("faible"),
        _ => kind,
    };

    private static HyperlinkButton Link(string label, Action click)
    {
        var b = new HyperlinkButton { Content = label, FontSize = Theme.Body, Padding = new Thickness(0, 4, 0, 4), Foreground = Theme.AccentText };
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click();
        return b;
    }
}
