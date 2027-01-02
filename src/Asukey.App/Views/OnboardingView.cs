using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Sync;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Premier démarrage (1.0.0) : Suki se réveille et pose ses questions, une par écran. Sa pilule porte la question ; les
/// réponses sont dessous : en bleu celle qu'elle conseille. Le noir et le blanc lui sont réservés.
/// Questions : prénom et photo, mot de passe maître, kit d'urgence, Windows Hello, import, navigateur, logos des sites,
/// clés d'accès ; celles que ce PC ne permet pas sont sautées. Le coffre est créé après la deuxième. Un bilan, puis Suki
/// part se ranger en bas à droite du coffre. « J'ai déjà un coffre » : elle le cherche, l'écran de verrouillage l'ouvre.
/// </summary>
public sealed partial class OnboardingView : Grid
{
    private enum Topic { Name, Password, Kit, Hello, Import, Browser, Logos, Passkeys }

    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly SukiHero _suki = new();
    private readonly ContentControl _answers = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    private readonly Grid _footer = new() { MaxWidth = 640, Height = 48, Margin = new Thickness(24, 8, 24, 20) };
    private readonly Profile _profile = new() { FirstName = "" };
    /// <summary>Ce qui est fait, avec le mot affiché dans le bilan.</summary>
    private readonly Dictionary<Topic, string> _done = [];
    private VaultSession? _session;
    private string? _photo;
    private bool _hello, _passkeys = PasskeyProvider.Supported && Updates.IsPackaged; // sans paquet, Windows refuse les gestionnaires de clés d'accès (0x80073D54)
    private bool _busy;

    public OnboardingView(AppHost host, MainWindow window)
    {
        _host = host; _window = window;
        Background = Theme.Bg;
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var column = new StackPanel { Spacing = 32, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(24, 0, 24, 16), Children = { _suki, _answers } };
        var scroll = new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        // Suki garde la même place d'une question à l'autre, au quart de la hauteur ; la page défile si la fenêtre est basse.
        // Largeur posée ici : laissée au contenu, elle décalerait la pilule à chaque question.
        SizeChanged += (_, e) => { column.Width = Math.Min(688, e.NewSize.Width); column.Margin = new Thickness(0, Math.Clamp(e.NewSize.Height * 0.235, 56, 240), 0, 0); };
        SetRow(_footer, 1);
        Children.Add(scroll); Children.Add(_footer);
        var name = Ui.Styled("asukey", TextKind.CaptionStrong, Theme.Muted);
        name.HorizontalAlignment = HorizontalAlignment.Left; name.VerticalAlignment = VerticalAlignment.Top; name.Margin = new Thickness(20, 15, 0, 0); name.IsHitTestVisible = false;
        Children.Add(name);

        Loaded += OnFirstLoaded;
    }

    private async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        try
        {
            var hello = WindowsHello.IsAvailableAsync();
            await _suki.WakeAsync(Welcome);
            _hello |= await hello;
        }
        catch (Exception ex) { Diagnostics.Log("Premier démarrage : " + ex.Message); }
    }

    /* ---------------- Éléments communs ---------------- */

    private IEnumerable<Topic> Topics => Enum.GetValues<Topic>().Where(t => t switch { Topic.Hello => _hello, Topic.Passkeys => _passkeys, _ => true });

    /// <summary>
    /// Une question : ce que dit Suki, les réponses, et le bas de page. <paramref name="topic"/> : null hors des questions
    /// numérotées. <paramref name="focus"/> : premier contrôle au clavier.
    /// </summary>
    private void Show(Topic? topic, Mood mood, string title, string detail, UIElement answers, Control? focus = null, Action? back = null, bool skip = false)
    {
        _suki.Say(mood, title, detail);
        _answers.Content = answers;
        Motion.Enter(answers, 260, 10);
        if (focus != null) { if (focus.IsLoaded) focus.Focus(FocusState.Programmatic); else focus.Loaded += (_, _) => focus.Focus(FocusState.Programmatic); }

        _footer.Children.Clear();
        if (back != null)
        {
            var b = Quiet(T("Retour"), back);
            b.HorizontalAlignment = HorizontalAlignment.Left;
            _footer.Children.Add(b);
        }
        if (topic is { } now)
        {
            var topics = Topics.ToList();
            var at = topics.IndexOf(now);
            var dots = Ui.H(4); dots.HorizontalAlignment = HorizontalAlignment.Center;
            for (var i = 0; i < topics.Count; i++) dots.Children.Add(new Border { Width = i == at ? 24 : 8, Height = 5, CornerRadius = Theme.Pill(5), Background = i <= at ? Theme.Ink : Theme.SearchLine, Opacity = i <= at || Theme.HighContrast ? 1 : 0.45 });
            AutomationProperties.SetAccessibilityView(dots, AccessibilityView.Raw); // le texte dit déjà où on en est
            var label = Ui.Styled(T("Question {0} sur {1}", at + 1, topics.Count), TextKind.Caption, Theme.Muted);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var place = Ui.V(7, dots, label);
            place.HorizontalAlignment = HorizontalAlignment.Center; place.VerticalAlignment = VerticalAlignment.Center;
            _footer.Children.Add(place);
        }
        _footer.Visibility = back == null && topic == null ? Visibility.Collapsed : Visibility.Visible;
        if (skip)
        {
            var s = Quiet(T("Passer la suite"), Finish);
            s.HorizontalAlignment = HorizontalAlignment.Right;
            _footer.Children.Add(s);
        }
    }

    /// <summary>Une action longue à la fois (fenêtre de fichier, création du coffre) : les autres clics attendent.</summary>
    private async Task RunAsync(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        try { await work(); }
        finally { _busy = false; }
    }

    private Action Free(Action click) => () => { if (!_busy) click(); };

    private Button Primary(string label, Action click)
    {
        var b = Ui.Button(label, Free(click), accent: true);
        Ui.AccentResources(b, blue: true);
        return Large(b, 28);
    }

    private Button Choice(string label, Action click, FrameworkElement? icon = null)
    {
        var b = new Button { Content = icon == null ? label : Ui.H(10, icon, new TextBlock { Text = label }) };
        b.Click += (_, _) => Free(click)();
        AutomationProperties.SetName(b, label);
        return Large(PaintChoice(b), 24);
    }

    private static T PaintChoice<T>(T b) where T : Button
    {
        b.BorderThickness = new Thickness(1);
        return Ui.Paint(b, Theme.CardBg, Theme.HighContrast ? Theme.Surface : Theme.QuietTile, Theme.Ink, Theme.LayerStroke);
    }

    private static T Large<T>(T b, double side) where T : Button
    {
        b.MinHeight = 38; b.Padding = new Thickness(Math.Min(side, 20), 0, Math.Min(side, 20), 0); b.VerticalContentAlignment = VerticalAlignment.Center; b.CornerRadius = Theme.RadiusControl;
        b.FontSize = Theme.Body; b.FontWeight = FontWeights.SemiBold;
        return b;
    }

    /// <summary>Action secondaire en texte bleu, sans cadre.</summary>
    private Button Quiet(string label, Action click)
    {
        var b = Ui.LinkButton(label, Free(click));
        b.MinHeight = 32; b.Padding = new Thickness(12, 0, 12, 0); b.VerticalContentAlignment = VerticalAlignment.Center; b.CornerRadius = Theme.RadiusControl; b.VerticalAlignment = VerticalAlignment.Center;
        return b;
    }

    /// <summary>Réponses centrées, qui passent à la ligne quand la fenêtre est étroite.</summary>
    private static CenteredWrap Row(params UIElement[] buttons)
    {
        var row = new CenteredWrap();
        foreach (var b in buttons) row.Children.Add(b);
        return row;
    }

    /// <summary>Champ Fluent 2, son nom au-dessus. Entrée valide.</summary>
    private static StackPanel Field(string label, Control box, Action enter)
    {
        box.Height = 42; box.CornerRadius = Theme.RadiusControl; box.Padding = new Thickness(14, 9, 12, 0); box.FontSize = Theme.Body;
        AutomationProperties.SetName(box, label);
        box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; enter(); } };
        var name = Ui.Styled(label, TextKind.Caption, Theme.Muted);
        name.Margin = new Thickness(2, 0, 2, 0);
        AutomationProperties.SetAccessibilityView(name, AccessibilityView.Raw);
        return new StackPanel { Spacing = 6, MaxWidth = 440, Children = { name, box } };
    }

    /// <summary>La question suivante, ou le bilan.</summary>
    private void After(Topic topic)
    {
        var next = Topics.Where(t => t > topic).Cast<Topic?>().FirstOrDefault();
        if (next is { } t) Ask(t); else Finish();
    }

    /// <summary>Retour à la question précédente. Le coffre créé, on ne revient plus au mot de passe.</summary>
    private Action? Before(Topic topic) => Topics.Where(t => t < topic && t > Topic.Password).Cast<Topic?>().LastOrDefault() is { } t ? () => Ask(t) : null;

    private void Ask(Topic topic)
    {
        switch (topic)
        {
            case Topic.Name: AskName(); break;
            case Topic.Password: AskPassword(); break;
            case Topic.Kit: AskKit(_session!); break;
            case Topic.Hello: AskHello(_session!); break;
            case Topic.Import: AskImport(_session!); break;
            case Topic.Browser: AskBrowser(); break;
            case Topic.Logos: AskLogos(); break;
            case Topic.Passkeys: AskPasskeys(); break;
        }
    }

    /// <summary>Réponse faite : Suki le dit, « Continuer » mène à la suite.</summary>
    private void Did(Topic topic, string summary, Mood mood, string title, string detail)
    {
        _done[topic] = summary;
        var next = Primary(T("Continuer"), () => After(topic));
        Show(topic, mood, title, detail, Row(next), next, () => Ask(topic));
    }

    /// <summary>« Non » ou « plus tard ». Ce qui a déjà été fait (kit enregistré, import…) reste au bilan.</summary>
    private void Skip(Topic topic)
    {
        if (topic is Topic.Logos or Topic.Passkeys) _done.Remove(topic); // là, « non » défait vraiment
        After(topic);
    }

    /* ---------------- Accueil et coffre d'un autre appareil ---------------- */

    private void Welcome()
    {
        var start = Primary(T("Non, je commence"), AskName);
        Show(null, Mood.Calm, T("Bienvenue dans asukey."), T("Tu as déjà un coffre asukey ?"),
            Row(start, Choice(T("Oui, sur un autre appareil"), Join)), start);
    }

    /// <summary>
    /// Deuxième appareil : Suki cherche les coffres dans OneDrive, Dropbox, Google Drive et iCloud. Un clic l'ouvre sur
    /// l'écran de verrouillage (même mot de passe maître, et la clé secrète du kit d'urgence si le coffre en a une).
    /// </summary>
    private void Join()
    {
        void Use(string file) { _host.Settings.VaultPath = file; _host.SaveSettings(); _window.ShowLockScreen(); }
        async void PickFile() => await RunAsync(async () => { if (await Ui.PickOpenAsync(".vault") is { } f) Use(f); });

        var found = SyncFolders.FindVaults();
        var list = new StackPanel { Spacing = 10, MaxWidth = 480 };
        Button? first = null;
        foreach (var (provider, file) in found.Take(6))
        {
            var row = new Button
            {
                Content = Ui.V(1, Ui.Styled(T("{0} · {1}", provider, file.Name), TextKind.BodyStrong, wrap: false), Ui.Styled(T("Modifié le {0} · {1}", file.LastWriteTime.ToString("d MMMM yyyy, HH:mm", Culture), file.DirectoryName ?? ""), TextKind.Caption, Theme.Muted, wrap: false)),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 62, Padding = new Thickness(18, 0, 18, 0), CornerRadius = Theme.RadiusCard,
            };
            PaintChoice(row);
            AutomationProperties.SetName(row, T("{0} · {1}", provider, file.Name));
            var path = file.FullName; row.Click += (_, _) => Free(() => Use(path))();
            list.Children.Add(row); first ??= row;
        }
        var places = CloudApps.Direct.Where(CloudApps.Configured).Select(id =>
            (UIElement)Choice(CloudApps.Name(id), () => _ = CloudDialogs.ConnectAsync(_host, id, newDevice: true), ServiceLogo.Tile(CloudApps.Name(id), 20, id == "webdav" ? "\uE774" : "\uE753")));
        var elsewhere = Row([.. places, Choice(T("Choisir un fichier…"), PickFile), Choice(T("En Wi-Fi, avec un code"), () => AskCode())]);
        var all = Ui.V(20);
        if (found.Count > 0)
        {
            all.Children.Add(list);
            var or = Ui.Styled(T("Ou cherche-le ailleurs"), TextKind.Body, Theme.Muted);
            or.HorizontalAlignment = HorizontalAlignment.Center;
            all.Children.Add(or);
        }
        all.Children.Add(elsewhere);
        var (mood, title, detail) = found.Count switch
        {
            0 => (Mood.Curious, T("Où est ton coffre ?"), T("Aucun coffre sur ce PC. Choisis où il est synchronisé, ou reçois-le de ton autre appareil par le réseau local.")),
            1 => (Mood.Happy, T("Un coffre est déjà sur ce PC."), T("C'est celui-ci ?")),
            _ => (Mood.Happy, T("Plusieurs coffres sont déjà sur ce PC."), T("Lequel est le tien ?")),
        };
        Show(null, mood, title, detail, all, first ?? (Control)elsewhere.Children[0], Welcome);
    }

    /// <summary>Coffre reçu en direct d'un autre appareil (1.0.2), avec le code qu'il affiche. L'écran de verrouillage l'ouvre ensuite.</summary>
    private void AskCode()
    {
        var code = new TextBox { PlaceholderText = "ABCD-EFGH-JKLM-NPQR", MaxLength = 30, FontFamily = Theme.Mono, IsSpellCheckEnabled = false };
        var ring = new ProgressRing { IsActive = false, Visibility = Visibility.Collapsed, Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
        async void Receive()
        {
            if (PairInvite.Normalize(code.Text) is not { } typed)
            {
                _suki.Say(Mood.Worried, T("Ce code n'est pas complet."), T("Il fait 16 caractères, affichés par quatre."));
                code.Focus(FocusState.Programmatic); return;
            }
            string? file = null;
            await RunAsync(async () =>
            {
                ring.IsActive = true; ring.Visibility = Visibility.Visible; code.IsEnabled = false;
                _suki.Say(Mood.Focused, T("asukey cherche ton autre appareil."), T("Garde le code affiché là-bas jusqu'à l'arrivée du coffre."));
                try
                {
                    await _host.WhenLockFinished;
                    var folder = Path.GetDirectoryName(_host.Settings.VaultPath)!;
                    using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                    file = (await Task.Run(() => DirectService.JoinAsync(typed, [], folder, Environment.MachineName, true, limit.Token))).Path;
                }
                catch (Exception e) when (e is DirectException or IOException or UnauthorizedAccessException or VaultException or OperationCanceledException or System.Net.Sockets.SocketException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or FormatException or InvalidOperationException)
                {
                    Diagnostics.Log("Coffre reçu en direct : " + e.Message);
                    _suki.Say(Mood.Worried, T("Ton coffre n'est pas arrivé."), e is UnauthorizedAccessException ? SaveErrors.Explain(e) : AppHost.DirectMessage((e as DirectException)?.Code ?? "IO"));
                }
                finally { ring.IsActive = false; ring.Visibility = Visibility.Collapsed; code.IsEnabled = true; }
            });
            if (file == null) { code.Focus(FocusState.Programmatic); return; }
            _host.Settings.VaultPath = file; _host.Settings.DirectSync = true; _host.SaveSettings();
            _window.ShowLockScreen();
        }
        Show(null, Mood.Curious, T("Quel code affiche ton autre appareil ?"), T("Là-bas, ouvre les Réglages, « Synchronisation » (« Appareils » sur Mac), puis « Ajouter un appareil ». Les deux doivent être sur le même réseau."),
            Ui.V(20, Field(T("Code affiché par l'autre appareil"), code, Free(Receive)), Row(Primary(T("Recevoir mon coffre"), Receive), ring)), code, Join);
    }

    /* ---------------- Questions ---------------- */

    private void AskName()
    {
        var first = new TextBox { Text = _profile.FirstName, MaxLength = 60 };
        var avatar = new ContentControl { IsTabStop = false, VerticalAlignment = VerticalAlignment.Center };
        Button photo = null!;
        void Draw()
        {
            avatar.Content = Ui.Avatar(first.Text.Trim(), _photo, 72);
            photo.Content = _photo == null ? T("Ajouter une photo") : T("Retirer la photo");
        }
        async void Photo() => await RunAsync(async () =>
        {
            if (_photo != null) { _photo = null; Draw(); return; }
            if (await Ui.PickOpenAsync(".jpg", ".jpeg", ".png") is not { } f) return;
            if (await PhotoTools.ToDataUrlAsync(f) is { } data) { _photo = data; Draw(); }
            else _suki.Say(Mood.Worried, T("Cette image est illisible."), T("Essaie avec une autre photo, en JPEG ou en PNG."));
        });
        photo = Quiet("", Photo);
        Draw();
        void Next()
        {
            var name = first.Text.Trim();
            if (name.Length == 0)
            {
                _suki.Say(Mood.Curious, T("Il manque ton prénom."), T("Un surnom convient aussi. Il reste sur cet ordinateur."));
                first.Focus(FocusState.Programmatic); return;
            }
            _profile.FirstName = name; _profile.Photo = _photo;
            AskPassword();
        }
        first.TextChanged += (_, _) => Draw();
        var who = Ui.H(12, avatar, photo); who.HorizontalAlignment = HorizontalAlignment.Center;
        Show(Topic.Name, Mood.Curious, T("Comment tu t'appelles ?"), T("Ton prénom et ta photo restent sur cet ordinateur."),
            Ui.V(20, who, Field(T("Ton prénom"), first, Free(Next)), Row(Primary(T("C'est moi"), Next))), first, Welcome);
    }

    private void AskPassword()
    {
        var pw = new PasswordBox();
        // Jauge de solidité en quatre segments.
        var segments = new Grid { ColumnSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 4; i++)
        {
            segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var seg = new Border { Height = 4, CornerRadius = Theme.Pill(4), Background = Theme.IdleBar };
            SetColumn(seg, i); segments.Children.Add(seg);
        }
        var label = Ui.Styled(" ", TextKind.CaptionStrong, Theme.Muted, wrap: false);
        var meter = new Grid { ColumnSpacing = 10, Margin = new Thickness(20, 4, 20, 0) };
        meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        meter.Children.Add(segments);
        SetColumn(label, 1); meter.Children.Add(label);

        var phrase = Ui.Text("", 17, bold: true, select: true);
        phrase.TextAlignment = TextAlignment.Center; phrase.HorizontalAlignment = HorizontalAlignment.Center;
        var hint = Ui.Styled(T("Un exemple. Note-la sur papier, puis tape-la ici."), TextKind.Caption, Theme.Muted);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        var idea = new Border { Background = Theme.CardBg, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusCard, Padding = new Thickness(18, 14, 18, 14), MaxWidth = 440, Visibility = Visibility.Collapsed, Child = Ui.V(4, phrase, hint) };

        var name = _profile.FirstName;
        var question = (name.Length is > 0 and <= 14 ? T("Bonjour {0}.", name) : T("Bonjour !")) + " " + T("Quel sera ton mot de passe maître ?");
        var detail = T("Le seul à retenir. Quelques mots sans rapport entre eux font très bien l'affaire.");
        pw.PasswordChanged += (_, _) =>
        {
            var s = Strength.Evaluate(pw.Password);
            var color = s.Score switch { <= 1 => Theme.Bad, 2 => Theme.Warn, _ => Theme.Good };
            var lit = pw.Password.Length == 0 ? 0 : Math.Clamp(s.Score, 1, 4);
            for (var i = 0; i < 4; i++) ((Border)segments.Children[i]).Background = i < lit ? color : Theme.IdleBar;
            label.Text = lit == 0 ? " " : $"{T(s.Label)} · {Strength.CrackTime(s.Bits)}";
            label.Foreground = lit == 0 ? Theme.Muted : color;
            _suki.Say(lit == 0 ? Mood.Calm : Mood.Away, question, detail);
        };
        void Idea()
        {
            phrase.Text = Generator.Generate(new GeneratorOptions("memorable", Words: 5));
            idea.Visibility = Visibility.Visible;
            _suki.Say(Mood.Wink, T("Cinq mots au hasard."), T("Facile à retenir pour toi, très long à deviner pour les autres."));
            pw.Focus(FocusState.Programmatic);
        }
        void Next()
        {
            try { _host.Policy.CheckMasterPassword(pw.Password); }
            catch (VaultException)
            {
                var min = _host.Policy.MinMasterPasswordLength;
                if (pw.Password.Length < min) _suki.Say(Mood.Worried, T("Un peu court."), T("Il faut au moins {0} caractères. Quelques mots sans rapport entre eux suffisent.", min));
                else _suki.Say(Mood.Worried, T("Trop facile à deviner."), T("Allonge-le : quelques mots sans rapport entre eux suffisent."));
                pw.Focus(FocusState.Programmatic); return;
            }
            AskAgain(pw.Password); // le champ n'est pas vidé : PasswordChanged, différé, ferait reposer cette question à Suki
        }
        var field = Field(T("Mot de passe maître"), pw, Free(Next));
        field.Children.Add(meter);
        Show(Topic.Password, Mood.Calm, question, detail,
            Ui.V(20, field, idea, Row(Choice(T("Une idée ?"), Idea), Primary(T("Continuer"), Next))), pw, AskName);
    }

    /// <summary>Deuxième saisie, puis création du coffre.</summary>
    private void AskAgain(string password)
    {
        var pw = new PasswordBox();
        var ring = new ProgressRing { IsActive = false, Visibility = Visibility.Collapsed, Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
        pw.PasswordChanged += (_, _) => { if (!_busy && pw.Password.Length > 0) _suki.Look(Mood.Away); };
        async void Create()
        {
            if (pw.Password != password)
            {
                pw.Password = "";
                _suki.Say(Mood.Worried, T("Ce n'est pas le même."), T("Retape-le doucement, ou reviens en arrière pour en changer."));
                pw.Focus(FocusState.Programmatic); return;
            }
            await RunAsync(async () =>
            {
                ring.IsActive = true; ring.Visibility = Visibility.Visible; pw.IsEnabled = false;
                _suki.Say(Mood.Focused, T("Ton coffre se prépare."), T("Il est chiffré sur cet ordinateur. Ça prend quelques secondes."));
                try
                {
                    await _host.WhenLockFinished;
                    var path = VaultSession.FreePath(_host.Settings.VaultPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    _session = await Task.Run(() => VaultSession.Create(path, password, _profile, _host.Policy));
                    if (path != _host.Settings.VaultPath) { _host.Settings.VaultPath = path; _host.SaveSettings(); }
                    pw.Password = "";
                }
                catch (Exception e) when (e is VaultException or IOException or UnauthorizedAccessException)
                {
                    _suki.Say(Mood.Worried, T("Ton coffre n'a pas pu être créé."), e.Message);
                }
                finally { ring.IsActive = false; ring.Visibility = Visibility.Collapsed; pw.IsEnabled = true; }
            });
            if (_session != null) AskKit(_session);
        }
        Show(Topic.Password, Mood.Away, T("Retape-le pour confirmer."), T("Il n'est enregistré nulle part : autant éviter une faute de frappe."),
            Ui.V(20, Field(T("Le même mot de passe"), pw, Free(Create)), Row(Primary(T("Créer mon coffre"), Create), ring)), pw, AskPassword);
    }

    private void AskKit(VaultSession s)
    {
        async void Save() => await RunAsync(async () =>
        {
            if (await Ui.PickSaveAsync("asukey-kit-urgence", "PDF", ".pdf") is not { } file) return;
            try
            {
                var code = await _host.VaultAsync(() => s.SetupRecovery());
                await File.WriteAllBytesAsync(file, EmergencyKit.Pdf(s.Data.Profile?.FullName ?? "", s.FilePath, code, DateTime.Now));
                Did(Topic.Kit, T("Enregistré"), Mood.Happy, T("Ton kit d'urgence est enregistré."), T("Imprime-le et range-le chez toi, puis supprime le fichier."));
            }
            catch (ObjectDisposedException) { _suki.Say(Mood.Worried, T("Ton kit n'a pas pu être enregistré."), T("Le coffre a été verrouillé. Rouvre-le pour enregistrer le kit.")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException) { _suki.Say(Mood.Worried, T("Ton kit n'a pas pu être enregistré."), e.Message); }
        });
        var save = Primary(T("Enregistrer mon kit d'urgence"), Save);
        // Le coffre existe déjà : pas de retour en arrière.
        Show(Topic.Kit, Mood.Calm, T("Ton coffre est créé. Et si tu oublies ton mot de passe maître ?"), T("Personne ne peut le réinitialiser, pas même asukey. Le kit d'urgence te rouvre la porte."),
            Row(save, Choice(T("Plus tard"), () => Skip(Topic.Kit))), save);
    }

    private void AskHello(VaultSession s)
    {
        async void Enable() => await RunAsync(async () =>
        {
            try
            {
                await _host.EnableHelloAsync(s);
                Did(Topic.Hello, T("Activé"), Mood.Happy, T("Windows Hello est activé."), T("Ton visage, ton empreinte ou ton code PIN, et ton coffre s'ouvre."));
            }
            catch (OperationCanceledException) { _suki.Say(Mood.Curious, T("On réessaie ?"), T("Windows Hello n'a pas été confirmé. Tu pourras aussi l'activer dans les Réglages.")); }
            catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { _suki.Say(Mood.Worried, T("Windows Hello ne répond pas."), e.Message); }
        });
        var yes = Primary(T("Oui, avec Windows Hello"), Enable);
        Show(Topic.Hello, Mood.Curious, T("Tu veux ouvrir asukey sans tout retaper ?"), T("Avec ton visage, ton empreinte ou ton code PIN."),
            Row(yes, Choice(T("Non merci"), () => Skip(Topic.Hello))), yes, Before(Topic.Hello));
    }

    /// <summary>Import : le coffre est déjà créé, les éléments arrivent dans le coffre personnel.</summary>
    private void AskImport(VaultSession s)
    {
        async void From(string format, string? source) => await RunAsync(async () =>
        {
            string? why = null;
            var n = await ImportFlow.RunAsync(s, format, quiet: true, failed: m => why = m);
            if (why != null) { _suki.Say(Mood.Worried, T("Ce fichier est illisible."), why); return; }
            if (n == 0)
            {
                _suki.Say(Mood.Curious, T("Il faut un fichier exporté."), source == null ? T("Exporte tes mots de passe, puis choisis le fichier ici.") : T("Dans {0}, exporte tes mots de passe, puis choisis le fichier ici.", source));
                return;
            }
            var count = n == 1 ? T("1 élément") : T("{0} éléments", n);
            Did(Topic.Import, count, Mood.Happy, source == null ? T("Import terminé : {0}.", count) : T("Import depuis {0} terminé : {1}.", source, count),
                format is "asukey" or "keepass" ? T("Tout est rangé dans ton coffre.") : T("Supprime le fichier exporté : il contient tes mots de passe en clair."));
        });
        Button Source(string name, string format) => Choice(name, () => From(format, name));
        var others = new MenuFlyout();
        foreach (var (format, text) in ImportFlow.Formats.Where(f => f.Format is "asukey" or "cxf" or "csv"))
        {
            var item = new MenuFlyoutItem { Text = format == "csv" ? T("Fichier CSV") : text }; var f = format;
            item.Click += (_, _) => Free(() => From(f, null))();
            others.Items.Add(item);
        }
        var other = Choice(T("Autre fichier"), () => { });
        other.Flyout = others;
        var chrome = Source("Chrome", "csv");
        Show(Topic.Import, Mood.Curious, T("Où sont tes mots de passe aujourd'hui ?"), T("asukey les récupère à partir d'un fichier exporté."),
            Ui.V(10, Row(chrome, Source("Edge", "csv"), Source("Firefox", "csv"), Source("1Password", "1pux"), Source("Bitwarden", "bitwarden"),
                Source("KeePass", "keepass"), Source("Proton Pass", "protonpass"), Source("LastPass", "csv"), other),
                Row(Quiet(T("Nulle part, je pars de zéro"), () => Skip(Topic.Import)))),
            chrome, Before(Topic.Import), skip: true);
    }

    /// <param name="all">Les quatre navigateurs, présents ou non (captures).</param>
    private void AskBrowser(bool all = false)
    {
        async void Install(BrowserTarget b, string name) => await RunAsync(async () =>
        {
            await ExtensionsDialog.InstallAsync(_host, b);
            Did(Topic.Browser, name, Mood.Wink, T("La page de l'extension est ouverte."), T("Ajoute-la à {0}, puis reviens ici.", name));
        });
        // Les navigateurs de ce PC ; aucun reconnu (version portable, par exemple) : tous.
        var here = BrowserExtensions.Browsers.Where(b => BrowserExtensions.ExePath(b) != null).ToList();
        if (here.Count == 0 || all) here = [.. BrowserExtensions.Browsers];
        var choices = here.Select(b => { var name = b.Name.Split(' ')[^1]; return Choice(name, () => Install(b, name)); }).ToArray();
        Show(Topic.Browser, Mood.Calm, T("Tu navigues avec quoi ?"), T("L'extension remplit tes identifiants à ta place."),
            Ui.V(10, Row(choices), Row(Quiet(T("Plus tard"), () => Skip(Topic.Browser)))), choices[0], Before(Topic.Browser), skip: true);
    }

    /// <summary>Seule connexion faite sans action de l'utilisateur : elle demande un vrai oui.</summary>
    private void SetLogos(bool on)
    {
        _host.Settings.SiteLogos = on; SiteLogos.Enabled = on;
        if (!on) SiteLogos.Clear();
        _host.SaveSettings();
    }

    private void AskLogos()
    {
        var yes = Primary(T("Oui, affiche-les"), () => { SetLogos(true); _done[Topic.Logos] = T("Affichés"); After(Topic.Logos); });
        Show(Topic.Logos, Mood.Curious, T("Afficher les logos des sites ?"), T("Pour les télécharger, asukey envoie seulement le nom du site."),
            Row(yes, Choice(T("Non, sans logos"), () => { SetLogos(false); Skip(Topic.Logos); })), yes, Before(Topic.Logos), skip: _passkeys);
    }

    private void AskPasskeys()
    {
        void Off()
        {
            if (!_host.Settings.PasskeyProvider) return;
            _host.Settings.PasskeyProvider = false; _host.SaveSettings(); _host.Passkeys.Stop(unregister: true);
        }
        async void On() => await RunAsync(async () =>
        {
            _host.Settings.PasskeyProvider = true; _host.SaveSettings();
            _host.Passkeys.Stop(unregister: false); _host.Passkeys.Start(register: false);
            // Même attente que dans les réglages : un refus de Windows remet l'option à l'arrêt.
            if (await PasskeyProvider.RegisterAsync() is { } error)
            {
                _host.Settings.PasskeyProvider = false; _host.SaveSettings(); _host.Passkeys.Stop(unregister: false);
                _suki.Say(Mood.Worried, T("Windows a refusé."), error);
                return;
            }
            PasskeyProvider.OpenWindowsSettings();
            Did(Topic.Passkeys, T("Activées"), Mood.Wink, T("Il reste un clic dans Windows."), T("Active asukey dans Paramètres › Comptes › Clés d'accès › Options avancées."));
        });
        var yes = Primary(T("Oui, garde-les"), On);
        Show(Topic.Passkeys, Mood.Calm, T("Garder aussi tes clés d'accès dans asukey ?"), T("Elles remplacent le mot de passe sur les sites et les applications qui les acceptent."),
            Row(yes, Choice(T("Pas maintenant"), () => { Off(); Skip(Topic.Passkeys); })), yes, Before(Topic.Passkeys));
    }

    /* ---------------- Bilan ---------------- */

    private void Finish()
    {
        if (!_done.ContainsKey(Topic.Logos)) SetLogos(false); // question passée : rien n'est téléchargé sans un oui
        var rows = new StackPanel();
        foreach (var topic in Topics.Where(t => t > Topic.Password))
        {
            var done = _done.TryGetValue(topic, out var value);
            var line = new Grid { MinHeight = 42, ColumnSpacing = 12 };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = Ui.Styled(topic switch
            {
                Topic.Kit => T("Kit d'urgence"), Topic.Hello => T("Windows Hello"), Topic.Import => T("Mots de passe importés"),
                Topic.Browser => T("Extension du navigateur"), Topic.Logos => T("Logos des sites"), _ => T("Clés d'accès de Windows"),
            });
            var state = Ui.Styled(done ? value! : T("Dans les Réglages"), done ? TextKind.CaptionStrong : TextKind.Caption, done ? Theme.Good : Theme.Muted);
            name.VerticalAlignment = state.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(state, 1);
            line.Children.Add(name); line.Children.Add(state);
            if (rows.Children.Count > 0) rows.Children.Add(Ui.Rule());
            rows.Children.Add(line);
        }
        var card = new Border { Background = Theme.CardBg, BorderBrush = Theme.LayerStroke, BorderThickness = new Thickness(1), CornerRadius = Theme.RadiusCard, Padding = new Thickness(20, 6, 20, 6), MaxWidth = 480, HorizontalAlignment = HorizontalAlignment.Stretch, Child = rows };
        var first = _profile.FirstName;
        UIElement answers;
        Control focus;
        if (_host.Settings.Browsers.Count == 0)
        {
            // Tant qu'aucun navigateur n'est associé : installer ou associer, le code seulement en secours dans la boîte.
            // La carte n'entre qu'une fois dans l'arbre : la reposer ailleurs fait échouer les captures.
            var pair = Primary(T("Installer ou associer l'extension"), () => _host.Run(PairThenFinish()));
            answers = Ui.V(24, card, Row(pair, Choice(T("Ouvrir asukey"), Open)));
            focus = pair;
        }
        else
        {
            var open = Primary(T("Ouvrir asukey"), Open);
            answers = Ui.V(24, card, Row(open));
            focus = open;
        }
        Show(null, Mood.Happy, first.Length is > 0 and <= 20 ? T("C'est prêt, {0}.", first) : T("C'est prêt."),
            !_host.Settings.HasSuki ? T("Tout se retrouve plus tard dans les Réglages.")
                : T("Je t'attends sur l'accueil. Ailleurs, je suis en bas à droite : clique sur moi pour un conseil."),
            answers, focus);
    }

    /// <summary>Fin du premier démarrage : installer ou associer, puis revenir au bilan.</summary>
    private async Task PairThenFinish()
    {
        await ExtensionsDialog.ShowAsync(_host);
        Finish();
    }

    private void Open()
    {
        if (_session is not { } s) return;
        _session = null; // un double-clic n'ouvre qu'une fois
        if (_host.Settings.HasSuki) _window.Suki.ArriveFrom(_suki.FaceBounds);
        _host.Opened(s, viaPassword: true);
    }
}

/// <summary>Ligne de boutons centrés, écartés de 10 px, qui continue dessous quand la largeur manque.</summary>
internal sealed partial class CenteredWrap : Panel
{
    private const double Gap = 10;

    private List<(List<UIElement> Items, double Width, double Height)> Lines(double width)
    {
        var lines = new List<(List<UIElement> Items, double Width, double Height)>();
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue; // un anneau d'attente caché ne décale pas le bouton
            var size = child.DesiredSize;
            if (lines.Count > 0 && lines[^1] is var last && last.Width + Gap + size.Width <= width + 0.5)
            {
                last.Items.Add(child);
                lines[^1] = (last.Items, last.Width + Gap + size.Width, Math.Max(last.Height, size.Height));
            }
            else lines.Add(([child], size.Width, size.Height));
        }
        return lines;
    }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Windows.Foundation.Size(availableSize.Width, double.PositiveInfinity));
        var lines = Lines(availableSize.Width);
        return lines.Count == 0 ? new Windows.Foundation.Size(0, 0) : new Windows.Foundation.Size(lines.Max(l => l.Width), lines.Sum(l => l.Height) + Gap * (lines.Count - 1));
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size finalSize)
    {
        double y = 0;
        foreach (var (items, width, height) in Lines(finalSize.Width))
        {
            var x = Math.Max(0, (finalSize.Width - width) / 2);
            foreach (var item in items)
            {
                var size = item.DesiredSize;
                item.Arrange(new Windows.Foundation.Rect(x, y + (height - size.Height) / 2, size.Width, size.Height));
                x += size.Width + Gap;
            }
            y += height + Gap;
        }
        return finalSize;
    }
}

internal static class PhotoTools
{
    /// <summary>Photo de profil : redimensionnée à 256 px maximum et réencodée en JPEG (aucune métadonnée conservée).</summary>
    public static async Task<string?> ToDataUrlAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            using var input = await file.OpenReadAsync();
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(input);
            var scale = Math.Min(1.0, 256.0 / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            using var output = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.JpegEncoderId, output);
            encoder.SetSoftwareBitmap(await decoder.GetSoftwareBitmapAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore));
            encoder.BitmapTransform.ScaledWidth = (uint)Math.Max(1, decoder.PixelWidth * scale);
            encoder.BitmapTransform.ScaledHeight = (uint)Math.Max(1, decoder.PixelHeight * scale);
            encoder.BitmapTransform.InterpolationMode = Windows.Graphics.Imaging.BitmapInterpolationMode.Fant;
            await encoder.FlushAsync();
            var bytes = new byte[output.Size];
            using (var reader = new Windows.Storage.Streams.DataReader(output.GetInputStreamAt(0)))
            {
                await reader.LoadAsync((uint)output.Size);
                reader.ReadBytes(bytes);
            }
            return VaultSession.CleanPhoto("data:image/jpeg;base64," + Convert.ToBase64String(bytes));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            Diagnostics.Log("Photo : " + e.Message);
            return null;
        }
    }
}
