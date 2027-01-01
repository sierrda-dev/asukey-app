using Asukey.App.Services;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Coffres : création, partage (fichier .coffre-partage dans un dossier synchronisé), membres, rôles.</summary>
internal static class VaultDialogs
{
    private static string[] Colors => VaultLook.Colors;

    private static string ShareError(Exception e) => e switch
    {
        ShareException { Code: "SELF" } => T("C'est ton propre code. Colle celui de la personne à inviter."),
        ShareException { Code: "CODE" } => T("Code de partage non reconnu. Il doit commencer par « COFFRE1- »."),
        ShareException { Code: "ALREADY" } => T("Cette personne ou ce coffre est déjà dans la liste."),
        ShareException { Code: "ROLE" } => T("Rôle inconnu."),
        ShareException { Code: "NOT_OWNER" } => T("Seul le propriétaire du coffre peut gérer les membres."),
        ShareException { Code: "READ_ONLY" } => T("Tu as un accès en lecture seule à ce coffre."),
        ShareException { Code: "REVOKED" } => T("Ton accès à ce coffre a été retiré par le propriétaire."),
        ShareException { Code: "EXPIRED" } => T("Cette invitation a expiré : demande au propriétaire de t'inviter à nouveau."),
        ShareException { Code: "OTHER_VAULT" } => T("Ce fichier correspond à un autre coffre partagé."),
        ShareException { Code: "NOT_MEMBER" } => T("Tu ne fais pas (ou plus) partie des membres de ce coffre."),
        ShareException { Code: "ROLLBACK" } => T("Le fichier partagé est plus ancien que la version connue, ce qui peut indiquer une restauration malveillante. Vérifie avec le propriétaire."),
        ShareException { Code: "INVALID" or "FORMAT" } => T("Fichier ou code de partage invalide."),
        ShareException { Code: "OWNER" } => T("Le propriétaire ne peut pas quitter son coffre. Arrête le partage à la place."),
        _ => e.Message,
    };

    public static async Task CreateAsync(AppHost host)
    {
        var name = await Dialogs.PromptAsync(T("Nouveau coffre"), T("Nom du coffre"), action: "Créer");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (host.Session is not { } s) return;
        // Une couleur bien différente de celles des autres coffres (1.0.1).
        var color = VaultColors.Distinct(Colors, s.Vaults.Select(v => v.Color).ToList());
        string? id = null;
        await host.VaultAsync(() => id = s.AddVault(name.Trim(), color).Id);
        host.KeepVaultColor(id);
    }

    /// <summary>
    /// Couleur et icône d'un coffre (0.2.0) : huit couleurs, soixante icônes ou la première lettre du nom, avec un aperçu tels
    /// qu'ils apparaissent dans la barre latérale. La couleur d'un coffre partagé ne peut être changée que par son
    /// propriétaire ; l'icône, chacun la choisit pour soi.
    /// </summary>
    public static async Task LookAsync(AppHost host, string vaultId)
    {
        var s = host.Session!;
        if (s.Vaults.FirstOrDefault(x => x.Id == vaultId) is not { } v) return;
        var canColor = !v.Shared || v.IsOwner;
        var color = Array.IndexOf(Colors, v.Color.ToLowerInvariant()) >= 0 ? v.Color.ToLowerInvariant() : v.Color;
        var icon = v.IconKey;
        string? picked = null; // icône touchée ici ; sinon celle du coffre reste, même venue d'une version plus récente

        var preview = new Grid { ColumnSpacing = 10 };
        preview.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        preview.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var previewName = new TextBlock { Text = v.Name, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(previewName, 1);
        var previewBox = new Border { Padding = new Thickness(12, 10, 12, 10), CornerRadius = Theme.RadiusControl, Child = preview };

        var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var icons = new StackPanel { Spacing = 6 };
        var colorButtons = new List<(Button B, string C)>();
        var iconButtons = new List<(Button B, string K)>();

        void Refresh()
        {
            var vv = v with { Color = color, Icon = icon };
            preview.Children.Clear();
            preview.Children.Add(Ui.VaultPill(vv, 22));
            preview.Children.Add(previewName);
            var c = new SolidColorBrush(Theme.Parse(color));
            previewBox.Background = Theme.HighContrast ? Theme.Transparent : Theme.Tonal;
            foreach (var (b, k) in colorButtons)
            {
                var on = k == color;
                b.BorderBrush = on ? Theme.Ink : Theme.Transparent;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(b, on ? T("Sélectionnée") : "");
            }
            foreach (var (b, k) in iconButtons)
            {
                var on = k == icon;
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(b, on ? T("Sélectionnée") : "");
                if (on) Ui.Paint(b, Theme.Soft(c, 0x33), Theme.Soft(c, 0x4D), Theme.Ink);
                else Ui.Paint(b, Theme.Transparent, Theme.Hover, Theme.Ink);
            }
        }

        foreach (var hex in Colors)
        {
            var k = hex;
            var b = new Button
            {
                Width = 32, Height = 32, Padding = new Thickness(3), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2),
                Background = Theme.Transparent, IsEnabled = canColor,
                Content = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Theme.Parse(hex)) },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, T("Couleur {0}", Array.IndexOf(Colors, hex) + 1));
            b.Click += (_, _) => { color = k; Refresh(); };
            colorRow.Children.Add(b); colorButtons.Add((b, k));
        }
        void AddIcon(Panel to, string key, Button b)
        {
            b.Padding = new Thickness(0); b.BorderThickness = new Thickness(0); b.CornerRadius = Theme.RadiusControl;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, VaultIconLabel(key));
            b.Click += (_, _) => { icon = key; picked = key; Refresh(); };
            to.Children.Add(b); iconButtons.Add((b, key));
        }
        AddIcon(icons, VaultLook.Letter, new Button
        {
            Height = 38, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = Ui.H(12, new TextBlock { Text = v.Initial.Length > 0 ? v.Initial : "•", Width = 42, TextAlignment = TextAlignment.Center, FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = VaultIconLabel(VaultLook.Letter), FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center }),
        });
        for (var i = 0; i < VaultLook.IconGroups.Length; i++)
        {
            var title = Ui.Text(IconGroupLabel(i), Theme.Caption, muted: true);
            title.Margin = new Thickness(0, 8, 0, 0);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level3);
            icons.Children.Add(title);
            var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 6, ItemWidth = 54, ItemHeight = 44, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var key in VaultLook.IconGroups[i])
            {
                var b = new Button { Width = 42, Height = 38, Content = Ui.Icon(Ui.VaultGlyph(key), 18) };
                ToolTipService.SetToolTip(b, VaultIconLabel(key));
                AddIcon(grid, key, b);
            }
            icons.Children.Add(grid);
        }
        var scroll = new ScrollViewer { Content = icons, MaxHeight = 280, Padding = new Thickness(0, 0, 14, 0) };
        scroll.Loaded += (_, _) => iconButtons.Find(x => x.K == icon).B?.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0.5 });
        Refresh();

        var panel = Ui.V(14, previewBox, Ui.Subtitle(T("Couleur")), colorRow);
        if (!canColor) panel.Children.Add(Ui.Text(T("Seul le propriétaire de ce coffre partagé peut changer sa couleur."), 12, muted: true));
        panel.Children.Add(Ui.Subtitle(T("Icône")));
        panel.Children.Add(scroll);
        var dialog = new ContentDialog { Title = T("Couleur et icône"), Content = panel, PrimaryButtonText = T("Enregistrer"), CloseButtonText = T("Annuler"), DefaultButton = ContentDialogButton.Primary };
        if (await Dialogs.ShowAsync(dialog) != ContentDialogResult.Primary) return;
        try { await host.VaultAsync(() => s.SetVaultLook(v.Id, color, picked)); }
        catch (Exception e) when (e is ShareException or VaultException or IOException) { await Dialogs.ErrorAsync(ShareError(e)); }
    }

    private static string IconGroupLabel(int group) => group switch
    {
        0 => T("Essentiels"),
        1 => T("Maison et proches"),
        2 => T("Travail et argent"),
        3 => T("Études et informatique"),
        _ => T("Loisirs, voyage et santé"),
    };

    private static string VaultIconLabel(string key) => key switch
    {
        VaultLook.Letter => T("Première lettre du nom"),
        "lock" => T("Cadenas"), "key" => T("Clé"), "shield" => T("Bouclier"), "star" => T("Étoile"), "heart" => T("Cœur"), "flag" => T("Drapeau"),
        "bookmark" => T("Signet"), "tag" => T("Étiquette"), "bell" => T("Cloche"), "bolt" => T("Éclair"), "flame" => T("Flamme"), "crown" => T("Couronne"),
        "home" => T("Maison"), "person" => T("Personne"), "people" => T("Personnes"), "group" => T("Groupe"), "pet" => T("Animal"), "bed" => T("Chambre"),
        "food" => T("Repas"), "cup" => T("Café"), "leaf" => T("Nature"), "light" => T("Ampoule"), "tools" => T("Bricolage"), "gift" => T("Cadeau"),
        "briefcase" => T("Travail"), "building" => T("Entreprise"), "card" => T("Carte bancaire"), "bank" => T("Banque"), "cash" => T("Argent"), "chart" => T("Graphique"),
        "cart" => T("Courses"), "bag" => T("Achats"), "folder" => T("Dossier"), "document" => T("Document"), "mail" => T("Courrier"), "phone" => T("Téléphone"),
        "school" => T("Études"), "book" => T("Livre"), "pencil" => T("Crayon"), "globe" => T("Web"), "code" => T("Code"), "terminal" => T("Terminal"),
        "computer" => T("Ordinateur"), "laptop" => T("Portable"), "server" => T("Serveur"), "cloud" => T("Nuage"), "wifi" => T("Wi-Fi"), "chip" => T("Processeur"),
        "game" => T("Jeux"), "music" => T("Musique"), "tv" => T("Télévision"), "film" => T("Cinéma"), "camera" => T("Photo"), "paint" => T("Dessin"),
        "ticket" => T("Billet"), "plane" => T("Voyage"), "map" => T("Carte routière"), "car" => T("Voiture"), "bike" => T("Vélo"), "health" => T("Santé"),
        _ => T("Cadenas"),
    };

    /// <summary>Mon code de partage : affiché en entier, à copier (sans effacement automatique), envoyer par e-mail ou enregistrer.</summary>
    public static async Task ShowMyCodeAsync(AppHost host)
    {
        var s = host.Session!;
        if (s.Data.Identity is not { } me) return;
        var code = ShareCrypto.ShareCode(me);
        var box = new TextBox { Text = code, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Theme.Mono, FontSize = Theme.Caption, MaxHeight = 140 };
        var buttons = Ui.H(8,
            Ui.Button(T("Copier"), () => host.CopyPublic(code, T("Code de partage copié : colle-le dans un message.")), accent: true, glyph: "\uE8C8"),
            Ui.Button(T("Envoyer par e-mail"), () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("mailto:?subject=" + Uri.EscapeDataString(T("Mon code de partage asukey"))
                + "&body=" + Uri.EscapeDataString(T("Voici mon code de partage asukey, pour m'inviter dans un coffre partagé :") + "\n\n" + code + "\n\n" + T("Empreinte à vérifier ensemble : {0}", ShareCrypto.FingerprintDisplay(me.Spub, me.Xpub))))), glyph: "\uE715"),
            Ui.Button(T("Enregistrer…"), async () =>
            {
                var f = await Ui.PickSaveAsync(T("Code de partage asukey"), T("Texte"), ".txt");
                if (f != null) await File.WriteAllTextAsync(f, code + Environment.NewLine);
            }, glyph: "\uE74E"));
        await Dialogs.ShowAsync(new ContentDialog
        {
            Title = T("Mon code de partage"),
            Content = Ui.V(12,
                Ui.Text(T("À donner à la personne qui veut t'inviter dans un coffre partagé. Contient seulement ton nom et tes clés publiques.")),
                box, buttons,
                Ui.Text(T("Empreinte : {0}. Comparez-la par téléphone ou en personne.", ShareCrypto.FingerprintDisplay(me.Spub, me.Xpub)), 12, muted: true)),
            CloseButtonText = T("Fermer"),
        });
    }

    public static async Task JoinAsync(AppHost host)
    {
        var s = host.Session!;
        var file = await Ui.PickOpenAsync(".coffre-partage");
        if (file == null) return;
        try
        {
            var p = s.Shared.PreviewJoin(file);
            var ok = await Dialogs.ConfirmAsync(null, T("Rejoindre « {0} » ?", p.Name),
                T("Propriétaire : {0}\nEmpreinte : {1}\nTon rôle : {2} · {3} éléments · {4} membres\n\nCompare l'empreinte avec celle que le propriétaire voit dans asukey (par téléphone ou en personne) avant d'accepter.",
                    p.Owner, p.OwnerFingerprint, p.Role == "editor" ? T("modification") : T("lecture seule"), p.Count, p.Members), T("Rejoindre"));
            if (ok) { await host.VaultAsync(() => s.Shared.Join(p.Token), strict: true); host.Notify(T("Coffre « {0} » ajouté.", p.Name)); }
        }
        catch (Exception e) when (e is ShareException or VaultException or IOException) { await Dialogs.ErrorAsync(ShareError(e)); }
    }

    public static async Task ManageAsync(AppHost host, string vaultId)
    {
        var s = host.Session!;
        var v = s.Vaults.FirstOrDefault(x => x.Id == vaultId);
        if (v == null) return;
        var panel = Ui.V(12);
        var close = new TaskCompletionSource();
        var dialog = new ContentDialog { Title = v.Name, CloseButtonText = T("Fermer"), Content = Ui.DialogScroll(panel) };

        async Task Run(Func<Task> a)
        {
            try { await a(); }
            catch (Exception e) when (e is ShareException or VaultException or IOException or UnauthorizedAccessException) { dialog.Hide(); await Dialogs.ErrorAsync(ShareError(e)); }
        }

        if (!v.Shared || v.IsOwner)
        {
            var name = new TextBox { Header = T("Nom du coffre"), Text = v.Name };
            panel.Children.Add(name);
            panel.Children.Add(Ui.H(8,
                Ui.Button(T("Renommer"), () => _ = Run(async () => { await host.VaultAsync(() => s.RenameVault(v.Id, name.Text.Trim(), v.Color)); })),
                Ui.Button(T("Couleur et icône…"), () => { dialog.Hide(); host.Run(LookAsync(host, v.Id)); }, glyph: "\uE790")));
        }

        // Mode voyage (0.0.7)
        var travelOn = s.Data.Travel != null;
        var safe = Ui.Toggle(s.IsSafeForTravel(v.Id), on => _ = Run(async () => { await host.VaultAsync(() => s.SetSafeForTravel(v.Id, on)); }));
        safe.IsEnabled = !travelOn;
        panel.Children.Add(Ui.SettingRow(T("Sûr pour le voyage"), travelOn
            ? T("Désactive le Mode voyage pour modifier ce réglage.")
            : T("En Mode voyage, seuls les coffres sûrs restent sur cet ordinateur."), safe));

        if (!v.Shared)
        {
            panel.Children.Add(Ui.Subtitle(T("Partager")));
            panel.Children.Add(Ui.Text(T("Le coffre est copié dans un fichier chiffré, à placer dans un dossier partagé. Chaque membre y accède avec sa propre clé. L'hébergeur ne peut pas le lire."), 12, muted: true));
            if (!s.Policy.AllowSharing) panel.Children.Add(Ui.Text(T("Le partage est désactivé par ton organisation."), 12, muted: true));
            else panel.Children.Add(Ui.Button(T("Partager ce coffre…"), () => { dialog.Hide(); host.Run(ShareFlows.ShareExistingAsync(host, null, v.Id)); }, accent: true, glyph: "\uE72D"));
            panel.Children.Add(Ui.Button(T("Supprimer ce coffre"), () => _ = Run(async () =>
            {
                dialog.Hide();
                if (await Dialogs.ConfirmAsync(null, T("Supprimer « {0} » ?", v.Name), T("Ses éléments sont déplacés dans la corbeille de ton coffre principal."), T("Supprimer"), true)) await host.VaultAsync(() => s.DeleteVault(v.Id));
            }), glyph: ""));
        }
        else
        {
            panel.Children.Add(Ui.Text(T("Fichier partagé : {0}", v.Path ?? "—"), 12, muted: true));
            panel.Children.Add(Ui.Text(v.IsOwner ? T("Tu es le propriétaire.") : T("Propriétaire : {0} · ton rôle : {1}", v.OwnerName ?? "?", v.Role == "editor" ? T("modification") : T("lecture seule")), 12, muted: true));
            panel.Children.Add(Ui.Subtitle(T("Membres")));
            if (s.Data.Vaults.FirstOrDefault(x => x.Id == v.Id)?.Share?.Pending == true)
                panel.Children.Add(Ui.Banner(T("Lecture seule jusqu'à ce que {0} confirme ton accès.", v.OwnerName ?? "?"), "info"));
            foreach (var m in s.Shared.MemberList(v.Id))
            {
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var who = Ui.V(0, Ui.Text(m.Name + (m.IsMe ? " (" + T("toi") + ")" : ""), bold: true), Ui.Text(T("Identité : {0}", m.Emojis), 12, muted: true));
                ToolTipService.SetToolTip(who, T("Empreinte complète : {0}", m.Fingerprint));
                row.Children.Add(Ui.H(10, Ui.Avatar(m.Name, null, 32), who));
                if (v.IsOwner && !m.IsMe)
                {
                    var role = Ui.Combo(new[] { ("editor", T("Modification")), ("viewer", T("Lecture seule")) }, m.Role, r => _ = Run(async () => { await host.VaultAsync(() => s.Shared.SetRole(v.Id, m.Id, r), strict: true); }));
                    var rm = Ui.IconButton("", T("Retirer {0}", m.Name), () => _ = Run(async () =>
                    {
                        dialog.Hide();
                        if (await Dialogs.ConfirmAsync(null, T("Retirer {0} ?", m.Name), T("La clé du coffre est renouvelée : {0} ne pourra plus lire les nouveaux éléments. Change les mots de passe auxquels cette personne avait accès.", m.Name), T("Retirer"), true))
                            await host.VaultAsync(() => s.Shared.RemoveMember(v.Id, m.Id), strict: true);
                    }));
                    var right = Ui.H(4, role, rm); Grid.SetColumn(right, 1); row.Children.Add(right);
                }
                else { var r = Ui.Text(m.Role == "owner" ? T("Propriétaire") : m.Role == "editor" ? T("Modification") : T("Lecture seule"), 12, muted: true); Grid.SetColumn(r, 1); row.Children.Add(r); }
                panel.Children.Add(row);
            }
            if (v.IsOwner)
            {
                panel.Children.Add(Ui.Button(T("Inviter quelqu'un…"), () => { dialog.Hide(); host.Run(ShareFlows.InviteAsync(host, v.Id)); }, accent: true, glyph: "\uE8FA"));
                foreach (var inv in s.Shared.Invitations(v.Id).Where(i => i.Open))
                {
                    var invite = inv;
                    panel.Children.Add(Ui.H(8, Ui.Chip(T("{0} · invitation envoyée · expire {1}", invite.For, Ui.Date(invite.Expires)), Theme.AccentText, Theme.AccentSoft, "\uE715"),
                        Ui.Subtle(T("Annuler"), () => _ = Run(async () => { await host.VaultAsync(() => s.Shared.CancelInvitation(invite.Id), strict: true); dialog.Hide(); host.Notify(T("Invitation de {0} annulée.", invite.For)); }))));
                }
                var advanced = Ui.V(10);
                var code = new TextBox { Header = T("Code de partage du nouveau membre"), PlaceholderText = "COFFRE1-…", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 110 };
                var check = new TextBlock { FontSize = Theme.Caption, TextWrapping = TextWrapping.Wrap };
                // Vérification immédiate du code collé : nom et empreinte de la personne, ou ce qui ne va pas.
                code.TextChanged += (_, _) =>
                {
                    var t = code.Text.Trim();
                    if (t.Length == 0) { check.Text = ""; return; }
                    try
                    {
                        var who = ShareCrypto.ParseShareCode(t);
                        var self = who.Id == s.Data.Identity?.Id;
                        check.Foreground = self ? Theme.Bad : Theme.Good;
                        check.Text = self ? T("C'est ton propre code. Colle celui de la personne à inviter.") : T("Code de {0} · empreinte {1}", who.Name, who.Fingerprint);
                    }
                    catch (ShareException) { check.Foreground = Theme.Bad; check.Text = T("Code incomplet ou non reconnu. Il doit commencer par « COFFRE1- »."); }
                };
                var role = Ui.Combo(new[] { ("editor", T("Modification")), ("viewer", T("Lecture seule")) }, "viewer", _ => { });
                advanced.Children.Add(Ui.Text(T("Ancienne méthode : la personne t'envoie son code de partage (COFFRE1-…), puis ouvre le fichier .coffre-partage."), 12, muted: true));
                advanced.Children.Add(code); advanced.Children.Add(check); advanced.Children.Add(role);
                panel.Children.Add(ItemDetail.Disclosure(T("Inviter avec un code de partage (avancé)"), advanced));
                advanced.Children.Add(Ui.Button(T("Inviter"), () => _ = Run(async () =>
                {
                    var p = await host.VaultAsync(() => s.Shared.Invite(v.Id, code.Text.Trim(), role.SelectedIndex == 0 ? "editor" : "viewer"));
                    dialog.Hide();
                    await Dialogs.InfoAsync(T("Invitation prête"), T("{0} a été ajouté. Envoie-lui le fichier partagé ou son emplacement, à ouvrir avec « Rejoindre un coffre partagé ».\n\nEmpreinte attendue : {1}", p.Name, ShareCrypto.FingerprintDisplay(p.Spub, p.Xpub)));
                }), accent: true, glyph: ""));
                panel.Children.Add(Ui.Button(T("Arrêter le partage"), () => _ = Run(async () =>
                {
                    dialog.Hide();
                    if (await Dialogs.ConfirmAsync(null, T("Arrêter le partage ?"), T("Le coffre redevient personnel et les membres perdent l'accès aux prochaines modifications."), T("Arrêter"), true)) await host.VaultAsync(() => s.Shared.StopSharing(v.Id), strict: true);
                }), glyph: ""));
            }
            else
            {
                panel.Children.Add(Ui.Button(T("Quitter ce coffre"), () => _ = Run(async () =>
                {
                    dialog.Hide();
                    if (await Dialogs.ConfirmAsync(null, T("Quitter « {0} » ?", v.Name), T("Les éléments partagés disparaîtront de ton asukey."), T("Quitter"), true)) await host.VaultAsync(() => s.Shared.Leave(v.Id), strict: true);
                }), glyph: ""));
            }
            panel.Children.Add(Ui.Button(T("Le fichier a été déplacé…"), () => _ = Run(async () =>
            {
                dialog.Hide();
                var f = await Ui.PickOpenAsync(SharedVaults.Extension);
                if (f != null) await host.VaultAsync(() => s.Shared.Relocate(v.Id, f), strict: true);
            }), glyph: ""));
        }
        await Dialogs.ShowAsync(dialog);
        close.TrySetResult();
    }
}
