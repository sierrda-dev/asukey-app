using System.Runtime.InteropServices;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Vault;
using Microsoft.UI.Dispatching;
using Windows.ApplicationModel.DataTransfer;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// Gestion isolée du presse-papiers protégé : exclut les secrets de l'historique Windows (Win+V) et de la synchro
/// cloud, ne retient qu'une empreinte SHA-256 en mémoire et efface de façon synchrone via Win32 à l'expiration.
/// </summary>
internal sealed class ClipboardGuard(
    AppSettings settings,
    Func<VaultSession?> session,
    Func<nint> hwnd,
    DispatcherQueue ui,
    Action<string> toast,
    Action<string> errorToast,
    Action secretCopied)
{
    private byte[]? _clipHash;
    private DispatcherQueueTimer? _clipTimer;

    public int CopyCount { get; private set; }
    public event Action? ClipboardOver;

    public void CopyPublic(string text, string? message = null)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        for (var i = 0; ; i++)
        {
            try { Clipboard.SetContent(dp); break; }
            catch (COMException) when (i < 4) { Thread.Sleep(30); }
            catch (COMException) { errorToast(T("Presse-papiers utilisé par une autre application. Réessaie.")); return; }
        }
        try { Clipboard.Flush(); } catch (COMException) { }
        toast(message ?? T("Copié"));
    }

    public void Copy(string text, VaultItem? item = null, string? what = null, string? label = null)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        var opts = new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false };
        for (var i = 0; ; i++)
        {
            try { Clipboard.SetContentWithOptions(dp, opts); break; }
            catch (COMException) when (i < 4) { Thread.Sleep(30); }
            catch (COMException) { errorToast(T("Presse-papiers utilisé par une autre application. Réessaie.")); return; }
        }
        ClipboardOver?.Invoke();
        ClipboardDigest.Clear(ref _clipHash);
        _clipHash = ClipboardDigest.Compute(text);
        CopyCount++;
        if (item != null) session()?.LogAccess("copy", item, what);
        toast(AppHost.Copied(what, label));
        if (what is "password" or "history" or "totp") secretCopied();
        _clipTimer?.Stop();
        if (settings.ClipboardSeconds <= 0) return;
        _clipTimer = ui.CreateTimer();
        _clipTimer.Interval = TimeSpan.FromSeconds(settings.ClipboardSeconds);
        _clipTimer.IsRepeating = false;
        _clipTimer.Tick += (_, _) => ClearNow();
        _clipTimer.Start();
    }

    public void ClearNow()
    {
        _clipTimer?.Stop();
        var expected = _clipHash;
        if (expected == null) return;
        _clipHash = null;
        ClipboardOver?.Invoke();
        try { Native.ClearClipboardIfDigest(hwnd(), expected); }
        catch (Exception) { }
        finally { ClipboardDigest.Clear(ref expected); }
    }
}
