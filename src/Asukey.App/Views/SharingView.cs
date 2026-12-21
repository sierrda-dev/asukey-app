using Asukey.App.Services;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Page Partage (0.1.5.2) : accueil qui explique le partage en trois étapes, coffres partagés (membres, invitations
/// en cours, état du fichier), invitations reçues et activité récente des autres membres.
/// </summary>
public sealed class SharingView : UserControl
{
    private readonly AppHost _host;
    private readonly ShellView _shell;
    private IReadOnlyList<InvitationFound> _received = Array.Empty<InvitationFound>();

    public SharingView(AppHost host, ShellView shell)
    {
        _host = host; _shell = shell;
        Background = Theme.Bg;
        Build();
        _ = ScanAsync();
    }

    /// <summary>Invitations reçues : recherche dans les dossiers synchronisés, hors du fil de l'interface.</summary>
    private async Task ScanAsync()
    {
        var s = _host.Session;
        if (s == null || !s.Policy.AllowSharing) return;
        var found = await Task.Run(() => s.Shared.FindInvitations());
        if (_host.Session == null) return; // verrouillé pendant l'attente
        if (found.Count == _received.Count) return;
        _received = found;
        Build();
    }

    public void Refresh() { if (_host.Session != null) Build(); }

    private void Build()
    {
        var s = _host.Session!;
        var root = new StackPanel { Spacing = 18, Padding = new Thickness(32, 22, 32, 48), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Stretch };
        var shared = s.Vaults.Where(v => v.Shared).ToList();

        /* ---------- En-tête ---------- */
        var head = new Grid { ColumnSpacing = 16 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Ui.V(8,
            Ui.H(12, Ui.Icon("", 26, Theme.Ink2), Ui.Heading(T("Partage"), 28)),
            new TextBlock { Text = T("Partage des mots de passe avec ta famille ou ton équipe. Chaque coffre partagé est chiffré pour ses membres et synchronisé par OneDrive, Google Drive ou Dropbox."), FontSize = Theme.Body, Foreground = Theme.Ink2, TextWrapping = TextWrapping.Wrap, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, LineHeight = 20 }));
        if (s.Policy.AllowSharing)
        {
            var actions = Ui.H(8,
                Ui.Button(T("J'ai reçu une invitation"), () => _ = ShareFlows.JoinAsync(_host, _shell), glyph: ""),
                Ui.Button(T("Nouveau coffre partagé"), () => _ = ShareFlows.CreateAsync(_host, _shell), accent: true, glyph: ""));
            actions.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(actions, 1); head.Children.Add(actions);
        }
        root.Children.Add(head);

        if (!s.Policy.AllowSharing)
        {
            root.Children.Add(Ui.Banner(T("Le partage est désactivé par ton organisation."), "warn"));
            Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
            return;
        }

        /* ---------- Invitations reçues ---------- */
        if (_received.Count > 0)
            root.Children.Add(Ui.Banner(_received.Count == 1
                    ? T("{0} t'invite dans « {1} ».", _received[0].Invitation.OwnerName, _received[0].Invitation.VaultName)
                    : T("Tu as {0} invitations en attente.", _received.Count), "info",
                Ui.Button(T("Rejoindre…"), () => _ = ShareFlows.JoinAsync(_host, _shell), accent: true)));

        /* ---------- Accueil : comment ça marche ---------- */
        if (shared.Count == 0) root.Children.Add(Welcome());
        else
        {
            root.Children.Add(Ui.Subtitle(T("Tes coffres partagés")));
            foreach (var v in shared) root.Children.Add(VaultCard(v));

            /* ---------- Activité ---------- */
            // Les 5 dernières, puis « Tout afficher » (0.2.0) : la page reste courte.
            var activity = s.Shared.Activity(max: _allActivity ? 50 : 6);
            if (activity.Count > 0)
            {
                root.Children.Add(Ui.Subtitle(T("Activité récente")));
                var rows = Ui.V(10);
                foreach (var a in activity.Take(_allActivity ? 50 : 5))
                {
                    var by = a.By.Length == 0 ? T("Quelqu'un") : a.By;
                    var text = a.Deleted ? T("{0} a mis « {1} » à la corbeille", by, a.ItemTitle) : T("{0} a modifié « {1} »", by, a.ItemTitle);
                    var row = new Grid { ColumnSpacing = 12 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(Face(by, IsMe(by), 28));
                    var mid = Ui.V(0, Ui.Text(text, 13.5), Ui.Text(a.VaultName, 12, muted: true)); Grid.SetColumn(mid, 1); row.Children.Add(mid);
                    var when = Ui.Text(ShareFlows.Ago(a.When), 12, muted: true); when.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(when, 2); row.Children.Add(when);
                    rows.Children.Add(row);
                }
                if (!_allActivity && activity.Count > 5)
                {
                    // Lien bleu avec flèche, comme « Afficher les éléments » de la Sentinelle.
                    var more = new HyperlinkButton { Foreground = Theme.AccentText, Padding = new Thickness(4, 4, 4, 0), HorizontalAlignment = HorizontalAlignment.Left };
                    more.Content = Ui.H(8, new TextBlock { Text = T("Tout afficher"), FontSize = Theme.Body }, Ui.Icon("\uE72A", 12, Theme.AccentText));
                    more.Click += (_, _) => { _allActivity = true; Build(); };
                    rows.Children.Add(more);
                }
                root.Children.Add(Ui.Card(rows));
            }
        }

        /* ---------- Sécurité, en bref ---------- */
        root.Children.Add(Ui.Card(Ui.V(6,
            Ui.H(8, Ui.Icon("", 16, Theme.Good), Ui.Text(T("Comment c'est protégé"), 14, bold: true)),
            Ui.Text(T("Chaque coffre partagé a sa propre clé, chiffrée pour chaque membre. Le service de stockage ne voit qu'un fichier illisible. Un code d'invitation ne sert qu'une fois et expire. Une personne non confirmée ne peut rien modifier. Retirer un membre change la clé du coffre."), 12.5, muted: true))));

        Content = SlimScroll.Wrap(new ScrollViewer { Content = root });
    }

    /// <summary>Accueil quand aucun coffre n'est encore partagé : trois étapes illustrées et les deux actions.</summary>
    private UIElement Welcome()
    {
        var steps = new Grid { ColumnSpacing = 14 };
        (string glyph, string title, string text)[] items =
        [
            ("", T("1. Crée un coffre partagé"), T("Choisis un modèle (Famille, Couple, Équipe) et un emplacement.")),
            ("", T("2. Invite en un message"), T("asukey crée un code de six mots à envoyer à la personne.")),
            ("", T("3. Tout le monde est à jour"), T("Les modifications sont synchronisées en quelques secondes. L'activité indique qui a changé quoi.")),
        ];
        for (var i = 0; i < items.Length; i++)
        {
            steps.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var (glyph, title, text) = items[i];
            var bubble = new Border
            {
                Width = 48, Height = 48, CornerRadius = new CornerRadius(24), Background = Theme.AccentSoft, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new FontIcon { Glyph = glyph, FontFamily = Theme.Icons, FontSize = 20, Foreground = Theme.AccentText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var card = Ui.Card(Ui.V(10, bubble, Ui.Text(title, 15, bold: true), Ui.Text(text, 13, muted: true)), 20);
            Grid.SetColumn(card, i); steps.Children.Add(card);
        }
        var hero = Ui.V(18,
            new Border
            {
                CornerRadius = Theme.RadiusCard, Padding = new Thickness(28, 26, 28, 26),
                Background = new LinearGradientBrush
                {
                    StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1),
                    GradientStops = { new GradientStop { Color = Theme.Parse("#2f6df6"), Offset = 0 }, new GradientStop { Color = Theme.Parse("#7c4dff"), Offset = 1 } },
                },
                Child = Ui.V(10,
                    new TextBlock { Text = T("Partage tes mots de passe, simplement"), FontSize = Theme.TitleSize, FontFamily = Theme.Display, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Theme.White, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = T("Partage les comptes communs, comme le Wi-Fi ou les abonnements. Tes mots de passe personnels restent privés."), FontSize = Theme.Body, Foreground = Theme.White, Opacity = 0.92, TextWrapping = TextWrapping.Wrap, MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left },
                    Ui.H(8,
                        Ui.Paint(new Button { Content = Ui.H(8, Ui.Icon("", 14, Theme.Ink), Ui.Text(T("Créer mon premier coffre partagé"), 14, bold: true)), Padding = new Thickness(16, 9, 16, 9), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0) },
                            Theme.White, Theme.Surface2, Theme.Ink).WithClick(() => _ = ShareFlows.CreateAsync(_host, _shell)),
                        Ui.Paint(new Button { Content = Ui.Text(T("J'ai reçu une invitation"), 14), Padding = new Thickness(16, 9, 16, 9), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(1), BorderBrush = Theme.White },
                            Theme.Transparent, Theme.Soft(Theme.White, 0x22), Theme.White).WithClick(() => _ = ShareFlows.JoinAsync(_host, _shell)))),
            },
            steps);
        return hero;
    }

    private bool _allActivity;

    /// <summary>
    /// Visage d'une personne (0.2.0) : toi, avec ta photo de profil partout (activité, membres) ; les autres, avec
    /// leurs initiales. Avant, la même personne apparaissait en « ER », « E » et en photo selon l'endroit.
    /// </summary>
    private FrameworkElement Face(string name, bool me, double size)
    {
        var p = _host.Session?.Data.Profile;
        var shown = me && p != null && p.FullName.Length > 0 ? p.FullName : name;
        return Ui.Avatar(shown, me ? p?.Photo : null, size);
    }

    /// <summary>L'auteur d'une modification est-il l'utilisateur ? (nom du profil ou nom de membre « moi »)</summary>
    private bool IsMe(string by)
    {
        var s = _host.Session;
        if (s == null || by.Length == 0) return false;
        if (string.Equals(by, s.Data.Profile?.FullName, StringComparison.OrdinalIgnoreCase)) return true;
        return s.Vaults.Where(v => v.Shared).Any(v => s.Shared.MemberList(v.Id).Any(m => m.IsMe && string.Equals(m.Name, by, StringComparison.OrdinalIgnoreCase)));
    }

    private UIElement VaultCard(VaultView v)
    {
        var s = _host.Session!;
        var members = s.Shared.MemberList(v.Id);
        var invites = s.Shared.Invitations(v.Id).Where(i => i.Open).ToList();
        var pending = s.Data.Vaults.FirstOrDefault(x => x.Id == v.Id)?.Share?.Pending == true;

        var g = new Grid { ColumnSpacing = 16 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var color = Theme.Parse(v.Color);
        g.Children.Add(new Border
        {
            Width = 46, Height = 46, CornerRadius = Theme.Tile(46), Background = new SolidColorBrush(color), VerticalAlignment = VerticalAlignment.Top,
            Child = new FontIcon { Glyph = "", FontFamily = Theme.Icons, FontSize = 20, Foreground = Theme.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });

        var role = v.IsOwner ? T("Propriétaire") : pending ? T("En attente") : v.Role == "editor" ? T("Modification") : T("Lecture seule");
        var title = Ui.H(10, Ui.Text(v.Name, 17, bold: true, wrap: false), Ui.Chip(role));
        var (statusText, statusColor) = v.Status switch
        {
            "missing" => (T("Fichier introuvable sur cet ordinateur"), Theme.Warn),
            "invalid" => (T("Fichier partagé illisible ou modifié"), Theme.Bad),
            "revoked" => (T("Ton accès a été retiré par {0}", v.OwnerName ?? "?"), Theme.Bad),
            "waiting" => (T("En attente de confirmation par {0}", v.OwnerName ?? "?"), Theme.Warn),
            _ when pending => (T("Lecture seule jusqu'à ce que {0} confirme ton accès", v.OwnerName ?? "?"), Theme.Warn),
            _ => (s.Shared.LastWrite(v.Id) is { } t ? T("À jour · dernière modification {0}", ShareFlows.Ago(new DateTimeOffset(t, TimeSpan.Zero).ToUnixTimeMilliseconds())) : T("À jour"), Theme.Good),
        };
        var status = Ui.H(6, new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = statusColor, VerticalAlignment = VerticalAlignment.Center }, Ui.Text(statusText, 12.5, muted: true));

        // Membres : pastilles (initiales) avec le nom et l'empreinte emoji en info-bulle.
        var faces = Ui.H(0);
        foreach (var m in members.Take(8))
        {
            var face = new Border { Child = Face(m.Name, m.IsMe, 30), BorderBrush = Theme.Surface, BorderThickness = new Thickness(2), CornerRadius = Theme.Tile(34), Margin = new Thickness(faces.Children.Count == 0 ? 0 : -6, 0, 0, 0) };
            ToolTipService.SetToolTip(face, $"{m.Name}{(m.IsMe ? " (" + T("toi") + ")" : "")} · {(m.Role == "owner" ? T("Propriétaire") : m.Role == "editor" ? T("Modification") : T("Lecture seule"))}\n{T("Identité")} : {m.Emojis}");
            faces.Children.Add(face);
        }
        var count = Ui.Text(members.Count == 1 ? T("Toi seul pour l'instant") : T("{0} membres", members.Count), 12.5, muted: true);
        count.VerticalAlignment = VerticalAlignment.Center; count.Margin = new Thickness(14, 0, 0, 0);
        var people = Ui.H(0, faces, count);

        var mid = Ui.V(8, title, status, people);
        foreach (var inv in invites)
        {
            var chip = Ui.Chip(T("{0} · invitation envoyée · expire {1}", inv.For, Ui.Date(inv.Expires)), Theme.AccentText, Theme.AccentSoft, "");
            var cancel = Ui.Subtle(T("Annuler"), async () =>
            {
                if (!await Dialogs.ConfirmAsync(null, T("Annuler l'invitation de {0} ?", inv.For), T("Le code ne fonctionnera plus. La clé du coffre est renouvelée."), T("Annuler l'invitation"), true)) return;
                try { await _host.VaultAsync(() => s.Shared.CancelInvitation(inv.Id)); Build(); }
                catch (Exception e) when (e is ShareException or VaultException or IOException) { await Dialogs.ErrorAsync(ShareFlows.Error(e)); }
            });
            mid.Children.Add(Ui.H(6, chip, cancel));
        }
        Grid.SetColumn(mid, 1); g.Children.Add(mid);

        // Actions côte à côte sous le texte (0.2.0), plutôt qu'empilées à droite.
        var buttons = Ui.H(8);
        buttons.HorizontalAlignment = HorizontalAlignment.Left;
        buttons.Margin = new Thickness(0, 6, 0, 0);
        if (v.Status is "missing" or "invalid")
            buttons.Children.Add(Ui.Button(T("Retrouver le fichier…"), async () =>
            {
                var f = await Ui.PickOpenAsync(SharedVaults.Extension);
                if (f == null) return;
                try { await _host.VaultAsync(() => s.Shared.Relocate(v.Id, f)); _host.Notify(T("« {0} » retrouvé.", v.Name)); Build(); }
                catch (Exception e) when (e is ShareException or VaultException or IOException) { await Dialogs.ErrorAsync(ShareFlows.Error(e)); }
            }, accent: true, glyph: ""));
        if (v.IsOwner && v.Status == "ok") buttons.Children.Add(Ui.Button(T("Inviter…"), () => _ = ShareFlows.InviteAsync(_host, v.Id), accent: v.Status == "ok", glyph: ""));
        if (v.Status is "ok") buttons.Children.Add(Ui.Button(T("Ouvrir"), () => _shell.Go("vault:" + v.Id), glyph: ""));
        buttons.Children.Add(Ui.Subtle(T("Gérer…"), () => _ = VaultDialogs.ManageAsync(_host, v.Id), ""));
        mid.Children.Add(buttons);
        return Ui.Card(g, 18);
    }
}

internal static class ButtonExtensions
{
    public static Button WithClick(this Button b, Action click) { b.Click += (_, _) => click(); return b; }
}
