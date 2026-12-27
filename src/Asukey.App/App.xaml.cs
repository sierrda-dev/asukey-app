using Asukey.App.Services;
using Asukey.Core.L10n;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Asukey.App;

public partial class App : Application
{
    public static AppHost Host { get; private set; } = null!;
    public static MainWindow Window { get; private set; } = null!;

    /// <summary>
    /// « --smoke-test » : lancement de contrôle par tools\release.ps1 avant publication. La fenêtre est créée avec
    /// les réglages indiqués (ASUKEY_SETTINGS), sans extension de navigateur ni ligne de commande, puis l'application
    /// se ferme : code 0 si tout s'est bien passé, 2 ou 3 sinon (aucune boîte de dialogue).
    /// </summary>
    internal static readonly bool SmokeTest = Environment.GetCommandLineArgs().Contains("--smoke-test");

    /// <summary>Mode sans échec : les deux derniers démarrages n'ont pas abouti, l'apparence a été remise par défaut.</summary>
    internal static bool SafeMode { get; private set; }

    /// <summary>Réglages repris d'une installation précédente (changement d'éditeur 0.1.6.1, Microsoft Store).</summary>
    internal static Asukey.Core.Settings.PackageMigration.Result? Migrated { get; private set; }

    /// <summary>
    /// Premier lancement d'un paquet à nouvelle identité : reprend les réglages de l'ancien paquet (voir PackageMigration).
    /// Ne concerne que la version installée par paquet ; la version portable lit déjà %LOCALAPPDATA%\asukey.
    /// </summary>
    private static void MigrateFromPreviousPackage()
    {
        if (SmokeTest) return;
        string family;
        try { family = Windows.ApplicationModel.Package.Current.Id.FamilyName; }
        catch (InvalidOperationException) { return; }
        try
        {
            Migrated = Asukey.Core.Settings.PackageMigration.Run(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Asukey.Core.Settings.AppSettings.Folder, family);
            if (Migrated != null)
                Diagnostics.Log($"Réglages repris de {Migrated.SourcePackage} ({Migrated.Files} fichiers, Windows Hello à réactiver : {Migrated.HelloWasEnabled})");
        }
        catch (Exception e) { Diagnostics.Log("Reprise des réglages de l'installation précédente : " + e.Message); }
    }

    // Démarrages commencés mais pas terminés (fenêtre jamais affichée) : à partir de 2, mode sans échec.
    private static string StartMarker => Path.Combine(Asukey.Core.Settings.AppSettings.Folder, "demarrage-en-cours");

    private static int BeginStart()
    {
        if (SmokeTest) return 0;
        try
        {
            var n = File.Exists(StartMarker) && int.TryParse(File.ReadAllText(StartMarker), out var c) ? c : 0;
            Directory.CreateDirectory(Asukey.Core.Settings.AppSettings.Folder);
            File.WriteAllText(StartMarker, (n + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return n;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static volatile bool _smokeShown;

    private static void EndStart()
    {
        if (SmokeTest)
        {
            _smokeShown = true;
            Diagnostics.Log("Contrôle : fenêtre affichée, fermeture");
            Environment.Exit(0);
            return;
        }
        try { File.Delete(StartMarker); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Lancement de contrôle : garde-fou (0.2.0). Si la fenêtre ne s'est pas fermée au bout de 40 s, le journal dit
    /// pourquoi (interface bloquée, ou fermeture bloquée après un démarrage réussi) et le contrôle échoue vite et clairement.
    /// </summary>
    private static void SmokeWatchdog() => new Thread(() =>
    {
        Thread.Sleep(TimeSpan.FromSeconds(40));
        if (_smokeShown)
        {
            // L'interface a fonctionné ; c'est la fermeture du processus qui traîne : sans effet pour l'utilisateur.
            Diagnostics.Log("Contrôle : démarrage réussi, fermeture du processus bloquée — arrêt forcé");
            Diagnostics.Log("Contrôle : threads actifs = " + System.Diagnostics.Process.GetCurrentProcess().Threads.Count);
            Native.ExitProcess(0);
        }
        Diagnostics.Log("Contrôle : l'interface ne répond plus 40 s après le lancement (fil principal bloqué)");
        Native.ExitProcess(4);
    }) { IsBackground = true, Name = "smoke-watchdog" }.Start();

    public App()
    {
        InitializeComponent();
        // Avant OnLaunched, une exception ferme l'application sans rien afficher : le thème et la couleur
        // d'accent sont donc appliqués « au mieux », et toute erreur est notée dans le journal (0.1.5.2).
        try
        {
            MigrateFromPreviousPackage();
            var failed = BeginStart();
            // Le thème de l'application doit être fixé avant la création de la fenêtre (les pinceaux système en dépendent).
            var settings = Asukey.Core.Settings.AppSettings.Load();
            if (failed >= 2)
            {
                // Deux démarrages de suite interrompus : apparence par défaut, pour sortir d'une boucle de plantages.
                SafeMode = true;
                settings.ResetAppearance();
                try { settings.Save(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                Diagnostics.Log($"Démarrage : {failed} lancements interrompus, mode sans échec (apparence remise par défaut)");
            }
            var theme = settings.Theme;
            if (theme == "light") RequestedTheme = ApplicationTheme.Light;
            else if (theme == "dark") RequestedTheme = ApplicationTheme.Dark;
            ApplyAccent(settings.AccentColor);
        }
        catch (Exception e) { Diagnostics.Log("Démarrage (thème) : " + e); }
        UnhandledException += (sender, e) =>
        {
            // e.Message porte le texte de WinUI (souvent vide dans l'exception COM elle-même) ; l'écran ouvert aide à
            // retrouver l'action en cause (0.1.8).
            string where;
            try { where = Window?.Content?.GetType().Name ?? "?"; } catch (Exception) { where = "?"; }
            Diagnostics.Log($"Exception non gérée (0x{e.Exception.HResult:X8}, écran {where}) : {e.Message}\n{e.Exception}");
            if (SmokeTest) Environment.Exit(3);
            e.Handled = true;
            Crash.Soft(e.Exception);
        };
        // Travail lancé sans attendre son résultat : l'erreur ne se voit pas, mais elle laisse au moins une trace (1.0.1).
        TaskScheduler.UnobservedTaskException += (_, e) => { Diagnostics.Log("Tâche en arrière-plan : " + e.Exception); e.SetObserved(); };
    }

    /// <summary>
    /// Couleur d'accent (0.1.5.1) : aussi pour les contrôles de Windows (boutons d'accent, interrupteurs, cases, focus).
    /// Sans choix dans les réglages, le bleu d'asukey plutôt que la couleur d'accent de Windows (0.1.6).
    /// </summary>
    private void ApplyAccent(string? hex)
    {
        var accent = Views.Theme.TryParse(hex) ?? Views.Theme.AccentBase; // #0570EB par défaut (0.3.1)
        try
        {
            // Dictionnaire ajouté par-dessus ceux de Windows plutôt que de modifier les ressources de l'application.
            var white = Microsoft.UI.Colors.White; var black = Microsoft.UI.Colors.Black;
            var d = new ResourceDictionary
            {
                ["SystemAccentColor"] = accent,
                ["SystemAccentColorLight1"] = Views.Theme.Mix(accent, white, 0.25),
                // Light2 (remplissage d'accent en sombre) et Dark1 (en clair) = l'accent tel quel (0.3.1) : interrupteurs,
                // cases et boutons d'accent dans le même bleu partout, #0570EB par défaut.
                ["SystemAccentColorLight2"] = accent,
                ["SystemAccentColorLight3"] = Views.Theme.Mix(accent, white, 0.65),
                ["SystemAccentColorDark1"] = accent,
                ["SystemAccentColorDark2"] = Views.Theme.Mix(accent, black, 0.30),
                ["SystemAccentColorDark3"] = Views.Theme.Mix(accent, black, 0.45),
            };
            // Boutons d'accent pleins (0.3.1) : la couleur d'accent telle quelle, en clair comme en sombre (Windows
            // l'éclaircit en sombre), texte blanc ; même couleur que l'élément sélectionné dans la liste. Dans les
            // dictionnaires de thème, là où WinUI cherche ces pinceaux.
            foreach (var themeKey in new[] { "Default", "Light", "Dark" })
                d.ThemeDictionaries[themeKey] = new ResourceDictionary
                {
                    ["AccentFillColorDefaultBrush"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(accent),
                    ["AccentFillColorSecondaryBrush"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Views.Theme.Mix(accent, white, 0.10)),
                    ["AccentFillColorTertiaryBrush"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Views.Theme.Mix(accent, black, 0.12)),
                    ["TextOnAccentFillColorPrimaryBrush"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(white),
                    ["TextOnAccentFillColorSecondaryBrush"] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)),
                };
            Resources.MergedDictionaries.Add(d);
        }
        catch (Exception e) { Diagnostics.Log("Couleur d'accent ignorée : " + e.Message); }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var asked = Services.TaskbarJumps.Find(string.Join(' ', Environment.GetCommandLineArgs().Skip(1)));
            // Une seule instance : une deuxième ouverture (raccourci, fichier .vault) réactive la fenêtre existante.
            var main = AppInstance.FindOrRegisterForKey(SmokeTest ? "asukey-smoke-" + Environment.ProcessId : "asukey-main");
            if (!main.IsCurrent)
            {
                await main.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
                Environment.Exit(0);
                return;
            }

            if (asked == Services.TaskbarJumps.Lock) { Environment.Exit(0); return; } // asukey fermée : le coffre l'est déjà

            if (!SmokeTest) Notifications.Register(); // avant toute autre initialisation, comme le demande le Windows App SDK
            Host = new AppHost();
            Strings.Language = Host.Settings.Language.Length > 0 ? Host.Settings.Language : Strings.Language;
            Window = new MainWindow(Host);
            main.Activated += (_, e) => Window.DispatcherQueue.TryEnqueue(() =>
            {
                // Windows a lancé une deuxième instance pour une passkey alors que le serveur COM n'était pas actif ici :
                // on le démarre pour que la tentative suivante aboutisse (0.1.8).
                if (e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs l && l.Arguments.Contains("-PluginActivated", StringComparison.OrdinalIgnoreCase))
                    Host.Passkeys.Start(register: false);
                if (e.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs jump && Services.TaskbarJumps.Find(jump.Arguments) is { } action) { Window.Run(action); return; }
                Window.BringToFront();
            });
            Host.Start(Window);
            Window.Activate();
            if (asked == Services.TaskbarJumps.Generate) Window.Run(asked);
            if (!SmokeTest) _ = Services.TaskbarJumps.RefreshAsync(Host.Settings.Suki != Views.Suki.Never);
#if CAPTURES
            Views.ShellView.Capture(Host, Window); // compilation de captures seulement (workflow « Captures Windows »)
#endif
            // Mesure locale (0.1.4) : temps entre le lancement du processus et l'affichage de la fenêtre.
            Window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Diagnostics.PerfSinceStart);
            // Démarrage réussi une fois la fenêtre affichée et rendue (quelques secondes plus tard).
            if (SmokeTest) SmokeWatchdog();
            var done = Window.DispatcherQueue.CreateTimer();
            done.Interval = TimeSpan.FromSeconds(SmokeTest ? 4 : 8);
            done.IsRepeating = false;
            done.Tick += (_, _) => EndStart();
            done.Start();
            Window.Closed += (_, _) => EndStart();
            if (SafeMode)
                Window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    Crash.Info(Strings.T("asukey n'a pas démarré correctement les deux dernières fois. L'apparence a été réinitialisée (Réglages › Apparence).")));
            // Version du Microsoft Store installée à côté de celle installée hors Store : elle ne peut pas retirer l'autre elle-même ; elle
            // ouvre la page de cette ancienne version dans les Paramètres, où il suffit de cliquer « Désinstaller » (0.1.7).
            if (Migrated is { } m && Updates.IsStore)
                Window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    var hello = m.HelloWasEnabled ? "\n\n" + Strings.T("Windows Hello est à réactiver : Réglages › Sécurité › Windows Hello.") : "";
                    if (Crash.Ask(Strings.T("Les réglages de ta version installée hors du Microsoft Store ont été repris. Désinstaller cette ancienne version dans les Paramètres de Windows ?") + hello))
                        _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:appsfeatures-app?" + m.SourcePackage));
                });
            else if (Migrated is { HelloWasEnabled: true })
                Window.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                    Crash.Info(Strings.T("Les réglages de l'installation précédente ont été repris. Déverrouille avec ton mot de passe maître, puis réactive Windows Hello dans Réglages › Sécurité.")));
        }
        catch (Exception e)
        {
            Diagnostics.Log("Démarrage : " + e);
            if (SmokeTest) Environment.Exit(2);
            Crash.Show(e);
            Environment.Exit(1);
        }
    }
}

/// <summary>Affiche l'erreur dans une boîte Windows simple (utile si l'interface n'a pas pu se créer).</summary>
internal static partial class Crash
{
    [System.Runtime.InteropServices.LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf16)]
    private static partial int MessageBox(nint hwnd, string text, string caption, uint type);

    private static DateTime _lastSoft;

    /// <summary>
    /// Erreur pendant l'utilisation (1.0.1) : une phrase claire et l'endroit du détail, plus la pile technique. Une seule boîte
    /// par demi-minute : une erreur qui se répète ne bloque pas l'écran.
    /// </summary>
    public static void Soft(Exception e)
    {
        if (DateTime.UtcNow - _lastSoft < TimeSpan.FromSeconds(30)) return;
        _lastSoft = DateTime.MaxValue; // boîte ouverte : aucune autre par-dessus
        MessageBox(0, Strings.T("asukey a rencontré un problème et ta dernière action n'a peut-être pas abouti. Tu peux continuer. Si ça se reproduit, verrouille puis déverrouille asukey.")
            + "\n\n" + Strings.T("Le détail est dans ce fichier : {0}", Path.Combine(Asukey.Core.Settings.AppSettings.Folder, "asukey.log")) + $"\n({e.GetType().Name} 0x{e.HResult:X8})", "asukey", 0x30);
        _lastSoft = DateTime.UtcNow;
    }

    public static void Show(Exception e, string? detail = null, string? where = null)
    {
        var text = string.IsNullOrWhiteSpace(e.Message) ? detail : e.Message;
        if (!string.IsNullOrWhiteSpace(detail) && detail != text) text += "\n" + detail;
        MessageBox(0, $"{e.GetType().Name} 0x{e.HResult:X8}{(where != null ? " · " + where : "")} : {text}\n\n{e.StackTrace}", "asukey — erreur", 0x10);
    }

    public static void Info(string text) => MessageBox(0, text, "asukey", 0x40);

    /// <summary>Question Oui / Non ; vrai si Oui (0.1.7).</summary>
    public static bool Ask(string text) => MessageBox(0, text, "asukey", 0x40 | 0x4) == 6;
}
