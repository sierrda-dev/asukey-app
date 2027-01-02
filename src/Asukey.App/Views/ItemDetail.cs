using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Fiche d'un élément : barre d'actions, grande tuile, champs séparés par un trait fin, sans cadre depuis la 1.0.0
/// (clic : copier), code 2FA en direct, passkeys, pièces jointes, historique.
/// </summary>
public sealed class ItemDetail : Grid
{
    private readonly AppHost _host;
    private readonly VaultItem _it;
    private readonly ShellView _shell;
    private VaultSession S => _host.Session!;
    private readonly ScrollViewer _scroll;

    /// <summary>
    /// Même fiche reconstruite (favori, synchronisation, analyse) : elle reste où l'utilisateur l'avait fait défiler, au
    /// lieu de remonter en haut (1.0.1).
    /// </summary>
    internal void KeepScrollOf(ItemDetail previous)
    {
        var y = previous._scroll.VerticalOffset;
        if (previous._it.Id != _it.Id || y <= 0) return;
        var content = (FrameworkElement)_scroll.Content;
        void Restore(object sender, SizeChangedEventArgs e)
        {
            content.SizeChanged -= Restore;
            // Au tour suivant : la zone de défilement connaît alors la hauteur de la fiche.
            DispatcherQueue.TryEnqueue(() => _scroll.ChangeView(null, y, null, disableAnimation: true));
        }
        content.SizeChanged += Restore;
    }

    private readonly Dictionary<string, Action> _copies = []; // une par ligne, pour les raccourcis (1.0.1)

    internal VaultItem Item => _it;

    /// <summary>Copie le premier de ces champs que la fiche affiche, comme un clic sur sa ligne (1.0.1).</summary>
    /// <returns>Faux si la fiche n'en a aucun.</returns>
    internal bool CopyField(params string[] fields)
    {
        foreach (var field in fields)
            if (_copies.TryGetValue(field, out var copy)) { copy(); return true; }
        return false;
    }

    public ItemDetail(AppHost host, VaultItem it, ShellView shell, Action<DispatcherTimerSlim> registerTimer)
    {
        _host = host; _it = it; _shell = shell;
        var canEdit = S.CanEdit(it.VaultId);
        var vault = S.Vaults.FirstOrDefault(v => v.Id == it.VaultId);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // pilule des options
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        /* ---------- Barre de la fiche : ........ ☆ Modifier Options ---------- */
        var bar = new Grid { Padding = new Thickness(32, 0, 16, 0), Height = Theme.HeaderHeight, ColumnSpacing = 6 }; // même hauteur que l'en-tête de la liste : contenus alignés
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        /* Emplacement : le coffre et les tags sous le titre (1.0.0). Un clic ouvre le panneau « Emplacement » : qui possède
           l'élément, son coffre, « Déplacer » et qui y a accès. */
        var profile = S.Data.Profile;
        var foreign = vault?.Shared == true && !vault.IsOwner;
        var ownerName = foreign ? vault!.OwnerName ?? "" : profile?.FullName is { Length: > 0 } n ? n : Environment.UserName;
        var ownerPhoto = foreign ? null : profile?.Photo;
        var targets = S.Vaults.Where(v => v.Id != it.VaultId && S.CanEdit(v.Id)).ToList();
        var canMove = canEdit && it.DeletedAt == null && targets.Count > 0;
        var placeText = string.Join(" · ", new[] { vault?.Name ?? "" }.Concat(it.Tags).Where(x => x.Length > 0));
        var placeLine = new Grid { ColumnSpacing = 8 };
        placeLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        placeLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        placeLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        placeLine.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = new SolidColorBrush(Theme.Parse(vault?.Color ?? "#1a6ef5")), VerticalAlignment = VerticalAlignment.Center });
        var placeLabel = Ui.Text(placeText, Theme.Body, muted: true, wrap: false);
        Grid.SetColumn(placeLabel, 1); placeLine.Children.Add(placeLabel);
        var placeChevron = Ui.Icon("\uE70D", 10, Theme.Muted); placeChevron.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(placeChevron, 2); placeLine.Children.Add(placeChevron);
        var place = new Button
        {
            Content = placeLine, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(-8, 0, 0, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
        };
        Ui.Paint(place, Theme.Transparent, Theme.Hover, Theme.Muted);
        AutomationProperties.SetName(place, T("Emplacement : {0}, coffre {1}", ownerName, vault?.Name ?? ""));
        ToolTipService.SetToolTip(place, T("Emplacement"));
        place.Flyout = PlaceFlyout(vault, ownerName, ownerPhoto, canMove);
        if (!canEdit)
        {
            var readOnly = Ui.Chip(T("Lecture seule"), glyph: "\uE7B3");
            readOnly.HorizontalAlignment = HorizontalAlignment.Left;
            bar.Children.Add(readOnly);
        }
        var actions = Ui.H(4);
        if (it.DeletedAt == null)
        {
            // Le reste (envoi sécurisé, dupliquer, corbeille…) est dans une pilule, sous la barre (1.0.0).
            if (canEdit)
            {
                actions.Children.Add(FavoriteButton());
                var edit = Ui.LinkButton(T("Modifier"), () => _host.Run(_shell.EditAsync(it)));
                ToolTipService.SetToolTip(edit, T("Modifier") + " (Ctrl+E)");
                actions.Children.Add(edit);
            }
            if (Options(canEdit) is { } options) actions.Children.Add(options);
        }
        else if (canEdit)
        {
            actions.Children.Add(Ui.Button(T("Restaurer"), () => _host.Run(RestoreAsync(it.Id)), accent: true, glyph: ""));
            actions.Children.Add(Ui.Button(T("Supprimer définitivement"), async () =>
            {
                if (!await Dialogs.ConfirmAsync(null, T("Supprimer définitivement ?"), T("« {0} » et ses pièces jointes seront supprimés définitivement.", it.Title), T("Supprimer"), destructive: true)) return;
                if (_host.Session is not { } s) return;
                var at = _shell.PlaceOf(it.Id);
                _host.Run(Then(_host.VaultAsync(() => s.Purge(it.Id)), () => _shell.AfterRemoval(at)));
            }, glyph: "", danger: true));
        }
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1); bar.Children.Add(actions);
        Children.Add(bar);

        /* ---------- Corps ---------- */
        var body = new StackPanel { MaxWidth = 664, Padding = new Thickness(32, 14, 32, 88), HorizontalAlignment = HorizontalAlignment.Stretch }; // 88 : la fin de la fiche passe au-dessus de Suki
        var scroll = _scroll = new ScrollViewer { Content = new Grid { Children = { body } } };
        var page = SlimScroll.Wrap(scroll); Grid.SetRow(page, 2); Children.Add(page);

        // Grande icône, titre, coffre et tags
        var hero = new Grid { ColumnSpacing = 20, Margin = new Thickness(0, 0, 0, 26) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = ShellView.ItemIcon(it, 64); // grande icône (0.3.1), à l'échelle du titre
        icon.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(icon);
        var title = Ui.Heading(it.Title, 28); title.IsTextSelectionEnabled = true; title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var titles = Ui.V(3, title, place);
        titles.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titles, 1); hero.Children.Add(titles);
        body.Children.Add(hero);

        // Modifiée sur deux appareils en même temps (1.0.2) : avant tout le reste, l'un des deux mots de passe n'est pas le bon.
        if (it.Conflicts is { Count: > 0 } conflicts) body.Children.Add(ConflictBlock(conflicts[^1], canEdit));

        // Le problème de la fiche, dit par Suki (1.0.1, comme sur iPhone).
        if (it.DeletedAt == null && ProblemBlock(canEdit) is { } problem) body.Children.Add(problem);

        // Champs, puis adresses web : une seule suite de lignes séparées par un trait fin, sans carte (1.0.0).
        var fields = new StackPanel();
        var defs = FieldDefs.For(it.Category).ToList();
        foreach (var (k, _) in it.Fields.Where(kv => defs.All(d => d.Key != kv.Key))) defs.Add(new FieldDef(k, k));
        var websites = new List<(string Label, string Value, string Pin)>();
        foreach (var d in defs)
        {
            var v = it.Field(d.Key);
            if (v.Length == 0) continue;
            if (d.Kind == FieldKind.Url) { websites.Add((d.Label, v, d.Key)); continue; }
            if (d.Kind == FieldKind.Totp) fields.Children.Add(TotpRow(T("Code à usage unique"), v, registerTimer, d.Key));
            else fields.Children.Add(Row(d.Label, v, FieldDefs.IsSecret(d), false, d.Key,
                monospace: d.Key is "privateKey" or "publicKey" or "iban" or "number" or "credential" or "secret", strength: d.Key == "password", pin: d.Key,
                keepCopy: it.Category == Categories.Login && d.Key is "username" or "email" or "password"));
        }
        foreach (var c in it.Custom.Where(c => c.Type == "url" && c.Value.Length > 0)) websites.Add((c.Label, c.Value, c.Id));
        // Passkeys (0.2.0) : sous l'identifiant, avec leur date de création, comme un champ.
        if (it.Passkeys is { Count: > 0 } pks)
        {
            var at = Math.Min(fields.Children.Count, new[] { "signin", "username", "email" }.Count(k => it.Field(k).Length > 0)); // après l'identifiant
            foreach (var p in pks)
            {
                var created = p.Created > 0 ? T("créée {0}", Moment(DateTimeOffset.FromUnixTimeMilliseconds(p.Created).ToLocalTime())) : T("Clé d'accès");
                var site = Watchtower.HostOf(it.Field("url"));
                var sub = site.Length > 0 && !site.EndsWith(p.RpId, StringComparison.OrdinalIgnoreCase) ? $"{created} · {p.RpId}" : created;
                var label = FieldLabel(T("Clé d'accès")); label.Foreground = Theme.PasskeyInk;
                var row = RowShell(Ui.V(0, label, Ui.Text(sub, 15)));
                var pkIcon = Ui.Icon("\uE8D7", 20, Theme.PasskeyInk); // toujours visible
                pkIcon.Margin = new Thickness(0, 0, 6, 0);
                ToolTipService.SetToolTip(pkIcon, p.UserName.Length > 0 ? T("Clé d'accès pour {0} sur {1}", p.UserName, p.RpId) : p.RpId);
                var pk = p;
                HoverCopy(row, T("Clé d'accès"), null, pkIcon, !canEdit ? [] :
                [
                    (T("Supprimer la clé d'accès"), "\uE74D", async () =>
                    {
                        if (!await Dialogs.ConfirmAsync(null, T("Supprimer la clé d'accès ?"), T("Tu ne pourras plus te connecter à {0} avec cette clé. Retire-la aussi dans les réglages du site.", pk.RpId), T("Supprimer"), true)) return;
                        if (_host.Session is not { } s) return;
                        var c = it.Clone(); c.Passkeys!.RemoveAll(x => x.Id == pk.Id); _host.Run(_host.VaultAsync(() => s.Upsert(c)));
                    }),
                ]);
                fields.Children.Insert(at++, PasskeyGlow(row));
            }
        }
        foreach (var (label, value, pin) in websites) fields.Children.Add(WebsiteRow(label.Trim().Length > 0 ? label : T("Site web"), value, pin));
        if (fields.Children.Count > 0) body.Children.Add(Lines(fields, first: true));

        // Sécurité de connexion : un seul bloc pour le mot de passe, la 2FA et la clé d'accès, sous les champs (1.0.0).
        if (SignInSecurity(it, canEdit) is { } signIn) body.Children.Add(signIn);

        var custom = it.Custom.Where(c => c.Value.Length > 0 && c.Type != "url").ToList();
        if (custom.Count > 0)
        {
            var box = new StackPanel();
            foreach (var c in custom)
                box.Children.Add(c.Type == "totp" ? TotpRow(c.Label, c.Value, registerTimer, c.Id) : Row(c.Label, c.Value, c.Type == "secret", false, "custom:" + c.Label, pin: c.Id));
            body.Children.Add(Section(T("Détails"), Lines(box)));
        }

        // Pièces jointes
        if ((it.Attachments?.Count ?? 0) > 0 || (canEdit && it.DeletedAt == null && it.Category == Categories.Document))
        {
            var box = new StackPanel();
            foreach (var a in it.Attachments ?? [])
            {
                var fileIcon = new Border { Width = 30, Height = 30, CornerRadius = Theme.Tile(30), Background = Theme.Surface2, Child = Ui.Icon("", 15, Theme.Ink2) };
                var row = RowShell(Ui.H(12, fileIcon, Ui.V(0, Ui.Text(a.Name, 14.5, wrap: false), Ui.Text($"{FormatSize(a.Size)} · {Ui.Date(a.Created)}", 12, muted: true))));
                var acts = Ui.H(2);
                if (CanPreview(a.Name, a.Size)) acts.Children.Add(Ui.IconButton("\uE7B3", T("Aperçu"), () => _host.Run(PreviewAsync(a))));
                acts.Children.Add(Ui.IconButton("", T("Enregistrer sous…"), async () =>
                {
                    var ext = Path.GetExtension(a.Name);
                    var dest = await Ui.PickSaveAsync(Path.GetFileNameWithoutExtension(a.Name), ext.Length > 0 ? ext.TrimStart('.').ToUpperInvariant() : T("Fichier"), ext.Length > 0 ? ext : ".bin");
                    if (dest == null) return;
                    if (_host.Session is not { } s) return;
                    byte[] data;
                    try { data = s.ReadAttachment(it.Id, a.Id); }
                    catch (Exception ex) when (ex is IOException or VaultException) { await Dialogs.ErrorAsync(ex.Message); return; }
                    try
                    {
                        await File.WriteAllBytesAsync(dest, data);
                        s.LogAccess("attachment_export", it, a.Name);
                        _host.Notify(T("Pièce jointe enregistrée en clair : {0}", dest));
                    }
                    finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(data); }
                }));
                if (canEdit) acts.Children.Add(Ui.IconButton("", T("Retirer la pièce jointe"), async () =>
                {
                    if (!await Dialogs.ConfirmAsync(null, T("Retirer la pièce jointe ?"), a.Name, T("Retirer"), true)) return;
                    if (_host.Session is not { } s) return;
                    _host.Run(_host.VaultAsync(() => s.RemoveAttachment(it.Id, a.Id)));
                }));
                AddRight(row, acts);
                box.Children.Add(row);
            }
            if (canEdit && it.DeletedAt == null)
            {
                var add = Ui.Subtle(T("Ajouter un fichier"), () => _host.Run(AddFileAsync()), "");
                add.Margin = new Thickness(-10, 4, 0, 0); add.HorizontalAlignment = HorizontalAlignment.Left;
                box.Children.Add(add);
            }
            body.Children.Add(Section(T("Pièces jointes"), Lines(box)));
        }

        // Notes
        if (it.Notes.Length > 0)
        {
            var notes = Ui.Text(it.Notes, Theme.Body, select: true); notes.LineHeight = 22;
            body.Children.Add(Section(T("Notes"), notes));
        }

        // Anciens mots de passe
        if (it.History.Count > 0)
        {
            var hist = new StackPanel();
            foreach (var h in Enumerable.Reverse(it.History)) hist.Children.Add(Row(Ui.Date(h.T), h.V, true, false, "history", monospace: true));
            body.Children.Add(Disclosure(T("Anciens mots de passe ({0})", it.History.Count), Lines(hist)));
        }

        // Qui a accès (0.0.7) : seulement si quelqu'un d'autre y a accès, ou l'a reçu par envoi sécurisé (1.0.0).
        var sends = S.Sends.Where(x => x.ItemId == it.Id).Reverse().Take(10).ToList();
        if (vault != null && it.DeletedAt == null && (vault.Shared || sends.Count > 0))
        {
            var who = new StackPanel();
            if (vault.Shared)
            {
                foreach (var m in S.Shared.Members(vault.Id))
                {
                    var role = m.Role == "owner" ? T("Propriétaire") : m.Role == "editor" ? T("Modification") : T("Lecture seule");
                    who.Children.Add(RowShell(Ui.H(12, Ui.Avatar(m.Name, null, 30), Ui.V(0, Ui.Text(m.Name + (m.IsMe ? " (" + T("toi") + ")" : ""), 14.5, wrap: false), Ui.Text(role, 12, muted: true)))));
                }
            }
            else who.Children.Add(RowShell(Ui.H(12, Ui.Avatar(ownerName, profile?.Photo, 30), Ui.V(0, Ui.Text(ownerName, 14.5, wrap: false), Ui.Text(T("Toi seul : ce coffre n'est pas partagé."), 12, muted: true)))));
            foreach (var x in sends)
            {
                var expired = x.Expires < Clock.Now();
                var to = x.Recipients.Count > 0 ? string.Join(", ", x.Recipients) : T("destinataire non nommé");
                var badge = new Border { Width = 30, Height = 30, CornerRadius = Theme.Tile(30), Background = Theme.Surface2, Child = Ui.Icon("\uE724", 14, Theme.Ink2) };
                who.Children.Add(RowShell(Ui.H(12, badge, Ui.V(0, Ui.Text(to, 14.5, wrap: false),
                    Ui.Text((expired ? T("Envoi sécurisé du {0} · expiré", Ui.Date(x.Created)) : T("Envoi sécurisé du {0} · lisible jusqu'au {1}", Ui.Date(x.Created), Ui.Date(x.Expires))), 12, muted: true)))));
            }
            body.Children.Add(Section(T("Qui a accès"), Lines(who)));
        }

        // Historique des modifications (0.0.7) : versions enregistrées, avec auteur et appareil.
        if (it.Versions is { Count: > 0 } versions)
        {
            var list = new StackPanel();
            list.Children.Add(RowShell(Ui.V(0, Ui.Text(T("Version actuelle"), 14, bold: true), Ui.Text(Ui.Date(it.Updated) + (it.By != null ? " · " + it.By : ""), 12, muted: true))));
            foreach (var v in Enumerable.Reverse(versions).Take(30))
            {
                var row = RowShell(Ui.V(0, Ui.Text(Ui.Date(v.T), 14), Ui.Text(v.By ?? T("auteur inconnu"), 12, muted: true)));
                if (canEdit && it.DeletedAt == null)
                {
                    var idx = versions.IndexOf(v);
                    AddRight(row, Ui.Subtle(T("Restaurer"), async () =>
                    {
                        if (!await Dialogs.ConfirmAsync(null, T("Restaurer cette version ?"), T("La version actuelle est conservée dans l'historique."), T("Restaurer"))) return;
                        _host.Run(Then(_host.VaultAsync(() => S.RestoreVersion(it.Id, idx)), () => _host.Notify(T("Version restaurée."))));
                    }));
                }
                list.Children.Add(row);
            }
            body.Children.Add(Disclosure(T("Historique des modifications ({0})", versions.Count + 1), Lines(list)));
        }

        // Pied : « Dernière modification hier à 20:11 », dépliable (création, auteur, mot de passe).
        var when = DateTimeOffset.FromUnixTimeMilliseconds(it.Updated).ToLocalTime();
        var details = Ui.V(2, Ui.Text(T("Créé le {0}", Ui.Date(it.Created)), 13, muted: true));
        if (it.By != null) details.Children.Add(Ui.Text(T("Modifié par {0}", it.By), 13, muted: true));
        if (it.Field("password").Length > 0 && it.PwChanged is { } pc) details.Children.Add(Ui.Text(T("Mot de passe changé le {0}", Ui.Date(pc)), 13, muted: true));
        details.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(Disclosure(T("Dernière modification {0}", Moment(when)), details));
    }

    /* ---------- Mise en page sans cadre (1.0.0) ---------- */
    private static string Sentence(string s) => s.Length > 0 ? char.ToUpper(s[0], Culture) + s[1..] : s;

    /// <summary>Lignes séparées par un trait fin ; <paramref name="first"/> : un trait aussi au-dessus de la première.</summary>
    private static StackPanel Lines(StackPanel rows, bool first = false)
    {
        for (var i = rows.Children.Count - 1; i >= (first ? 0 : 1); i--) rows.Children.Insert(i, Ui.Rule());
        return rows;
    }

    /// <summary>Section : trait fin, titre en gras, contenu.</summary>
    private static StackPanel Section(string title, UIElement content)
    {
        var t = new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, Margin = new Thickness(0, 23, 0, 8) };
        AutomationProperties.SetHeadingLevel(t, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        return new StackPanel { Children = { Ui.Rule(), t, content, new Border { Height = 18 } } };
    }

    /// <summary>Ligne qui se déplie : trait fin, texte gris, chevron à droite. Remplace les Expander encadrés.</summary>
    internal static StackPanel Disclosure(string title, FrameworkElement content)
    {
        var panel = new Unroll(content);
        var chevron = Ui.Icon("\uE70D", 12, Theme.Ink2); chevron.VerticalAlignment = VerticalAlignment.Center;
        Motion.Turn(chevron, false, 12);
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = title, FontSize = Theme.Body, Foreground = Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(chevron, 1); g.Children.Add(chevron);
        var b = new Button
        {
            Content = g, MinHeight = 46, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(-12, 0, -12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink2);
        AutomationProperties.SetName(b, title);
        AutomationProperties.SetItemStatus(b, T("Replié"));
        b.Click += (_, _) =>
        {
            panel.Toggle();
            Motion.Turn(chevron, panel.IsOpen, 12);
            AutomationProperties.SetItemStatus(b, panel.IsOpen ? T("Déplié") : T("Replié"));
        };
        return new StackPanel { Children = { Ui.Rule(), b, panel } };
    }

    /// <summary>
    /// Bloc noir de Suki en tête de la fiche : un changement commencé, sinon le problème le plus grave, les autres dessous,
    /// et de quoi agir. « Ignorer » se défait depuis la Sentinelle ou « Annuler ».
    /// </summary>
    private SukiPill? ProblemBlock(bool canEdit)
    {
        var problems = _shell.ProblemsOf(_it);
        var pending = _it.Pending != null;
        if (!pending && problems.Count == 0 || _shell.SukiFolded) return null; // repliée : elle le signale en bas à droite
        var advice = pending ? _shell.PendingAdvice(_it) : _shell.ProblemAdvice(_it, problems[0]);
        var face = _host.Settings.HasSuki;
        var critical = !pending && problems.Any(p => p is "breached" or "weak" or "reused");
        var bg = critical ? Theme.AlertBg : Theme.WarnBg;
        var line = critical ? Theme.AlertLine : Theme.WarnLine;
        var badgeBg = critical ? Theme.AlertBadgeBg : Theme.WarnBadgeBg;
        var accentFg = critical ? Theme.Bad : Theme.Warn;
        var actionBg = Theme.AccentFill;
        var actionFg = Theme.OnAccentFill;
        var actionHover = new SolidColorBrush(Theme.Mix(actionBg.Color, actionFg.Color, 0.14));

        TextBlock Line(string text, double size, bool strong) => new()
        {
            Text = text, FontSize = size, Foreground = Theme.Ink, TextWrapping = TextWrapping.Wrap, FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        };
        // Un seul problème : son titre et quoi faire. Plusieurs : une liste, du plus grave au moins grave.
        var several = !pending && problems.Count > 1;
        var password = problems.Count > 0 && problems[0] is "breached" or "reused" or "weak" or "predictable" or "similar" or "old";
        var text = Ui.V(3, Line(several ? password ? T("Mot de passe à changer") : T("À corriger dans cette fiche") : advice.Title, 16, true));
        if (!several || !canEdit) text.Children.Add(Line(advice.Detail, Theme.Body, false));
        AutomationProperties.SetHeadingLevel(text.Children[0], Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        if (several || pending)
            foreach (var problem in problems)
            {
                var pCritical = problem is "breached" or "weak" or "reused";
                var row = new Grid { ColumnSpacing = 9, Margin = new Thickness(0, 3, 0, 0), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
                var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = pCritical ? Theme.Bad : Theme.Warn, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
                var issueText = problem switch
                {
                    "reused" or "predictable" or "similar" => _shell.ProblemAdvice(_it, problem).Title,
                    _ => Sentence(IssueLabel(problem)),
                };
                var itemText = Line(issueText, Theme.Body, false);
                Grid.SetColumn(itemText, 1); row.Children.Add(dot); row.Children.Add(itemText);
                text.Children.Add(row);
            }
        var buttons = Ui.H(8);
        buttons.Margin = new Thickness(0, 12, 0, 0);
        if (advice is { Action: { } label, Go: { } go })
        {
            var act = new Button
            {
                Content = new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center },
                Height = 32, MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), CornerRadius = Theme.RadiusControl,
                BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            };
            Ui.Paint(act, actionBg, actionHover, actionFg, Theme.HighContrast ? Theme.Ink : null);
            act.Click += (_, _) => go();
            buttons.Children.Add(act);
        }
        if (canEdit && !pending) buttons.Children.Add(IgnoreButton(problems));
        if (buttons.Children.Count > 0) text.Children.Add(buttons);

        var block = new SukiPill { Margin = new Thickness(0, 0, 0, 22), Fold = () => _shell.FoldSuki(true) };
        if (face) block.Wear(advice.Mood, 40, 22, top: 18);
        block.Pill.Background = bg;
        block.Pill.BorderBrush = line;
        block.Pill.BorderThickness = new Thickness(1);
        block.Pill.CornerRadius = Theme.RadiusCard;
        if (face)
        {
            block.Pill.Padding = new Thickness(block.Room + 4, 16, 20, 16);
            block.Pill.Child = text;
        }
        else
        {
            var badge = new Border
            {
                Width = 36, Height = 36, CornerRadius = Theme.Tile(36), Background = badgeBg, VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Icon(critical ? "\uE7BA" : "\uE946", 17, accentFg),
            };
            ((FontIcon)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
            ((FontIcon)badge.Child).VerticalAlignment = VerticalAlignment.Center;
            var layout = new Grid
            {
                ColumnSpacing = 14,
                ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } },
            };
            layout.Children.Add(badge);
            Grid.SetColumn(text, 1); layout.Children.Add(text);
            block.Pill.Padding = new Thickness(18, 16, 20, 16);
            block.Pill.Child = layout;
        }
        block.Loaded += (_, _) => { if (App.Window.Suki.TakeReturn() && face) Motion.Pop(block, open: true, 60, fromLeft: true); };
        return block;
    }

    /// <summary>Carte ambre en tête de la fiche, comme les alertes : une autre version attend un choix.</summary>
    private Border ConflictBlock(ItemVersion other, bool canEdit)
    {
        TextBlock Line(string text, double size, bool strong) => new()
        {
            Text = text, FontSize = size, Foreground = Theme.Ink, TextWrapping = TextWrapping.Wrap, FontWeight = strong ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        };
        var text = Ui.V(3, Line(T("Cette fiche a deux versions"), 16, true),
            Line(ConflictDialog.When(other.T, other.By) + ". " + (canEdit ? T("asukey garde les deux jusqu'à ton choix.") : T("Coffre en lecture seule : son propriétaire peut choisir.")), Theme.Body, false));
        AutomationProperties.SetHeadingLevel(text.Children[0], Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        if (canEdit)
        {
            var id = _it.Id;
            var compare = new Button
            {
                Content = new TextBlock { Text = T("Comparer"), FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center },
                Height = 32, MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), CornerRadius = Theme.RadiusControl, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalContentAlignment = VerticalAlignment.Center,
            };
            var (fill, ink) = (Theme.AccentFill, Theme.OnAccentFill);
            Ui.Paint(compare, fill, new SolidColorBrush(Theme.Mix(fill.Color, ink.Color, 0.14)), ink, Theme.HighContrast ? Theme.Ink : null);
            compare.Click += (_, _) => _host.Run(ConflictDialog.ShowAsync(_host, id));
            text.Children.Add(compare);
        }
        var icon = Ui.Icon("\uE946", 17, Theme.Warn);
        icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center;
        var layout = new Grid { ColumnSpacing = 14, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } } };
        layout.Children.Add(new Border { Width = 36, Height = 36, CornerRadius = Theme.Tile(36), Background = Theme.WarnBadgeBg, VerticalAlignment = VerticalAlignment.Top, Child = icon });
        Grid.SetColumn(text, 1); layout.Children.Add(text);
        return new Border { Background = Theme.WarnBg, BorderBrush = Theme.WarnLine, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusCard, Padding = new Thickness(18, 16, 20, 16), Margin = new Thickness(0, 0, 0, 22), Child = layout };
    }

    private Button IgnoreButton(List<string> problems)
    {
        var id = _it.Id;
        void Ignore(string kind)
        {
            _host.Run(IgnoreAlertAsync(id, kind, true));
            _host.NotifyUndo(T("Alerte ignorée."), () => _host.Run(IgnoreAlertAsync(id, kind, false)));
        }
        Button Make(Action click)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = T("Ignorer"), FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center },
                Height = 32, MinHeight = 32, Padding = new Thickness(14, 0, 14, 0), CornerRadius = Theme.RadiusControl,
                BorderThickness = new Thickness(1), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            };
            Ui.Paint(b, Theme.CardBg, Theme.Hover, Theme.Ink, Theme.LayerStroke);
            b.Click += (_, _) => click();
            return b;
        }
        if (problems.Count == 1) return Make(() => Ignore(problems[0]));
        var menu = new MenuFlyout();
        foreach (var kind in problems)
        {
            var one = new MenuFlyoutItem { Text = Sentence(IssueLabel(kind)) };
            one.Click += (_, _) => Ignore(kind);
            menu.Items.Add(one);
        }
        var btn = Make(() => { });
        btn.Flyout = menu;
        return btn;
    }

    /// <summary>Étoile des favoris : pleine et jaune quand l'élément en fait partie.</summary>
    private Button FavoriteButton()
    {
        var name = _it.Fav ? T("Retirer des favoris") : T("Ajouter aux favoris");
        var b = Ui.IconButton("\uE734", name, () => _host.Run(ToggleFavoriteAsync()), Theme.Ink2);
        if (_it.Fav) b.Content = new FontIcon { Glyph = "\uE735", FontSize = 16, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = Theme.Star };
        return b;
    }

    private async Task ToggleFavoriteAsync()
    {
        if (_host.Session == null) return;
        try { await _host.VaultAsync(() => S.SetFavorite(_it.Id, !_it.Fav)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException)
        {
            Diagnostics.Log("Favori : " + e.Message);
            _host.NotifyError(SaveErrors.Explain(e));
        }
    }

    /// <summary>« aujourd'hui à 15:11 », « hier à 15:11 », « 25 nov. 2026 à 15:11 » (0.2.0, sans les secondes).</summary>
    internal static string Moment(DateTimeOffset when)
    {
        var day = when.Date;
        var today = DateTime.Today;
        var hour = when.ToString("HH:mm", Culture);
        if (day == today) return T("aujourd'hui à {0}", hour);
        if (day == today.AddDays(-1)) return T("hier à {0}", hour);
        return T("le {0} à {1}", when.ToString(day.Year == today.Year ? "d MMM" : "d MMM yyyy", Culture), hour);
    }

    /// <summary>Le site accepte les clés d'accès (catalogue intégré ou liste publique) : page où en créer une, sinon le site.</summary>
    internal static (bool Accepts, Uri? Go) PasskeyOffer(VaultItem it)
    {
        var url = it.Field("url");
        var known = ServiceCatalog.ForUrl(url);
        var listed = PasskeyDirectory.ForUrl(url);
        if (known?.Passkey != true && listed == null) return (false, null);
        var target = listed?.Documentation ?? listed?.Url ?? url;
        if (target.Length == 0) return (true, null);
        // Catalogue / saisie sans schéma : compléter pour que le lien « Créer une clé » fonctionne.
        if (!target.Contains("://", StringComparison.Ordinal)) target = "https://" + target;
        return (true, Uri.TryCreate(target, UriKind.Absolute, out var go) ? go : null);
    }

    /// <summary>
    /// « Sécurité de connexion » : une carte claire par identifiant (1.0.1, avant une pilule violette). En haut, le niveau et ce
    /// qu'il veut dire ; en dessous, trois colonnes : mot de passe, 2FA, clé d'accès. Le trait d'une protection en place prend sa
    /// couleur (orange, jaune, vert), les autres restent gris. Une seule action, « Ajouter » : la clé d'accès d'abord, sinon
    /// la 2FA, et seulement si le site l'accepte. Rien à faire au niveau maximal.
    /// Clic droit sur l'étape à ajouter : « Ne plus proposer » (rangé avec les alertes ignorées de la Sentinelle).
    /// </summary>
    private StackPanel? SignInSecurity(VaultItem it, bool canEdit)
    {
        if (it.Category != Categories.Login || it.DeletedAt != null) return null;
        var hasPw = it.Field("password").Length > 0;
        var hasPk = (it.Passkeys?.Count ?? 0) > 0;
        var has2fa = it.Field("totp").Length > 0 || it.Custom.Any(c => c.Type == "totp" && c.Value.Length > 0);
        if (!hasPw && !hasPk) return null;
        var level = hasPk ? 3 : has2fa ? 2 : 1;
        var (pkAccepted, pkGo) = PasskeyOffer(it);
        var pkOpen = !hasPk && pkAccepted && it.Ignore?.Contains("passkey") != true;
        var tfaOpen = !has2fa && _shell.CurrentReport()?.TwoFactor.Contains(it.Id) == true && it.Ignore?.Contains("twofa") != true;

        var (title, line) = level switch
        {
            3 => (T("Connexion maximale"), T("Windows Hello suffit, rien à retenir ni à voler.")),
            2 => (T("Connexion renforcée"), T("Un code à usage unique protège ton mot de passe.")),
            _ => (T("Connexion simple"), T("Seul le mot de passe protège ce compte.")),
        };
        var hc = Theme.HighContrast;

        // Une seule action, la plus utile : la clé d'accès d'abord (niveau maximal), sinon la 2FA. -1 : aucune.
        var actionAt = level < 3 && pkOpen && pkGo != null ? 2 : level < 2 && tfaOpen && canEdit ? 1 : -1;

        string PkState() => hasPk ? T("Clé d'accès : enregistrée") : pkOpen ? T("Clé d'accès : possible sur ce site") : T("Clé d'accès : non proposée");
        string TfaState() => has2fa ? T("2FA : activée") : tfaOpen ? T("2FA : possible sur ce site") : T("2FA : non configurée");
        var detail = string.Join("\n", line, "", PkState(), TfaState());

        // Couleur de chaque étape, seulement une fois configurée (choix de design du 12 déc.) : orange, jaune, vert.
        var steps = new (string Label, string Glyph, bool On, SolidColorBrush Color, string State)[]
        {
            (T("Mot de passe"), "\uE72E", hasPw, Theme.StepPassword, hasPw ? T("En place") : T("Aucun")),
            (T("Code 2FA"), "\uE916", has2fa, Theme.StepTwoFactor, has2fa ? T("En place") : tfaOpen ? T("Possible ici") : T("Aucun")),
            (T("Clé d'accès"), "\uE8D7", hasPk, Theme.StepPasskey, hasPk ? T("En place") : pkOpen ? T("Possible ici") : T("Aucune")),
        };

        // En-tête : titre « Sécurité de connexion », pastille de niveau centrée à droite et explication dessous.
        var sectionLabel = new TextBlock { Text = T("Sécurité de connexion"), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
        var levelChip = Ui.Chip(title,
            fg: level == 3 ? Theme.Good : level == 2 ? Theme.Warn : Theme.Muted,
            bg: level == 3 ? Theme.GoodBg : level == 2 ? Theme.WarnBg : Theme.Tonal);
        levelChip.HorizontalAlignment = HorizontalAlignment.Right;
        var topRow = new Grid { ColumnSpacing = 12 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.Children.Add(sectionLabel);
        Grid.SetColumn(levelChip, 1); topRow.Children.Add(levelChip);
        var head = Ui.V(4, topRow, new TextBlock { Text = line, FontSize = Theme.Caption, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap });
        ToolTipService.SetToolTip(head, detail);
        AutomationProperties.SetHeadingLevel(sectionLabel, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
        AutomationProperties.SetName(sectionLabel, T("Sécurité de connexion") + " : " + title);
        var signs = new List<FrameworkElement>(); // les icônes, retirées quand la place manque

        // Une protection : un trait de sa couleur si elle est en place, son icône, son nom et son état.
        FrameworkElement Step(int i)
        {
            var s = steps[i];
            var isAction = i == actionAt;
            var bar = new Border { Height = 4, CornerRadius = Theme.Pill(4), Background = s.On ? s.Color : Theme.IdleBar, Margin = new Thickness(0, 0, 0, 12) };
            var sign = new Border
            {
                Width = 32, Height = 32, CornerRadius = Theme.RadiusSmall, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
                Background = hc ? Theme.Transparent : s.On ? Theme.Soft(s.Color, Theme.Dark ? (byte)0x33 : (byte)0x2E) : Theme.Tonal,
                Child = Ui.Icon(s.Glyph, 16, s.On ? Theme.Ink : isAction ? Theme.AccentText : Theme.Muted),
            };
            signs.Add(sign);
            var name = new TextBlock { Text = s.Label, FontSize = Theme.Body, FontWeight = s.On || isAction ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = s.On || isAction ? Theme.Ink : Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
            var state = new TextBlock { Text = isAction ? T("Ajouter") : s.State, FontSize = Theme.Caption, Foreground = isAction ? Theme.AccentText : Theme.Muted, FontWeight = isAction ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
            var words = Ui.V(0, name, state); words.VerticalAlignment = VerticalAlignment.Center;
            var line2 = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) } }, Children = { sign, words } };
            Grid.SetColumn(words, 1);
            var col = new StackPanel { Children = { bar, line2 } };
            if (!isAction)
            {
                AutomationProperties.SetName(name, s.Label + ", " + s.State); AutomationProperties.SetAccessibilityView(state, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                return col;
            }

            var kind = i == 2 ? "passkey" : "twofa";
            // Le survol déborde de 6 px autour d'elle, qui reste alignée avec les autres.
            var b = new Button { Content = col, Padding = new Thickness(6), Margin = new Thickness(-6), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
            if (kind == "passkey" && pkGo is { } go)
            {
                b.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(go);
                ToolTipService.SetToolTip(b, T("Crée-la dans les réglages de sécurité du site : l'extension asukey l'enregistrera ici."));
                AutomationProperties.SetName(b, T("Ajouter une clé d'accès"));
            }
            else
            {
                b.Click += (_, _) => _host.Run(_shell.EditAsync(it));
                ToolTipService.SetToolTip(b, T("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément."));
                AutomationProperties.SetName(b, T("Activer le 2FA"));
            }
            if (canEdit)
            {
                var id = it.Id;
                var menu = new MenuFlyout();
                var stop = new MenuFlyoutItem { Text = T("Ne plus proposer"), Icon = Ui.Icon("") };
                stop.Click += (_, _) =>
                {
                    _host.Run(IgnoreAlertAsync(id, kind, true));
                    _host.NotifyUndo(T("Suggestion ignorée."), () => _host.Run(IgnoreAlertAsync(id, kind, false)));
                };
                menu.Items.Add(stop);
                b.ContextFlyout = menu;
            }
            return b;
        }

        // Une carte claire, trois colonnes égales : la ligne du haut se remplit de couleur à mesure que le compte est protégé.
        var track = new Grid { ColumnSpacing = 14, Margin = new Thickness(0, 14, 0, 0) };
        for (var i = 0; i < steps.Length; i++)
        {
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var part = Step(i);
            Grid.SetColumn(part, i); track.Children.Add(part);
        }
        var card = new Border
        {
            Background = Theme.CardBg, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusCard,
            Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(0, 22, 0, 26), Child = Ui.V(0, head, track),
        };
        card.SizeChanged += (_, e) => { foreach (var sign in signs) sign.Visibility = e.NewSize.Width < 440 ? Visibility.Collapsed : Visibility.Visible; };
        return new StackPanel { Children = { card } };
    }

    private static string IssueLabel(string code) => code switch
    {
        "breached" => T("trouvé dans une fuite de données"), "weak" => T("mot de passe faible"), "reused" => T("mot de passe réutilisé"),
        "predictable" => T("mot de passe prévisible"), "similar" => T("proche d'un autre mot de passe"),
        "twofa" => T("2FA disponible sur ce site"), "insecure" => T("adresse non sécurisée (http)"), "old" => T("plus d'un an sans changement"),
        "expiring" => T("expire bientôt"), "duplicate" => T("doublon d'un autre élément"), _ => code,
    };

    /// <summary>Joint un fichier (50 Mo au plus), chiffré avec sa propre clé. Possible sur tout élément (0.1.5).</summary>
    private async Task AddFileAsync()
    {
        var f = await Ui.PickOpenAsync();
        if (f == null) return;
        try
        {
            var info = new FileInfo(f);
            if (info.Length > VaultSession.MaxAttachmentBytes) { await Dialogs.ErrorAsync(T("Fichier trop volumineux (50 Mo maximum).")); return; }
            var bytes = await File.ReadAllBytesAsync(f);
            await _host.VaultAsync(() => S.AddAttachment(_it.Id, info.Name, bytes, MimeOf(info.Extension)));
        }
        catch (Exception e) when (e is VaultException || SaveErrors.IsFileProblem(e)) { await Dialogs.ErrorAsync(SaveErrors.Explain(e)); }
    }

    /// <summary>
    /// Panneau « Emplacement » (0.3.1) : propriétaire, coffre avec « Déplacer », puis qui d'autre a accès à l'élément
    /// (membres du coffre partagé, ou personne).
    /// </summary>
    private Flyout PlaceFlyout(VaultView? vault, string ownerName, string? ownerPhoto, bool canMove)
    {
        var flyout = new Flyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var panelHolder = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var panel = new StackPanel { Spacing = 12, Width = 340, Padding = new Thickness(4, 2, 4, 4) };
        panel.Children.Add(new TextBlock { Text = T("Emplacement"), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Muted });
        var owner = Ui.H(10, Ui.Avatar(ownerName, ownerPhoto, 22), new TextBlock { Text = ownerName, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(owner);

        var vaultRow = new Grid { ColumnSpacing = 12 };
        vaultRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        vaultRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var vaultMeta = Ui.V(0, new TextBlock { Text = vault?.Name ?? "", FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var role = vault == null ? null : !S.CanEdit(vault.Id) ? T("Lecture seule") : vault.Shared ? T("Coffre partagé") : null;
        if (role != null) vaultMeta.Children.Add(new TextBlock { Text = role, FontSize = Theme.Caption, Foreground = Theme.Muted });
        vaultMeta.VerticalAlignment = VerticalAlignment.Center;
        vaultRow.Children.Add(Ui.H(12, Ui.VaultPill(vault, 24), vaultMeta));
        if (canMove)
        {
            // Le choix du coffre se fait dans le panneau lui-même (0.3.1) : une boîte de dialogue ouverte depuis ce
            // panneau échouait (« Déplacer » ne faisait rien, puis erreur 0x800F0902).
            var move = Ui.Button(T("Déplacer"), () => ShowMoveChoice(flyout, panelHolder), glyph: "\uE8DE");
            move.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(move, T("Déplacer vers un autre coffre"));
            Grid.SetColumn(move, 1); vaultRow.Children.Add(move);
        }
        panel.Children.Add(vaultRow);

        panel.Children.Add(new Border { Height = 1, Background = Theme.Line, Margin = new Thickness(-4, 2, -4, 0) });
        var shared = vault?.Shared == true;
        var info = new Grid { ColumnSpacing = 10 };
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var infoIcon = Ui.Icon(shared ? "\uE716" : "\uE72E", 14, Theme.Ink2); infoIcon.VerticalAlignment = VerticalAlignment.Top; infoIcon.Margin = new Thickness(0, 2, 0, 0);
        info.Children.Add(infoIcon);
        var infoText = Ui.Text(shared ? T("Les membres de « {0} » ont aussi accès à cet élément.", vault!.Name) : T("Personne d'autre n'a accès à ce coffre."), Theme.Body, muted: true);
        Grid.SetColumn(infoText, 1); info.Children.Add(infoText);
        panel.Children.Add(info);
        if (shared && S.Policy.AllowSharing)
        {
            var manage = Ui.Button(T("Voir le partage"), () => { flyout.Hide(); _shell.Go("sharing"); }, glyph: "\uE716");
            manage.HorizontalAlignment = HorizontalAlignment.Stretch;
            panel.Children.Add(manage);
        }
        panelHolder.Content = panel;
        flyout.Content = panelHolder;
        // À la réouverture, le panneau « Emplacement » revient.
        flyout.Closed += (_, _) => panelHolder.Content = panel;
        return flyout;
    }

    /// <summary>« Déplacer » : la liste des coffres remplace le contenu du panneau ; un coffre partagé demande confirmation sur place.</summary>
    private void ShowMoveChoice(Flyout flyout, ContentControl holder)
    {
        if (_host.Session == null) return;
        var it = _it;
        var (picker, search) = VaultPicker.Panel(_host, T("Déplacer cet élément dans :"), it.VaultId, target =>
        {
            if (!target.Shared) { flyout.Hide(); MoveTo(target); return; }
            // Coffre partagé : confirmation dans le panneau, sans boîte de dialogue.
            var confirm = new StackPanel { Spacing = 12, Width = 340, Padding = new Thickness(4, 2, 4, 4) };
            confirm.Children.Add(new TextBlock { Text = T("Déplacer vers « {0} » ?", target.Name), FontSize = Theme.BodyLarge, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            confirm.Children.Add(Ui.Text(T("Les membres de ce coffre partagé pourront voir « {0} ».", it.Title), Theme.Body, muted: true));
            var yes = Ui.Button(T("Déplacer"), () => { flyout.Hide(); MoveTo(target); }, accent: true);
            var no = Ui.Button(T("Annuler"), () => flyout.Hide());
            var buttons = Ui.H(8, yes, no); buttons.HorizontalAlignment = HorizontalAlignment.Right;
            confirm.Children.Add(buttons);
            holder.Content = confirm;
            yes.Focus(FocusState.Programmatic);
        }, () => flyout.Hide());
        picker.Width = 360; picker.Padding = new Thickness(4, 2, 0, 4);
        holder.Content = picker;
        search.Loaded += (_, _) => search.Focus(FocusState.Programmatic);
        search.Focus(FocusState.Programmatic);
    }

    /// <summary>Déplace l'élément vers <paramref name="target"/>, avec « Annuler » dans la notification.</summary>
    private async void MoveTo(VaultView target)
    {
        if (_host.Session == null) return;
        var it = _it;
        try
        {
            var from = it.VaultId; var id = it.Id;
            var c = it.Clone(); c.VaultId = target.Id; await _host.VaultAsync(() => S.Upsert(c));
            _host.NotifyUndo(T("« {0} » déplacé vers {1}.", it.Title, target.Name), () => _host.Run(UndoMoveAsync(id, from)));
        }
        catch (Exception e) when (e is VaultException or ObjectDisposedException || SaveErrors.IsFileProblem(e)) { Diagnostics.Log("Déplacer : " + e.Message); _host.NotifyError(SaveErrors.Explain(e)); }
    }

    private async Task UndoMoveAsync(string id, string from)
    {
        if (_host.Session is not { } s2 || s2.Items.FirstOrDefault(x => x.Id == id) is not { } now || !s2.CanEdit(from)) return;
        var back = now.Clone(); back.VaultId = from; await _host.VaultAsync(() => s2.Upsert(back)); _shell.OpenItem(id);
    }

    private static async Task Then(Task work, Action next) { await work; next(); }

    private async Task RestoreAsync(string id)
    {
        var at = _shell.PlaceOf(id);
        await _host.VaultAsync(() => S.Restore(id));
        _shell.AfterRemoval(at);
    }

    private async Task DuplicateAsync(VaultItem c)
    {
        await _host.VaultAsync(() => S.Upsert(c));
        _shell.OpenItem(c.Id);
        _host.Notify(T("Copie créée."));
    }

    private async Task ArchiveAsync(bool archived)
    {
        var id = _it.Id;
        var at = _shell.PlaceOf(id);
        await _host.VaultAsync(() => S.Archive(id, archived));
        _shell.AfterRemoval(at);
        if (archived) _host.NotifyUndo(T("« {0} » est archivé.", _it.Title), () => _host.Run(UndoArchiveAsync(id)));
    }

#if CAPTURES
    internal Task CaptureArchiveAsync() => ArchiveAsync(true);
#endif

    private async Task UndoArchiveAsync(string id)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.Archive(id, false));
        _shell.OpenItem(id);
    }

    private async Task TrashAsync()
    {
        var id = _it.Id;
        var title = _it.Title;
        var at = _shell.PlaceOf(id);
        await _host.VaultAsync(() => S.Trash(id));
        _shell.AfterRemoval(at);
        _host.NotifyUndo(T("« {0} » est dans la corbeille.", title), () => _host.Run(UndoTrashAsync(id)));
    }

    private async Task UndoTrashAsync(string id)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.Restore(id));
        _shell.OpenItem(id);
    }

    private async Task IgnoreAlertAsync(string id, string kind, bool ignored)
    {
        if (_host.Session is not { } s) return;
        await _host.VaultAsync(() => s.SetAlertIgnored(id, kind, ignored));
        _shell.InvalidateReport();
        _shell.OpenItem(id);
    }

    /// <summary>Ouvre ou referme la pilule des options (bouton « Options », et captures d'écran).</summary>
    internal Action? ToggleOptions { get; private set; }

    /// <summary>
    /// « Options » (1.0.0) : remplace le menu « ⋯ ». Un clic fait sortir une pilule du bouton, sur la barre de la fiche
    /// (1.0.1) : la fiche ne bouge pas. Un deuxième clic sur « Options », ou Échap, la referme.
    /// </summary>
    private Button? Options(bool canEdit)
    {
        var probe = new ActionList(); FillOptions(probe, canEdit);
        if (probe.Count == 0) return null;
        var b = new Button
        {
            Content = new TextBlock { Text = T("Options"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center },
            Height = 32, MinHeight = 32, Padding = new Thickness(14, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink2);
        AutomationProperties.SetName(b, T("Options"));
        var menu = ActionList.Floating(m => { AutomationProperties.SetName(m, T("Options")); FillOptions(m, canEdit); }, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight);
        b.Flyout = menu;
        ToggleOptions = () => { if (menu.IsOpen) menu.Hide(); else if (b.XamlRoot != null) menu.ShowAt(b); };
        return b;
    }

    private void FillOptions(ActionList pill, bool canEdit)
    {
        if (_host.Session == null) return;
        if (canEdit && _it.Pending == null && _it.Field("password").Length > 0) pill.Add(T("Changer le mot de passe"), "\uE8D7", () => _shell.ChangePasswordGuided(_it.Id));
        if (S.Policy.AllowSecureSend) pill.Add(T("Envoi sécurisé…"), "\uE724", () => _host.Run(SendAsync()));
        var shares = ShareFlows.ItemActions(_host, _shell, _it);
        if (shares.Count == 1) pill.Add(shares[0].Label, "\uE716", shares[0].Run);
        else if (shares.Count > 1)
        {
            // Plusieurs coffres partagés possibles : le choix se fait dans une petite liste.
            var menu = new MenuFlyout();
            foreach (var (label, run) in shares)
            {
                var m = new MenuFlyoutItem { Text = label };
                m.Click += (_, _) => { ToggleOptions?.Invoke(); run(); };
                menu.Items.Add(m);
            }
            pill.Add(T("Partager"), "\uE716", () => { }, menu: menu);
        }
        if (canEdit)
        {
            pill.Add(T("Ajouter un fichier…"), "\uE723", () => _host.Run(AddFileAsync())); // sur tout élément, pas seulement les documents (0.1.5)
            pill.Add(T("Dupliquer"), "\uE8C8", () =>
            {
                var c = _it.Clone(); c.Id = Asukey.Core.Crypto.Enc.Id(); c.Title = T("{0} (copie)", _it.Title); c.History.Clear(); c.Pending = null; c.Versions = null; c.Conflicts = null; c.Attachments = null; c.Passkeys = null; c.Created = 0;
                _host.Run(DuplicateAsync(c));
            });
            if (_it.Archived == true) pill.Add(T("Désarchiver"), "\uE7B8", () => _host.Run(ArchiveAsync(false)));
            else pill.Add(T("Archiver"), "\uE7B8", () => _host.Run(ArchiveAsync(true)));
            pill.Add(T("Mettre à la corbeille"), "\uE74D", () => _host.Run(TrashAsync()), danger: true);
        }
    }

    /* ---------- Aperçu des pièces jointes (0.0.7) ---------- */
    private static readonly string[] ImageExt = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];
    private static readonly string[] TextExt = [".txt", ".md", ".csv", ".json", ".log", ".xml", ".ini", ".conf", ".yml", ".yaml", ".pem", ".pub", ".env"];

    private static bool CanPreview(string name, long size)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return (ImageExt.Contains(ext) && size <= 20 * 1024 * 1024) || (TextExt.Contains(ext) && size <= 1024 * 1024);
    }

    private async Task PreviewAsync(AttachmentRef a)
    {
        byte[] data;
        try { data = S.ReadAttachment(_it.Id, a.Id); }
        catch (Exception e) when (e is VaultException || SaveErrors.IsFileProblem(e)) { await Dialogs.ErrorAsync(SaveErrors.Explain(e)); return; }
        S.LogAccess("attachment_view", _it, a.Name);
        FrameworkElement view;
        if (ImageExt.Contains(Path.GetExtension(a.Name).ToLowerInvariant()))
        {
            var bmp = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
            using (var ms = new Windows.Storage.Streams.InMemoryRandomAccessStream())
            {
                await ms.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(data));
                ms.Seek(0);
                await bmp.SetSourceAsync(ms);
            }
            view = new Image { Source = bmp, Stretch = Stretch.Uniform, MaxHeight = 520, MaxWidth = 720 };
        }
        else
        {
            var text = System.Text.Encoding.UTF8.GetString(data);
            view = new ScrollViewer
            {
                MaxHeight = 520, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock { Text = text, FontFamily = Theme.Mono, FontSize = Theme.Caption, IsTextSelectionEnabled = true },
            };
        }
        System.Security.Cryptography.CryptographicOperations.ZeroMemory(data);
        var d = new ContentDialog { Title = a.Name, Content = view, CloseButtonText = T("Fermer") };
        d.Resources["ContentDialogMaxWidth"] = Theme.DialogLarge;
        await Dialogs.ShowAsync(d);
    }

    private async Task SendAsync()
    {
        var days = new ComboBox { Header = T("Disponible pendant") };
        days.Items.Add(T("1 heure")); days.Items.Add(T("1 jour")); days.Items.Add(T("7 jours")); days.Items.Add(T("30 jours")); days.SelectedIndex = 2;
        var recipients = new TextBox
        {
            Header = T("Destinataires (facultatif)"), PlaceholderText = T("Marie, Paul…"),
            Description = T("Un code par personne. L'historique indique qui a reçu quoi."),
        };
        var include = Ui.V(4);
        var boxes = new List<(CheckBox Box, SendField Field)>();
        foreach (var d in FieldDefs.For(_it.Category))
            if (_it.Field(d.Key) is { Length: > 0 } v && d.Kind != FieldKind.Totp) boxes.Add((new CheckBox { Content = d.Label, IsChecked = true }, new SendField(d.Label, v, FieldDefs.IsSecret(d))));
        foreach (var c in _it.Custom.Where(c => c.Value.Length > 0 && c.Type != "totp")) boxes.Add((new CheckBox { Content = c.Label, IsChecked = true }, new SendField(c.Label, c.Value, c.Type == "secret")));
        foreach (var (b, _) in boxes) include.Children.Add(b);
        var notes = new CheckBox { Content = T("Inclure les notes"), IsChecked = false, Visibility = _it.Notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        var d2 = new ContentDialog
        {
            Title = T("Envoi sécurisé"),
            Content = Ui.DialogScroll(Ui.V(12, Ui.Text(T("asukey crée une page web chiffrée à envoyer. Transmets ensuite le code de déchiffrement par un autre moyen (SMS, appel).")), include, notes, recipients, days)),
            PrimaryButtonText = T("Créer la page"), CloseButtonText = T("Annuler"),
        };
        if (await Dialogs.ShowAsync(d2) != ContentDialogResult.Primary) return;
        var file = await Ui.PickSaveAsync(T("Envoi sécurisé - {0}", _it.Title), "HTML", ".html");
        if (file == null) return;
        if (_host.Session is not { } session) return;
        var validity = days.SelectedIndex switch { 0 => TimeSpan.FromHours(1), 1 => TimeSpan.FromDays(1), 3 => TimeSpan.FromDays(30), _ => TimeSpan.FromDays(7) };
        var names = recipients.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var pkg = SecureSend.Create(_it.Title, boxes.Where(x => x.Box.IsChecked == true).Select(x => x.Field).ToList(), notes.IsChecked == true ? _it.Notes : "", validity, session.Data.Profile?.FullName ?? "", names);
        await File.WriteAllTextAsync(file, pkg.Html);
        await _host.VaultAsync(() => session.RecordSend(_it, pkg.Codes.Keys.ToList(), pkg.Expires, file));
        var codes = Ui.V(10);
        foreach (var (who, c) in pkg.Codes)
        {
            var line = new Grid { ColumnSpacing = 12 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = Ui.V(0);
            if (who.Length > 0) left.Children.Add(Ui.Text(who, 13, bold: true));
            left.Children.Add(new TextBlock { Text = c, FontFamily = Theme.Mono, FontSize = who.Length > 0 ? 17 : 22, IsTextSelectionEnabled = true });
            line.Children.Add(left);
            var copy = Ui.IconButton("", T("Copier le code"), () => _host.Copy(c));
            Grid.SetColumn(copy, 1); line.Children.Add(copy);
            codes.Children.Add(line);
        }
        await Dialogs.ShowAsync(new ContentDialog
        {
            Title = T("Page créée"),
            Content = Ui.DialogScroll(Ui.V(12, Ui.Text(pkg.Codes.Count > 1
                        ? T("Envoie le fichier {0} à chacun, puis transmets à chaque personne son propre code par un autre moyen :", Path.GetFileName(file))
                        : T("Envoie le fichier {0}, puis transmets ce code par un autre moyen :", Path.GetFileName(file))), codes,
                    Ui.Text(T("L'expiration est vérifiée sur l'ordinateur du destinataire."), 12, muted: true)), 520),
            CloseButtonText = T("Fermer"),
        });
    }

    /* ---------------- Lignes de champs ---------------- */
    private static Grid RowShell(UIElement content)
    {
        var g = new Grid
        {
            // Le survol déborde de 12 px de chaque côté : au repos, le texte reste aligné avec le titre.
            Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(-12, 0, -12, 0), ColumnSpacing = 10, MinHeight = 62, CornerRadius = Theme.RadiusControl, Background = Theme.Transparent,
        };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (content is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(content);
        return g;
    }

    /// <summary>Une clé d'accès se repère d'un coup d'œil (1.0.1) : un dégradé rose puis violet arrive sous sa ligne, depuis la droite.</summary>
    private static Grid PasskeyGlow(Grid row)
    {
        var glow = new Border { Background = Theme.PasskeyGlow, CornerRadius = Theme.RadiusControl, Margin = row.Margin, IsHitTestVisible = false };
        return new Grid { Children = { glow, row } };
    }

    private static TextBlock FieldLabel(string text) => new() { Text = text, FontSize = Theme.Caption, Foreground = Theme.Muted };

    /// <summary>
    /// Survol d'un champ (0.2.0) : la ligne se teinte, « Copier » apparaît à droite avec les autres
    /// actions en icônes (gros caractères, ouvrir le site…). Un clic n'importe où sur la ligne copie.
    /// Au clavier : Tab arrive sur la ligne (même teinte, contour de focus), Entrée ou Espace copie, Tab suivant va
    /// aux icônes. Sans <paramref name="copy"/> (passkey), la ligne ne garde que les icônes.
    /// <paramref name="always"/> (robustesse, œil, secondes du code) reste affiché à droite (1.0.0).
    /// </summary>
    private void HoverCopy(Grid row, string name, Action? copy, FrameworkElement? always, (string Label, string Glyph, Action Run)[] extras, string? pin = null, bool keepCopy = false)
    {
        var copyText = new TextBlock { Text = T("Copier"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.Medium, Foreground = Theme.AccentText, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        if (copy == null) copyText.Visibility = Visibility.Collapsed;
        Action copyAndConfirm = () => copy?.Invoke(); // remplacé plus bas par la version qui confirme sur place
        if (pin != null && copy != null) _copies[pin] = () => copyAndConfirm();
        var more = Ui.H(2);
        foreach (var (label, glyph, run) in extras)
        {
            var icon = Ui.IconButton(glyph, label, run, Theme.Ink2);
            icon.Tapped += (_, e) => e.Handled = true; // jamais de copie depuis une icône
            AutomationProperties.SetName(icon, $"{label} · {name}");
            more.Children.Add(icon);
        }
        // Épingler à l'accueil (1.0.1) : le champ s'y copie d'un clic.
        if (pin != null && _it.IsActive)
        {
            Button toggle = null!;
            void Draw()
            {
                var on = _host.Settings.Home.IsPinned(_it.Id, pin);
                var label = on ? T("Retirer de l'accueil") : T("Épingler à l'accueil");
                toggle.Content = Ui.Icon(on ? "\uE020" : "\uE718", 16);
                AutomationProperties.SetName(toggle, $"{label} · {name}"); ToolTipService.SetToolTip(toggle, label);
            }
            toggle = Ui.IconButton("\uE718", "", () =>
            {
                var on = _host.Settings.Home.TogglePin(_it.Id, pin);
                _host.SaveSettings(); Draw();
                _host.Notify(on ? T("Épinglé à l'accueil.") : T("Retiré de l'accueil."));
            }, Theme.Ink2);
            toggle.Tapped += (_, e) => e.Handled = true;
            Draw();
            more.Children.Insert(0, toggle);
        }

        // Accès clavier : un bouton sans apparence sous toute la ligne. Il ne reçoit pas la souris (le clic sur la
        // ligne copie déjà), seulement le focus : Entrée ou Espace copie.
        Button? key = null;
        if (copy != null)
        {
            key = new Button
            {
                Background = Theme.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, CornerRadius = Theme.RadiusControl,
                Margin = new Thickness(-row.Padding.Left, -row.Padding.Top, -row.Padding.Right, -row.Padding.Bottom), UseSystemFocusVisuals = true,
            };
            Grid.SetColumnSpan(key, 3);
            key.Click += (_, _) => copyAndConfirm();
            AutomationProperties.SetName(key, T("Copier {0}", name));
            row.Children.Insert(0, key); // sous le contenu, et avant les icônes dans l'ordre de tabulation
        }

        copyText.Opacity = keepCopy ? 1 : 0;
        var hoverIcons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0, Children = { more } };
        var right = Ui.H(4, copyText, hoverIcons);
        // La copie faite, une coche et un anneau restent là jusqu'à l'effacement du presse-papiers, souris partie ou non (1.0.1).
        var mark = new CopyMark(_host, null, Theme.Good, Theme.Good) { VerticalAlignment = VerticalAlignment.Center };
        var middle = Ui.H(6, right, mark);
        Grid.SetColumn(middle, 1); row.Children.Add(middle);
        // Fiche étroite : les icônes et l'indicateur suffisent, « Copier » prendrait la place de la valeur (un clic copie toujours).
        // Sur une connexion, « Copier » reste visible pour l'identifiant, le mot de passe et le code 2FA.
        if (!keepCopy && copy != null && always != null && more.Children.Count > 1) row.SizeChanged += (_, e) => copyText.Visibility = e.NewSize.Width < 520 ? Visibility.Collapsed : Visibility.Visible;
        // Indicateur (robustesse, œil, secondes, icône de clé d'accès), calé à droite et toujours visible.
        if (always != null) { Grid.SetColumn(always, 2); always.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(always); }

        // Souris sur le champ : le champ se teinte et « Copier » apparaît ; sur une icône : seulement l'icône.
        bool over = false, focused = false;
        // Teinte et « Copier » passent en fondu court (0.4.2) au lieu d'apparaître d'un coup.
        Motion.SoftBackground(row); Motion.SoftOpacity(hoverIcons); if (!keepCopy) Motion.SoftOpacity(copyText);
        void Tint(bool on) => row.Background = on ? Theme.Hover : Theme.Transparent;
        void Show(bool on)
        {
            hoverIcons.Opacity = on ? 1 : 0;
            copyText.Opacity = keepCopy || on ? 1 : 0;
            if (!on) Tint(false);
        }
        void Settle() { if (!over && !focused) Show(false); }
        bool OnIcon(RoutedEventArgs e) => IsInside(e.OriginalSource as DependencyObject, more);
        void Track(RoutedEventArgs e) => Tint(!OnIcon(e));
        row.PointerEntered += (_, e) => { over = true; Show(true); Track(e); };
        row.PointerMoved += (_, e) => Track(e);
        row.PointerExited += (_, _) => { over = false; Settle(); };
        more.GotFocus += (_, _) => { focused = true; Show(true); };
        more.LostFocus += (_, _) => { focused = false; Settle(); };
        if (key != null)
        {
            key.GotFocus += (_, _) => { focused = true; Show(true); Tint(true); };
            key.LostFocus += (_, _) => { focused = false; if (!over) Tint(false); Settle(); };
        }
        row.Tapped += (_, e) =>
        {
            if (copy == null || e.Handled || OnIcon(e)) return;
            e.Handled = true;
            copyAndConfirm(); // la notification en bas de la fenêtre dit aussi ce qui a été copié
        };

        // Copie confirmée sur place (0.3.0) : « Copier » devient « Copié » en vert pendant 1,5 s, sans quitter le champ
        // des yeux ; seulement si la copie a vraiment eu lieu (presse-papiers libre, code présent).
        Microsoft.UI.Dispatching.DispatcherQueueTimer? confirmTimer = null;
        copyAndConfirm = () =>
        {
            var before = _host.CopyCount;
            copy?.Invoke();
            if (_host.CopyCount == before) return;
            copyText.Text = T("Copié"); copyText.Foreground = Theme.Good; mark.Done();
            Show(true);
            confirmTimer?.Stop();
            confirmTimer = row.DispatcherQueue.CreateTimer();
            confirmTimer.Interval = TimeSpan.FromMilliseconds(1500);
            confirmTimer.IsRepeating = false;
            confirmTimer.Tick += (_, _) => { copyText.Text = T("Copier"); copyText.Foreground = Theme.AccentText; Settle(); };
            confirmTimer.Start();
        };
    }

    private static bool IsInside(DependencyObject? d, DependencyObject ancestor)
    {
        for (; d != null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d)) if (ReferenceEquals(d, ancestor)) return true;
        return false;
    }

    /// <summary>Actions à droite d'une ligne : invisibles jusqu'au survol (ou au focus clavier).</summary>
    private static void AddRight(Grid row, FrameworkElement e, FrameworkElement? always = null)
    {
        Grid.SetColumn(e, 2); e.VerticalAlignment = VerticalAlignment.Center;
        e.Opacity = 0;
        Motion.SoftOpacity(e); Motion.SoftBackground(row); // fondu court au survol (0.4.2)
        row.PointerEntered += (_, _) => { e.Opacity = 1; row.Background = Theme.Hover; };
        row.PointerExited += (_, _) => { e.Opacity = 0; row.Background = Theme.Transparent; };
        e.GotFocus += (_, _) => e.Opacity = 1;
        e.LostFocus += (_, _) => e.Opacity = 0;
        row.Children.Add(e);
        if (always != null) { Grid.SetColumn(always, 1); always.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(always); }
    }

    /// <summary>
    /// Robustesse à droite du mot de passe : pastille teintée avec le niveau (« Excellent ») et une jauge de quatre
    /// traits pleins, comme sur l'écran de démarrage.
    /// </summary>
    private static Border StrengthBadge(string pw)
    {
        var s = Strength.Evaluate(pw);
        var ink = s.Score <= 1 ? Theme.Bad : s.Score == 2 ? Theme.Warn : Theme.Good;
        var fill = s.Score <= 1 ? Theme.BadFill : s.Score == 2 ? Theme.WarnFill : Theme.GoodFill;
        var gauge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var lit = Math.Clamp(s.Score, 1, 4);
        for (var i = 0; i < 4; i++)
            gauge.Children.Add(new Border { Width = 11, Height = 4, CornerRadius = new CornerRadius(2), Background = i < lit ? fill : Theme.Soft(Theme.Ink, Theme.Dark ? (byte)0x40 : (byte)0x2A) });
        var label = new TextBlock { Text = T(s.Label), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, TextLineBounds = TextLineBounds.Tight };
        var badge = new Border
        {
            Child = Ui.H(8, label, gauge), Padding = new Thickness(10, 4, 10, 4), CornerRadius = Theme.Pill(24), VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.HighContrast ? Theme.Transparent : Theme.Soft(fill, Theme.Dark ? (byte)0x33 : (byte)0x1F),
            BorderBrush = Theme.Ink, BorderThickness = new Thickness(Theme.HighContrast ? 1 : 0),
        };
        ToolTipService.SetToolTip(badge, $"{s.Bits} bits · {Strength.CrackTime(s.Bits)}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(badge, T(s.Label));
        return badge;
    }

    /// <summary>Mot de passe en couleurs : chiffres en bleu, symboles en orange (lisibilité).</summary>
    private static void Colorize(TextBlock tb, string value)
    {
        tb.Inlines.Clear();
        foreach (var ch in value)
        {
            var run = new Microsoft.UI.Xaml.Documents.Run { Text = ch.ToString() };
            if (char.IsDigit(ch)) run.Foreground = Theme.AccentText;
            else if (!char.IsLetter(ch)) run.Foreground = new SolidColorBrush(Theme.Dark ? Theme.Parse("#ff9d61") : Theme.Parse("#c2410c"));
            tb.Inlines.Add(run);
        }
    }

    private Grid Row(string label, string value, bool secret, bool url, string what, bool monospace = false, bool strength = false, string? pin = null, bool keepCopy = false)
    {
        const string Mask = "●●●●●●●●●●";
        var val = new TextBlock { Text = secret ? Mask : value, TextWrapping = TextWrapping.Wrap, FontSize = secret ? 10 : 16, CharacterSpacing = secret ? 160 : 0, Foreground = Theme.Ink, Margin = new Thickness(0, 2, 0, 0) };
        if (monospace && !secret) val.FontFamily = Theme.Mono;
        var fieldLabel = FieldLabel(label);
        var row = RowShell(Ui.V(0, fieldLabel, val));
        var shown = false;
        // Œil toujours visible (1.0.0).
        Button? eye = null;
        void Toggle()
        {
            shown = !shown;
            if (eye != null)
            {
                eye.Content = Ui.Icon(shown ? "\uED1A" : "\uE7B3", 16);
                var action = shown ? T("Masquer") : T("Révéler");
                AutomationProperties.SetName(eye, $"{action} · {label}"); ToolTipService.SetToolTip(eye, action);
            }
            if (shown) { val.FontFamily = Theme.Mono; val.FontSize = 16; val.CharacterSpacing = 0; if (what is "password" or "history") Colorize(val, value); else val.Text = value; }
            else { val.FontFamily = Theme.Text; val.FontSize = 10; val.CharacterSpacing = 160; val.Text = Mask; }
            if (shown) S.LogAccess("reveal", _it, what);
        }
        void Copy() => _host.Copy(value, _it, what, label);
        var end = Ui.H(8);
        if (strength) end.Children.Add(StrengthBadge(value));
        if (secret)
        {
            eye = Ui.IconButton("\uE7B3", T("Révéler"), Toggle, Theme.Ink2);
            AutomationProperties.SetName(eye, $"{T("Révéler")} · {label}");
            eye.Tapped += (_, e) => e.Handled = true; // jamais de copie depuis l'œil
            end.Children.Add(eye);
        }
        // Révéler est déjà l'œil : pas de deuxième entrée.
        HoverCopy(row, label, Copy, end.Children.Count > 0 ? end : null, value.Length > 64 || what is "privateKey" or "history" ? [] :
            [(T("Afficher en gros caractères"), "\uE8A3", () => { S.LogAccess("large_type", _it, what); LargeTypeWindow.Show(_host, $"{_it.Title} · {label}", value); })], pin, keepCopy);
        return row;
    }

    /// <summary>Adresse web : adresse avec le nom de domaine mis en valeur, ouverture d'un clic.</summary>
    private Grid WebsiteRow(string label, string value, string pin)
    {
        var full = value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
        var tb = new TextBlock { FontSize = 16, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        if (Uri.TryCreate(full, UriKind.Absolute, out var u) && u.Scheme is "https" or "http")
        {
            var i = value.IndexOf(u.Host, StringComparison.OrdinalIgnoreCase);
            if (i >= 0)
            {
                tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = value[..i] });
                tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = value.Substring(i, u.Host.Length), Foreground = Theme.AccentText });
                tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = value[(i + u.Host.Length)..] });
            }
            else tb.Text = value;
        }
        else tb.Text = value;
        var fieldLabel = FieldLabel(label);
        var row = RowShell(Ui.V(0, fieldLabel, tb));
        void Copy() => _host.Copy(value, _it, "url", label);
        HoverCopy(row, label, Copy, null, u?.Scheme is "https" or "http" ? [(T("Ouvrir le site"), "\uE8A7", () => _ = Windows.System.Launcher.LaunchUriAsync(u))] : [], pin);
        return row;
    }

    private Grid TotpRow(string label, string raw, Action<DispatcherTimerSlim> register, string pin)
    {
        var code = new RollText(() => new TextBlock { FontSize = 16, Foreground = Theme.Ink }) { Margin = new Thickness(0, 2, 0, 0) };
        var seconds = new TextBlock { FontSize = Theme.Caption + 1, Foreground = Theme.Muted, MinWidth = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(seconds, FontNumeralAlignment.Tabular);
        var row = RowShell(Ui.V(0, FieldLabel(label), code));
        string current = "";
        void Update()
        {
            try
            {
                var (c, left) = Totp.Generate(raw);
                current = c;
                code.Text = c.Length == 6 ? c[..3] + " " + c[3..] : c;
                seconds.Text = T("{0} s", left);
                seconds.Foreground = left <= 5 ? Theme.Bad : Theme.Muted; // bientôt remplacé
                AutomationProperties.SetName(seconds, T("{0} secondes restantes", left));
            }
            catch (FormatException) { code.Text = T("Clé 2FA invalide"); seconds.Visibility = Visibility.Collapsed; }
        }
        Update();
        register(new DispatcherTimerSlim(DispatcherQueue, TimeSpan.FromSeconds(1), Update));
        HoverCopy(row, label, () => { if (current.Length > 0) _host.Copy(current, _it, "totp"); }, seconds, [], pin, keepCopy: _it.Category == Categories.Login);
        return row;
    }

    private static string FormatSize(long b) => b < 1024 ? $"{b} o" : b < 1024 * 1024 ? $"{b / 1024.0:0.#} Ko" : $"{b / 1048576.0:0.#} Mo";

    private static string MimeOf(string ext) => ext.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".txt" => "text/plain", ".zip" => "application/zip",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document", _ => "application/octet-stream",
    };
}
