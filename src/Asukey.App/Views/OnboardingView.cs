using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Première configuration (épurée en 1.0.0) : une seule surface (Mica, claire ou sombre comme Windows), une colonne
/// centrée, des lignes séparées par des traits fins, un seul bouton bleu par étape. Ni cartes ni tuiles de couleur.
/// Étapes : accueil, puis 1 profil, 2 mot de passe maître, 3 protection (kit d'urgence, Windows Hello),
/// 4 bien démarrer (import, extension, logos, passkeys), avec un repère « Étape n sur 4 » en haut.
/// Rien ne tourne en continu : seule la coche de « Ton coffre est créé » s'anime, une fois. Animations coupées si
/// Windows les désactive.
/// </summary>
public sealed partial class OnboardingView : Grid
{
    private const int Steps = 4;
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private readonly ContentControl _step = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    private readonly Grid _stepper = new() { ColumnSpacing = 16 };
    private readonly Profile _profile = new() { FirstName = "" };
    private string? _photo;

    private static bool Animations => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    public OnboardingView(AppHost host, MainWindow window)
    {
        _host = host; _window = window;
        Background = Theme.Bg;
        // Colonne centrée de 440 px ; elle défile si la fenêtre est basse.
        var column = new Grid { MaxWidth = 488, Padding = new Thickness(24, 56, 24, 40), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch };
        column.Children.Add(Ui.V(28, _stepper, _step));
        Children.Add(new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        StepWelcome();
    }

    /* ---------------- Éléments communs ---------------- */

    private static string[] StepNames => [T("Profil"), T("Mot de passe maître"), T("Protection"), T("Bien démarrer")];

    /// <summary>Repère d'étape : « Étape 2 sur 4 · Mot de passe maître » à gauche, quatre petits traits à droite.</summary>
    private void Stepper(int current)
    {
        _stepper.Children.Clear();
        _stepper.Visibility = current < 1 ? Visibility.Collapsed : Visibility.Visible;
        if (current < 1) return;
        var label = Ui.Styled(T("Étape {0} sur {1} · {2}", current, Steps, StepNames[current - 1]), TextKind.Caption, Theme.Muted);
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 1; i <= Steps; i++)
            bars.Children.Add(new Border { Width = 20, Height = 3, CornerRadius = new CornerRadius(1.5), Background = i <= current ? Theme.Ink : Theme.Hairline });
        AutomationProperties.SetAccessibilityView(bars, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw); // le texte dit déjà l'étape
        _stepper.Children.Add(label);
        _stepper.Children.Add(bars);
    }

    /// <summary>Affiche une étape : ses blocs entrent l'un après l'autre (fondu et léger glissement, comme les pages de l'app).</summary>
    private void Show(int step, StackPanel content)
    {
        Stepper(step);
        _step.Content = content;
        var i = 0;
        foreach (var child in content.Children) Enter(child, 40 * i++);
    }

    private static void Enter(UIElement e, double delayMs)
    {
        if (!Animations) { e.Opacity = 1; return; }
        var t = new TranslateTransform { Y = 12 };
        e.RenderTransform = t; e.Opacity = 0;
        var sb = new Storyboard();
        foreach (var (target, prop, from, to) in new (DependencyObject, string, double, double)[] { (e, "Opacity", 0, 1), (t, "Y", 12, 0) })
        {
            var a = new DoubleAnimation { From = from, To = to, Duration = new Duration(TimeSpan.FromMilliseconds(320)), BeginTime = TimeSpan.FromMilliseconds(delayMs), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(a, target); Storyboard.SetTargetProperty(a, prop);
            sb.Children.Add(a);
        }
        sb.Begin();
    }

    /// <summary>Titre de l'étape (28 px) et phrase d'explication en texte secondaire.</summary>
    private static StackPanel Header(string title, string? lead = null)
    {
        var h = Ui.Styled(title, TextKind.Title);
        AutomationProperties.SetHeadingLevel(h, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var p = Ui.V(8, h);
        if (lead != null) p.Children.Add(Ui.Styled(lead, TextKind.Body, Theme.Muted));
        return p;
    }

    /// <summary>Logo d'asukey, le même que sur l'écran de verrouillage.</summary>
    private static FrameworkElement Logo(double size)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Square44x44Logo.targetsize-256.png");
        FrameworkElement logo = File.Exists(file)
            ? new Image { Width = size, Height = size, Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(file)) { DecodePixelWidth = (int)(size * 2) } }
            : new Border { Width = size, Height = size, CornerRadius = Theme.Tile(size), Background = Theme.Accent, Child = new FontIcon { Glyph = "", FontFamily = Theme.Icons, FontSize = Math.Round(size * 0.4), Foreground = Theme.White } };
        logo.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(logo, "asukey");
        return logo;
    }

    /// <summary>Ligne : icône grise, titre, description, et un contrôle à droite.</summary>
    private static Grid Row(string glyph, string title, TextBlock description, FrameworkElement? control = null)
    {
        var g = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 14, 0, 14), MinHeight = 60 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(glyph, 20, Theme.Ink2);
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var text = Ui.V(1, Ui.Styled(title, TextKind.BodyStrong), description);
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1); g.Children.Add(text);
        if (control != null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(control, title);
            Grid.SetColumn(control, 2); g.Children.Add(control);
        }
        return g;
    }

    private static Grid Row(string glyph, string title, string description, FrameworkElement? control = null) => Row(glyph, title, Note(description), control);

    private static TextBlock Note(string text) => Ui.Styled(text, TextKind.Caption, Theme.Muted);

    /// <summary>Les lignes visibles, chacune entre deux traits fins.</summary>
    private static StackPanel Lines(params Grid[] rows)
    {
        var s = new StackPanel { Children = { Ui.Rule() } };
        foreach (var r in rows)
        {
            var line = Ui.Rule();
            // Le trait suit la ligne : masqué avec elle (Windows Hello indisponible, par exemple).
            r.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => line.Visibility = r.Visibility);
            line.Visibility = r.Visibility;
            s.Children.Add(r); s.Children.Add(line);
        }
        return s;
    }

    private static Button Primary(string label, Action click, bool stretch = false)
    {
        var b = Ui.Button(label, click, accent: true);
        b.MinHeight = 36; b.Padding = new Thickness(20, 6, 20, 7);
        if (stretch) b.HorizontalAlignment = HorizontalAlignment.Stretch;
        return b;
    }

    private static Button Secondary(string label, Action click, bool stretch = false, string? glyph = null)
    {
        var b = Ui.Button(label, click, glyph: glyph);
        b.MinHeight = 36; b.Padding = new Thickness(16, 6, 16, 7);
        if (stretch) b.HorizontalAlignment = HorizontalAlignment.Stretch;
        return b;
    }

    /// <summary>Action secondaire en texte bleu, sans cadre.</summary>
    private static Button Quiet(string label, Action click)
    {
        var b = Ui.LinkButton(label, click);
        b.MinHeight = 36;
        return b;
    }

    /// <summary>Bas d'étape : « Retour » à gauche (facultatif), l'action principale à droite.</summary>
    private static Grid Nav(Action? back, params FrameworkElement[] right)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        if (back != null)
        {
            var b = Quiet(T("Retour"), back);
            b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(-12, 0, 0, 0); // texte aligné avec le reste
            g.Children.Add(b);
        }
        var r = Ui.H(12, right);
        r.HorizontalAlignment = HorizontalAlignment.Right;
        g.Children.Add(r);
        return g;
    }

    /* ---------------- Étapes ---------------- */

    /// <summary>Accueil : le logo, trois promesses, puis « Créer mon coffre » ou « J'ai déjà un coffre ».</summary>
    private void StepWelcome()
    {
        var promises = Lines(
            Row("", T("Chiffré sur ton ordinateur"), T("Ton coffre reste sur ton PC, ou dans le cloud de ton choix.")),
            Row("", T("Aucun compte, aucun abonnement"), T("Un seul mot de passe maître, pas d'adresse e-mail.")),
            Row("", T("Dans ton navigateur"), T("Remplissage dans Chrome, Edge, Brave et Firefox.")));
        var start = Primary(T("Créer mon coffre"), StepProfile, stretch: true);
        var join = Quiet(T("J'ai déjà un coffre sur un autre appareil"), StepJoin);
        join.HorizontalAlignment = HorizontalAlignment.Stretch;
        Show(0, Ui.V(24,
            Logo(56),
            Header(T("Bienvenue dans asukey"), T("Ton gestionnaire de mots de passe. Crée ton coffre, ou ouvre celui d'un autre appareil.")),
            promises,
            Ui.V(8, start, join)));
        start.Loaded += (_, _) => start.Focus(FocusState.Programmatic);
    }

    private void StepProfile()
    {
        var first = new TextBox { Header = T("Prénom"), Text = _profile.FirstName };
        var last = new TextBox { Header = T("Nom (facultatif)"), Text = _profile.LastName };
        var avatar = new ContentControl { Content = Ui.Avatar(first.Text, _photo, 72), IsTabStop = false };
        var photo = Ui.Button(T("Choisir une photo"), async () =>
        {
            var f = await Ui.PickOpenAsync(".jpg", ".jpeg", ".png");
            if (f == null) return;
            var data = await PhotoTools.ToDataUrlAsync(f);
            if (data == null) { await Dialogs.ErrorAsync(T("Image illisible.")); return; }
            _photo = data; avatar.Content = Ui.Avatar(first.Text, _photo, 72);
        }, glyph: "");
        first.TextChanged += (_, _) => avatar.Content = Ui.Avatar(first.Text, _photo, 72);
        var right = Ui.V(4, photo, Note(T("Facultatif")));
        right.VerticalAlignment = VerticalAlignment.Center;
        var who = Ui.H(16, avatar, right);
        var next = Primary(T("Continuer"), () =>
        {
            if (first.Text.Trim().Length == 0) { first.Focus(FocusState.Programmatic); return; }
            _profile.FirstName = first.Text.Trim(); _profile.LastName = last.Text.Trim(); _profile.Photo = _photo;
            StepPassword();
        });
        Show(1, Ui.V(24,
            Header(T("Qui utilise asukey ?"), T("Ton prénom et ta photo s'affichent sur l'écran de verrouillage.")),
            who, first, last,
            Note(T("Ces informations restent sur cet ordinateur.")),
            Nav(StepWelcome, next)));
        first.Loaded += (_, _) => first.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Deuxième appareil (0.1.5.1) : asukey cherche les coffres dans OneDrive, Dropbox, Google Drive et iCloud ; un clic
    /// l'ouvre (même mot de passe maître, et la clé secrète du kit d'urgence si le coffre en a une).
    /// </summary>
    private void StepJoin()
    {
        var list = Ui.V(0);
        void Use(string file) { _host.Settings.VaultPath = file; _host.SaveSettings(); _window.ShowLockScreen(); }
        var found = SyncFolders.FindVaults();
        if (found.Count == 0)
            list.Children.Add(Note(T("Aucun coffre trouvé dans OneDrive, Dropbox, Google Drive ou iCloud sur ce PC. Attends la fin de la synchronisation ou choisis le fichier.")));
        foreach (var (provider, file) in found.Take(6))
        {
            var row = new Button
            {
                Content = Ui.V(1, Ui.Styled(T("{0} · {1}", provider, file.Name), TextKind.BodyStrong), Ui.Styled(T("Modifié le {0} · {1}", file.LastWriteTime.ToString("d MMMM yyyy, HH:mm", Culture), file.DirectoryName ?? ""), TextKind.Caption, Theme.Muted, wrap: false)),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 60, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(-12, 0, -12, 0), CornerRadius = Theme.RadiusControl, BorderThickness = new Thickness(0),
            };
            Ui.Paint(row, Theme.Transparent, Theme.Hover, Theme.Ink);
            var path = file.FullName; row.Click += (_, _) => Use(path);
            list.Children.Add(Ui.Rule());
            list.Children.Add(row);
        }
        // Connexion directe au compte (0.1.5.1) : le coffre est téléchargé depuis le dossier choisi.
        var direct = Ui.V(8);
        foreach (var id in Asukey.Core.Sync.CloudApps.Direct.Where(Asukey.Core.Sync.CloudApps.Configured))
        {
            var pid = id;
            var name = Asukey.Core.Sync.CloudApps.Name(id);
            var connect = Secondary(T("Me connecter à {0}", name), () => _ = CloudDialogs.ConnectAsync(_host, pid, newDevice: true), stretch: true);
            connect.Content = Ui.H(10, ServiceLogo.Tile(name, 20, id == "webdav" ? "\uE774" : "\uE753"), new TextBlock { Text = T("Me connecter à {0}", name), VerticalAlignment = VerticalAlignment.Center });
            AutomationProperties.SetName(connect, T("Me connecter à {0}", name));
            direct.Children.Add(connect);
        }
        if (direct.Children.Count > 0) direct.Children.Insert(0, Ui.Styled(T("Coffre synchronisé avec un compte :"), TextKind.BodyStrong));
        if (found.Count > 0) list.Children.Insert(0, Ui.Styled(direct.Children.Count > 0 ? T("Ou trouvé sur ce PC :") : T("Trouvé sur ce PC :"), TextKind.BodyStrong));
        if (list.Children.Count > 1) { ((FrameworkElement)list.Children[0]).Margin = new Thickness(0, 0, 0, 10); list.Children.Add(Ui.Rule()); }
        async void PickFile()
        {
            var f = await Ui.PickOpenAsync(".vault");
            if (f != null) Use(f);
        }
        var pick = found.Count == 0 ? Primary(T("Choisir le fichier du coffre…"), PickFile, stretch: true) : Secondary(T("Choisir le fichier du coffre…"), PickFile, stretch: true, glyph: "");
        Show(0, Ui.V(24,
            Header(T("Ouvrir mon coffre"), T("Ton coffre doit être synchronisé depuis l'autre appareil (Réglages › Synchronisation). Connecte ici le même service, puis ouvre le coffre avec ton mot de passe maître.")),
            direct, list, pick,
            Nav(StepWelcome)));
    }

    private void StepPassword()
    {
        var pw = new PasswordBox { Header = T("Mot de passe maître") };
        var pw2 = new PasswordBox { Header = T("Confirme le mot de passe") };
        // Jauge de solidité en quatre segments, comme le repère d'étape.
        var segments = new Grid { ColumnSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 4; i++)
        {
            segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var seg = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.Hairline };
            Grid.SetColumn(seg, i); segments.Children.Add(seg);
        }
        var label = Ui.Styled("", TextKind.CaptionStrong, Theme.Muted, wrap: false);
        var meter = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, -10, 0, 0) };
        meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        meter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        meter.Children.Add(segments);
        Grid.SetColumn(label, 1); meter.Children.Add(label);
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        pw.PasswordChanged += (_, _) =>
        {
            var s = Strength.Evaluate(pw.Password);
            var color = s.Score switch { <= 1 => Theme.Bad, 2 => Theme.Warn, _ => Theme.Good };
            var lit = pw.Password.Length == 0 ? 0 : Math.Clamp(s.Score, 1, 4);
            for (var i = 0; i < 4; i++) ((Border)segments.Children[i]).Background = i < lit ? color : Theme.Hairline;
            label.Text = pw.Password.Length == 0 ? "" : $"{T(s.Label)} · {Strength.CrackTime(s.Bits)}";
            label.Foreground = pw.Password.Length == 0 ? Theme.Muted : color;
        };
        var suggest = new HyperlinkButton { Content = Ui.H(6, new FontIcon { Glyph = "", FontFamily = Theme.Icons, FontSize = 14 }, new TextBlock { Text = T("Proposer une phrase de passe") }), Padding = new Thickness(0, 4, 4, 4), Foreground = Theme.AccentText };
        suggest.Click += (_, _) =>
        {
            var p = Generator.Generate(new GeneratorOptions("memorable", Words: 5));
            _ = Dialogs.InfoAsync(T("Suggestion"), T("{0}\n\nRecopie-la à la main, ne la copie pas ailleurs.", p));
        };
        var busy = new ProgressRing { IsActive = false, Width = 20, Height = 20 };
        Button create = null!;
        create = Primary(T("Créer mon coffre"), async () =>
        {
            error.IsOpen = false;
            if (pw.Password != pw2.Password) { error.Message = T("Les deux mots de passe ne correspondent pas."); error.IsOpen = true; return; }
            try
            {
                _host.Policy.CheckMasterPassword(pw.Password);
                create.IsEnabled = false; busy.IsActive = true;
                var path = _host.Settings.VaultPath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var password = pw.Password;
                var s = await Task.Run(() => VaultSession.Create(path, password, _profile, _host.Policy));
                pw.Password = pw2.Password = "";
                StepSecurity(s);
            }
            catch (VaultException e) { error.Message = e.Message; error.IsOpen = true; }
            catch (IOException e) { error.Message = e.Message; error.IsOpen = true; }
            finally { create.IsEnabled = true; busy.IsActive = false; }
        });
        Show(2, Ui.V(24,
            Header(T("Ton mot de passe maître"), T("Le seul mot de passe à retenir. Personne ne peut le réinitialiser. En cas d'oubli, le kit d'urgence de l'étape suivante permet de récupérer ton coffre.")),
            pw, meter, pw2, suggest, error,
            Nav(StepProfile, busy, create)));
        pw.Loaded += (_, _) => pw.Focus(FocusState.Programmatic);
    }

    private void StepSecurity(VaultSession s)
    {
        var kitNote = Note(T("Une clé de récupération si tu oublies ton mot de passe maître. À imprimer."));
        var kit = Ui.Button(T("Enregistrer (PDF)"), async () =>
        {
            var file = await Ui.PickSaveAsync("asukey-kit-urgence", "PDF", ".pdf");
            if (file == null) return;
            try
            {
                var code = await _host.VaultAsync(() => s.SetupRecovery());
                await File.WriteAllBytesAsync(file, EmergencyKit.Pdf(s.Data.Profile?.FullName ?? "", s.FilePath, code, DateTime.Now));
                kitNote.Text = T("Kit enregistré. Imprime-le, puis supprime le fichier.");
                kitNote.Foreground = Theme.Good;
            }
            catch (ObjectDisposedException) { kitNote.Text = T("Le coffre a été verrouillé. Rouvre-le pour enregistrer le kit."); }
        });
        var helloNote = Note(T("Déverrouille avec ton visage, ton empreinte ou ton code PIN."));
        Button hello = null!;
        hello = Ui.Button(T("Activer"), async () =>
        {
            try
            {
                await _host.EnableHelloAsync(s);
                helloNote.Text = T("Windows Hello est activé."); helloNote.Foreground = Theme.Good; hello.IsEnabled = false;
            }
            catch (Exception e) when (e is OperationCanceledException or NotSupportedException or InvalidOperationException) { helloNote.Text = T("Windows Hello n'est pas disponible : {0}", e.Message); }
        });
        var helloRow = Row("", T("Windows Hello"), helloNote, hello);
        helloRow.Visibility = Visibility.Collapsed;
        hello.Loaded += async (_, _) => helloRow.Visibility = await WindowsHello.IsAvailableAsync() ? Visibility.Visible : Visibility.Collapsed;
        var protect = Lines(Row("", T("Kit d'urgence"), kitNote, kit), helloRow);
        var next = Primary(T("Continuer"), () => StepStart(s));
        // Le coffre existe déjà : pas de retour en arrière.
        Show(3, Ui.V(24,
            Celebration(),
            Header(T("Protège ton accès"), T("Deux sécurités, à faire une fois.")),
            protect,
            Nav(null, next)));
    }

    /// <summary>« Ton coffre est créé » : une coche verte qui apparaît avec un petit rebond, une seule fois.</summary>
    private static Grid Celebration()
    {
        var check = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = Theme.Good, VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon { Glyph = "", FontFamily = Theme.Icons, FontSize = Ui.Crisp(18), Foreground = new SolidColorBrush(Theme.Dark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White) },
            RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5),
        };
        if (Animations)
        {
            var pop = new ScaleTransform { ScaleX = 0.2, ScaleY = 0.2 };
            check.RenderTransform = pop;
            var sb = new Storyboard();
            foreach (var prop in new[] { "ScaleX", "ScaleY" })
            {
                var a = new DoubleAnimation { From = 0.2, To = 1, Duration = new Duration(TimeSpan.FromMilliseconds(520)), BeginTime = TimeSpan.FromMilliseconds(180), EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } };
                Storyboard.SetTarget(a, pop); Storyboard.SetTargetProperty(a, prop); sb.Children.Add(a);
            }
            sb.Begin();
        }
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(check);
        var text = Ui.V(0, Ui.Styled(T("Ton coffre est créé"), TextKind.Subtitle), Note(T("Il est chiffré et enregistré sur ce PC.")));
        text.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1); g.Children.Add(text);
        return g;
    }

    /// <summary>
    /// Bien démarrer (0.1.8) : récupérer ses mots de passe, installer l'extension, choisir explicitement si asukey
    /// contacte les sites pour leurs logos (seule connexion faite sans action de l'utilisateur), passkeys de Windows.
    /// </summary>
    private void StepStart(VaultSession s)
    {
        var st = _host.Settings;
        // Import : le coffre est déjà créé, les éléments arrivent dans le coffre personnel.
        var importNote = Note(T("Depuis un navigateur ou un autre gestionnaire."));
        var total = 0;
        var import = new DropDownButton
        {
            Content = T("Importer depuis…"), MinHeight = 32, CornerRadius = Theme.RadiusControl,
            Flyout = ImportFlow.Menu(() => s, n => { total += n; importNote.Text = T("{0} éléments importés.", total); importNote.Foreground = Theme.Good; }),
        };
        var extension = Ui.Button(T("Installer"), () => _ = ExtensionsDialog.ShowAsync(_host));
        var logos = Ui.Toggle(st.SiteLogos, on =>
        {
            st.SiteLogos = on; SiteLogos.Enabled = on;
            if (!on) SiteLogos.Clear();
            _host.SaveSettings();
        });
        var rows = new List<Grid>
        {
            Row("", T("Importer des mots de passe"), importNote, import),
            Row("", T("Extension du navigateur"), T("Remplit et enregistre tes identifiants dans Chrome, Edge, Brave et Firefox."), extension),
            Row("", T("Logos des sites"), T("Seul le nom du site est envoyé, pour télécharger son logo."), logos),
        };
        // Version lancée sans installation : Windows refuse les gestionnaires de passkeys sans paquet (0x80073D54).
        if (Services.PasskeyProvider.Supported && Updates.IsPackaged)
        {
            ToggleSwitch passkeys = null!;
            var revertingPasskeys = false;
            passkeys = Ui.Toggle(st.PasskeyProvider, async on =>
            {
                if (revertingPasskeys) return;
                st.PasskeyProvider = on; _host.SaveSettings();
                if (on)
                {
                    _host.Passkeys.Stop(unregister: false); _host.Passkeys.Start(register: false);
                    // Même attente que dans les réglages : un refus de Windows remet l'option à l'arrêt.
                    if (await Services.PasskeyProvider.RegisterAsync() is { } error)
                    {
                        st.PasskeyProvider = false; _host.SaveSettings(); _host.Passkeys.Stop(unregister: false);
                        revertingPasskeys = true;
                        passkeys.IsOn = false;
                        revertingPasskeys = false;
                        await Dialogs.ErrorAsync(T("Windows a refusé asukey comme gestionnaire de passkeys : {0}", error));
                    }
                    else Services.PasskeyProvider.OpenWindowsSettings();
                }
                else _host.Passkeys.Stop(unregister: true);
            });
            rows.Add(Row("", T("Gestionnaire de passkeys de Windows"), T("Enregistre les passkeys des sites et des applications dans asukey, avec Windows Hello."), passkeys));
        }
        var open = Primary(T("Ouvrir asukey"), () => _host.Opened(s, viaPassword: true));
        Show(4, Ui.V(24,
            Header(T("Bien démarrer"), T("Tout se retrouve plus tard dans les Réglages.")),
            Lines([.. rows]),
            Nav(null, open)));
        open.Loaded += (_, _) => open.Focus(FocusState.Programmatic);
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
