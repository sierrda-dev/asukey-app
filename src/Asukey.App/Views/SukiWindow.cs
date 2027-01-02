using Asukey.App.Services;
using Asukey.Core.Mascot;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Suki partout (1.0.1, remplace la recherche rapide) : sa pilule au-dessus des autres applications, appelée par le
/// raccourci (Ctrl+Maj+Espace) ou son icône près de l'heure. « Demande à Suki » trouve, copie, ouvre ou propose ; coffre
/// verrouillé, la pilule est sans visage et s'ouvre avec Windows Hello ; pendant un changement de mot de passe, elle reste à côté du
/// site. Refermée ou verrouillée, elle ne garde rien : ni phrase, ni mot de passe. Ses réponses : SukiWindow.Answers.cs.
/// </summary>
internal sealed partial class SukiWindow : Window
{
    private enum Page { None, Welcome, Locked, Ask, Copied, Mission, Done }
    private enum Field { None, Old, New }

    private readonly AppHost _host;
    private readonly nint _hwnd;
    private readonly Canvas _root = new();
    private readonly SukiPill _stage = new(); // la pilule, et Suki dedans
    private readonly Border _pill;
    private readonly Native.SubclassProc _proc;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _leave, _clock;

    private Page _page;
    private nint _previous;           // application où la personne était : le clavier et la saisie automatique y retournent
    private string _previousProcess = "", _previousTitle = "";
    private DateTime _lostKeyAt;      // quand elle s'est refermée en perdant le clavier
    private bool _waking;             // Windows Hello est affiché
    private bool _helloFailed;
    private string? _notice;

    // Demande en cours
    private string _generated = "";
    private TextBox? _box;

    // Changement de mot de passe en cours
    private string _missionId = "", _proposed = "", _missionTitle = "";
    private Field _copied;
    private bool _confirming;

    // Place à l'écran
    private RectInt32 _area;
    private bool _corner;             // en bas à droite, au-dessus de l'heure ; sinon en haut au centre
    private int? _anchorX;            // milieu de l'icône
    private bool _moved;              // posée ailleurs par la personne

    private static bool Face(AppHost host) => host.Settings.HasSuki;
    private bool HasFace => Face(_host);

    public SukiWindow(AppHost host)
    {
        _host = host;
        _pill = _stage.Pill;
        Title = "Suki";
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = p.IsMaximizable = p.IsMinimizable = false; p.IsAlwaysOnTop = true;
            p.SetBorderAndTitleBar(false, false);
        }
        _proc = WndProc;
        Native.SetWindowSubclass(_hwnd, _proc, 2, 0);
        Native.ClearWindow(_hwnd);
        try { SystemBackdrop = new ClearBackdrop(); }
        catch (Exception e) { Diagnostics.Log("Pilule, fond transparent : " + e.Message); }
        ApplyCaptureProtection();

        _root.Children.Add(_stage);
        Content = _root;
        _stage.SizeChanged += (_, _) => Place();
        _root.Loaded += (_, _) => _root.XamlRoot.Changed += (_, _) => Place(); // autre échelle d'affichage
        _root.PreviewKeyDown += OnKey;
        InitDrag();
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated || _waking) return;
            if (_page is not (Page.Ask or Page.Locked or Page.Welcome)) return;
            _lostKeyAt = DateTime.UtcNow;
            Dismiss();
        };
        _leave = DispatcherQueue.CreateTimer();
        _leave.Interval = TimeSpan.FromMilliseconds(2600); _leave.IsRepeating = false;
        _leave.Tick += (_, _) => Dismiss();
        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => Second();
        host.Locked += OnLocked;
        host.Unlocked += OnUnlocked;
        host.DataChanged += OnDataChanged;
        Closed += (_, _) =>
        {
            _leave.Stop(); _clock.Stop();
            host.Locked -= OnLocked; host.Unlocked -= OnUnlocked; host.DataChanged -= OnDataChanged;
            Native.RemoveWindowSubclass(_hwnd, _proc, 2);
        };
    }

    public void ApplyCaptureProtection() => Native.SetWindowDisplayAffinity(_hwnd, _host.CaptureAffinity);

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint data)
    {
        switch (msg)
        {
            case Native.WM_ERASEBKGND: Native.EraseClear(hwnd, wParam); return 1;
            case Native.WM_NCCALCSIZE when wParam != 0: return 0; // la pilule occupe toute la fenêtre : Windows réserve sinon 3 pixels de cadre
            case Native.WM_NCPAINT: return 0;
            case Native.WM_NCACTIVATE: return 1;
        }
        return Native.DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    /* ================= Appeler, refermer ================= */

    /// <summary>Raccourci clavier : l'appelle ou la referme ; pendant un changement, lui donne le clavier.</summary>
    public void Toggle()
    {
        if (_page == Page.Mission && !HasKeyboard) { Remember(); Show(Page.Mission, keyed: true); return; }
        if (_page != Page.None) { Dismiss(); return; }
        Call(null);
    }

    /// <summary>Clic sur l'icône. Celui qui vient de la refermer ne la rouvre pas.</summary>
    public void Clicked(Native.Rect? icon)
    {
        if (_page != Page.None) { Dismiss(); return; }
        if (DateTime.UtcNow - _lostKeyAt < TimeSpan.FromMilliseconds(500)) return;
        Call(icon, fromIcon: true);
    }

    public void Call(Native.Rect? icon, bool fromIcon = false)
    {
        Remember();
        Aim(icon, corner: fromIcon);
        _notice = null; _helloFailed = false; _generated = "";
        if (_host.Session != null) Ask();
        else Show(_host.VaultExists ? Page.Locked : Page.Welcome, keyed: true);
    }

    /// <summary>« Générer un mot de passe » dans la barre des tâches : un mot de passe neuf, copié. Sans rapport avec le coffre.</summary>
    public void CopyNew()
    {
        Remember();
        Aim(null, corner: false);
        Copy(Generator.Generate(_host.Settings.Generator), null, "generated", T("Mot de passe neuf copié"));
    }

    private void Ask()
    {
        _notice = null; _pick = 0;
        if (_generated.Length == 0) _generated = Generator.Generate(_host.Settings.Generator);
        Show(Page.Ask, keyed: true);
    }

    /// <summary>La referme ; rien n'en reste.</summary>
    public void Dismiss()
    {
        if (_page == Page.None) return;
        _leave.Stop(); _clock.Stop();
        _page = Page.None;
        Forget();
        _pill.Child = null; _stage.Wear(null, 0);
        if (HasKeyboard) GiveBack();
        AppWindow.Hide();
    }

    private void Forget()
    {
        if (_box != null) _box.Text = "";
        _box = null; _generated = ""; _notice = null; _missionId = _proposed = _missionTitle = ""; _copied = Field.None;
        _previousProcess = ""; _previousTitle = "";
        _rows = []; _lines.Clear();
    }

    private bool HasKeyboard => Native.GetForegroundWindow() == _hwnd;

    /// <summary>Retient l'application devant laquelle elle s'ouvre et identifie son processus.</summary>
    private void Remember()
    {
        var front = Native.GetForegroundWindow();
        if (front == _hwnd) return;
        _previous = front == Native.FindWindow("Shell_TrayWnd", null) || front == Native.FindWindow("TopLevelWindowForOverflowXamlIsland", null) ? 0 : front;
        (_previousProcess, _previousTitle) = _previous != 0 ? Native.ForegroundApp(_previous) : ("", "");
    }

    /// <summary>Rend le clavier à l'application d'avant.</summary>
    private void GiveBack() { if (_previous != 0 && Native.IsWindow(_previous)) Native.SetForegroundWindow(_previous); }

    /// <summary><paramref name="keyed"/> : elle prend le clavier ; sinon il reste à l'application d'à côté.</summary>
    private void Show(Page next, bool keyed)
    {
        _leave.Stop();
        var fresh = _page == Page.None;
        _page = next;
        if (fresh) _moved = false;
        Build();
        if (fresh) Motion.Pop(_stage, open: true, (float)_pill.Width / 2, fromBottom: _corner);
        Native.KeepKeyboardElsewhere(_hwnd, !keyed);
        Place();
        if (keyed)
        {
            AppWindow.Show(true); Activate(); Native.SetForegroundWindow(_hwnd);
            FocusMain();
        }
        else
        {
            var had = HasKeyboard;
            if (had && _previous == 0) AppWindow.Hide(); // Windows choisit la fenêtre suivante
            AppWindow.Show(false);
            if (had) GiveBack();
        }
        if (_page is Page.Ask or Page.Mission) _clock.Start(); else _clock.Stop();
    }

    /* ================= Verrouillage ================= */

    private void OnLocked()
    {
        // La demande, le changement et le mot de passe proposé partent avec le coffre.
        if (_page == Page.None) return;
        var asking = _page == Page.Ask && HasKeyboard;
        Forget();
        if (asking) Show(Page.Locked, keyed: true);
        else if (_page is Page.Ask or Page.Mission or Page.Done) Dismiss();
    }

    private void OnUnlocked() { if (_page == Page.Locked && !_waking) Dismiss(); }

    private bool CanHello => _host.HelloAllowedNow && !_helloFailed;

    /// <summary>Windows Hello, ou la fenêtre d'asukey pour le mot de passe maître.</summary>
    private async Task WakeAsync()
    {
        if (_page != Page.Locked || _waking) return;
        if (!CanHello) { Dismiss(); _host.ShowWindow(); return; }
        _waking = true; _notice = null;
        Build();
        var older = false;
        try
        {
            var s = await _host.OpenWithHelloAsync();
            if (_host.Session != null) s.Dispose(); // ouvert entre-temps dans la fenêtre d'asukey
            else _host.Opened(s, viaPassword: false);
        }
        catch (OperationCanceledException) { }
        catch (VaultRollbackException) { older = true; }
        catch (Exception e)
        {
            Diagnostics.Log("Windows Hello, pilule : " + e.Message);
            _helloFailed = true;
            _notice = T("Échec de Windows Hello. Utilise ton mot de passe maître.");
        }
        finally { _waking = false; }
        if (_page != Page.Locked) return;
        if (older) { Dismiss(); _host.ShowWindow(); }  // l'écran de verrouillage explique et demande
        else if (_host.Session != null) Ask();
        else Show(Page.Locked, keyed: true);
    }

    /* ================= Copier, ouvrir ================= */

    /// <summary>Copie, le dit les yeux ailleurs, puis s'en va ; le clavier est déjà revenu à l'application d'avant.</summary>
    private void Copy(string value, VaultItem? item, string what, string done, bool secret = true)
    {
        if (value.Length == 0) return;
        var before = _host.CopyCount;
        _host.Copy(value, item, what);
        if (_host.CopyCount == before) { Notice(T("Presse-papiers utilisé par une autre application. Réessaie.")); return; }
        var seconds = _host.Settings.ClipboardSeconds;
        Forget();
        _notice = secret && seconds > 0 ? T("{0}, effacé dans {1} s", done, seconds) : done;
        Show(Page.Copied, keyed: false);
        Say(_notice);
        _leave.Start();
    }

    private void CopyUser(VaultItem it)
    {
        var user = it.Field("username") is { Length: > 0 } u ? u : it.Field("email");
        if (user.Length == 0) Notice(T("Pas de nom d'utilisateur pour « {0} ».", it.Title));
        else Copy(user, it, "username", T("Nom d'utilisateur copié"), secret: false);
    }

    private void CopyCode(VaultItem it)
    {
        var key = SukiAsk.TotpOf(it);
        if (key.Length == 0) { Notice(T("Pas de code 2FA pour « {0} ».", it.Title)); return; }
        try { Copy(Totp.Generate(key).Code, it, "totp", T("Code copié")); }
        catch (FormatException) { Notice(T("La clé 2FA de « {0} » est illisible.", it.Title)); }
    }

    private void OpenSite(VaultItem it)
    {
        var url = it.Field("url");
        if (url.Length == 0 || !Uri.TryCreate(url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http"))
        {
            Notice(T("Aucun site pour « {0} ».", it.Title));
            return;
        }
        Dismiss();
        _ = Launcher.LaunchUriAsync(u);
    }

    private void OpenItem(VaultItem it) { var id = it.Id; InMain(shell => shell.OpenItem(id)); }

    /// <summary>La suite se passe dans la fenêtre du coffre.</summary>
    private void InMain(Action<ShellView> action)
    {
        Dismiss();
        _host.ShowWindow();
        App.Window.DispatcherQueue.TryEnqueue(() => { if (App.Window.Shell is { } shell) action(shell); });
    }

    /// <summary>
    /// Saisie automatique (0.0.9) : pour remplir une application de bureau (client VPN, jeu, logiciel métier…), asukey
    /// revient à la fenêtre précédente et tape l'identifiant, Tab, puis le mot de passe, sans passer par le presse-papiers.
    /// Rien n'est validé : c'est la personne qui appuie sur Entrée.
    /// </summary>
    private async Task AutoTypeAsync(VaultItem it)
    {
        var user = it.Field("username") is { Length: > 0 } u ? u : it.Field("email");
        var secret = it.Category switch
        {
            Categories.Card => it.Field("number"), Categories.Bank => it.Field("iban"), Categories.ApiKey => it.Field("credential"),
            Categories.Note => "", _ => it.Field("password"),
        };
        var text = user.Length > 0 && secret.Length > 0 ? user + "\t" + secret : user.Length > 0 ? user : secret;
        if (text.Length == 0) { Notice(T("Rien à taper pour « {0} ».", it.Title)); return; }
        if (_previous == 0 || !Native.IsWindow(_previous)) { Notice(T("Aucune application à remplir. Ouvre la recherche rapide depuis la fenêtre de connexion.")); return; }
        var target = _previous;
        var expectedProc = _previousProcess;
        Dismiss();
        await Task.Delay(120);
        if (_host.Session == null) return; // verrouillé pendant l'attente
        Native.SetForegroundWindow(target);
        await Task.Delay(180);
        if (_host.Session == null) return;
        if (Native.GetForegroundWindow() != target || (expectedProc.Length > 0 && !string.Equals(Native.ForegroundApp(target).ProcessName, expectedProc, StringComparison.OrdinalIgnoreCase)))
        {
            _host.NotifyError(T("Saisie annulée : impossible d'activer la fenêtre de destination."));
            return;
        }
        if (!Native.TypeText(text)) _host.NotifyError(T("Saisie bloquée. L'application est peut-être lancée en administrateur."));
        else _host.Session?.LogAccess("autotype", it, null);
    }

    /* ================= Changer un mot de passe à côté du site ================= */

    /// <summary>Depuis la pilule : la page du site s'ouvre, et la pilule reste au-dessus.</summary>
    private async Task BeginAsync(VaultItem it)
    {
        if (_host.Session is not { } s || !s.CanEdit(it.VaultId)) return;
        if (s.Unsaved) { Notice(T("Une modification attend encore d'être enregistrée. Réessaie dans un instant.")); return; }
        Follow(it, it.Pending?.V is { Length: > 0 } started ? started : ChangePassword.Propose(_host, it));
        await ChangePassword.OpenAsync(_host, it);
    }

    /// <summary>Depuis le changement pas à pas de la fenêtre, que le navigateur recouvre.</summary>
    public void Accompany(string id, string proposed)
    {
        if (_host.Session?.Get(id) is not { } it || !ChangePassword.Available(it)) return;
        _previous = 0;
        Follow(it, proposed);
        _copied = Field.New; // déjà copié dans la fenêtre
        Build();
    }

    private void Follow(VaultItem it, string proposed)
    {
        Forget();
        Aim(null, corner: true);
        _missionId = it.Id; _missionTitle = it.Title; _proposed = proposed;
        Show(Page.Mission, keyed: false);
    }

    private VaultItem? MissionItem => _missionId.Length == 0 ? null : _host.Session?.Get(_missionId);

    private async Task MissionCopyAsync(Field field)
    {
        if (MissionItem is not { } it) return;
        _notice = null;
        if (field == Field.New && !await KeepAsync(it)) return;
        if (_page != Page.Mission || _host.Session == null) return;
        var label = field == Field.Old ? T("Ancien mot de passe") : T("Nouveau mot de passe");
        var before = _host.CopyCount;
        _host.Copy(field == Field.Old ? it.Field("password") : _proposed, it, "password", label);
        if (_host.CopyCount == before) { Notice(T("Presse-papiers utilisé par une autre application. Réessaie.")); return; }
        _copied = field;
        Say(AppHost.Copied("password", label));
        if (HasKeyboard) Show(Page.Mission, keyed: false); // le clavier retourne au site, pour y coller
        else Build();
    }

    /// <summary>Le nouveau est gardé à côté de l'ancien avant d'être donné : jamais un mot de passe copié et perdu.</summary>
    private async Task<bool> KeepAsync(VaultItem it)
    {
        var (id, proposed) = (it.Id, _proposed);
        if (_host.Session is not { } s) return false;
        if (s.Get(id)?.Pending?.V == proposed && !s.Unsaved) return true;
        return await WriteAsync(() => s.SetPendingPassword(id, proposed));
    }

    private async Task<bool> WriteAsync(Action work)
    {
        try { await _host.VaultAsync(work, strict: true); return _host.Session != null; }
        catch (Exception e) when (e is VaultException or ObjectDisposedException || SaveErrors.IsFileProblem(e))
        {
            Diagnostics.Log("Pilule, enregistrement : " + e.Message);
            if (_page == Page.Mission) Notice(SaveErrors.Explain(e));
            return false;
        }
    }

    private async Task MissionDoneAsync()
    {
        if (_confirming || MissionItem is not { } it || _host.Session is not { } s) return;
        _confirming = true;
        try
        {
            var id = it.Id;
            if (!await KeepAsync(it) || !await WriteAsync(() => s.ConfirmPendingPassword(id)) || _page != Page.Mission) return;
            _notice = null; _proposed = "";
            Show(Page.Done, keyed: false);
            Say(T("C'est fait. Ta fiche a le nouveau mot de passe."));
        }
        finally { _confirming = false; }
    }

    private void OnDataChanged()
    {
        if (_page == Page.Ask) { Refresh(keepPick: true); return; }
        if (_page != Page.Mission || _confirming) return;
        // Confirmé dans la fenêtre ou sur un autre appareil, ou élément supprimé : elle n'a plus rien à suivre.
        if (MissionItem is not { DeletedAt: null } it || (it.Pending == null && it.Field("password") == _proposed)) Dismiss();
    }

    private void Second()
    {
        if (_page == Page.Ask) UpdateCodes();
        // La personne passe d'une fenêtre à l'autre pendant le changement : le clavier reviendra à la bonne.
        else if (_page == Page.Mission && !HasKeyboard) Remember();
    }

    /* ================= Clavier ================= */

    private static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnKey(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = Down(VirtualKey.Control), shift = Down(VirtualKey.Shift), alt = Down(VirtualKey.Menu);
        // Échap, Ctrl+W et Ctrl+Q la referment, elle : jamais asukey sans le vouloir.
        if (e.Key == VirtualKey.Escape || (ctrl && !shift && !alt && e.Key is VirtualKey.W or VirtualKey.Q)) { e.Handled = true; Dismiss(); return; }
        if (_page != Page.Ask) return;
        switch (e.Key)
        {
            case VirtualKey.Down or VirtualKey.Up when !ctrl && !shift && !alt:
                e.Handled = true;
                Move(e.Key == VirtualKey.Down ? 1 : -1);
                return;
            case VirtualKey.O when ctrl && !shift && !alt && Picked?.Item is { } open:
                e.Handled = true;
                OpenItem(open);
                return;
            case VirtualKey.Enter when ReferenceEquals(FocusManager.GetFocusedElement(_root.XamlRoot), _box):
                e.Handled = true;
                if (Picked is not { } row) return;
                if (!ctrl && !shift && !alt) { row.Run(); return; }
                if (row.Item is not { } it) return;
                if (ctrl && shift) _host.Run(AutoTypeAsync(it));
                else if (ctrl) CopyCode(it);
                else if (shift) CopyUser(it);
                else OpenSite(it);
                return;
        }
    }

    /* ================= Place à l'écran ================= */

    private double Scale => Native.GetDpiForWindow(_hwnd) is > 0 and var dpi ? dpi / 96.0 : 1;

    private void Aim(Native.Rect? icon, bool corner)
    {
        var display = icon is { } r ? DisplayArea.GetFromPoint(new PointInt32((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2), DisplayAreaFallback.Nearest)
            : _previous != 0 ? DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_previous), DisplayAreaFallback.Nearest) : DisplayArea.Primary;
        _area = (display ?? DisplayArea.Primary).WorkArea;
        _corner = corner; _anchorX = icon is { } at ? (at.Left + at.Right) / 2 : null; _moved = false;
        AppWindow.Move(new PointInt32(_area.X + _area.Width / 2, _area.Y + _area.Height / 2)); // prend l'échelle de cet écran
    }

    /// <summary>La fenêtre a exactement la taille de la pilule et de ses yeux : autour, les clics vont aux autres applications.</summary>
    private void Place()
    {
        if (_page == Page.None) return;
        var scale = Scale;
        var w = (int)Math.Ceiling((_stage.ActualWidth > 0 ? _stage.ActualWidth : _pill.Width) * scale);
        var h = (int)Math.Ceiling((_stage.ActualHeight > 0 ? _stage.ActualHeight : 104) * scale);
        var gap = (int)(12 * scale);
        int x, y;
        if (_moved)
        {
            var (pos, size) = (AppWindow.Position, AppWindow.Size);
            x = pos.X + (size.Width - w) / 2; y = _corner ? pos.Y + size.Height - h : pos.Y;
        }
        else if (_corner) { x = (_anchorX is { } middle ? middle - w / 2 : _area.X + _area.Width - w - gap); y = _area.Y + _area.Height - h - gap; }
        else { x = _area.X + (_area.Width - w) / 2; y = _area.Y + (int)(_area.Height * 0.2); }
        x = Math.Clamp(x, _area.X + gap, Math.Max(_area.X + gap, _area.X + _area.Width - w - gap));
        y = Math.Clamp(y, _area.Y + gap, Math.Max(_area.Y + gap, _area.Y + _area.Height - h - gap));
        AppWindow.MoveAndResize(new RectInt32(x, y, w, h));
    }

    /// <summary>On la déplace en la prenant n'importe où, sauf par un bouton ou le champ.</summary>
    private void InitDrag()
    {
        Native.Point from = default; PointInt32 start = default; var dragging = false;
        _stage.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_stage).Properties.IsLeftButtonPressed || !Native.GetCursorPos(out from) || !_stage.CapturePointer(e.Pointer)) return;
            start = AppWindow.Position; dragging = true;
        };
        _stage.PointerMoved += (_, _) =>
        {
            if (!dragging || !Native.GetCursorPos(out var now) || (!_moved && Math.Abs(now.X - from.X) + Math.Abs(now.Y - from.Y) < 6)) return;
            _moved = true;
            var to = new PointInt32(start.X + now.X - from.X, start.Y + now.Y - from.Y);
            AppWindow.Move(to);
            if (DisplayArea.GetFromPoint(new PointInt32(now.X, now.Y), DisplayAreaFallback.Nearest) is { } display) _area = display.WorkArea;
        };
        _stage.PointerReleased += (_, e) => { dragging = false; _stage.ReleasePointerCapture(e.Pointer); };
        _stage.PointerCaptureLost += (_, _) => dragging = false;
    }

    /* ================= Pages ================= */

    private void Build()
    {
        var narrow = _page is Page.Mission or Page.Done;
        _pill.RequestedTheme = Theme.Dark ? ElementTheme.Light : ElementTheme.Dark; // posée sur l'inverse du thème
        _pill.Background = Theme.PillFill;
        // Un filet la détache d'une page de la même couleur qu'elle.
        _pill.BorderBrush = Theme.HighContrast ? Theme.PillLine : Theme.PillRule; _pill.BorderThickness = new Thickness(1);
        _pill.Width = narrow ? 392 : _page == Page.Copied ? 400 : 560;
        _pill.CornerRadius = new CornerRadius(_page switch { Page.Copied => 28, Page.Mission or Page.Done => 36, Page.Ask => 32, _ => 46 });
        AutomationProperties.SetName(_pill, HasFace ? "Suki" : "asukey");
        if (_page != Page.Ask) { _box = null; _rows = []; _lines.Clear(); }
        // Sa taille et sa place selon la page ; un clic sur elle ferme la pilule.
        _stage.Fold = Dismiss;
        var (mood, size, left, top) = _page switch
        {
            Page.Welcome => (Mood.Asleep, 34.0, 28.0, (double?)null), Page.Copied => (Mood.Away, 22, 20, null),
            Page.Mission => (Mood.Curious, 28, 26, 20), Page.Done => (Mood.Happy, 28, 26, 20), _ => (Mood.Calm, 22, 24, 17.5),
        };
        _stage.Wear(HasFace && _page != Page.Locked ? mood : null, size, left, top); // pas d'elle au déverrouillage
        _pill.Child = _page switch
        {
            Page.Ask => BuildAsk(),
            Page.Welcome => Sleeping(T("Choisis d'abord ton coffre"), T("Ça se passe dans la fenêtre d'asukey."), T("Ouvrir asukey"), () => { Dismiss(); _host.ShowWindow(); }),
            Page.Locked => Sleeping(T("Ton coffre est verrouillé"),
                _notice ?? (CanHello ? T("Ouvre-le avec Windows Hello.") : T("Ouvre-le avec ton mot de passe maître.")),
                CanHello ? "Windows Hello" : T("Ouvrir asukey"), () => _ = WakeAsync()),
            Page.Copied => BuildCopied(),
            Page.Mission => BuildMission(),
            Page.Done => BuildDone(),
            _ => null,
        };
    }

    private Button? _main; // bouton qui prend le focus

    private void FocusMain() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_box != null) _box.Focus(FocusState.Programmatic);
        else _main?.Focus(FocusState.Programmatic);
    });

    private static TextBlock Line(string text, double size, bool strong = false, bool quiet = false) => new()
    {
        Text = text, FontSize = size, FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Theme.PillInk,
        Opacity = quiet && !Theme.HighContrast ? 0.76 : 1, TextWrapping = TextWrapping.Wrap,
    };

    private Grid Sleeping(string title, string detail, string action, Action run)
    {
        var g = Columns(12, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        g.MinHeight = 92; g.Padding = new Thickness(_stage.Face != null ? _stage.Room : 26, 14, 20, 14);
        var heading = Line(title, 16, strong: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        var text = Ui.V(2, heading, Line(detail, 14, quiet: true));
        text.VerticalAlignment = VerticalAlignment.Center;
        Put(g, text, 1);
        _main = Suki.PillButton(action, run, height: 44);
        _main.IsEnabled = !_waking;
        Put(g, _main, 2);
        return g;
    }

    private Grid BuildCopied()
    {
        var g = Columns(6, GridLength.Auto, new GridLength(1, GridUnitType.Star));
        g.Height = 54; g.Padding = new Thickness(HasFace ? _stage.Room - 2 : 18, 0, 20, 0);
        var text = Line(_notice ?? "", 15); text.FontWeight = FontWeights.Medium; text.VerticalAlignment = VerticalAlignment.Center;
        text.TextWrapping = TextWrapping.NoWrap; text.TextTrimming = TextTrimming.CharacterEllipsis;
        Put(g, text, 1);
        _main = null;
        return g;
    }

    private StackPanel BuildMission()
    {
        var it = MissionItem;
        var site = it != null && ChangePasswordPage.CanOpen(it.Field("url"));
        var text = _copied switch
        {
            Field.None => site ? T("Copie l'ancien, puis colle-le sur le site.") : T("Copie l'ancien, puis colle-le là où il sert."),
            Field.Old => site ? T("Colle-le sur le site, puis copie le nouveau.") : T("Colle-le là où il sert, puis copie le nouveau."),
            _ => site ? T("Colle-le deux fois, puis enregistre sur le site.") : T("Colle-le, puis enregistre."),
        };
        Button? reopen = null;
        if (site)
        {
            reopen = new Button { Content = Ui.Icon("\uE774", 16), Width = 40, Height = 40, Padding = new Thickness(0), CornerRadius = Theme.Pill(40), BorderThickness = new Thickness(0) };
            Ui.Paint(reopen, Theme.Transparent, Theme.PillHover, Theme.PillInk);
            AutomationProperties.SetName(reopen, T("Rouvrir la page du site")); ToolTipService.SetToolTip(reopen, T("Rouvrir la page du site"));
            reopen.Click += (_, _) => { if (MissionItem is { } now) _host.Run(ChangePassword.OpenAsync(_host, now)); };
        }
        var help = Line(_notice ?? text, 14); help.Margin = new Thickness(6, 12, 6, 12);
        var later = Wide(T("Plus tard"), Dismiss, main: false);
        ToolTipService.SetToolTip(later, T("Le changement reste à finir : tu le retrouveras ici et dans la fiche."));
        var done = Wide(T("C'est changé"), () => _host.Run(MissionDoneAsync()), main: _copied == Field.New);
        ToolTipService.SetToolTip(done, T("Seulement quand le site a accepté le nouveau mot de passe."));
        var foot = Columns(8, new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star));
        foot.Margin = new Thickness(0, 4, 0, 0);
        foot.Children.Add(later); Put(foot, done, 1);
        return new StackPanel
        {
            Padding = new Thickness(18, 16, 18, 16),
            Children =
            {
                MissionHead(T("Changer le mot de passe"), reopen), help,
                Secret(T("Ancien mot de passe"), "••••••••••", Field.Old, main: _copied == Field.None),
                Secret(T("Nouveau mot de passe"), _proposed, Field.New, main: _copied == Field.Old), foot,
            },
        };
    }

    private StackPanel BuildDone()
    {
        var help = Line(T("Ta fiche a le nouveau mot de passe. L'ancien reste dans son historique."), 14);
        help.Margin = new Thickness(6, 12, 6, 12);
        return new StackPanel
        {
            Padding = new Thickness(18, 16, 18, 16),
            Children = { MissionHead(T("Mot de passe changé"), null), help, Wide(T("Terminer"), Dismiss, main: true) },
        };
    }

    private Grid MissionHead(string title, Button? action)
    {
        var g = Columns(4, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        g.MinHeight = 50;
        var heading = Line(title, 17, strong: true);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        var name = Line(_missionTitle, 13, quiet: true); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = Ui.V(1, heading, name);
        text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(HasFace ? _stage.Room - 18 : 2, 0, 0, 0);
        Put(g, text, 1);
        if (action != null) Put(g, action, 2);
        return g;
    }

    private Border Secret(string label, string value, Field field, bool main)
    {
        var g = Columns(8, new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var password = Line(value, 15); password.FontFamily = Theme.Mono; password.TextWrapping = TextWrapping.NoWrap; password.TextTrimming = TextTrimming.CharacterEllipsis;
        var text = Ui.V(1, Line(label, 12, quiet: true), password);
        text.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(text);
        var copied = _copied == field;
        var copy = Wide(copied ? T("Copié") : T("Copier"), () => _host.Run(MissionCopyAsync(field)), main);
        AutomationProperties.SetName(copy, (copied ? T("Copier à nouveau") : T("Copier")) + " · " + label);
        Put(g, copy, 1);
        return new Border { Height = 54, CornerRadius = Theme.RadiusCard, Background = Theme.PillHover, Padding = new Thickness(16, 0, 8, 0), Margin = new Thickness(0, 0, 0, 8), Child = g };
    }

    private Button Wide(string label, Action run, bool main)
    {
        var b = Suki.PillButton(label, run, main, 36);
        b.HorizontalAlignment = HorizontalAlignment.Stretch; b.FontWeight = FontWeights.SemiBold;
        if (!main) Ui.Paint(b, Theme.PillHover, Theme.PillOn, Theme.PillInk);
        else _main = b;
        return b;
    }

    internal static Grid Columns(double spacing, params GridLength[] widths)
    {
        var g = new Grid { ColumnSpacing = spacing };
        foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        return g;
    }

    private static void Put(Grid g, FrameworkElement e, int column) { Grid.SetColumn(e, column); g.Children.Add(e); }

    /// <summary>Un mot à la place de la petite phrase : ce qui a manqué.</summary>
    private void Notice(string text)
    {
        _notice = text;
        if (_page == Page.Ask) Refresh(keepPick: true); else Build();
        Say(text);
    }

    /// <summary>Lu par le Narrateur sans déplacer le focus.</summary>
    private void Say(string text)
    {
        try
        {
            FrameworkElement from = _box ?? (FrameworkElement)_pill;
            (FrameworkElementAutomationPeer.FromElement(from) ?? FrameworkElementAutomationPeer.CreatePeerForElement(from))
                ?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, text, "suki");
        }
        catch (Exception e) { Diagnostics.Log("Narrateur : " + e.Message); }
    }
}
