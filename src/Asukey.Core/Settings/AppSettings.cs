using System.Text.Json;
using System.Text.Json.Serialization;
using Asukey.Core.Json;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Core.Settings;

public sealed class PairedBrowser
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hash { get; set; } = "";
    public long Created { get; set; }
    public long LastUsed { get; set; }
}

/// <summary>Réglages de l'appareil (non secrets), dans %LOCALAPPDATA%\asukey\settings.json.</summary>
public sealed class AppSettings
{
    public string VaultPath { get; set; } = DefaultVaultPath;
    public string Language { get; set; } = "";
    public string Theme { get; set; } = "system";               // system | light | dark
    // Apparence (0.1.5.1)
    public string Density { get; set; } = "comfortable";        // comfortable | compact
    public int Zoom { get; set; } = 100;                        // taille de l'interface, en % (80 à 150)
    public bool SidebarCategories { get; set; }                 // rubrique « Catégories » dans la barre latérale
    public bool SidebarTags { get; set; } = true;               // rubrique « Tags »
    /// <summary>
    /// Groupe « Épinglés » de la barre latérale (0.4.2) : « tag:… » et « cat:… » dans l'ordre choisi. Null tant que la
    /// personne n'a rien choisi : semé une fois à partir de <see cref="SidebarCategories"/> et <see cref="SidebarTags"/>.
    /// </summary>
    public List<string>? SidebarPins { get; set; }
    /// <summary>Astuces de navigation (recherche unique, épinglés, filtres) déjà montrées (0.4.2).</summary>
    public bool NavTipsShown { get; set; }
    public bool SidebarCounts { get; set; }                     // nombre d'éléments à côté de chaque rubrique
    public string Suki { get; set; } = "always";                // mascotte (1.0.0) : always | never ; « click » (1.0.0) vaut always
    /// <summary>Suki n'est pas dans la 1.0.1 : aucun visage, dans l'application comme dans l'extension. Le choix de chacun (<see cref="Suki"/>) est gardé.</summary>
    public static readonly bool SukiAvailable = false;
    [JsonIgnore] public bool HasSuki => SukiAvailable && Suki != "never";
    public bool SukiFolded { get; set; }                        // repliée d'un clic : elle attend en bas à droite (1.0.1)
    public string ListSort { get; set; } = ItemSort.Updated;    // ordre de la liste, et son sens (1.0.1)
    public bool ListReversed { get; set; }
    public HomeLayout Home { get; set; } = new();               // page d'accueil (1.0.1)
    public string SidebarColor { get; set; } = "";              // "" (selon le thème) ou couleur #RRGGBB
    public string AccentColor { get; set; } = "";               // "" (bleu de Coffre) ou couleur #RRGGBB
    /// <summary>Comptes (coffres) déjà ouverts sur cet ordinateur (0.1.6, « Gérer les comptes »), le plus récent d'abord.</summary>
    public List<AccountEntry> Accounts { get; set; } = [];
    public string Backdrop { get; set; } = "mica";               // fond de la fenêtre : toujours Mica depuis 0.3.0 (Acrylique de 0.1.8 à 0.2.1)
    public bool SiteLogos { get; set; } = true;                 // logos des sites, téléchargés depuis chaque site (0.1.6)
    /// <summary>Synchronisation directe avec OneDrive ou Google Drive (0.1.5.1) ; null : aucune.</summary>
    public Asukey.Core.Sync.CloudLink? Cloud { get; set; }
    /// <summary>Liaisons cloud des autres coffres ouverts sur ce PC : chaque coffre garde la sienne.</summary>
    public List<Asukey.Core.Sync.CloudLink>? OtherClouds { get; set; }

    /// <summary>Liaison d'avant le rattachement à un coffre : rattachée au coffre ouvert à ce moment-là.</summary>
    public void BindCloudToCurrentVault()
    {
        if (Cloud is { VaultPath: null } c && !string.IsNullOrWhiteSpace(VaultPath)) c.VaultPath = Path.GetFullPath(VaultPath);
    }

    /// <summary>Liaison cloud du coffre local <paramref name="path"/>, s'il en a une.</summary>
    public Asukey.Core.Sync.CloudLink? CloudOf(string path)
    {
        if (Cloud != null && Cloud.BelongsTo(path)) return Cloud;
        return OtherClouds?.FirstOrDefault(c => c.VaultPath != null && c.BelongsTo(path));
    }

    /// <summary>Verrou protégeant les lectures/modifications concurrentes des réglages (UI, pont navigateur, sync).</summary>
    [JsonIgnore] public Lock SyncRoot { get; } = new();

    /// <summary>Remplace ou retire la liaison cloud du coffre <paramref name="path"/>, sans toucher à celles des autres coffres.</summary>
    public void SetCloudOf(string path, Asukey.Core.Sync.CloudLink? link)
    {
        lock (SyncRoot)
        {
            var all = new List<Asukey.Core.Sync.CloudLink>();
            if (Cloud != null) all.Add(Cloud);
            if (OtherClouds != null) all.AddRange(OtherClouds);
            all.RemoveAll(c => c.BelongsTo(path) || ReferenceEquals(c, link));
            if (link != null)
            {
                link.VaultPath = Path.GetFullPath(path);
                all.Insert(0, link);
            }
            Cloud = all.FirstOrDefault();
            OtherClouds = all.Count > 1 ? all.Skip(1).ToList() : null;
        }
    }
    public int AutoLockMinutes { get; set; } = 10;
    public bool LockOnSessionLock { get; set; } = true;
    public bool DirectSync { get; set; }                         // synchronisation directe par le réseau local (1.0.2)
    public bool LockOnMinimize { get; set; }
    public int ClipboardSeconds { get; set; } = 30;
    public bool HideFromCapture { get; set; } = true;
    /// <summary>Raccourci qui appelle Suki depuis n'importe quelle application (jusqu'à la 1.0 : la recherche rapide).</summary>
    public string QuickAccessHotKey { get; set; } = "Ctrl+Shift+Space";
    public bool TrayIcon { get; set; } = true;                  // Suki près de l'heure, et fermer la fenêtre n'arrête pas asukey (1.0.1)
    public bool TrayNoticeShown { get; set; }                   // « asukey reste ouverte » a été dit une fois
    /// <summary>Coffres dont la couleur ne change plus toute seule (1.0.1) : vus une fois, un choix ultérieur est gardé.</summary>
    public List<string> SettledColors { get; set; } = [];
    // Fenêtre principale (0.3.1) : position et taille en pixels de l'écran (fenêtre non agrandie), et état agrandi.
    // Largeur 0 : jamais enregistrée, la fenêtre s'ouvre en 1320 × 860 au centre.
    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    // Barre latérale masquée par le bouton de volet (0.3.1).
    public bool SidebarCollapsed { get; set; }

    // Windows Hello : clé des données protégée par la clé Hello (blob opaque, aucune donnée en clair)
    public string? HelloBlob { get; set; }
    public long HelloPasswordCheckedAt { get; set; }
    // Clés de sécurité FIDO2 (0.4.1) : clé des données chiffrée par la sortie PRF de chaque clé (voir SecurityKeyUnlock).
    // Même règle que Windows Hello : mot de passe maître redemandé tous les N jours (HelloPasswordCheckedAt).
    public List<Asukey.Core.Vault.SecurityKeyEntry> SecurityKeys { get; set; } = [];

    // Sauvegardes automatiques
    public string BackupFrequency { get; set; } = "daily";      // off | hourly | daily | weekly
    public string BackupDirectory { get; set; } = "";
    public int BackupKeep { get; set; } = 30;
    public DateTime? LastBackup { get; set; }

    // Navigateur
    public bool BrowserBridge { get; set; } = true;
    /// <summary>asukey, gestionnaire de passkeys de Windows 11 (0.1.8) : désactivé tant que l'utilisateur ne l'a pas choisi.</summary>
    public bool PasskeyProvider { get; set; }
    public bool AutofillOffer { get; set; } = true;
    public bool AutofillSavePrompt { get; set; } = true;
    /// <summary>Liste des identifiants sous le champ, ouverte dès le focus (0.4.0) ; sinon seulement d'un clic sur l'icône.</summary>
    public bool AutofillInlineMenu { get; set; } = true;
    /// <summary>Sites pour lesquels « Jamais pour ce site » a été choisi (0.4.0) : domaines enregistrables, sans identifiant.</summary>
    public List<string> AutofillNeverSave { get; set; } = [];
    public List<PairedBrowser> Browsers { get; set; } = [];
    /// <summary>Un remplissage navigateur a déjà eu lieu sur cet ordinateur (aucun secret, seulement le fait).</summary>
    public bool FirstBrowserFill { get; set; }

    // SSH
    public bool SshAgent { get; set; }
    public bool SshConfirmEachUse { get; set; } = true;

    // Watchtower
    public bool BreachCheck { get; set; }                         // Have I Been Pwned (k-anonymat), opt-in
    public bool PasskeyDirectory { get; set; } = true;            // liste publique des sites à passkeys, téléchargée chaque semaine (0.3.1)

    public GeneratorOptions Generator { get; set; } = new();
    public string UsernameMode { get; set; } = "words";         // words | random | alias
    public string AliasEmail { get; set; } = "";                 // adresse de base des alias « +site »
    // Service d'alias e-mail (0.4.1) : "" (aucun) | simplelogin | addy | fastmail. Jeton chiffré par Windows (DPAPI).
    public string AliasService { get; set; } = "";
    public string AliasToken { get; set; } = "";
    public string AliasDomain { get; set; } = "";                // addy.io : domaine des alias (anonaddy.me, le tien…)
    public string AliasServer { get; set; } = "";                // serveur auto-hébergé (https://…), sinon celui du service
    public bool ExpiryNotifications { get; set; } = true;       // notification Windows des échéances au déverrouillage (0.0.7)
    public string LastExpiryNotice { get; set; } = "";          // jour (yyyy-MM-dd) de la dernière notification
    public bool UpdatesCheck { get; set; } = true;               // recherche automatique des mises à jour (0.1.2)
    public DateTime? LastUpdateCheck { get; set; }
    public string LaterVersion { get; set; } = "";               // version reportée par « Plus tard »
    public DateTime? LaterUntil { get; set; }
    public string LastRunVersion { get; set; } = "";             // pour « Coffre a été mis à jour » (0.1.3)
    public bool LockShowPhoto { get; set; } = true;              // photo du profil sur l'écran de verrouillage (0.1.4)
    public string? LockPhoto { get; set; }                       // copie de cette photo, lisible avant le déverrouillage
    /// <summary>Dernière version vue de chaque coffre (protection contre le retour à une ancienne copie, 0.1.5).</summary>
    public Dictionary<string, long> VaultSeen { get; set; } = [];

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>
    /// Dossier des données de l'application : %LOCALAPPDATA%\asukey (0.2.0). Avant, %LOCALAPPDATA%\Coffre : il est
    /// recopié une fois dans le nouveau dossier (voir <see cref="ResolveFolder"/>), et laissé intact.
    /// </summary>
    public static string Folder => _folder ??= ResolveFolder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    private static string? _folder;

    /// <summary>Nom du dossier de données d'avant le renommage.</summary>
    public const string LegacyFolderName = "Coffre";

    /// <summary>
    /// Renommage du dossier de données (0.2.1), sans risque de perte : l'ancien dossier est copié dans un dossier
    /// temporaire, les chemins des réglages qui pointaient dedans sont corrigés, puis le dossier temporaire prend
    /// son nom définitif d'un coup. L'ancien dossier n'est ni déplacé ni effacé (la clé secrète du coffre y est aussi) ;
    /// en cas d'échec (fichier verrouillé, disque plein…), asukey continue simplement avec l'ancien dossier.
    /// </summary>
    public static string ResolveFolder(string localAppData)
    {
        var now = Path.Combine(localAppData, "asukey");
        var old = Path.Combine(localAppData, LegacyFolderName);
        if (Directory.Exists(now) || !Directory.Exists(old)) return now;
        var tmp = now + ".copie-en-cours";
        try
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            foreach (var file in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (name is "demarrage-en-cours") continue;
                var dest = Path.Combine(tmp, Path.GetRelativePath(old, file));
                if (name.Equals("coffre.log", StringComparison.OrdinalIgnoreCase)) dest = Path.Combine(Path.GetDirectoryName(dest)!, "asukey.log");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest);
            }
            Directory.CreateDirectory(tmp);
            var settings = Path.Combine(tmp, "settings.json");
            if (File.Exists(settings))
            {
                // Chemins enregistrés dans les réglages (photo de l'écran de verrouillage…) : vers le nouveau dossier.
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(settings)) is { } root && RepointPaths(root, old + Path.DirectorySeparatorChar, now + Path.DirectorySeparatorChar))
                    File.WriteAllText(settings, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
            Directory.Move(tmp, now);
            return now;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception e2) when (e2 is IOException or UnauthorizedAccessException) { }
            return old;
        }
    }

    /// <summary>Remplace, dans toutes les valeurs texte, le début de chemin <paramref name="from"/> par <paramref name="to"/>.</summary>
    private static bool RepointPaths(System.Text.Json.Nodes.JsonNode node, string from, string to)
    {
        var changed = false;
        switch (node)
        {
            case System.Text.Json.Nodes.JsonObject o:
                foreach (var (k, v) in o.ToList())
                    if (v is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var s) && s.StartsWith(from, StringComparison.OrdinalIgnoreCase)) { o[k] = to + s[from.Length..]; changed = true; }
                    else if (v != null) changed |= RepointPaths(v, from, to);
                break;
            case System.Text.Json.Nodes.JsonArray a:
                for (var i = 0; i < a.Count; i++)
                    if (a[i] is System.Text.Json.Nodes.JsonValue jv && jv.TryGetValue<string>(out var s) && s.StartsWith(from, StringComparison.OrdinalIgnoreCase)) { a[i] = to + s[from.Length..]; changed = true; }
                    else if (a[i] is { } c) changed |= RepointPaths(c, from, to);
                break;
        }
        return changed;
    }

    /// <summary>Réglages : %LOCALAPPDATA%\asukey\settings.json, ou le fichier indiqué par ASUKEY_SETTINGS
    /// (lancement de contrôle de tools\release.ps1, sur une copie des réglages).</summary>
    public static string DefaultPath => Environment.GetEnvironmentVariable("ASUKEY_SETTINGS") is { Length: > 0 } p ? p : Path.Combine(Folder, "settings.json");
    /// <summary>
    /// Emplacement par défaut : Documents\asukey\asukey.vault. Un coffre créé avant le renommage
    /// (Documents\Coffre\Coffre.vault) reste utilisé tel quel : rien n'est déplacé.
    /// </summary>
    public static string DefaultVaultPath
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var legacy = Path.Combine(docs, "Coffre", "Coffre.vault");
            return File.Exists(legacy) ? legacy : Path.Combine(docs, "asukey", "asukey.vault");
        }
    }

    /// <summary>Dossier de l'application dans Documents : l'ancien « Coffre » s'il existe déjà, sinon « asukey ».</summary>
    public static string DocumentsFolder
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var legacy = Path.Combine(docs, "Coffre");
            return Directory.Exists(legacy) ? legacy : Path.Combine(docs, "asukey");
        }
    }
    public string BackupDirectoryFor(string vaultPath) => BackupDirectory.Length > 0 ? BackupDirectory : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(vaultPath)) ?? Folder, "Sauvegardes");

    [JsonIgnore] public string FilePath { get; private set; } = DefaultPath;

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        AppSettings s;
        try { s = File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Canon.Options) ?? new() : new(); }
        catch (JsonException) { File.Copy(path, path + ".illisible", true); s = new(); }
        s.FilePath = path;
        s.AutoLockMinutes = Math.Clamp(s.AutoLockMinutes, 0, 24 * 60);
        s.ClipboardSeconds = Math.Clamp(s.ClipboardSeconds, 0, 600);
        s.BackupKeep = Math.Clamp(s.BackupKeep, 1, 365);
        // Apparence (0.1.5.2) : une valeur inattendue (fichier modifié à la main, version future) revient à la valeur par défaut.
        s.Zoom = Math.Clamp(s.Zoom, 80, 150);
        s.Home = (s.Home ?? new()).Clean();
        if (s.Theme is not ("system" or "light" or "dark")) s.Theme = "system";
        if (s.Density is not ("comfortable" or "compact")) s.Density = "comfortable";
        s.Backdrop = "mica"; // 0.3.0 : Mica, le fond des fenêtres principales de Windows 11 (Acrylique avant) ; Windows passe seul à un fond uni si la transparence est coupée
        if (!IsColor(s.AccentColor)) s.AccentColor = "";
        if (!IsColor(s.SidebarColor)) s.SidebarColor = "";
        return s;
    }

    private static bool IsColor(string? c) => c is { Length: 0 } || (c is { Length: 7 } && c[0] == '#' && c.Skip(1).All(Uri.IsHexDigit));

    /// <summary>Retient le compte ouvert (chemin du coffre, nom et adresse affichés dans « Comptes »), en tête de liste.</summary>
    public void RememberAccount(string path, string name, string email)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var full = Path.GetFullPath(path);
        lock (SyncRoot)
        {
            Accounts.RemoveAll(a => string.Equals(Path.GetFullPath(a.Path), full, StringComparison.OrdinalIgnoreCase));
            Accounts.Insert(0, new AccountEntry { Path = full, Name = name.Trim(), Email = email.Trim(), LastOpened = DateTime.UtcNow });
            if (Accounts.Count > 20) Accounts.RemoveRange(20, Accounts.Count - 20);
        }
    }

    /// <summary>Retire un compte de la liste (le fichier du coffre n'est pas touché).</summary>
    public void ForgetAccount(string path)
    {
        var full = Path.GetFullPath(path);
        lock (SyncRoot) Accounts.RemoveAll(a => string.Equals(Path.GetFullPath(a.Path), full, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Remet l'apparence par défaut (mode sans échec, après des démarrages interrompus).</summary>
    public void ResetAppearance()
    {
        Theme = "system"; Density = "comfortable"; Zoom = 100; AccentColor = ""; SidebarColor = "";
        Backdrop = "mica"; // la transparence n'est plus coupée (seul fond proposé, repli automatique de Windows)
    }

    /// <summary>Applique les plafonds de la stratégie d'organisation.</summary>
    public void Enforce(Policy p)
    {
        if (p.MaxAutoLockMinutes is { } m && (AutoLockMinutes == 0 || AutoLockMinutes > m)) AutoLockMinutes = m;
        if (p.MaxClipboardSeconds is { } c && (ClipboardSeconds == 0 || ClipboardSeconds > c)) ClipboardSeconds = c;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // Écriture comprise : sinon un état plus ancien, écrit en dernier, effacerait le plus récent.
        lock (SyncRoot) VaultFile.WriteAtomic(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions(Canon.Options) { WriteIndented = true }), backup: false);
    }
}

/// <summary>Compte connu sur cet ordinateur (0.1.6) : un coffre déjà ouvert ici, avec le nom et l'adresse de son profil.</summary>
public sealed class AccountEntry
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime? LastOpened { get; set; }
}
