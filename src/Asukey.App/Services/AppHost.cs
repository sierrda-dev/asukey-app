using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Sharing;
using Asukey.Core.Ssh;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// État de l'application : réglages, stratégie, coffre ouvert, pont navigateur, agent SSH,
/// verrouillage automatique, sauvegardes planifiées et presse-papiers protégé.
/// </summary>
public sealed partial class AppHost : IBridgeHost
{
    public AppSettings Settings { get; } = AppSettings.Load();
    public Policy Policy { get; } = Policy.Load(Policy.DefaultPath);
    public VaultSession? Session { get; private set; }
    public BridgeServer Bridge { get; }
    /// <summary>Synchronisation directe avec OneDrive ou Google Drive (0.1.5.1).</summary>
    public CloudService Cloud { get; }
    /// <summary>asukey, gestionnaire de passkeys de Windows 11 (0.1.8).</summary>
    public PasskeyProvider Passkeys { get; private set; } = null!;

    public event Action? Unlocked;
    public event Action? Locked;
    /// <summary>Juste avant le verrouillage : les éditeurs ouverts enregistrent leur brouillon.</summary>
    public event Action? Locking;
    public event Action? DataChanged;
    /// <summary>Exclusion des captures pour une fenêtre d'asukey : réglage « Masquer des captures ».</summary>
    public uint CaptureAffinity => Settings.HideFromCapture ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE;

    public void ApplyCaptureProtection() => _window?.ApplyCaptureProtection();
    public event Action<string>? Toast;
    /// <summary>Message d'échec : Suki le porte avec un visage inquiet.</summary>
    public event Action<string>? ErrorToast;
    /// <summary>Enregistrement en attente (la raison), ou null quand c'est enregistré.</summary>
    public event Action<string?>? Unsaved;
    /// <summary>Message avec bouton « Annuler » (déplacement, mise à la corbeille).</summary>
    public event Action<string, Action>? UndoToast;
    /// <summary>Un secret vient d'être copié (1.0.0), juste après son message : Suki regarde ailleurs.</summary>
    public event Action? SecretCopied;

    private MainWindow _window = null!;
    private DispatcherQueue _ui = null!;
    private DispatcherQueueTimer? _tick;
    private CancellationTokenSource? _sshCts;
    private DateTime _lastShareSync;

    public AppHost()
    {
        Settings.Enforce(Policy);
        Settings.BindCloudToCurrentVault();
        Views.Theme.Configure(Settings); // apparence choisie (0.1.5.1)
        SiteLogos.Enabled = Settings.SiteLogos; // logos des sites (0.1.6)
        Bridge = new BridgeServer(this);
        Cloud = new CloudService(this);
        VaultSession.DefaultDevice = Environment.MachineName;
        // Dossiers synchronisés de cet ordinateur : emplacement relatif des coffres partagés, invitations reçues (0.1.5.2).
        SharedVaults.Roots = () => SyncFolders.Roots().Select(r => (r.Name, r.Path)).ToList();
        VaultSession.SecretKeys = new DpapiSecretKeyStore();
        VaultSession.SeenStore = new SettingsSeenStore(this);
    }

    /// <summary>Dernière version vue de chaque coffre, gardée dans les réglages de ce PC (0.1.5).</summary>
    private sealed class SettingsSeenStore(AppHost host) : IVaultSeenStore
    {
        public long Get(string vaultKey) { lock (host.Settings.SyncRoot) return host.Settings.VaultSeen.GetValueOrDefault(vaultKey); }
        public void Put(string vaultKey, long updated)
        {
            lock (host.Settings.SyncRoot)
            {
                if (updated <= host.Settings.VaultSeen.GetValueOrDefault(vaultKey)) return;
                host.Settings.VaultSeen[vaultKey] = updated;
            }
            host.SaveSettings();
        }
    }

    /// <summary>Oublie la dernière version vue d'un coffre (avant une restauration volontaire de sauvegarde).</summary>
    public void ForgetSeen(VaultSession s)
    {
        bool removed;
        lock (Settings.SyncRoot) removed = s.SeenKey is { } k && Settings.VaultSeen.Remove(k);
        if (removed) SaveSettings();
    }

    public void Start(MainWindow window)
    {
        _window = window; _ui = window.DispatcherQueue;
        // Sites qui acceptent les clés d'accès (0.3.1) : copie locale de la liste publique, lue avant la première analyse.
        if (Settings.PasskeyDirectory) Asukey.Core.Tools.PasskeyDirectory.LoadCache();
        // Passkeys de Windows (0.1.8) : serveur COM dès le lancement, surtout quand c'est Windows qui lance asukey.
        Passkeys = new PasskeyProvider(this, _ui);
        if (!Asukey.App.App.SmokeTest && (Settings.PasskeyProvider || PasskeyProvider.LaunchedByWindows))
            Passkeys.Start(register: Settings.PasskeyProvider);
        // Lancement de contrôle (release.ps1) : pas d'extension de navigateur, l'app installée peut tourner à côté.
        if (Settings.BrowserBridge && !Asukey.App.App.SmokeTest) Bridge.Start();
        _ = Task.Run(BrowserExtensions.RefreshPrepared); // extension actualisée après une mise à jour de Coffre (0.1.5.1)
        _tick = _ui.CreateTimer();
        _tick.Interval = TimeSpan.FromSeconds(5);
        _tick.Tick += (_, _) => Tick();
        _tick.Start();
    }

    /// <summary>Appelé aussi hors du fil de l'interface (dernière version vue du coffre, synchronisation) : un seul enregistrement à la fois.</summary>
    public void SaveSettings()
    {
        try { Settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Diagnostics.Log("Réglages : " + e.Message); }
    }
    public void ShowWindow() => _window.BringToFront();

    /// <summary>Le site d'un changement de mot de passe vient de s'ouvrir : la pilule de Suki le suit (1.0.1).</summary>
    public void Accompany(string id, string proposed) { if (Session != null) _window.Pill.Accompany(id, proposed); }

    /// <summary>« Le changer » dans la fenêtre de l'extension (1.0.0) : asukey passe devant, sur le changement pas à pas.</summary>
    public void ChangePassword(string id)
    {
        _window.BringToFront();
        _window.Shell?.ChangePasswordGuided(id);
    }

    /// <summary>
    /// Déverrouillage demandé depuis un champ du navigateur (0.4.0) : la fenêtre active (le navigateur) est retenue,
    /// asukey passe devant et lance Windows Hello ; une fois le coffre ouvert, le navigateur revient au premier plan,
    /// où la liste des identifiants attend déjà. Sans déverrouillage dans les 2 minutes, rien ne se passe.
    /// </summary>
    public void RequestUnlock(string site)
    {
        if (Session != null) return;
        var browser = Native.GetForegroundWindow();
        if (browser != _window.Hwnd && browser != 0) { _returnTo = browser; _returnUntil = DateTime.UtcNow.AddMinutes(2); }
        _window.BrowserUnlock(site);
    }

    /// <summary>
    /// Association en un clic (0.4.0) : « Autoriser ce navigateur ? » au premier plan. L'extension officielle est
    /// reconnue ; sinon (Firefox, extension chargée à la main), un avertissement invite à refuser en cas de doute.
    /// </summary>
    public Task<bool> ConfirmPairingAsync(string browser, bool official) => ConfirmPairingAsync(browser, official, CancellationToken.None);

    public Task<bool> ConfirmPairingAsync(string browser, bool official, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reg = ct.CanBeCanceled ? ct.Register(() => tcs.TrySetResult(false)) : default;
        if (!_ui.TryEnqueue(async () =>
        {
            try
            {
                if (ct.IsCancellationRequested) { tcs.TrySetResult(false); return; }
                _window.BringToFront();
                var text = official
                    ? T("L'extension asukey de {0} demande à se connecter. Elle pourra remplir et enregistrer tes identifiants dans ce navigateur.", browser)
                    : T("Une extension de {0} demande à se connecter à asukey. Elle pourra remplir et enregistrer tes identifiants. Si tu ne viens pas de cliquer sur « Connecter à asukey », refuse.", browser);
                tcs.TrySetResult(await Views.Dialogs.ConfirmAsync(_window.Root.XamlRoot, T("Autoriser ce navigateur ?"), text, T("Autoriser"), ct: ct));
            }
            catch (Exception) { tcs.TrySetResult(false); } // dialogue annulé ou autre fenêtre déjà ouverte
            finally { reg.Dispose(); }
        })) { reg.Dispose(); tcs.TrySetResult(false); }
        return tcs.Task;
    }

    private nint _returnTo;
    private DateTime _returnUntil;

    /// <summary>Après un déverrouillage demandé par le navigateur : lui rendre le premier plan.</summary>
    private void ReturnToBrowser()
    {
        var target = _returnTo; _returnTo = 0;
        if (target == 0 || DateTime.UtcNow > _returnUntil || !Native.IsWindow(target)) return;
        _ui.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Native.SetForegroundWindow(target));
    }
    public void Notify(string message) => _ui.TryEnqueue(() => Toast?.Invoke(message));
    public void NotifyError(string message) => _ui.TryEnqueue(() => ErrorToast?.Invoke(message));
    public void NotifyUndo(string message, Action undo) => _ui.TryEnqueue(() => UndoToast?.Invoke(message, undo));

    public Task<T> RunAsync<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_ui.TryEnqueue(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception e) { tcs.SetException(e); }
        })) tcs.SetException(new InvalidOperationException("UI"));
        return tcs.Task;
    }

    /// <summary>
    /// Travail du coffre (enregistrement, fusion) hors du fil de l'interface. La fenêtre reste utilisable.
    /// Si seule l'écriture du fichier échoue (1.0.1), la modification reste dans le coffre ouvert : on le dit, et l'écriture
    /// est refaite toutes les 5 secondes. <paramref name="strict"/> : l'erreur remonte, quand la suite n'a de sens qu'une fois
    /// le fichier écrit (mot de passe à coller sur un site, partage).
    /// </summary>
    public async Task VaultAsync(Action work, bool strict = false)
    {
        var s = Session;
        try { await Task.Run(work); }
        catch (VaultWriteRefusedException e) when (strict && RearmConflictPrompt(e)) { throw; }
        catch (Exception e) when (!strict && SaveErrors.IsFileProblem(e) && !SaveErrors.WasReverted(e) && s is { Unsaved: true } && ReferenceEquals(s, Session))
        {
            Diagnostics.Log("Enregistrement : " + e.Message);
            _unsavedShown = true;
            if (e is VaultWriteRefusedException r) RearmConflictPrompt(r);
            _ui.TryEnqueue(() => DataChanged?.Invoke());
            var why = SaveErrors.Explain(e);
            _ui.TryEnqueue(() => { if (ReferenceEquals(s, Session)) Unsaved?.Invoke(why); });
        }
    }

    private bool _unsavedShown;
    private int _retrying;

    /// <summary>Écriture qui avait échoué : nouvel essai, et un mot quand c'est enfin enregistré.</summary>
    private async Task RetrySaveAsync(VaultSession s)
    {
        if (Interlocked.Exchange(ref _retrying, 1) == 1) return;
        try
        {
            if (s.Unsaved) await s.SaveAsync();
            if (_unsavedShown && ReferenceEquals(s, Session)) { _unsavedShown = false; _ui.TryEnqueue(() => Unsaved?.Invoke(null)); Notify(T("C'est enregistré.")); }
        }
        catch (Exception e) when (SaveErrors.IsFileProblem(e) || e is VaultException or ObjectDisposedException) { Diagnostics.Log("Nouvel essai d'enregistrement : " + e.Message); }
        finally { Interlocked.Exchange(ref _retrying, 0); }
    }

    /// <summary>
    /// Action lancée par un bouton ou un menu (1.0.1) : si elle échoue, on le dit. Avant, une erreur y passait inaperçue et
    /// l'action semblait faite.
    /// </summary>
    public async void Run(Task work)
    {
        try { await work; }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Diagnostics.Log("Action : " + e);
            if (Session == null || e is ObjectDisposedException) return; // verrouillé entre-temps : l'écran de verrouillage le montre déjà
            NotifyError(SaveErrors.IsFileProblem(e) || e is VaultException ? SaveErrors.Explain(e) : T("L'action n'a pas abouti. Réessaie."));
        }
    }

    /// <summary>Même chose, avec un résultat (élément enregistré, etc.). Une erreur d'écriture remonte toujours.</summary>
    public async Task<T> VaultAsync<T>(Func<T> work)
    {
        try { return await Task.Run(work); }
        catch (VaultWriteRefusedException e) when (RearmConflictPrompt(e)) { throw; }
    }

    /* ---------------- Ouverture / verrouillage ---------------- */
    public bool VaultExists => File.Exists(Settings.VaultPath);

    public void Opened(VaultSession s, bool viaPassword)
    {
        var shown = System.Diagnostics.Stopwatch.StartNew();
        Session = s; _unsavedShown = false;
        s.Changed += () => _ui.TryEnqueue(() => { if (s.TravelConflict) _travelAsked = null; DataChanged?.Invoke(); });
        s.Changed += () => _ui.TryEnqueue(Cloud.MarkDirty); // envoi vers le cloud quelques secondes après une modification
        _ui.TryEnqueue(() => _ = Cloud.SyncNowAsync(quiet: true));
        RememberLockPhoto();
        // Liste des comptes de cet ordinateur (0.1.6) : ce coffre en tête, avec le nom et l'adresse de son profil.
        Settings.RememberAccount(s.FilePath, s.Data.Profile?.FullName ?? "", s.Data.Profile?.Email ?? "");
        SaveSettings();
        if (viaPassword) { Settings.HelloPasswordCheckedAt = Clock.Now(); SaveSettings(); }
        StartSsh();
        StartDirect();
        _ = BackupIfDueAsync();
        Unlocked?.Invoke();
        ReturnToBrowser();
        Run(SpreadVaultColorsAsync(s));
        // Mesure locale (0.1.4) : du déverrouillage à l'affichage de la liste, et mémoire utilisée.
        _ui.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Diagnostics.Perf($"ouverture du coffre ({s.Items.Count()} éléments)", shown.Elapsed));
        NotifyExpiries();
        _ui.TryEnqueue(() => _ = Updates.ShowWhatsNewAsync(this)); // après une mise à jour : nouveautés (0.1.3)
    }

    /// <summary>
    /// Une couleur bien différente pour chaque coffre (1.0.1), comme sur Mac : ceux qui se ressemblent sont séparés une seule
    /// fois. Une couleur choisie ensuite reste, même si c'est celle d'un autre coffre.
    /// </summary>
    private async Task SpreadVaultColorsAsync(VaultSession s)
    {
        var ids = s.Vaults.Select(v => v.Id).ToList();
        HashSet<string> settled;
        lock (Settings.SyncRoot) settled = Settings.SettledColors.ToHashSet(StringComparer.Ordinal);
        if (settled.IsSupersetOf(ids)) return;
        if (ids.Count > 1) await VaultAsync(() => s.SpreadColors(settled));
        lock (Settings.SyncRoot) Settings.SettledColors = [.. settled.Union(ids)];
        SaveSettings();
    }

    /// <summary>La couleur de ce coffre ne change plus toute seule.</summary>
    public void KeepVaultColor(string? id)
    {
        if (id == null) return;
        lock (Settings.SyncRoot)
        {
            if (Settings.SettledColors.Contains(id)) return;
            Settings.SettledColors = [.. Settings.SettledColors, id];
        }
        SaveSettings();
    }

    /// <summary>Échéances (0.0.7) : une notification Windows par jour au plus, au déverrouillage.</summary>
    private void NotifyExpiries()
    {
        if (Session == null || !Settings.ExpiryNotifications) return;
        var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (Settings.LastExpiryNotice == today) return;
        var soon = Watchtower.Upcoming(Session.Items, 30);
        if (soon.Count == 0) return;
        Settings.LastExpiryNotice = today; SaveSettings();
        var first = soon[0];
        var title = soon.Count == 1 ? T("« {0} » expire bientôt", first.Item.Title) : T("{0} éléments expirent bientôt", soon.Count);
        var text = string.Join("\n", soon.Take(3).Select(x => x.When < DateTime.Today
            ? T("{0} : expiré le {1}", x.Item.Title, x.When.ToString("d MMM yyyy", Culture))
            : T("{0} : expire le {1}", x.Item.Title, x.When.ToString("d MMM yyyy", Culture))));
        Notifications.Show(title, text);
    }

    /// <summary>Windows Hello autorisé maintenant ? (stratégie : mot de passe exigé tous les N jours)</summary>
    public bool HelloAllowedNow =>
        Settings.HelloBlob != null && Clock.Now() - Settings.HelloPasswordCheckedAt < TimeSpan.FromDays(Policy.HelloPasswordMaxAgeDays ?? 14).TotalMilliseconds;

    /// <summary>
    /// Copie de la photo du profil pour l'écran de verrouillage (0.1.4) : le profil est chiffré dans le coffre,
    /// la photo doit donc être gardée à part (dans les réglages de cet ordinateur) pour s'afficher avant le
    /// déverrouillage. Ni le nom ni rien d'autre n'en sort. Réglage « Photo sur l'écran de verrouillage » pour la retirer.
    /// </summary>
    public void RememberLockPhoto()
    {
        var photo = Settings.LockShowPhoto ? Session?.Data.Profile?.Photo : null;
        if (photo is { Length: > 400_000 }) photo = null; // photo trop lourde pour le fichier de réglages
        if (photo == Settings.LockPhoto) return;
        Settings.LockPhoto = photo;
        SaveSettings();
    }

    private volatile bool _locking;
    private TaskCompletionSource? _lockDone;
    /// <summary>Terminé quand l'enregistrement de verrouillage a fini et que la clé est effacée.</summary>
    public Task WhenLockFinished => _lockDone?.Task ?? Task.CompletedTask;

    /// <summary>
    /// Résultat de la dernière vérification des fuites (mot de passe → nombre d'apparitions), gardé jusqu'au verrouillage :
    /// la Sentinelle, la barre latérale et les fiches en tiennent toutes compte (1.0.0).
    /// </summary>
    public IReadOnlyDictionary<string, int>? Breaches { get; set; }

    public void Lock()
    {
        if (Session == null || _locking) return;
        _locking = true;
        _lockDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RememberLockPhoto();
        try { Locking?.Invoke(); } catch (Exception e) { Diagnostics.Log("Verrouillage : " + e.Message); } // rien ne doit empêcher de verrouiller
        _sshCts?.Cancel(); _sshCts = null;
        StopDirect();
        var s = Session;
        Session = null;
        Breaches = null;
        Asukey.Core.Security.Strength.ClearCache(); // les mots de passe évalués ne restent pas en mémoire
        ClearClipboardNow();
        Locked?.Invoke();
        _ = FinishLockAsync(s);
    }

    /// <summary>
    /// Enregistre puis efface la clé, hors du fil de l'interface. Le cloud part ensuite. Quelle que soit l'erreur, la clé est
    /// effacée et le prochain verrouillage reste possible (1.0.1). Rien n'attend le fil de l'interface : à la fermeture, la
    /// fenêtre attend la fin (<see cref="LockAndWait"/>).
    /// </summary>
    private async Task FinishLockAsync(VaultSession s)
    {
        Exception? failed = null;
        for (var i = 0; i < 3; i++)
        {
            try { await s.SaveAsync().ConfigureAwait(false); failed = null; break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception e)
            {
                failed = e;
                Diagnostics.Log("Enregistrement au verrouillage : " + e.Message);
                if (!SaveErrors.IsFileProblem(e)) break;
                await Task.Delay(300).ConfigureAwait(false);
            }
        }
        var path = s.FilePath;
        try { if (Settings.CloudOf(path) is { } link) Asukey.Core.Sync.CloudSync.RememberBeforeLock(link, s); }
        catch (Exception e) { Diagnostics.Log("Verrouillage : " + e.Message); }
        try { s.Dispose(); } catch (Exception e) { Diagnostics.Log("Verrouillage : " + e.Message); }
        _locking = false;
        _lockDone?.TrySetResult();
        if (failed != null) NotifyError(T("Les dernières modifications n'ont pas pu être enregistrées. {0}", SaveErrors.Explain(failed)));
        _ui.TryEnqueue(() => _ = Cloud.PushAfterLockAsync(path)); // dernières modifications envoyées au cloud (0.1.5.1)
    }

    /// <summary>
    /// Fermeture de l'application : verrouille et attend la fin de l'écriture (5 s au plus). Sinon Windows arrête asukey avant,
    /// et une saisie en cours (le brouillon) est perdue (1.0.1).
    /// </summary>
    public void LockAndWait()
    {
        Lock();
        WhenLockFinished.Wait(TimeSpan.FromSeconds(8));
    }

    private bool _bridgeWarned;

    /// <summary>
    /// Port du pont déjà pris (0.4.1) : souvent une autre copie d'asukey (la version installée à côté d'une version
    /// de développement). L'extension parle alors à cette copie, et l'association échoue. On le dit une fois, et on
    /// reprend le port dès qu'il se libère.
    /// </summary>
    private void BridgeTick()
    {
        if (!Settings.BrowserBridge || Bridge.Listening || Bridge.Error != "PORT_IN_USE" || Asukey.App.App.SmokeTest) return;
        Bridge.Start();
        if (Bridge.Listening) { Toast?.Invoke(T("Connexion avec le navigateur active")); return; }
        if (_bridgeWarned) return;
        _bridgeWarned = true;
        ErrorToast?.Invoke(T("Une autre copie d'asukey utilise la connexion avec le navigateur. Quitte-la pour que l'extension parle à celle-ci."));
    }

    private int _syncTick;

    private void Tick()
    {
        Cloud.Tick(); // synchronisation cloud directe (0.1.5.1), coffre ouvert ou verrouillé
        BridgeTick();
        if (Session == null) return;
        if (Settings.AutoLockMinutes > 0 && Native.IdleTime() > TimeSpan.FromMinutes(Settings.AutoLockMinutes)) { Lock(); return; }
        if (Session is { } open && (open.Unsaved || _unsavedShown)) _ = RetrySaveAsync(open);
        _ = SyncTickAsync();
        _ = Updates.AutoCheckAsync(this); // au plus une fois par 24 heures (0.1.2)
        if (DateTime.Now - _lastShareSync > TimeSpan.FromMinutes(10)) { _lastShareSync = DateTime.Now; _ = BackupIfDueAsync(); }
    }

    /// <summary>Surveillance du fichier et des coffres partagés, hors du fil de l'interface.</summary>
    private async Task SyncTickAsync()
    {
        if (Interlocked.Exchange(ref _syncTick, 1) == 1) return;
        var s = Session;
        try
        {
            if (s == null) return;
            var known = Conflicts(s);
            var disk = await Task.Run(() => s.SyncFromDisk());
            if (!ReferenceEquals(Session, s)) return;
            if (disk) Toast?.Invoke(Conflicts(s).IsSubsetOf(known) ? T("Ton coffre a été mis à jour depuis un autre appareil") : T("Une fiche a été modifiée sur deux appareils : asukey garde les deux versions."));
            if (s.TravelConflict && !ReferenceEquals(_travelAsked, s)) { _travelAsked = s; Run(ResolveTravelConflictAsync(s)); }
            else if (s.WriteBlocked && !ReferenceEquals(_travelAsked, s)) { _travelAsked = s; Run(ResolveBlockedWriteAsync(s)); }
            var (changes, any) = await Task.Run(() => s.Shared.Tick());
            if (!ReferenceEquals(Session, s)) return;
            if (any) DataChanged?.Invoke();
            foreach (var c in changes)
                Toast?.Invoke(c.Joined ? T("{0} a rejoint « {1} »", c.By, c.VaultName) : T("« {0} » mis à jour par {1}", c.VaultName, c.By));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or ObjectDisposedException) { Diagnostics.Log("Synchronisation : " + e.Message); }
        finally { Interlocked.Exchange(ref _syncTick, 0); }
    }

    private VaultSession? _travelAsked;

    /// <summary>Une nouvelle écriture refusée repose la question remise à plus tard. Renvoie toujours faux, pour servir de filtre.</summary>
    private bool RearmConflictPrompt(VaultWriteRefusedException e)
    {
        if (e.Code is "TRAVEL_CONFLICT" or "UNREADABLE" or "SYNC_OTHER") _travelAsked = null;
        return false;
    }

    /// <summary>Fichier du coffre durablement illisible : l'utilisateur peut le mettre de côté et enregistrer.</summary>
    private async Task ResolveBlockedWriteAsync(VaultSession s)
    {
        var d = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            XamlRoot = _window.Root.XamlRoot,
            Title = T("Le fichier du coffre ne peut pas être lu"),
            Content = Views.Ui.Text(T("Tes modifications attendent d'être enregistrées. Tu peux attendre que la synchronisation se termine, ou mettre ce fichier de côté et enregistrer l'état de cet appareil.")),
            PrimaryButtonText = T("Mettre de côté et enregistrer"),
            CloseButtonText = T("Attendre"),
            DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close,
        };
        var choice = await Views.Dialogs.ShowAsync(d);
        if (choice != Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary || !ReferenceEquals(Session, s)) return;
        string? aside = null;
        await VaultAsync(() => aside = s.SetAsideAndSave(), strict: true);
        _travelAsked = null;
        if (aside != null) Notify(T("L'ancien fichier est gardé sous « {0} ».", Path.GetFileName(aside)));
        DataChanged?.Invoke();
    }

    /// <summary>Mode voyage changé sur un autre appareil : l'utilisateur choisit l'état à garder.</summary>
    private async Task ResolveTravelConflictAsync(VaultSession s)
    {
        var d = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            XamlRoot = _window.Root.XamlRoot,
            Title = T("Le Mode voyage a changé ailleurs"),
            Content = Views.Ui.Text(T("Un autre appareil a activé ou désactivé le Mode voyage. asukey n'écrit rien tant que tu n'as pas choisi l'état à garder.")),
            PrimaryButtonText = T("Reprendre l'autre appareil"),
            SecondaryButtonText = T("Garder cet appareil"),
            CloseButtonText = T("Plus tard"),
            DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Close,
        };
        var choice = await Views.Dialogs.ShowAsync(d);
        if (!ReferenceEquals(Session, s) || !s.TravelConflict) return;
        if (choice == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary) await VaultAsync(s.AdoptDisk, strict: true);
        else if (choice == Microsoft.UI.Xaml.Controls.ContentDialogResult.Secondary) await VaultAsync(s.KeepOverTravelConflict, strict: true);
        else return;
        _travelAsked = null;
        DataChanged?.Invoke();
    }

    /* ---------------- Sauvegardes ---------------- */
    public async Task<BackupInfo?> BackupIfDueAsync(bool force = false)
    {
        if (Session == null || (!force && !Backups.IsDue(Settings.LastBackup, Settings.BackupFrequency))) return null;
        // Mode voyage : pas de sauvegarde automatique (elle contiendrait un coffre allégé, ou pire, l'ancienne copie complète resterait à côté).
        if (Session.Data.Travel != null && !force) return null;
        var path = Session.FilePath; var dir = Settings.BackupDirectoryFor(path); var keep = Settings.BackupKeep;
        try
        {
            var info = await Task.Run(() => Backups.Run(path, dir, keep));
            Settings.LastBackup = DateTime.Now; SaveSettings();
            Session?.Log("backup", null, Path.GetFileName(info.Path));
            return info;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException)
        {
            Diagnostics.Log("Sauvegarde : " + e.Message);
            ErrorToast?.Invoke(T("La sauvegarde automatique a échoué : {0}", e.Message));
            return null;
        }
    }

    /* ---------------- Agent SSH ---------------- */
    public List<SshKey> SshKeys()
    {
        var list = new List<SshKey>();
        if (Session == null) return list;
        foreach (var it in Session.Items.Where(i => i.IsActive && i.Category == Categories.SshKey && i.Field("privateKey").Length > 0))
        {
            try { var k = SshKey.Parse(it.Field("privateKey")); k.Comment = it.Title; list.Add(k); }
            catch (SshException) { }
        }
        return list;
    }

    public void StartSsh()
    {
        _sshCts?.Cancel(); _sshCts = null;
        if (!Settings.SshAgent || Session == null) return;
        _sshCts = new CancellationTokenSource();
        var agent = new SshAgent(() => RunAsync(SshKeys).GetAwaiter().GetResult(), Approve); // appelé depuis le thread du canal, jamais l'UI
        agent.Used += (k, ok) => _ui.TryEnqueue(() => Session?.Log(ok ? "ssh_sign" : "ssh_refused", null, k.Comment));
        var ct = _sshCts.Token;
        _ = Task.Run(async () =>
        {
            try { await agent.ServeNamedPipeAsync(SshAgent.WindowsPipeName, ct); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Diagnostics.Log("Agent SSH : " + e.Message);
                NotifyError(T("L'agent SSH n'a pas pu démarrer. Arrête le service Windows « OpenSSH Authentication Agent »."));
            }
        }, ct);
    }

    private Task<bool> Approve(SshKey key, string client)
    {
        if (!Settings.SshConfirmEachUse) return Task.FromResult(true);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        _ui.TryEnqueue(async () =>
        {
            try { _window.BringToFront(); tcs.TrySetResult(await Views.Dialogs.ConfirmAsync(_window.Root.XamlRoot, T("Autoriser la clé SSH ?"), T("Un programme veut utiliser la clé « {0} » pour se connecter.", key.Comment), T("Autoriser"), ct: cts.Token)); }
            catch (Exception) { tcs.TrySetResult(false); }
            finally { cts.Dispose(); }
        });
        return tcs.Task;
    }

    /* ---------------- Presse-papiers protégé ---------------- */
    private string? _clip;
    private DispatcherQueueTimer? _clipTimer;

    /// <summary>
    /// Copie d'une information non secrète (code de partage, clé publique) : pas d'effacement
    /// automatique, pour qu'elle survive au temps de l'envoyer par message ou de changer de coffre.
    /// </summary>
    public void CopyPublic(string text, string? message = null)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        // Le presse-papiers peut être tenu un instant par une autre app (COMException CLIPBRD_E_CANT_OPEN) :
        // on réessaie brièvement, et Flush (garder le texte après fermeture d'asukey) n'est qu'un bonus.
        for (var i = 0; ; i++)
        {
            try { Clipboard.SetContent(dp); break; }
            catch (COMException) when (i < 4) { Thread.Sleep(30); }
            catch (COMException) { ErrorToast?.Invoke(T("Presse-papiers utilisé par une autre application. Réessaie.")); return; }
        }
        try { Clipboard.Flush(); } catch (COMException) { }
        Toast?.Invoke(message ?? T("Copié"));
    }

    /// <summary>Nombre de copies réussies (0.3.0) : la fiche compare avant et après pour confirmer « Copié » sur place.</summary>
    public int CopyCount { get; private set; }

    /// <summary>La dernière copie n'est plus dans le presse-papiers (1.0.1) : effacée, ou remplacée par une autre.</summary>
    internal event Action? ClipboardOver;

    public void Copy(string text, VaultItem? item = null, string? what = null, string? label = null)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        // Exclu de l'historique Windows (Win+V) et de la synchronisation entre appareils.
        var opts = new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false };
        for (var i = 0; ; i++)
        {
            try { Clipboard.SetContentWithOptions(dp, opts); break; }
            catch (COMException) when (i < 4) { Thread.Sleep(30); }
            catch (COMException) { ErrorToast?.Invoke(T("Presse-papiers utilisé par une autre application. Réessaie.")); return; }
        }
        ClipboardOver?.Invoke();
        _clip = text;
        CopyCount++;
        if (item != null) Session?.LogAccess("copy", item, what);
        Toast?.Invoke(Copied(what, label));
        if (what is "password" or "history" or "totp") SecretCopied?.Invoke();
        _clipTimer?.Stop();
        if (Settings.ClipboardSeconds <= 0) return;
        _clipTimer = _ui.CreateTimer();
        _clipTimer.Interval = TimeSpan.FromSeconds(Settings.ClipboardSeconds);
        _clipTimer.IsRepeating = false;
        _clipTimer.Tick += (_, _) => ClearClipboardNow();
        _clipTimer.Start();
    }

    /// <summary>
    /// « Site web copié », « Adresse e-mail copiée » : le nom du champ tel qu'il est affiché dans la fiche, avec
    /// l'accord au féminin pour les noms féminins courants.
    /// </summary>
    internal static string Copied(string? what, string? label)
    {
        if (label is not { Length: > 0 }) return what is "password" or "history" ? T("Mot de passe copié") : what == "totp" ? T("Code copié") : T("Copié");
        var name = char.ToUpper(label[0], System.Globalization.CultureInfo.CurrentCulture) + label[1..];
        var first = label.Split(' ', 2)[0].ToLowerInvariant();
        return FeminineWords.Contains(first) ? T("{0} copiée", name) : T("{0} copié", name);
    }

    private static readonly HashSet<string> FeminineWords = ["adresse", "clé", "date", "empreinte", "expiration", "banque", "question", "réponse", "note", "carte", "phrase", "licence", "référence"];

    public void ClearClipboardNow()
    {
        _clipTimer?.Stop();
        if (_clip == null) return;
        var expected = _clip; _clip = null;
        ClipboardOver?.Invoke();
        Native.ClearClipboardIfEquals(_window?.Hwnd ?? 0, expected);
    }

    /* ---------------- Windows Hello ---------------- */
    /// <summary>
    /// Demande Windows Hello et ouvre le coffre (écran de verrouillage et pilule de Suki). L'appelant l'affiche ensuite avec
    /// <see cref="Opened"/>.
    /// </summary>
    public async Task<VaultSession> OpenWithHelloAsync(bool allowOlder = false)
    {
        var dek = await WindowsHello.UnlockAsync(Settings.HelloBlob ?? throw new InvalidOperationException("Windows Hello"));
        try
        {
            await WhenLockFinished;
            await Cloud.PullBeforeUnlockAsync();
            return await VaultSession.OpenWithKeyAsync(Settings.VaultPath, dek, Policy, allowOlder);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(dek); }
    }

    public async Task EnableHelloAsync(VaultSession? session = null)
    {
        var s = session ?? Session;
        if (s == null) return;
        var dek = s.ExportKeyForWrapping();
        try
        {
            Settings.HelloBlob = await WindowsHello.EnrollAsync(dek);
            if (!ReferenceEquals(Session, s) && session == null) return; // verrouillé pendant l'attente
            Settings.HelloPasswordCheckedAt = Clock.Now(); SaveSettings(); s.Log("hello_enable"); await s.SaveAsync();
        }
        finally { CryptographicOperations.ZeroMemory(dek); }
    }

    public async Task DisableHelloAsync()
    {
        Settings.HelloBlob = null; SaveSettings();
        await WindowsHello.RemoveAsync();
        Session?.Log("hello_disable");
    }
}
