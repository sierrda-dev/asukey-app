using Asukey.Core.Crypto;
using Asukey.Core.Passkeys;
using Asukey.Core.Passkeys.WindowsPlugin;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// asukey, gestionnaire de passkeys de Windows 11 (0.1.8). Windows appelle asukey (objet COM du cœur,
/// PluginAuthenticator) quand un site ou une application crée ou utilise une passkey et que l'utilisateur a choisi
/// asukey dans Paramètres › Comptes › Passkeys › Options avancées. Cette classe fournit ce qui dépend de
/// l'application : déverrouillage du coffre, choix du coffre ou de la passkey, vérification par Windows Hello, et le
/// cache des passkeys que Windows propose dans les navigateurs.
/// Les appels arrivent sur des fils COM (MTA) : tout accès au coffre passe par le fil de l'interface.
/// </summary>
public sealed class PasskeyProvider : IPluginHandler
{
    private readonly AppHost _host;
    private readonly DispatcherQueue _ui;
    private readonly Lock _gate = new();
    private CancellationTokenSource? _op;
    private Guid _opTx;
    private ContentDialog? _dialog;
    private DispatcherQueueTimer? _cacheTimer;

    /// <summary>Durée maximale d'une opération (déverrouillage compris).</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public PasskeyProvider(AppHost host, DispatcherQueue ui) { _host = host; _ui = ui; }

    /// <summary>Ce Windows accepte-t-il les gestionnaires de passkeys tiers ?</summary>
    public static bool Supported { get; } = WebAuthn.Supported();

    /// <summary>Lancé par Windows pour une passkey (argument du manifeste).</summary>
    public static bool LaunchedByWindows => Environment.GetCommandLineArgs().Any(a => a.Contains("-PluginActivated", StringComparison.OrdinalIgnoreCase));

    public bool Running { get; private set; }

    /// <summary>Démarre le serveur COM (et enregistre asukey auprès de Windows si l'option est active).</summary>
    public void Start(bool register)
    {
        if (!Supported || !Updates.IsPackaged || Running) return;
        PluginComServer.Start(this, Log);
        Running = true;
        if (register) _ = RegisterAsync();
        _host.Unlocked += ScheduleCache;
        _host.DataChanged += ScheduleCache;
        if (_host.Session != null) ScheduleCache();
    }

    /// <summary>Déclare asukey auprès de Windows ; renvoie null si c'est fait, sinon le message d'erreur (affiché et noté).</summary>
    public static Task<string?> RegisterAsync() => Task.Run(() =>
    {
        try
        {
            var key = PluginRegistration.Register();
            Diagnostics.Log($"Passkeys Windows : asukey enregistré auprès de Windows (clé de signature {key.Length} octets).");
            return (string?)null;
        }
        catch (Exception e)
        {
            Diagnostics.Log($"Passkeys Windows : enregistrement impossible (0x{e.HResult:X8}) : {e}");
            return $"{e.Message} (0x{e.HResult:X8})";
        }
    });

    public void Stop(bool unregister)
    {
        _host.Unlocked -= ScheduleCache;
        _host.DataChanged -= ScheduleCache;
        if (Running) PluginComServer.Stop();
        Running = false;
        if (unregister && Supported)
            _ = Task.Run(() =>
            {
                try { PluginRegistration.Unregister(); }
                catch (Exception e) { Log("Passkeys Windows : retrait impossible : " + e.Message); }
            });
    }

    /// <summary>Vrai si l'utilisateur a choisi asukey dans les Paramètres de Windows.</summary>
    public static bool EnabledInWindows()
    {
        try { return Supported && PluginRegistration.EnabledInWindows(); }
        catch (Exception) { return false; }
    }

    /// <summary>Ouvre la page des Paramètres où l'on choisit son gestionnaire de passkeys.</summary>
    public static void OpenWindowsSettings() => _ = Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:passkeys-advancedoptions"));

    /* ---------------- Cache des passkeys de Windows (proposition dans les navigateurs) ---------------- */

    private void ScheduleCache()
    {
        _ui.TryEnqueue(() =>
        {
            _cacheTimer ??= _ui.CreateTimer();
            _cacheTimer.Interval = TimeSpan.FromSeconds(3);
            _cacheTimer.IsRepeating = false;
            _cacheTimer.Tick -= OnCacheTick;
            _cacheTimer.Tick += OnCacheTick;
            _cacheTimer.Stop(); _cacheTimer.Start();
        });
    }

    private void OnCacheTick(DispatcherQueueTimer t, object o)
    {
        if (_host.Session is not { } s || !Running) return;
        var list = PasskeyStore.All(s).Select(m => new CachedCredential(Enc.UnB64Url(m.Passkey.Id), m.Passkey.RpId, m.Passkey.RpName,
            Enc.UnB64Url(m.Passkey.UserId), m.Passkey.UserName, m.Passkey.UserDisplayName)).ToList();
        _ = Task.Run(() =>
        {
            try { PluginRegistration.ReplaceCache(list); }
            catch (Exception e) { Log("Passkeys Windows : cache non mis à jour : " + e.Message); }
        });
    }

    /* ---------------- IPluginHandler ---------------- */

    public bool IsUnlocked => _host.Session != null;

    public byte[]? RequestSigningKey()
    {
        try { return PluginRegistration.SigningKey(); }
        catch (Exception) { return null; }
    }

    public void Log(string message) => Diagnostics.Log(message);

    public void Cancel(Guid transactionId)
    {
        var match = false;
        lock (_gate) { if (transactionId == _opTx) { match = true; _op?.Cancel(); } }
        // Ne masquer le dialogue que pour la transaction en cours (un Cancel d'une autre tx ne doit pas l'interrompre).
        if (match) _ui.TryEnqueue(() => _dialog?.Hide());
    }

    private CancellationTokenSource Begin(Guid tx)
    {
        lock (_gate)
        {
            _op?.Cancel();
            _op?.Dispose();
            _op = new CancellationTokenSource(Timeout);
            _opTx = tx;
            return _op;
        }
    }

    private void End(Guid tx)
    {
        lock (_gate)
        {
            if (_opTx != tx) return;
            _op?.Dispose(); _op = null; _opTx = Guid.Empty;
        }
    }

    private static PluginOperationException Cancelled() => new(HResults.NTE_USER_CANCELLED, "annulé");

    /// <summary>Exécute un travail sur le fil de l'interface et attend son résultat (ou l'annulation).</summary>
    private T OnUi<T>(Func<Task<T>> work, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_ui.TryEnqueue(async () =>
        {
            try { tcs.TrySetResult(await work()); }
            catch (Exception e) { tcs.TrySetException(e); }
        })) throw new PluginOperationException(HResults.E_FAIL, "interface indisponible");
        try { return tcs.Task.WaitAsync(ct).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { throw Cancelled(); }
    }

    /// <summary>Coffre verrouillé : asukey passe au premier plan et attend le déverrouillage. Vrai si l'utilisateur vient de déverrouiller.</summary>
    private bool EnsureUnlocked(string rpId, CancellationToken ct)
    {
        if (_host.Session != null) return false;
        var unlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnUnlock() => unlocked.TrySetResult();
        _host.Unlocked += OnUnlock;
        try
        {
            _ui.TryEnqueue(() =>
            {
                _host.ShowWindow();
                _host.Notify(T("{0} demande une clé d'accès : déverrouille asukey.", rpId));
            });
            if (_host.Session == null) unlocked.Task.WaitAsync(ct).GetAwaiter().GetResult();
            return true;
        }
        catch (OperationCanceledException) { throw Cancelled(); }
        finally { _host.Unlocked -= OnUnlock; }
    }

    /// <summary>Windows Hello, dans la fenêtre au premier plan pour cette opération.</summary>
    private static void VerifyUser(nint window, Guid tx, string userName, string hint)
    {
        if (!PluginRegistration.VerifyUser(window, tx, userName, hint)) throw Cancelled();
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog d)
    {
        _host.ShowWindow();
        _dialog = d;
        try { return await Views.Dialogs.ShowAsync(d); }
        finally { _dialog = null; }
    }

    public PlatformCredential MakeCredential(PluginRequest request, MakeCredentialRequest ctap)
    {
        var cts = Begin(request.TransactionId);
        try
        {
            Ctap.CheckRpId(ctap.RpId);
            var unlockedNow = EnsureUnlocked(ctap.RpId, cts.Token);
            var who = ctap.UserName is { Length: > 0 } n ? n : ctap.UserDisplayName ?? "";
            var (vaultId, shown) = OnUi(async () =>
            {
                var s = _host.Session ?? throw Cancelled();
                if (PasskeyStore.AnyExists(s, ctap.Exclude.Select(e => Enc.B64Url(e.Id))))
                    throw new PluginOperationException(HResults.NTE_EXISTS, "passkey déjà enregistrée pour ce compte");
                var vaults = s.Vaults.Where(v => s.CanEdit(v.Id)).ToList();
                if (vaults.Count == 0) throw new PluginOperationException(HResults.E_FAIL, "aucun coffre modifiable");
                if (vaults.Count == 1) return (vaults[0].Id, false);
                var pick = new ComboBox { Header = T("Coffre"), HorizontalAlignment = HorizontalAlignment.Stretch };
                foreach (var v in vaults) pick.Items.Add(v.Name);
                pick.SelectedIndex = 0;
                var d = new ContentDialog
                {
                    Title = T("Enregistrer la clé d'accès"),
                    Content = Views.Ui.V(12, Views.Ui.Text(who.Length > 0 ? T("Clé d'accès de {0} pour {1}.", who, ctap.RpId) : T("Clé d'accès pour {0}.", ctap.RpId)), pick),
                    PrimaryButtonText = T("Enregistrer"), CloseButtonText = T("Annuler"),
                };
                if (await ShowDialogAsync(d) != ContentDialogResult.Primary) throw Cancelled();
                return (vaults[Math.Max(0, pick.SelectedIndex)].Id, true);
            }, cts.Token);

            // Déverrouillé à l'instant (mot de passe maître ou Windows Hello d'asukey) : l'utilisateur est déjà vérifié.
            if (!unlockedNow) VerifyUser(shown ? Asukey.App.App.Window.Hwnd : request.Window, request.TransactionId, who, T("Enregistrer une clé d'accès pour {0}", ctap.RpId));
            cts.Token.ThrowIfCancellationRequested();
            var cred = Ctap.MakeCredential(ctap, userVerified: true);
            var title = Task.Run(() =>
            {
                var s = _host.Session ?? throw Cancelled();
                return PasskeyStore.Save(s, cred.Record, vaultId).Title;
            }, cts.Token).GetAwaiter().GetResult();
            _host.Notify(T("Clé d'accès enregistrée dans « {0} ».", title));
            ScheduleCache();
            return cred;
        }
        catch (OperationCanceledException) { throw Cancelled(); }
        finally { End(request.TransactionId); }
    }

    public PlatformAssertion GetAssertion(PluginRequest request, GetAssertionRequest ctap)
    {
        var cts = Begin(request.TransactionId);
        try
        {
            var unlockedNow = EnsureUnlocked(ctap.RpId, cts.Token);
            var allow = ctap.Allow.Select(a => Enc.B64Url(a.Id)).ToList();
            var (id, who, shown) = OnUi(async () =>
            {
                var s = _host.Session ?? throw Cancelled();
                var matches = PasskeyStore.Find(s, ctap.RpId, allow);
                if (matches.Count == 0) throw new PluginOperationException(HResults.NTE_NOT_FOUND, "aucune passkey pour " + ctap.RpId);
                static string Label(PasskeyStore.Match m) => m.Passkey.UserName.Length > 0 ? m.Passkey.UserName : m.Passkey.UserDisplayName.Length > 0 ? m.Passkey.UserDisplayName : m.Item.Title;
                if (matches.Count == 1) return (matches[0].Passkey.Id, Label(matches[0]), false);
                var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320 };
                foreach (var m in matches) list.Items.Add(new ListViewItem { Content = Views.Ui.V(2, Views.Ui.Text(Label(m), 14, bold: true), Views.Ui.Text(m.Item.Title, 12, muted: true)) });
                list.SelectedIndex = 0;
                var d = new ContentDialog
                {
                    Title = T("Se connecter à {0}", ctap.RpId), Content = Views.Ui.V(10, Views.Ui.Text(T("Choisis la clé d'accès à utiliser.")), list),
                    PrimaryButtonText = T("Continuer"), CloseButtonText = T("Annuler"),
                };
                if (await ShowDialogAsync(d) != ContentDialogResult.Primary) throw Cancelled();
                var chosen = matches[Math.Max(0, list.SelectedIndex)];
                return (chosen.Passkey.Id, Label(chosen), true);
            }, cts.Token);

            if (!unlockedNow) VerifyUser(shown ? Asukey.App.App.Window.Hwnd : request.Window, request.TransactionId, who, T("Se connecter à {0}", ctap.RpId));
            cts.Token.ThrowIfCancellationRequested();
            return OnUi(() =>
            {
                var s = _host.Session ?? throw Cancelled();
                var m = PasskeyStore.ById(s, id) ?? throw new PluginOperationException(HResults.NTE_NOT_FOUND, "passkey retirée entre-temps");
                var a = Ctap.GetAssertion(m.Passkey, ctap, userVerified: true);
                s.LogAccess("passkey", m.Item, m.Passkey.RpId);
                return Task.FromResult(a);
            }, cts.Token);
        }
        catch (OperationCanceledException) { throw Cancelled(); }
        finally { End(request.TransactionId); }
    }
}
