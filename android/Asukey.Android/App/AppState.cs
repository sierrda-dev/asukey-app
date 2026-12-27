using System.Text.Json;
using Android.Content;
using Android.OS;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Asukey.Droid.Security;
using Asukey.Droid.Vault;

namespace Asukey.Droid;

/// <summary>
/// État de l'app, commun à tous les écrans et aux services Android (remplissage automatique, clés d'accès) :
/// réglages, coffre ouvert, synchronisation. Le coffre est une copie de travail chiffrée dans le stockage privé
/// de l'app (jamais sauvegardée par Google) ; Asukey.Core la synchronise avec le cloud comme sur Windows.
/// </summary>
static class App
{
    public static Context Context { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = null!;
    public static DroidPrefs Prefs { get; private set; } = null!;
    public static VaultSession? Session { get; private set; }
    public static string DataDir { get; private set; } = "";
    public static string VaultPath { get; private set; } = "";
    public static CloudService Cloud { get; private set; } = null!;
    public static BiometricUnlock Biometric { get; private set; } = null!;

    public static readonly HttpClient Http = new(FastConnect.CreateHandler())
    {
        Timeout = TimeSpan.FromSeconds(60),
        DefaultRequestHeaders = { { "User-Agent", "asukey-android/" + Version } },
    };

    public const string Version = "0.4.11";

    /// <summary>Le coffre a changé (modification ici, synchro reçue) : les écrans se mettent à jour.</summary>
    public static event Action? Changed;
    /// <summary>Le coffre vient d'être verrouillé.</summary>
    public static event Action? Locked;

    static readonly Handler main = new(Looper.MainLooper!);
    static WatchtowerReport? report;
    public static Dictionary<string, int>? Breaches { get; set; }

    public static bool IsUnlocked => Session != null;
    public static bool HasVault => File.Exists(VaultPath);

    public static void Init(Context context)
    {
        if (Context != null) return;
        Context = context.ApplicationContext ?? context;
        DataDir = Context.NoBackupFilesDir!.AbsolutePath;
        Directory.CreateDirectory(Path.Combine(DataDir, "vault"));
        VaultPath = Path.Combine(DataDir, "vault", "asukey.vault");
        Settings = AppSettings.Load(Path.Combine(DataDir, "settings.json"));
        Settings.VaultPath = VaultPath;
        // Lien resté d'une liaison interrompue : sans révision, il ne peut pas synchroniser sans risque.
        if (Settings.Cloud is { } stale && string.IsNullOrEmpty(stale.Rev)) Settings.Cloud = null;
        Prefs = DroidPrefs.Load(Path.Combine(DataDir, "android.json"));
        L10n.Apply(Settings.Language);

        VaultSession.SecretKeys = new AndroidSecretKeyStore(Path.Combine(DataDir, "secret-keys.json"));
        VaultSession.SeenStore = new FileSeenStore(Path.Combine(DataDir, "seen.json"));
        VaultSession.DefaultDevice = $"{Build.Manufacturer} {Build.Model}".Trim();
        Cloud = new CloudService();
        Biometric = new BiometricUnlock(Context);

        // Liste publique des sites qui acceptent les clés d'accès (2factorauth, CC BY 4.0) : cache local, rafraîchi chaque semaine.
        PasskeyCache = Path.Combine(DataDir, "passkeys-directory.json");
        try { if (File.Exists(PasskeyCache)) PasskeyDirectory.Load(File.ReadAllText(PasskeyCache)); } catch (Exception e) when (e is IOException or JsonException) { }
    }

    static string PasskeyCache = "";

    public static void SaveSettings()
    {
        try { Settings.Save(); } catch (IOException) { }
    }

    public static void SavePrefs()
    {
        try { Prefs.Save(); } catch (IOException) { }
    }

    /// <summary>Coffre ouvert : synchronisation, rapport de la Sentinelle recalculé à la demande.</summary>
    public static void Open(VaultSession s)
    {
        // Remplacer une session : attendre la synchro en cours pour ne pas Dispose pendant un Encrypt.
        var previous = Session;
        Session = null;
        report = null;
        if (previous != null)
        {
            Cloud.CancelPending();
            _ = ReplaceSessionAsync(previous, s);
            return;
        }
        Attach(s);
    }

    static async Task ReplaceSessionAsync(VaultSession previous, VaultSession next)
    {
        await Cloud.DrainAsync().ConfigureAwait(false);
        previous.Dispose();
        main.Post(() => Attach(next));
    }

    static void Attach(VaultSession s)
    {
        Session = s;
        report = null;
        Biometric.ForgetIfOtherVault(s.SeenKey);
        s.Changed += () =>
        {
            report = null;
            Cloud.MarkDirty();
            main.Post(() => Changed?.Invoke());
        };
        Settings.RememberAccount(VaultPath, s.Data.Profile?.FullName ?? "", s.Data.Profile?.Email ?? "");
        SaveSettings();
        _ = Cloud.SyncNowAsync(quiet: true);
        _ = RefreshPasskeyDirectoryAsync();
        Notifications.CheckExpiry();
        main.Post(() => Changed?.Invoke());
    }

    /// <summary>Signale un changement fait sans passer par Save (filtre, rapport).</summary>
    public static void RaiseChanged() => main.Post(() => Changed?.Invoke());

    /// <summary>
    /// Verrouille sans bloquer le thread UI : la DEK n'est zéroée qu'après la synchro en cours
    /// (sinon risque de corruption du fichier .vault).
    /// </summary>
    public static void Lock()
    {
        if (Session is not { } s) return;
        Session = null;
        report = null;
        Breaches = null;
        Cloud.CancelPending();
        Strength.ClearCache();
        SecureClipboard.ClearIfOurs();
        try { var share = Path.Combine(Context.CacheDir!.AbsolutePath, "partage"); if (Directory.Exists(share)) Directory.Delete(share, true); }
        catch (IOException) { }
        main.Post(() => Locked?.Invoke());
        _ = FinalizeLockAsync(s);
    }

    static async Task FinalizeLockAsync(VaultSession s)
    {
        await Cloud.DrainAsync().ConfigureAwait(false);
        if (Settings.Cloud is { } link) Asukey.Core.Sync.CloudSync.RememberBeforeLock(link, s);
        s.Dispose();
        _ = Cloud.SyncNowAsync(quiet: true); // dernières modifications envoyées, coffre verrouillé
    }

    /// <summary>Rapport de la Sentinelle (calculé une fois par modification du coffre).</summary>
    public static WatchtowerReport? Report()
    {
        if (Session is not { } s) return null;
        return report ??= Watchtower.Analyse(s.Items, Breaches);
    }

    public static void InvalidateReport() { report = null; RaiseChanged(); }

    static async Task RefreshPasskeyDirectoryAsync()
    {
        if (!Settings.PasskeyDirectory) return;
        try
        {
            if (File.Exists(PasskeyCache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(PasskeyCache) < PasskeyDirectory.RefreshEvery) return;
            var json = await Http.GetStringAsync(PasskeyDirectory.SourceUrl);
            if (PasskeyDirectory.Load(json) > 0) await File.WriteAllTextAsync(PasskeyCache, json);
            InvalidateReport();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or JsonException) { }
    }

    /// <summary>Nom affiché d'un coffre (coffre personnel ou partagé).</summary>
    public static string VaultName(string vaultId) => Session?.Vaults.FirstOrDefault(v => v.Id == vaultId)?.Name ?? "";

    public static bool IsPasskeyItem(VaultItem it) => (it.Passkeys?.Count ?? 0) > 0;
}

/// <summary>Réglages propres à Android (les réglages communs restent dans AppSettings, comme sur Windows).</summary>
sealed class DroidPrefs
{
    /// <summary>Verrouillage après ce délai en arrière-plan, en secondes (0 = dès que l'app passe en arrière-plan, -1 = jamais).</summary>
    public int LockAfterSeconds { get; set; } = 60;
    /// <summary>asukey : palette tirée du bleu d'asukey ; wallpaper : couleurs du fond d'écran (Material You).</summary>
    public string Colors { get; set; } = "asukey";
    /// <summary>Captures d'écran et aperçu dans les apps récentes (bloqués par défaut).</summary>
    public bool AllowScreenshots { get; set; }
    public bool BiometricAsked { get; set; }
    public bool NotificationsAsked { get; set; }
    /// <summary>Astuce « glisser pour copier » déjà montrée une fois dans la liste.</summary>
    public bool SwipeHintShown { get; set; }
    /// <summary>Astuce « Afficher » (choisir un coffre, épingler un tag) déjà montrée (0.4.2).</summary>
    public bool NavHintShown { get; set; }
    /// <summary>Période de la courbe de la Sentinelle : 7, 30 ou 90 jours (0.4.15).</summary>
    public int TrendDays { get; set; } = 30;
    /// <summary>Réponses à « Qu'est-ce qui compte pour toi ? » (null = question jamais posée, coffre d'avant 0.4.15).</summary>
    public List<string>? StartGoals { get; set; }
    /// <summary>Carte « Pour bien commencer » masquée.</summary>
    public bool StartDismissed { get; set; }
    /// <summary>Objectif de la semaine de la Sentinelle : semaine ISO en cours, alertes vues et réparées depuis lundi.</summary>
    public string? WeekKey { get; set; }
    public List<string>? WeekSeen { get; set; }
    public List<string>? WeekFixed { get; set; }
    /// <summary>Tri de la liste, comme le bouton « Trier » de Windows : updated (par défaut, comme Windows), title ou created (0.4.2).</summary>
    public string Sort { get; set; } = "updated";
    /// <summary>Suggestions du remplissage automatique dans la barre du clavier (Android 11+).</summary>
    public bool InlineSuggestions { get; set; } = true;
    /// <summary>Bandeau « Active le remplissage » masqué volontairement (jusqu'à activation système).</summary>
    public bool AutofillBannerDismissed { get; set; }
    /// <summary>Requêtes récentes de la SearchView du coffre (locales, max 8).</summary>
    public List<string> RecentSearches { get; set; } = [];
    /// <summary>Tags épinglés en tête de la feuille « Afficher » (0.4.2), dans l'ordre d'épinglage.</summary>
    public List<string> PinnedTags { get; set; } = [];
    /// <summary>Applications Android associées à un site, ajoutées quand tu choisis un identifiant pour une app.</summary>
    public Dictionary<string, string> AppSites { get; set; } = [];
    /// <summary>Sites signalés comme trompeurs que tu as marqués « C'est bien le bon site ».</summary>
    public List<string> TrustedLookalikes { get; set; } = [];
    /// <summary>Score de la Sentinelle par jour (« yyyy-MM-dd » → 0-100), 90 jours au plus, pour la courbe d'évolution.</summary>
    public Dictionary<string, int> ScoreHistory { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore] public string FilePath { get; private set; } = "";

    public static DroidPrefs Load(string path)
    {
        DroidPrefs p;
        try { p = File.Exists(path) ? JsonSerializer.Deserialize<DroidPrefs>(File.ReadAllText(path)) ?? new() : new(); }
        catch (JsonException) { p = new(); }
        p.FilePath = path;
        return p;
    }

    public void Save() => VaultFile.WriteAtomic(FilePath, JsonSerializer.Serialize(this), backup: false);
}
