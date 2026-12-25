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
/// Fiche d'un élément : barre d'actions, grande tuile, champs dans une carte
/// (actions au survol), code 2FA en direct, passkeys, pièces jointes, historique.
/// </summary>
public sealed class ItemDetail : Grid
{
    private readonly AppHost _host;
    private readonly VaultItem _it;
    private readonly ShellView _shell;
    private VaultSession S => _host.Session!;

    public ItemDetail(AppHost host, VaultItem it, ShellView shell, Action<DispatcherTimerSlim> registerTimer)
    {
        _host = host; _it = it; _shell = shell;
        var canEdit = S.CanEdit(it.VaultId);
        var vault = S.Vaults.FirstOrDefault(v => v.Id == it.VaultId);
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        /* ---------- Barre de la fiche : propriétaire | coffre ▾ ........ Modifier ⋮ ---------- */
        var bar = new Grid { Padding = new Thickness(24, 0, 16, 0), Height = Theme.HeaderHeight, ColumnSpacing = 6 }; // même hauteur que l'en-tête de la liste : contenus alignés
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        /* Emplacement (0.3.1) : propriétaire et coffre dans une seule étiquette, aux coins des autres boutons de la barre
           (4 px). Un clic ouvre le panneau « Emplacement » : qui possède l'élément, son coffre, « Déplacer » et qui y a accès. */
        var profile = S.Data.Profile;
        var foreign = vault?.Shared == true && !vault.IsOwner;
        var ownerName = foreign ? vault!.OwnerName ?? "" : profile?.FullName is { Length: > 0 } n ? n : Environment.UserName;
        var ownerPhoto = foreign ? null : profile?.Photo;
        var targets = S.Vaults.Where(v => v.Id != it.VaultId && S.CanEdit(v.Id)).ToList();
        var canMove = canEdit && it.DeletedAt == null && targets.Count > 0;
        var sep = new Border { Width = 1, Height = 16, Background = Theme.Line2, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        var place = new Button
        {
            Content = Ui.H(8, Ui.Avatar(ownerName, ownerPhoto, 20), Ui.Text(ownerName, Theme.Body, wrap: false), sep, Ui.VaultTile(vault, 20), Ui.Text(vault?.Name ?? "", Theme.Body, wrap: false), Ui.Icon("\uE70D", 10, Theme.Ink2)),
            MinHeight = 32, Padding = new Thickness(8, 4, 10, 4), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
        };
        // Sans fond au repos (0.3.1) : seul le survol marque l'étiquette, comme « Envoi sécurisé » à droite.
        Ui.Paint(place, Theme.Transparent, Theme.Hover, Theme.Ink);
        AutomationProperties.SetName(place, T("Emplacement : {0}, coffre {1}", ownerName, vault?.Name ?? ""));
        ToolTipService.SetToolTip(place, T("Emplacement"));
        place.Flyout = PlaceFlyout(vault, ownerName, ownerPhoto, canMove);
        var crumb = Ui.H(8, place);
        if (!canEdit) crumb.Children.Add(Ui.Chip(T("Lecture seule"), glyph: "\uE7B3"));
        crumb.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(crumb);
        var actions = Ui.H(4);
        if (it.DeletedAt == null)
        {
            // « Envoi sécurisé » (pas « Partager ») : évite la confusion avec le partage de coffre (sidebar Partage).
            if (S.Policy.AllowSecureSend) actions.Children.Add(Ui.Subtle(T("Envoi sécurisé"), () => _ = SendAsync(), "\uE72D"));
            if (canEdit) actions.Children.Add(Ui.Subtle(T("Modifier"), () => _ = _shell.EditAsync(it), "\uE70F")); // discret comme « Envoi sécurisé » (0.3.1)
            actions.Children.Add(MoreButton(canEdit));
        }
        else if (canEdit)
        {
            actions.Children.Add(Ui.Button(T("Restaurer"), () => _ = RestoreAsync(it.Id), accent: true, glyph: ""));
            actions.Children.Add(Ui.Button(T("Supprimer définitivement"), async () =>
            {
                if (!await Dialogs.ConfirmAsync(null, T("Supprimer définitivement ?"), T("« {0} » et ses pièces jointes seront supprimés définitivement.", it.Title), T("Supprimer"), destructive: true)) return;
                if (_host.Session is not { } s) return;
                await _host.VaultAsync(() => s.Purge(it.Id)); _shell.AfterRemoval();
            }, glyph: "", danger: true));
        }
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1); bar.Children.Add(actions);
        Children.Add(bar);

        /* ---------- Corps ---------- */
        var body = new StackPanel { Spacing = 16, MaxWidth = 760, Padding = new Thickness(16, 10, 16, 48), HorizontalAlignment = HorizontalAlignment.Stretch };
        var scroll = new ScrollViewer { Content = new Grid { Children = { body } } };
        Grid.SetRow(scroll, 1); Children.Add(SlimScroll.Wrap(scroll));

        // Grande icône (avec étoile si favori) et titre
        var hero = new Grid { ColumnSpacing = 18, Margin = new Thickness(16, 8, 0, 2) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = ShellView.ItemIcon(it, 64); // grande icône (0.3.1), à l'échelle du titre
        if (canEdit && it.DeletedAt == null)
        {
            var favButton = new Button { Content = icon, Padding = new Thickness(0), BorderThickness = new Thickness(0), CornerRadius = Theme.RadiusCard };
            Ui.Paint(favButton, Theme.Transparent, Theme.Transparent, Theme.Ink);
            favButton.Click += (_, _) => _ = _host.VaultAsync(() => S.SetFavorite(it.Id, !it.Fav));
            var favName = it.Fav ? T("Retirer des favoris") : T("Ajouter aux favoris");
            AutomationProperties.SetName(favButton, favName); ToolTipService.SetToolTip(favButton, favName);
            hero.Children.Add(favButton);
        }
        else hero.Children.Add(icon);
        var title = Ui.Heading(it.Title, 28); title.IsTextSelectionEnabled = true; title.VerticalAlignment = VerticalAlignment.Center;
        var titles = Ui.V(6, title);
        if (it.Tags.Count > 0) { var tagRow = Ui.H(6); foreach (var t in it.Tags.Take(6)) tagRow.Children.Add(Ui.Chip(t, Theme.Tag, Theme.Soft(Theme.Tag, 0x1E))); titles.Children.Add(tagRow); }
        titles.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(titles, 1); hero.Children.Add(titles);
        body.Children.Add(hero);

        // Alertes Watchtower
        // « 2FA disponible » n'est plus une alerte ici (0.3.1) : le bloc « Sécurité de connexion » le montre.
        var issues = _shell.CurrentReport()?.IssuesFor(it.Id).Where(x => x != "twofa").ToList() ?? [];
        if (issues.Count > 0)
            body.Children.Add(Ui.Banner(string.Join(" · ", issues.Select(x => x == "expiring" && Watchtower.ExpiryOf(it) is { } when
                    ? (when < DateTime.Today ? T("expiré le {0}", when.ToString("d MMMM yyyy", Culture)) : T("expire le {0}", when.ToString("d MMMM yyyy", Culture)))
                    : IssueLabel(x))), issues.Any(x => x is "breached" or "weak" or "reused") ? "bad" : "warn",
                canEdit && it.Pending == null && it.Field("password").Length > 0 ? Ui.Button(T("Changer"), () =>
                {
                    if (issues.Any(x => x is "breached" or "weak" or "reused" or "old")) _shell.ChangePasswordGuided(it.Id);
                    else _ = _shell.EditAsync(it);
                }) : null));

        // Changement de mot de passe commencé (0.4.4) : la fiche a encore l'ancien, on le dit tant que ce n'est pas confirmé.
        if (it.Pending != null && it.DeletedAt == null)
            body.Children.Add(Ui.Banner(T("Changement de mot de passe commencé. Cette fiche garde l'ancien jusqu'à ta confirmation."), "info",
                canEdit ? Ui.Button(T("Reprendre"), () => _shell.ChangePasswordGuided(it.Id)) : null));

        // Sécurité de connexion (0.3.1) : un seul bloc compact pour le mot de passe, la 2FA et la clé d'accès ; il remplace
        // les encadrés « Clé d'accès disponible » et la mention « 2FA disponible » du bandeau d'alertes.
        if (SignInSecurity(it, canEdit) is { } signIn) body.Children.Add(signIn);

        // Champs principaux dans une carte ; adresses web et champs personnalisés en dessous, sans cadre.
        var fields = new StackPanel();
        var defs = FieldDefs.For(it.Category).ToList();
        foreach (var (k, _) in it.Fields.Where(kv => defs.All(d => d.Key != kv.Key))) defs.Add(new FieldDef(k, k));
        var websites = new List<(string Label, string Value)>();
        foreach (var d in defs)
        {
            var v = it.Field(d.Key);
            if (v.Length == 0) continue;
            if (d.Kind == FieldKind.Url) { websites.Add((d.Label, v)); continue; }
            if (d.Kind == FieldKind.Totp) fields.Children.Add(TotpRow(T("mot de passe à usage unique"), v, registerTimer));
            else fields.Children.Add(Row(d.Label.ToLower(Culture), v, FieldDefs.IsSecret(d), false, d.Key,
                monospace: d.Key is "privateKey" or "publicKey" or "iban" or "number" or "credential" or "secret", strength: d.Key == "password"));
        }
        // Sites web sous la carte, sans cadre (0.3.1) : la carte garde les secrets (identifiant, mot de passe, code).
        foreach (var c in it.Custom.Where(c => c.Type == "url" && c.Value.Length > 0)) websites.Add((c.Label, c.Value));
        var sites = new StackPanel();
        foreach (var (label, value) in websites) sites.Children.Add(WebsiteRow(label.Trim().Length > 0 ? label.ToLower(Culture) : T("site web"), value)); // site sans libellé : « site web »
        foreach (var r in sites.Children.OfType<Grid>()) r.BorderThickness = new Thickness(0);
        // Passkeys (0.2.0) : dans la carte principale, sous l'identifiant, avec leur date de création, comme un champ.
        if (it.Passkeys is { Count: > 0 } pks)
        {
            var at = Math.Min(fields.Children.Count, new[] { "signin", "username", "email" }.Count(k => it.Field(k).Length > 0)); // après l'identifiant
            foreach (var p in pks)
            {
                var created = p.Created > 0 ? T("créée {0}", Moment(DateTimeOffset.FromUnixTimeMilliseconds(p.Created).ToLocalTime())) : T("Clé d'accès");
                var site = Watchtower.HostOf(it.Field("url"));
                var sub = site.Length > 0 && !site.EndsWith(p.RpId, StringComparison.OrdinalIgnoreCase) ? $"{created} · {p.RpId}" : created;
                var row = RowShell(Ui.V(0, FieldLabel(T("passkey")), Ui.Text(sub, 15)));
                var pkIcon = Ui.Icon("\uE8D7", 16, Theme.AccentText); // toujours visible ; la flèche le remplace au survol
                pkIcon.Margin = new Thickness(0, 0, 6, 0);
                ToolTipService.SetToolTip(pkIcon, p.UserName.Length > 0 ? T("Clé d'accès pour {0} sur {1}", p.UserName, p.RpId) : p.RpId);
                var pk = p;
                HoverCopy(row, T("passkey"), null, pkIcon, menu =>
                {
                    if (!canEdit) return;
                    menu.Items.Add(MenuItem(T("Supprimer la clé d'accès"), async () =>
                    {
                        if (!await Dialogs.ConfirmAsync(null, T("Supprimer la clé d'accès ?"), T("Tu ne pourras plus te connecter à {0} avec cette clé. Retire-la aussi dans les réglages du site.", pk.RpId), T("Supprimer"), true)) return;
                        if (_host.Session is not { } s) return;
                        var c = it.Clone(); c.Passkeys!.RemoveAll(x => x.Id == pk.Id); await _host.VaultAsync(() => s.Upsert(c));
                    }));
                });
                fields.Children.Insert(at++, row);
            }
        }
        if (fields.Children.Count > 0) { LastRow(fields); body.Children.Add(Ui.Card(fields, 0)); }
        // Texte des sites aligné sur celui de la carte (bordure de 1 px).
        if (sites.Children.Count > 0) { sites.Margin = new Thickness(1, 4, 0, 0); body.Children.Add(sites); }

        var custom = it.Custom.Where(c => c.Value.Length > 0 && c.Type != "url").ToList();
        if (custom.Count > 0)
        {
            var box = new StackPanel();
            foreach (var c in custom)
                box.Children.Add(c.Type == "totp" ? TotpRow(c.Label, c.Value, registerTimer) : Row(c.Label, c.Value, c.Type == "secret", false, "custom:" + c.Label));
            foreach (var r in box.Children.OfType<Grid>()) r.BorderThickness = new Thickness(0);
            body.Children.Add(Section(T("Détails"), box));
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
                if (CanPreview(a.Name, a.Size)) acts.Children.Add(Ui.IconButton("\uE7B3", T("Aperçu"), () => _ = PreviewAsync(a)));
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
                    await _host.VaultAsync(() => s.RemoveAttachment(it.Id, a.Id));
                }));
                AddRight(row, acts);
                box.Children.Add(row);
            }
            if (canEdit && it.DeletedAt == null)
            {
                var add = Ui.Subtle(T("Ajouter un fichier"), () => _ = AddFileAsync(), "");
                add.Margin = new Thickness(8);
                box.Children.Add(add);
            }
            body.Children.Add(Section(T("Pièces jointes"), Ui.Card(box, 0)));
        }

        // Notes
        if (it.Notes.Length > 0)
        {
            var notes = Ui.Text(it.Notes, Theme.Body, select: true); notes.LineHeight = 20;
            body.Children.Add(Section(T("Notes"), Ui.Card(notes, 16)));
        }

        // Anciens mots de passe
        if (it.History.Count > 0)
        {
            var hist = new StackPanel();
            foreach (var h in Enumerable.Reverse(it.History)) hist.Children.Add(Row(Ui.Date(h.T), h.V, true, false, "history", monospace: true));
            LastRow(hist);
            var exp = new Expander
            {
                Header = Ui.Text(T("Anciens mots de passe ({0})", it.History.Count), 13, bold: true, muted: true), Content = hist,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = Theme.RadiusCard,
            };
            body.Children.Add(exp);
        }

        // Qui a accès (0.0.7)
        if (vault != null && it.DeletedAt == null)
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
            var sends = S.Sends.Where(x => x.ItemId == it.Id).Reverse().Take(10).ToList();
            foreach (var x in sends)
            {
                var expired = x.Expires < Clock.Now();
                var to = x.Recipients.Count > 0 ? string.Join(", ", x.Recipients) : T("destinataire non nommé");
                var badge = new Border { Width = 30, Height = 30, CornerRadius = Theme.Tile(30), Background = Theme.Surface2, Child = Ui.Icon("\uE724", 14, Theme.Ink2) };
                who.Children.Add(RowShell(Ui.H(12, badge, Ui.V(0, Ui.Text(to, 14.5, wrap: false),
                    Ui.Text((expired ? T("Envoi sécurisé du {0} · expiré", Ui.Date(x.Created)) : T("Envoi sécurisé du {0} · lisible jusqu'au {1}", Ui.Date(x.Created), Ui.Date(x.Expires))), 12, muted: true)))));
            }
            LastRow(who);
            body.Children.Add(Section(T("Qui a accès"), Ui.Card(who, 0)));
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
                        await _host.VaultAsync(() => S.RestoreVersion(it.Id, idx)); _host.Notify(T("Version restaurée."));
                    }));
                }
                list.Children.Add(row);
            }
            LastRow(list);
            body.Children.Add(new Expander
            {
                Header = Ui.Text(T("Historique des modifications ({0})", versions.Count + 1), 13, bold: true, muted: true), Content = list,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = Theme.RadiusCard,
            });
        }

        // Pied : « › Dernière modification lundi 9 novembre 2026 à 20:11:03 », dépliable (création, auteur, mot de passe).
        var when = DateTimeOffset.FromUnixTimeMilliseconds(it.Updated).ToLocalTime();
        var details = Ui.V(2, Ui.Text(T("Créé le {0}", Ui.Date(it.Created)), 13, muted: true));
        if (it.By != null) details.Children.Add(Ui.Text(T("Modifié par {0}", it.By), 13, muted: true));
        if (it.Field("password").Length > 0 && it.PwChanged is { } pc) details.Children.Add(Ui.Text(T("Mot de passe changé le {0}", Ui.Date(pc)), 13, muted: true));
        details.Margin = new Thickness(34, 2, 0, 0); details.Visibility = Visibility.Collapsed;
        var chevron = Ui.Icon("", 11, Theme.Ink2);
        var lastMod = new Button
        {
            Content = Ui.H(12, chevron, new TextBlock { Text = T("Dernière modification {0}", Moment(when)), FontSize = Theme.Body, Foreground = Theme.Ink2 }),
            Padding = new Thickness(10, 6, 10, 6), CornerRadius = Theme.RadiusSmall, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left,
        };
        Ui.Paint(lastMod, Theme.Transparent, Theme.Hover, Theme.Ink2);
        lastMod.Click += (_, _) =>
        {
            var open = details.Visibility == Visibility.Collapsed;
            details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Glyph = open ? "" : "";
        };
        body.Children.Add(Ui.V(0, lastMod, details));
    }

    /// <summary>Titre de section au style Windows 11 (0.2.0) : « Qui a accès », « Pièces jointes »… sans capitales.</summary>
    // Titre de section en petites capitales (0.3.1), comme les mois de la liste : « DÉTAILS », « QUI A ACCÈS ».
    private static StackPanel Section(string title, UIElement content) => Ui.V(6,
        new TextBlock { Text = title.ToUpper(Culture), FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, CharacterSpacing = 40, Foreground = Theme.Ink, Margin = new Thickness(17, 20, 0, 4) }, content);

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

    /// <summary>La dernière ligne d'une carte n'a pas de séparateur.</summary>
    private static void LastRow(StackPanel p) { if (p.Children.Count > 0 && p.Children[^1] is Grid g) g.BorderThickness = new Thickness(0); }

    /// <summary>Le site accepte les clés d'accès (catalogue intégré ou liste publique) : page où en créer une, sinon le site.</summary>
    private static (bool Accepts, Uri? Go) PasskeyOffer(VaultItem it)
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
    /// « Sécurité de connexion » (0.4.1, piste « Parcours ») : un seul bloc par identifiant. En haut, le niveau et sa
    /// phrase ; en dessous, trois étapes reliées : mot de passe, 2FA, clé d'accès. Une étape configurée prend sa couleur
    /// (orange, jaune, vert) avec une coche ; une étape absente reste un cercle en pointillé gris. L'action unique est
    /// l'étape manquante elle-même : cercle en pointillé bleu avec un « + », la clé d'accès d'abord, sinon la 2FA, et
    /// seulement si le site l'accepte. Rien à faire au niveau maximal. Le détail s'ouvre au survol ou au clic du titre.
    /// Clic droit sur l'étape à ajouter : « Ne plus proposer » (rangé avec les alertes ignorées de la Sentinelle).
    /// </summary>
    private Border? SignInSecurity(VaultItem it, bool canEdit)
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
        var empty = Theme.Soft(Theme.Ink, Theme.Dark ? (byte)0x40 : (byte)0x2A);

        // Une seule action, la plus utile : la clé d'accès d'abord (niveau maximal), sinon la 2FA. -1 : aucune.
        var actionAt = level < 3 && pkOpen && pkGo != null ? 2 : level < 2 && tfaOpen && canEdit ? 1 : -1;

        string PkState() => hasPk ? T("Clé d'accès : enregistrée") : pkOpen ? T("Clé d'accès : possible sur ce site") : T("Clé d'accès : non proposée");
        string TfaState() => has2fa ? T("2FA : activée") : tfaOpen ? T("2FA : possible sur ce site") : T("2FA : non configurée");
        var detail = string.Join("\n", line, "", PkState(), TfaState());

        // Couleur de chaque étape, seulement une fois configurée (choix de design du 12 déc.) : orange, jaune, vert.
        var steps = new (string Label, bool On, SolidColorBrush Color, string State)[]
        {
            (T("Mot de passe"), hasPw, Theme.StepPassword, T("Mot de passe")),
            ("2FA", has2fa, Theme.StepTwoFactor, TfaState()),
            (T("Clé d'accès"), hasPk, Theme.StepPasskey, PkState()),
        };

        // Titre : le niveau et sa phrase ; un clic ouvre le détail (le survol montre le même texte).
        var name = new TextBlock { Text = title, FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var sub = new TextBlock { Text = line, FontSize = Theme.Caption, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var info = new Button
        {
            Content = Ui.H(8, name, sub), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(-6, 0, 0, 0),
            CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left,
            Flyout = new Flyout { Content = new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, MaxWidth = 320, FontSize = Theme.Body } },
        };
        Ui.Paint(info, Theme.Transparent, Theme.Hover, Theme.Ink);
        ToolTipService.SetToolTip(info, detail);
        AutomationProperties.SetName(info, T("Sécurité de connexion") + " : " + title + ". " + detail.Replace("\n", " ", StringComparison.Ordinal));

        // Étape : cercle de 28 px et son nom dessous, dans une colonne de 92 px.
        FrameworkElement Step(int i)
        {
            var s = steps[i];
            var isAction = i == actionAt;
            FrameworkElement dot;
            if (s.On)
                dot = new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Center,
                    Background = hc ? Theme.Transparent : Theme.Soft(s.Color, Theme.Dark ? (byte)0x38 : (byte)0x1F),
                    BorderBrush = hc ? Theme.Ink : Theme.Transparent, BorderThickness = new Thickness(hc ? 1 : 0),
                    Child = Ui.Icon("", 13, hc ? Theme.Ink : s.Color),
                };
            else
            {
                var ring = new Microsoft.UI.Xaml.Shapes.Ellipse
                {
                    Width = 28, Height = 28, StrokeThickness = 1.5, Stroke = hc ? Theme.Ink : isAction ? Theme.AccentText : empty,
                    StrokeDashArray = new DoubleCollection { 2, 2 },
                };
                var g = new Grid { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center };
                g.Children.Add(ring);
                if (isAction) g.Children.Add(Ui.Icon("", 13, hc ? Theme.Ink : Theme.AccentText));
                dot = g;
            }
            var label = new TextBlock
            {
                Text = s.Label, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = s.On || isAction ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = hc ? Theme.Ink : s.On ? Theme.Ink : isAction ? Theme.AccentText : Theme.Muted,
            };
            var col = new StackPanel { Spacing = 5, Width = 92 };
            col.Children.Add(dot); col.Children.Add(label);
            if (!isAction)
            {
                col.Margin = new Thickness(0, 2, 0, 2); // même hauteur que l'étape cliquable : les traits restent alignés
                ToolTipService.SetToolTip(col, s.State);
                AutomationProperties.SetName(col, s.State);
                return col;
            }

            var kind = i == 2 ? "passkey" : "twofa";
            var b = new Button { Content = col, Padding = new Thickness(0, 2, 0, 2), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top };
            Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.AccentText);
            if (kind == "passkey" && pkGo is { } go)
            {
                b.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(go);
                ToolTipService.SetToolTip(b, T("Crée-la dans les réglages de sécurité du site : l'extension asukey l'enregistrera ici."));
                AutomationProperties.SetName(b, T("Ajouter une clé d'accès"));
            }
            else
            {
                b.Click += (_, _) => _ = _shell.EditAsync(it);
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
                    _ = IgnoreAlertAsync(id, kind, true);
                    _host.NotifyUndo(T("Suggestion ignorée."), () => _ = IgnoreAlertAsync(id, kind, false));
                };
                menu.Items.Add(stop);
                b.ContextFlyout = menu;
            }
            return b;
        }

        // Trait entre deux étapes : coloré quand l'étape de droite est configurée, en dégradé si celle de gauche l'est aussi.
        Border Link(int right)
        {
            Brush brush = empty;
            if (steps[right].On)
            {
                var to = hc ? Theme.Ink : steps[right].Color;
                var from = hc ? Theme.Ink : steps[right - 1].On ? steps[right - 1].Color : to;
                brush = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0.5), EndPoint = new Windows.Foundation.Point(1, 0.5),
                    GradientStops = { new GradientStop { Color = from.Color, Offset = 0 }, new GradientStop { Color = to.Color, Offset = 1 } },
                };
            }
            return new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = brush, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 15, 4, 0) };
        }

        var track = new Grid();
        foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        var parts = new FrameworkElement[] { Step(0), Link(1), Step(1), Link(2), Step(2) };
        for (var c = 0; c < parts.Length; c++) { Grid.SetColumn(parts[c], c); track.Children.Add(parts[c]); }

        return new Border
        {
            Child = Ui.V(10, info, track), Padding = new Thickness(14, 10, 14, 10), CornerRadius = Theme.RadiusCard,
            Background = Theme.CardBg, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1),
        };
    }

    private static string IssueLabel(string code) => code switch
    {
        "breached" => T("trouvé dans une fuite de données"), "weak" => T("mot de passe faible"), "reused" => T("mot de passe réutilisé"),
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
        catch (Exception e) when (e is IOException or VaultException) { await Dialogs.ErrorAsync(e.Message); }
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
        vaultRow.Children.Add(Ui.H(12, Ui.VaultTile(vault, 32), vaultMeta));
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
            _host.NotifyUndo(T("« {0} » déplacé vers {1}.", it.Title, target.Name), () => _ = UndoMoveAsync(id, from));
        }
        catch (VaultException e) { Diagnostics.Log("Déplacer : " + e.Message); _host.Notify(e.Message); }
    }

    private async Task UndoMoveAsync(string id, string from)
    {
        if (_host.Session is not { } s2 || s2.Items.FirstOrDefault(x => x.Id == id) is not { } now || !s2.CanEdit(from)) return;
        var back = now.Clone(); back.VaultId = from; await _host.VaultAsync(() => s2.Upsert(back)); _shell.OpenItem(id);
    }

    private async Task RestoreAsync(string id)
    {
        await _host.VaultAsync(() => S.Restore(id));
        _shell.AfterRemoval();
    }

    private async Task DuplicateAsync(VaultItem c)
    {
        await _host.VaultAsync(() => S.Upsert(c));
        _shell.OpenItem(c.Id);
    }

    private async Task ArchiveAsync(bool archived)
    {
        await _host.VaultAsync(() => S.Archive(_it.Id, archived));
        _shell.AfterRemoval();
    }

    private async Task TrashAsync()
    {
        var id = _it.Id;
        var title = _it.Title;
        await _host.VaultAsync(() => S.Trash(id));
        _shell.AfterRemoval();
        _host.NotifyUndo(T("« {0} » est dans la corbeille.", title), () => _ = UndoTrashAsync(id));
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

    private Button MoreButton(bool canEdit)
    {
        var menu = new MenuFlyout();
        void Item(string label, string glyph, Action a) { var m = new MenuFlyoutItem { Text = label, Icon = Ui.Icon(glyph) }; m.Click += (_, _) => a(); menu.Items.Add(m); }
        if (ItemMenus.LargeType(_host, _it) is { } large) menu.Items.Add(large);
        menu.Items.Add(new MenuFlyoutSeparator());
        if (S.Policy.AllowSecureSend) Item(T("Envoi sécurisé…"), "", () => _ = SendAsync());
        if (ShareFlows.ItemMenu(_host, _shell, _it) is { } shareWith) menu.Items.Add(shareWith); // 0.1.5.2
        if (canEdit && _it.DeletedAt == null)
            Item(T("Ajouter une pièce jointe…"), "", () => _ = AddFileAsync()); // sur tout élément, pas seulement les documents (0.1.5)
        if (canEdit)
        {
            Item(T("Dupliquer"), "", () =>
            {
                var c = _it.Clone(); c.Id = Asukey.Core.Crypto.Enc.Id(); c.Title = T("{0} (copie)", _it.Title); c.History.Clear(); c.Pending = null; c.Versions = null; c.Attachments = null; c.Passkeys = null; c.Created = 0;
                _ = DuplicateAsync(c);
            });
            if (_it.Versions is { Count: > 0 }) Item(T("Versions précédentes…"), "", () => _ = VersionsAsync());
            menu.Items.Add(new MenuFlyoutSeparator());
            if (_it.Archived == true) Item(T("Désarchiver"), "", () => _ = ArchiveAsync(false));
            else Item(T("Archiver"), "", () => _ = ArchiveAsync(true));
            Item(T("Mettre à la corbeille"), "", () => _ = TrashAsync());
        }
        // Discret comme « Envoi sécurisé » et « Modifier » (0.3.1) : sans fond ni contour, survol seulement.
        var b = new Button
        {
            Content = Ui.Icon("", 15), Flyout = menu, MinHeight = 32, MinWidth = 36, Padding = new Thickness(10, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
        };
        Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink2);
        AutomationProperties.SetName(b, T("Plus d'actions"));
        ToolTipService.SetToolTip(b, T("Plus d'actions"));
        return b;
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
        catch (Exception e) when (e is IOException or VaultException) { await Dialogs.ErrorAsync(e.Message); return; }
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

    private async Task VersionsAsync()
    {
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 360 };
        var versions = _it.Versions!;
        for (var i = versions.Count - 1; i >= 0; i--)
        {
            var v = versions[i];
            list.Items.Add(new ListViewItem { Tag = i, Content = Ui.V(0, Ui.Text(Ui.Date(v.T), bold: true), Ui.Text(v.By ?? "", 12, muted: true)) });
        }
        var d = new ContentDialog { Title = T("Versions précédentes"), Content = Ui.V(8, Ui.Text(T("La version actuelle reste dans l'historique."), muted: true), list), PrimaryButtonText = T("Restaurer"), CloseButtonText = T("Annuler") };
        if (await Dialogs.ShowAsync(d) != ContentDialogResult.Primary || list.SelectedItem is not ListViewItem { Tag: int idx }) return;
        await _host.VaultAsync(() => S.RestoreVersion(_it.Id, idx));
        _host.Notify(T("Version restaurée."));
    }

    /* ---------------- Lignes de champs ---------------- */
    private static Grid RowShell(UIElement content)
    {
        var g = new Grid { Padding = new Thickness(16, 8, 12, 8), ColumnSpacing = 8, MinHeight = 54, BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = Theme.Transparent };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (content is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(content);
        return g;
    }

    private static TextBlock FieldLabel(string text) => new() { Text = text, FontSize = Theme.Caption, Foreground = Theme.FieldLabel };

    /// <summary>
    /// Survol d'un champ (0.2.0, comme 1Password) : la ligne se teinte, « Copier » apparaît à droite et un chevron
    /// ouvre les autres actions (révéler, gros caractères, ouvrir le site…). Un clic n'importe où sur la ligne copie.
    /// Au clavier : Tab arrive sur la ligne (même teinte, contour de focus), Entrée ou Espace copie, Tab suivant va
    /// à la flèche. Sans <paramref name="copy"/> (passkey), la ligne ne garde que la flèche.
    /// Le menu est construit à l'ouverture, pour refléter l'état du moment (affiché ou masqué).
    /// </summary>
    private void HoverCopy(Grid row, string name, Action? copy, FrameworkElement? always, Action<MenuFlyout> fill)
    {
        var copyText = new TextBlock { Text = T("Copier"), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        if (copy == null) copyText.Visibility = Visibility.Collapsed;
        Action copyAndConfirm = () => copy?.Invoke(); // remplacé plus bas par la version qui confirme sur place
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };
        Button more = null!;
        menu.Opening += (_, _) => { menu.Items.Clear(); fill(menu); };
        more = new Button
        {
            Content = Ui.Icon("\uE70D", 12), Width = 44, Padding = new Thickness(0), CornerRadius = new CornerRadius(0),
            BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = Theme.Line, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -row.Padding.Top, -row.Padding.Right, -row.Padding.Bottom), Flyout = menu,
        };
        void Chevron(bool lit) => Ui.Paint(more, lit ? Theme.AccentSoft : Theme.CardBg, Theme.AccentSoft, lit ? Theme.Ink : Theme.Ink2);
        Chevron(false);
        var probe = new MenuFlyout(); fill(probe);
        if (probe.Items.Count == 0) more.Visibility = Visibility.Collapsed; // rien d'autre que copier : pas de chevron
        more.Tapped += (_, e) => e.Handled = true; // jamais de copie depuis la flèche
        AutomationProperties.SetName(more, T("Plus d'actions pour {0}", name));
        ToolTipService.SetToolTip(more, T("Plus d'actions"));

        // Accès clavier : un bouton sans apparence sous toute la ligne. Il ne reçoit pas la souris (le clic sur la
        // ligne copie déjà), seulement le focus : Entrée ou Espace copie.
        Button? key = null;
        if (copy != null)
        {
            key = new Button
            {
                Background = Theme.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, CornerRadius = new CornerRadius(0),
                Margin = new Thickness(-row.Padding.Left, -row.Padding.Top, -row.Padding.Right, -row.Padding.Bottom), UseSystemFocusVisuals = true,
            };
            Grid.SetColumnSpan(key, 3);
            key.Click += (_, _) => copyAndConfirm();
            AutomationProperties.SetName(key, T("Copier {0}", name));
            row.Children.Insert(0, key); // sous le contenu, et avant la flèche dans l'ordre de tabulation
        }

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0, Children = { copyText, more } };
        Grid.SetColumn(right, 2); row.Children.Add(right);
        // Indicateur (robustesse, icône de passkey…) dans la même colonne, calé tout à droite ; il laisse la place à
        // « Copier » et à la flèche au survol.
        if (always != null) { Grid.SetColumn(always, 2); always.HorizontalAlignment = HorizontalAlignment.Right; always.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(always); }

        // Comme 1Password : souris sur le champ → le champ se teinte, la flèche reste neutre ; souris sur la flèche (ou
        // menu ouvert) → seule la flèche se teinte. « Copier » reste affiché tant que la souris est sur la ligne.
        bool over = false, focused = false;
        // Teinte, « Copier » et indicateur passent en fondu court (0.4.2) au lieu d'apparaître d'un coup.
        Motion.SoftBackground(row); Motion.SoftOpacity(right);
        if (always != null) Motion.SoftOpacity(always);
        void Tint(bool on) => row.Background = on ? Theme.AccentSoft : Theme.Transparent;
        void Show(bool on)
        {
            right.Opacity = on ? 1 : 0;
            // L'indicateur s'efface en fondu pendant que « Copier » apparaît ; caché, il ne prend plus les clics.
            if (always != null) { always.Opacity = on ? 0 : 1; always.IsHitTestVisible = !on; }
            if (!on) Tint(false);
        }
        void Settle() { if (!over && !focused && !menu.IsOpen) Show(false); }
        bool OnChevron(RoutedEventArgs e) => IsInside(e.OriginalSource as DependencyObject, more);
        void Track(RoutedEventArgs e) => Tint(!menu.IsOpen && !OnChevron(e));
        row.PointerEntered += (_, e) => { over = true; Show(true); Track(e); };
        row.PointerMoved += (_, e) => Track(e);
        row.PointerExited += (_, _) => { over = false; Settle(); };
        menu.Opening += (_, _) => { Chevron(true); Tint(false); };
        menu.Closed += (_, _) => { Chevron(false); Settle(); };
        more.GotFocus += (_, _) => { focused = true; Show(true); };
        more.LostFocus += (_, _) => { focused = false; Settle(); };
        if (key != null)
        {
            key.GotFocus += (_, _) => { focused = true; Show(true); Tint(true); };
            key.LostFocus += (_, _) => { focused = false; if (!over) Tint(false); Settle(); };
        }
        row.Tapped += (_, e) =>
        {
            if (copy == null || e.Handled || OnChevron(e)) return; // la flèche ouvre son menu, ne copie pas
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
            copyText.Text = T("Copié"); copyText.Foreground = Theme.Good;
            Show(true);
            confirmTimer?.Stop();
            confirmTimer = row.DispatcherQueue.CreateTimer();
            confirmTimer.Interval = TimeSpan.FromMilliseconds(1500);
            confirmTimer.IsRepeating = false;
            confirmTimer.Tick += (_, _) => { copyText.Text = T("Copier"); copyText.Foreground = Theme.Ink; Settle(); };
            confirmTimer.Start();
        };
    }

    private static bool IsInside(DependencyObject? d, DependencyObject ancestor)
    {
        for (; d != null; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d)) if (ReferenceEquals(d, ancestor)) return true;
        return false;
    }

    private static MenuFlyoutItem MenuItem(string text, Action click)
    {
        var mi = new MenuFlyoutItem { Text = text };
        // Élément survolé en couleur d'accent pleine, texte blanc (comme 1Password).
        foreach (var k in new[] { "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed" }) mi.Resources[k] = Theme.Accent;
        foreach (var k in new[] { "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed" }) mi.Resources[k] = new SolidColorBrush(Microsoft.UI.Colors.White);
        mi.Click += (_, _) => click();
        return mi;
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
    /// Indicateur de robustesse à droite du mot de passe (0.3.1) : pastille teintée avec le niveau en gras (« Excellent »)
    /// et une jauge de quatre traits pleins, comme sur l'écran de démarrage. Plus visible que l'ancien anneau fin.
    /// </summary>
    private static Border StrengthBadge(string pw)
    {
        var s = Strength.Evaluate(pw);
        var fill = s.Score <= 1 ? Theme.BadFill : s.Score == 2 ? Theme.WarnFill : Theme.GoodFill;
        var gauge = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        var lit = Math.Clamp(s.Score, 1, 4);
        for (var i = 0; i < 4; i++)
            gauge.Children.Add(new Border { Width = 14, Height = 6, CornerRadius = new CornerRadius(3), Background = i < lit ? fill : Theme.Soft(Theme.Ink, Theme.Dark ? (byte)0x40 : (byte)0x2A) });
        var label = new TextBlock { Text = T(s.Label), FontSize = Theme.Body, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center };
        var badge = new Border
        {
            Child = Ui.H(10, label, gauge), Padding = new Thickness(10, 4, 10, 5), CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.HighContrast ? Theme.Transparent : Theme.Soft(fill, Theme.Dark ? (byte)0x33 : (byte)0x1F),
            BorderBrush = Theme.Soft(fill, 0x80), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0),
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

    private Grid Row(string label, string value, bool secret, bool url, string what, bool monospace = false, bool strength = false)
    {
        const string Mask = "●●●●●●●●●●";
        var val = new TextBlock { Text = secret ? Mask : value, TextWrapping = TextWrapping.Wrap, FontSize = secret ? 10 : 15, CharacterSpacing = secret ? 160 : 0, Foreground = Theme.Ink, Margin = new Thickness(0, 2, 0, 0) };
        if (monospace && !secret) val.FontFamily = Theme.Mono;
        var fieldLabel = FieldLabel(label);
        var row = RowShell(Ui.V(0, fieldLabel, val));
        var shown = false;
        void Toggle()
        {
            shown = !shown;
            if (shown) { val.FontFamily = Theme.Mono; val.FontSize = 16; val.CharacterSpacing = 0; if (what is "password" or "history") Colorize(val, value); else val.Text = value; }
            else { val.FontFamily = Theme.Text; val.FontSize = 10; val.CharacterSpacing = 160; val.Text = Mask; }
            if (shown) S.LogAccess("reveal", _it, what);
        }
        if (secret && _host.Presenting) ToolTipService.SetToolTip(val, T("Masqué pendant le mode présentation")); // pas d'Afficher (0.2.0)
        void Copy() => _host.Copy(value, _it, what, label);
        HoverCopy(row, label, Copy, strength ? StrengthBadge(value) : null, menu =>
        {
            if (secret && !_host.Presenting) menu.Items.Add(MenuItem(shown ? T("Masquer") : T("Révéler"), Toggle));
            if (!_host.Presenting && value.Length <= 64 && what is not ("privateKey" or "history"))
                menu.Items.Add(MenuItem(T("Afficher en gros caractères"), () => { S.LogAccess("large_type", _it, what); LargeTypeWindow.Show(_host, $"{_it.Title} · {label}", value); }));
        });
        return row;
    }

    /// <summary>Adresse web : libellé bleu-violet, adresse avec le nom de domaine mis en valeur, ouverture d'un clic.</summary>
    private Grid WebsiteRow(string label, string value)
    {
        var full = value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
        var tb = new TextBlock { FontSize = Theme.Body, Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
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
        HoverCopy(row, label, Copy, null, menu =>
        {
            if (u != null && u.Scheme is "https" or "http") menu.Items.Add(MenuItem(T("Ouvrir le site"), () => _ = Windows.System.Launcher.LaunchUriAsync(u)));
            if (u != null && u.Scheme is "https" or "http" && ChangePassword.Available(_it) && Watchtower.HostOf(value) == Watchtower.HostOf(_it.Field("url")))
                menu.Items.Add(MenuItem(T("Changer le mot de passe sur le site"), () => _ = ChangePassword.OpenAsync(_host, _it)));
        });
        return row;
    }

    private Grid TotpRow(string label, string raw, Action<DispatcherTimerSlim> register)
    {
        var code = new TextBlock { FontFamily = Theme.Mono, FontSize = 16, Foreground = Theme.Ink, VerticalAlignment = VerticalAlignment.Center };
        var ring = new ProgressRing { IsIndeterminate = false, Width = 16, Height = 16, Maximum = 30, Background = Theme.Line };
        var seconds = new TextBlock { FontSize = Theme.Body, Foreground = Theme.Muted, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 3, 10, 3), Background = Theme.Surface2, Child = Ui.H(6, ring, seconds), VerticalAlignment = VerticalAlignment.Center };
        var line = Ui.H(10, code, pill);
        line.Margin = new Thickness(0, 3, 0, 0);
        var row = RowShell(Ui.V(0, FieldLabel(label), line));
        string current = "";
        void Update()
        {
            try
            {
                var (c, left) = Totp.Generate(raw);
                current = c;
                code.Text = _host.Presenting ? "••• • •••" : c.Length == 6 ? c[..3] + " • " + c[3..] : c; // masqué en mode présentation (0.2.0)
                ring.Maximum = Math.Max(left, Totp.Parse(raw).Period); ring.Value = left;
                ring.Foreground = left <= 5 ? Theme.Bad : Theme.Good;
                seconds.Text = left.ToString(Culture);
                AutomationProperties.SetName(pill, T("{0} secondes restantes", left));
            }
            catch (FormatException) { code.Text = T("Clé 2FA invalide"); pill.Visibility = Visibility.Collapsed; }
        }
        Update();
        register(new DispatcherTimerSlim(DispatcherQueue, TimeSpan.FromSeconds(1), Update));
        HoverCopy(row, label, () => { if (current.Length > 0) _host.Copy(current, _it, "totp"); }, null, _ => { });
        return row;
    }

    private static string FormatSize(long b) => b < 1024 ? $"{b} o" : b < 1024 * 1024 ? $"{b / 1024.0:0.#} Ko" : $"{b / 1048576.0:0.#} Mo";

    private static string MimeOf(string ext) => ext.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".txt" => "text/plain", ".zip" => "application/zip",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document", _ => "application/octet-stream",
    };
}
