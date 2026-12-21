using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Partage en quelques clics (0.1.5.2) : assistant de création (modèle, service de stockage), invitation en une étape
/// (prénom, rôle, code de six mots), « J'ai reçu une invitation » (détectée dans les dossiers synchronisés),
/// partage d'un élément.
/// </summary>
internal static class ShareFlows
{
    private sealed record Template(string Name, string Glyph, string Color, string Hint);

    private static Template[] Templates() =>
    [
        new(T("Famille"), "", "#1fa463", T("Abonnements, Wi-Fi, comptes de la maison")),
        new(T("Couple"), "", "#e5484d", T("Banque, factures, comptes communs")),
        new(T("Équipe"), "", "#1a6ef5", T("Outils et accès partagés au travail")),
        new(T("Autre"), "", "#7c4dff", T("Un nom de ton choix")),
    ];

    public static string Error(Exception e) => e switch
    {
        ShareException { Code: "CODE_WRONG" } => T("Code incorrect. Vérifie les six mots et leur ordre."),
        ShareException { Code: "EXPIRED" } => T("Invitation expirée. Demande une nouvelle invitation."),
        ShareException { Code: "STALE" } => T("Invitation annulée ou plus valable. Demande une nouvelle invitation."),
        ShareException { Code: "LOCATE" } => T("Le coffre partagé est introuvable sur cet ordinateur."),
        ShareException { Code: "NAME" } => T("Indique le prénom de la personne à inviter."),
        ShareException { Code: "ACCEPTED" } => T("Cette invitation a déjà été acceptée."),
        ShareException { Code: "SELF" } => T("C'est ta propre invitation. Envoie-la à la personne invitée."),
        ShareException { Code: "ALREADY" } => T("Ce coffre partagé est déjà dans ton asukey."),
        ShareException { Code: "INVALID" or "FORMAT" } => T("Invitation non valable ou modifiée."),
        ShareException { Code: "OTHER_VAULT" } => T("Ce fichier correspond à un autre coffre partagé."),
        ShareException { Code: "NOT_OWNER" } => T("Seul le propriétaire du coffre peut inviter."),
        UnauthorizedAccessException => T("Accès refusé au dossier partagé. Il doit être partagé avec l'autorisation de modifier."),
        _ => e.Message,
    };

    /// <summary>Temps écoulé lisible : « à l'instant », « il y a 5 min », « hier »…</summary>
    public static string Ago(long unixMs)
    {
        var d = DateTimeOffset.Now - DateTimeOffset.FromUnixTimeMilliseconds(unixMs);
        if (d.TotalMinutes < 1) return T("à l'instant");
        if (d.TotalHours < 1) return T("il y a {0} min", (int)d.TotalMinutes);
        if (d.TotalDays < 1) return T("il y a {0} h", (int)d.TotalHours);
        if (d.TotalDays < 2) return T("hier");
        if (d.TotalDays < 7) return T("il y a {0} jours", (int)d.TotalDays);
        return Ui.Date(unixMs);
    }

    private static Border Step(string number, string title, string text) => new()
    {
        Padding = new Thickness(12, 10, 12, 10), CornerRadius = Theme.RadiusControl, Background = Theme.Surface2,
        Child = Ui.H(10, new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = Theme.Accent, VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = number, FontSize = Theme.Caption, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        }, Ui.V(2, Ui.Text(title, 13.5, bold: true), Ui.Text(text, 12.5, muted: true))),
    };

    /* ================= Assistant de création ================= */

    /// <summary>Nouveau coffre partagé : modèle, nom, service de stockage ; puis invitation. <paramref name="itemId"/> : élément à y placer.</summary>
    public static async Task<string?> CreateAsync(AppHost host, ShellView? shell, string? itemId = null)
    {
        var s = host.Session!;
        if (!s.Policy.AllowSharing) { await Dialogs.InfoAsync(T("Partage désactivé"), T("Le partage est désactivé par ton organisation.")); return null; }
        var templates = Templates();
        var chosen = templates[0];
        var name = new TextBox { Header = T("Nom du coffre"), Text = chosen.Name, MaxLength = 80 };
        var tiles = new Grid { ColumnSpacing = 8 };
        var tileButtons = new List<Button>();
        void Paint()
        {
            for (var i = 0; i < tileButtons.Count; i++)
                Ui.Paint(tileButtons[i], templates[i] == chosen ? Theme.AccentSoft : Theme.Surface2, Theme.Hover, Theme.Ink, templates[i] == chosen ? Theme.Accent : Theme.Line);
        }
        for (var i = 0; i < templates.Length; i++)
        {
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var t = templates[i];
            var b = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(6, 10, 6, 10),
                CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(1.5),
                Content = Ui.V(6, Ui.Icon(t.Glyph, 22, new SolidColorBrush(Theme.Parse(t.Color))), Ui.Text(t.Name, 13, bold: true)),
            };
            ToolTipService.SetToolTip(b, t.Hint);
            b.Click += (_, _) =>
            {
                if (templates.Any(x => x.Name == name.Text.Trim()) || name.Text.Trim().Length == 0) name.Text = t == templates[^1] ? "" : t.Name;
                chosen = t; Paint();
                if (t == templates[^1]) name.Focus(FocusState.Programmatic);
            };
            Grid.SetColumn(b, i); tiles.Children.Add(b); tileButtons.Add(b);
        }
        Paint();

        // Où ranger le fichier partagé : services détectés, ou un autre dossier (NAS, dossier réseau).
        var roots = SyncFolders.Roots().ToList();
        var places = new RadioButtons { Header = T("Où le ranger ?"), MaxColumns = 1 };
        foreach (var (provider, path) in roots)
            places.Items.Add(new RadioButton { Content = Ui.V(0, Ui.Text(provider, 13.5, bold: true), Ui.Text(Path.Combine(path, SharedVaults.SharedFolder), 11.5, muted: true)), Tag = path });
        places.Items.Add(new RadioButton { Content = Ui.V(0, Ui.Text(T("Autre dossier…"), 13.5, bold: true), Ui.Text(T("NAS, dossier réseau, Nextcloud…"), 11.5, muted: true)), Tag = "" });
        places.SelectedIndex = 0;
        var error = new TextBlock { Foreground = Theme.Bad, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Caption };

        var content = Ui.V(14,
            Ui.Text(T("Chiffré pour chaque membre. Le service de stockage ne peut pas le lire."), 13, muted: true),
            Ui.Text(T("À quoi va-t-il servir ?"), 13.5, bold: true), tiles, name, places,
            Ui.Text(roots.Count == 0
                ? T("Aucun dossier synchronisé détecté. Choisis un dossier accessible aux autres membres.")
                : T("Ce dossier devra être partagé avec les personnes invitées."), 12, muted: true),
            error);
        string? created = null;
        var d = new ContentDialog
        {
            Title = T("Nouveau coffre partagé"), Content = Ui.DialogScroll(content),
            PrimaryButtonText = T("Créer et inviter"), CloseButtonText = T("Annuler"),
        };
        d.PrimaryButtonClick += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            VaultRef? added = null;
            var dialogHidden = false;
            try
            {
                var n = name.Text.Trim();
                if (n.Length == 0) { error.Text = T("Donne un nom au coffre."); e.Cancel = true; return; }
                var root = (places.SelectedItem as RadioButton)?.Tag as string ?? "";
                string file;
                if (root.Length == 0)
                {
                    dialogHidden = true;
                    d.Hide();
                    var folder = await Ui.PickFolderAsync();
                    if (folder == null) return;
                    // Nom de fichier assaini (caractères interdits Windows).
                    var safe = new string(n.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim();
                    if (safe.Length == 0) safe = "Coffre partagé";
                    file = Path.Combine(folder, safe + SharedVaults.Extension);
                }
                else file = SharedVaults.SuggestedFile(root, n);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                added = await host.VaultAsync(() => s.AddVault(n, chosen.Color));
                if (itemId != null && s.Items.FirstOrDefault(i => i.Id == itemId) is { } it && s.CanEdit(it.VaultId))
                {
                    var c = it.Clone(); c.VaultId = added.Id; await host.VaultAsync(() => s.Upsert(c));
                }
                await host.VaultAsync(() => s.Shared.MakeShared(added.Id, file));
                created = added.Id;
            }
            catch (Exception ex) when (ex is ShareException or VaultException or IOException or UnauthorizedAccessException)
            {
                if (added != null)
                {
                    try { await host.VaultAsync(() => s.DeleteVault(added.Id)); } catch (VaultException) { }
                }
                // Dialogue déjà masqué (choix de dossier) : erreur dans une boîte séparée.
                if (dialogHidden) await Dialogs.ErrorAsync(Error(ex));
                else { error.Text = Error(ex); e.Cancel = true; }
            }
            finally { deferral.Complete(); }
        };
        await Dialogs.ShowAsync(d);
        if (created == null) return null;
        host.Notify(T("« {0} » est créé. Invite les membres.", name.Text.Trim()));
        shell?.Go("vault:" + created);
        await InviteAsync(host, created, first: true);
        return created;
    }

    /// <summary>Partager un coffre personnel existant : choix du service, puis invitation.</summary>
    public static async Task ShareExistingAsync(AppHost host, ShellView? shell, string vaultId)
    {
        var s = host.Session!;
        var v = s.Vaults.FirstOrDefault(x => x.Id == vaultId && !x.Shared);
        if (v == null) return;
        if (!s.Policy.AllowSharing) { await Dialogs.InfoAsync(T("Partage désactivé"), T("Le partage est désactivé par ton organisation.")); return; }
        var roots = SyncFolders.Roots().ToList();
        var places = new RadioButtons { Header = T("Où le ranger ?"), MaxColumns = 1 };
        foreach (var (provider, path) in roots)
            places.Items.Add(new RadioButton { Content = Ui.V(0, Ui.Text(provider, 13.5, bold: true), Ui.Text(Path.Combine(path, SharedVaults.SharedFolder), 11.5, muted: true)), Tag = path });
        places.Items.Add(new RadioButton { Content = Ui.V(0, Ui.Text(T("Autre dossier…"), 13.5, bold: true), Ui.Text(T("NAS, dossier réseau, Nextcloud…"), 11.5, muted: true)), Tag = "" });
        places.SelectedIndex = 0;
        var error = new TextBlock { Foreground = Theme.Bad, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Caption };
        var done = false;
        var d = new ContentDialog
        {
            Title = T("Partager « {0} »", v.Name),
            Content = Ui.V(14,
                Ui.Text(T("Ses {0} éléments sont placés dans un fichier chiffré que tu partages avec les membres. Le service de stockage ne peut pas le lire.", s.Items.Count(i => i.VaultId == vaultId)), 13, muted: true),
                places, error),
            PrimaryButtonText = T("Partager et inviter"), CloseButtonText = T("Annuler"),
        };
        d.PrimaryButtonClick += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            var dialogHidden = false;
            try
            {
                var root = (places.SelectedItem as RadioButton)?.Tag as string ?? "";
                string file;
                if (root.Length == 0)
                {
                    dialogHidden = true;
                    d.Hide();
                    var folder = await Ui.PickFolderAsync();
                    if (folder == null) return;
                    var safe = new string(v.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c).ToArray()).Trim();
                    if (safe.Length == 0) safe = "Coffre partagé";
                    file = Path.Combine(folder, safe + SharedVaults.Extension);
                }
                else file = SharedVaults.SuggestedFile(root, v.Name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await host.VaultAsync(() => s.Shared.MakeShared(vaultId, file));
                done = true;
            }
            catch (Exception ex) when (ex is ShareException or VaultException or IOException or UnauthorizedAccessException)
            {
                if (dialogHidden) await Dialogs.ErrorAsync(Error(ex));
                else { error.Text = Error(ex); e.Cancel = true; }
            }
            finally { deferral.Complete(); }
        };
        await Dialogs.ShowAsync(d);
        if (!done) return;
        shell?.Go("vault:" + vaultId);
        await InviteAsync(host, vaultId, first: true);
    }

    /* ================= Inviter ================= */

    public static async Task InviteAsync(AppHost host, string vaultId, bool first = false)
    {
        var s = host.Session!;
        var v = s.Vaults.FirstOrDefault(x => x.Id == vaultId);
        if (v == null || !v.IsOwner) return;
        var who = new TextBox { Header = T("Prénom de la personne"), PlaceholderText = T("Par exemple : Marie"), MaxLength = 60 };
        var role = new RadioButtons { Header = T("Elle pourra…"), MaxColumns = 1 };
        role.Items.Add(new RadioButton { Content = Ui.V(0, Ui.Text(T("Ajouter et modifier"), 13.5, bold: true), Ui.Text(T("Idéal pour la famille ou l'équipe proche"), 11.5, muted: true)), Tag = "editor" });
        role.Items.Add(new RadioButton { Content = Ui.V(0, Ui.Text(T("Voir et copier seulement"), 13.5, bold: true), Ui.Text(T("Elle ne peut rien changer"), 11.5, muted: true)), Tag = "viewer" });
        role.SelectedIndex = 0;
        var days = Ui.Combo(new[] { (3, T("3 jours")), (7, T("7 jours")), (14, T("14 jours")), (30, T("30 jours")) }, 7, _ => { });
        days.Header = T("Valable");
        var error = new TextBlock { Foreground = Theme.Bad, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Caption };
        (string Code, string File, PendingInvite Invite)? made = null;
        var d = new ContentDialog
        {
            Title = first ? T("Qui invites-tu dans « {0} » ?", v.Name) : T("Inviter dans « {0} »", v.Name),
            Content = Ui.V(14,
                Ui.Text(T("asukey crée une invitation et un code de six mots. La personne saisit ce code dans son asukey."), 13, muted: true),
                who, role, days, error),
            PrimaryButtonText = T("Créer l'invitation"), CloseButtonText = first ? T("Plus tard") : T("Annuler"),
        };
        d.Opened += (_, _) => who.Focus(FocusState.Programmatic);
        d.PrimaryButtonClick += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                var r = (role.SelectedItem as RadioButton)?.Tag as string ?? "viewer";
                var n = who.Text.Trim();
                var length = days.SelectedIndex switch { 0 => 3, 2 => 14, 3 => 30, _ => 7 };
                // Argon2id (64 Mio) : quelques dixièmes de seconde, hors du fil de l'interface.
                made = await Task.Run(() => s.Shared.CreateInvitation(vaultId, n, r, length));
            }
            catch (Exception ex) when (ex is ShareException or VaultException or IOException or UnauthorizedAccessException) { error.Text = Error(ex); e.Cancel = true; }
            finally { deferral.Complete(); }
        };
        await Dialogs.ShowAsync(d);
        if (made is { } m) await ShowInvitationAsync(host, v, m.Code, m.File, m.Invite);
    }

    /// <summary>Invitation prête : le code en grand, le message à envoyer, et comment partager le dossier.</summary>
    private static async Task ShowInvitationAsync(AppHost host, VaultView v, string code, string file, PendingInvite inv)
    {
        var provider = SyncFolders.ProviderOf(file);
        var folder = Path.GetDirectoryName(file)!;
        var expires = Ui.Date(inv.Expires);
        var message = T("Je t'invite dans mon coffre « {0} » sur asukey.", v.Name) + "\n\n"
            + (provider != null ? T("1. Ajoute le dossier « {0} » que je viens de partager avec toi à ton {1} (« Partagés avec moi » › Ajouter à mon {1}).", Path.GetFileName(folder), provider)
                                : T("1. Vérifie que tu as accès au dossier partagé « {0} ».", Path.GetFileName(folder))) + "\n"
            + T("2. Ouvre asukey › Partage › « J'ai reçu une invitation ».") + "\n"
            + T("3. Tape ce code : {0}", code) + "\n\n"
            + T("L'invitation expire le {0}.", expires);
        var big = new TextBlock
        {
            Text = code.Replace("-", " · ", StringComparison.Ordinal), FontFamily = Theme.Mono, FontSize = Theme.Subtitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Theme.AccentText, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        };
        var codeCard = new Border { Child = big, Padding = new Thickness(16, 14, 16, 14), CornerRadius = Theme.RadiusCard, Background = Theme.AccentSoft };
        var buttons = Ui.H(8,
            Ui.Button(T("Copier le message"), () => host.CopyPublic(message, T("Message copié.")), accent: true, glyph: ""),
            Ui.Button(T("Envoyer par e-mail"), () => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("mailto:?subject=" + Uri.EscapeDataString(T("Invitation à mon coffre asukey « {0} »", v.Name)) + "&body=" + Uri.EscapeDataString(message))), glyph: ""),
            Ui.Button(T("Copier le code"), () => host.CopyPublic(code, T("Code copié.")), glyph: ""));
        var shareHelp = provider is "OneDrive" or "Google Drive" or "Dropbox" or "pCloud" or "iCloud"
            ? T("Partage le dossier « {0} » avec {1} dans {2}, avec l'autorisation de modifier. Il contient l'invitation et le coffre.", Path.GetFileName(folder), inv.For, provider)
            : T("Vérifie que {0} peut modifier le dossier « {1} ».", inv.For, folder);
        await Dialogs.ShowAsync(new ContentDialog
        {
            Title = T("Invitation prête pour {0}", inv.For),
            Content = Ui.DialogScroll(Ui.V(14,
                    Ui.Text(T("Transmets ce code à {0}. Valable jusqu'au {1}.", inv.For, expires), 13),
                    codeCard, buttons,
                    Ui.Banner(shareHelp, "info", Ui.Subtle(T("Ouvrir le dossier"), () => _ = Windows.System.Launcher.LaunchFolderPathAsync(folder), "")),
                    Ui.Text(T("Quand {0} aura saisi le code, asukey l'ajoutera au coffre. Suis l'invitation dans la page Partage.", inv.For), 12, muted: true))),
            CloseButtonText = T("Terminé"),
        });
    }

    /* ================= Rejoindre ================= */

    /// <summary>« J'ai reçu une invitation » : invitations trouvées dans les dossiers synchronisés (ou fichier choisi), puis le code.</summary>
    public static async Task JoinAsync(AppHost host, ShellView? shell)
    {
        var s = host.Session!;
        var found = await Task.Run(() => s.Shared.FindInvitations().ToList());
        var list = new RadioButtons { MaxColumns = 1 };
        void AddCard(InvitationFound f)
        {
            var inv = f.Invitation;
            var card = Ui.V(2,
                Ui.Text(T("« {0} » de la part de {1}", inv.VaultName, inv.OwnerName), 14, bold: true),
                Ui.Text(T("{0} · expire le {1}", inv.Role == "editor" ? T("Ajouter et modifier") : T("Voir et copier seulement"), Ui.Date(inv.Expires)), 12, muted: true),
                Ui.Text(T("Identité de {0} : {1}", inv.OwnerName, inv.OwnerEmojis), 12.5));
            list.Items.Add(new RadioButton { Content = card, Tag = f });
        }
        foreach (var f in found) AddCard(f);
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        var none = Ui.Text(T("Aucune invitation trouvée. Vérifie que le dossier partagé apparaît dans ton OneDrive ou Google Drive, ou choisis le fichier d'invitation."), 12.5, muted: true);
        none.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var pick = Ui.Subtle(T("Choisir un fichier d'invitation…"), async () =>
        {
            var file = await Ui.PickOpenAsync(ShareInvitation.Extension);
            if (file == null) return;
            try
            {
                var inv = SharedVaults.ReadInvitation(file);
                AddCard(new InvitationFound(file, inv));
                list.SelectedIndex = list.Items.Count - 1;
                none.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) when (ex is ShareException or IOException) { await Dialogs.ErrorAsync(Error(ex)); }
        }, "");
        var code = new TextBox { Header = T("Code reçu (six mots)"), PlaceholderText = T("par exemple : tigre velours nuage…"), FontFamily = Theme.Mono };
        var error = new TextBlock { Foreground = Theme.Bad, TextWrapping = TextWrapping.Wrap, FontSize = Theme.Caption };
        var legacy = Ui.Subtle(T("J'ai reçu un fichier .coffre-partage (ancienne méthode)"), () => { }, "");
        string? joined = null; bool pending = false; string owner = "";
        var d = new ContentDialog
        {
            Title = T("Rejoindre un coffre partagé"),
            Content = Ui.DialogScroll(Ui.V(12, list, none, pick, code,
                Ui.Text(T("Compare ces emojis avec la personne qui t'invite, de vive voix ou par téléphone. S'ils sont identiques, l'invitation vient bien d'elle."), 12, muted: true),
                error, legacy)),
            PrimaryButtonText = T("Rejoindre"), CloseButtonText = T("Annuler"),
        };
        legacy.Click += (_, _) => { d.Hide(); _ = VaultDialogs.JoinAsync(host); };
        d.Opened += (_, _) => code.Focus(FocusState.Programmatic);
        d.PrimaryButtonClick += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                if ((list.SelectedItem as RadioButton)?.Tag is not InvitationFound f) { error.Text = T("Choisis une invitation (ou son fichier)."); e.Cancel = true; return; }
                if (code.Text.Trim().Length == 0) { error.Text = T("Tape le code reçu."); e.Cancel = true; return; }
                error.Text = T("Vérification du code…"); error.Foreground = Theme.Ink2;
                string? sharedFile = null;
                while (true)
                {
                    try
                    {
                        joined = await Task.Run(() => s.Shared.AcceptInvitation(f.File, code.Text, sharedFile));
                        break;
                    }
                    catch (ShareException ex) when (ex.Code == "LOCATE" && sharedFile == null)
                    {
                        // Coffre partagé introuvable : on le demande une fois.
                        sharedFile = await Ui.PickOpenAsync(SharedVaults.Extension);
                        if (sharedFile == null) throw;
                    }
                }
                owner = f.Invitation.OwnerName;
                pending = s.Data.Vaults.FirstOrDefault(x => x.Id == joined)?.Share?.Pending == true;
            }
            catch (Exception ex) when (ex is ShareException or VaultException or IOException or UnauthorizedAccessException)
            {
                error.Foreground = Theme.Bad; error.Text = Error(ex); e.Cancel = true;
            }
            finally { deferral.Complete(); }
        };
        await Dialogs.ShowAsync(d);
        if (joined == null) return;
        var name = s.Vaults.FirstOrDefault(x => x.Id == joined)?.Name ?? "";
        host.Notify(pending
            ? T("Tu as rejoint « {0} ». Lecture seule jusqu'à ce que {1} confirme ton accès.", name, owner)
            : T("Tu as rejoint « {0} »", name));
        shell?.Go("vault:" + joined);
    }

    /* ================= Partager un élément ================= */

    /// <summary>Sous-menu « Partager avec… » d'un élément : coffres partagés modifiables, ou nouveau coffre partagé.</summary>
    public static MenuFlyoutSubItem? ItemMenu(AppHost host, ShellView shell, VaultItem it)
    {
        var s = host.Session!;
        if (!s.Policy.AllowSharing || it.DeletedAt != null || !s.CanEdit(it.VaultId)) return null;
        var sub = new MenuFlyoutSubItem { Text = T("Partager avec…"), Icon = Ui.Icon("") };
        foreach (var v in s.Vaults.Where(v => v.Shared && v.Id != it.VaultId && s.CanEdit(v.Id)))
        {
            var mi = new MenuFlyoutItem { Text = v.Name, Icon = Ui.Icon("", 14, new SolidColorBrush(Theme.Parse(v.Color))) };
            var target = v;
            mi.Click += async (_, _) =>
            {
                var members = s.Shared.MemberList(target.Id).Where(m => !m.IsMe).Select(m => m.Name).ToList();
                var who = members.Count == 0 ? T("Les futurs membres") : string.Join(", ", members);
                if (!await Dialogs.ConfirmAsync(null, T("Partager « {0} » ?", it.Title), T("« {0} » passe dans le coffre partagé « {1} ». {2} pourront le voir.", it.Title, target.Name, who), T("Partager"))) return;
                try
                {
                    var c = it.Clone(); c.VaultId = target.Id; await host.VaultAsync(() => s.Upsert(c));
                    host.Notify(T("« {0} » est partagé dans « {1} ».", it.Title, target.Name));
                    shell.OpenItem(it.Id);
                }
                catch (Exception ex) when (ex is ShareException or VaultException or IOException) { await Dialogs.ErrorAsync(Error(ex)); }
            };
            sub.Items.Add(mi);
        }
        if (sub.Items.Count > 0) sub.Items.Add(new MenuFlyoutSeparator());
        var create = new MenuFlyoutItem { Text = T("Nouveau coffre partagé…"), Icon = Ui.Icon("") };
        create.Click += (_, _) => _ = CreateAsync(host, shell, it.Id);
        sub.Items.Add(create);
        return sub;
    }
}
