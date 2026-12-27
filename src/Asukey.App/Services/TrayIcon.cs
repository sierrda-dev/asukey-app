using System.Runtime.InteropServices;
using Asukey.Core.Mascot;
using Microsoft.Win32;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// Suki près de l'heure (1.0.1) : son icône dans la zone de notification, éveillée quand le coffre est ouvert, endormie
/// sinon. Un clic l'appelle ; un clic droit ouvre un petit menu. Sans la mascotte, l'icône est celle d'asukey.
/// </summary>
internal sealed class TrayIcon(nint hwnd, AppHost host) : IDisposable
{
    public const uint Message = Native.WM_APP + 11;
    private const uint Id = 1;

    private readonly uint _taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
    private nint _icon;
    private string _look = "";

    public event Action? Clicked;
    public event Action? OpenAsked;
    public event Action? SettingsAsked;
    public event Action? QuitAsked;

    /// <summary>L'icône est bien affichée : fermer la fenêtre peut alors laisser asukey ouverte.</summary>
    public bool Shown { get; private set; }

    private static bool Suki(AppHost host) => host.Settings.Suki != Views.Suki.Never;

    /// <summary>Met l'icône en accord avec les réglages, le coffre et la barre des tâches.</summary>
    public void Refresh()
    {
        if (!host.Settings.TrayIcon) { Remove(); return; }
        var size = Math.Clamp(Native.GetSystemMetricsForDpi(49, Dpi()), 16, 64); // SM_CXSMICON
        var (open, suki, light) = (host.Session != null, Suki(host), LightTaskbar());
        var look = $"{open}|{suki}|{light}|{size}|{host.Settings.QuickAccessHotKey}|{Language}";
        if (Shown && look == _look) return;
        var ink = (byte)(light ? 0x1A : 0xFF);
        var icon = suki ? Native.IconFromPixels(SukiMark.Draw(size, open, ink, ink, ink), size)
            : Native.LoadIconFile(Path.Combine(AppContext.BaseDirectory, "Assets", "asukey.ico"), size);
        var name = suki ? "Suki" : "asukey";
        var tip = (open ? T("{0}, coffre ouvert", name) : T("{0}, coffre verrouillé", name)) + (Native.ParseHotKey(host.Settings.QuickAccessHotKey) != null ? "\n" + Shortcut(host.Settings.QuickAccessHotKey) : "");
        var data = Data(Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP);
        data.Icon = icon; data.Tip = tip.Length > 127 ? tip[..127] : tip;
        if (Shown) Native.ShellNotifyIcon(Native.NIM_MODIFY, ref data);
        else
        {
            Shown = Native.ShellNotifyIcon(Native.NIM_ADD, ref data);
            if (Shown) { data.Version = 4; Native.ShellNotifyIcon(Native.NIM_SETVERSION, ref data); }
            else Diagnostics.Log("Icône près de l'heure : refusée par Windows");
        }
        if (_icon != 0) Native.DestroyIcon(_icon);
        _icon = icon; _look = Shown ? look : "";
    }

    /// <summary>Raccourci tel qu'on le lit sur le clavier : « Ctrl+Maj+Espace ».</summary>
    public static string Shortcut(string keys) => Language == "en" ? keys
        : keys.Replace("Shift", "Maj", StringComparison.OrdinalIgnoreCase).Replace("Space", "Espace", StringComparison.OrdinalIgnoreCase);

    /// <summary>Message reçu par la fenêtre principale ; vrai s'il était pour l'icône.</summary>
    public bool Handle(uint msg, nint wParam, nint lParam)
    {
        if (msg == _taskbarCreated && _taskbarCreated != 0) { Shown = false; Refresh(); return false; } // l'Explorateur a redémarré
        if (msg == Native.WM_SETTINGCHANGE) { Refresh(); return false; }                                 // barre des tâches claire ou sombre
        if (msg != Message) return false;
        switch ((uint)(lParam & 0xFFFF))
        {
            case Native.NIN_SELECT or Native.NIN_KEYSELECT: Clicked?.Invoke(); break;
            case Native.WM_CONTEXTMENU: Menu((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF)); break;
        }
        return true;
    }

    private void Menu(int x, int y)
    {
        switch (Native.PopupMenu(hwnd, x, y, [(T("Ouvrir asukey"), true), (T("Réglages…"), true), (T("Verrouiller"), host.Session != null), ("", true), (T("Quitter asukey"), true)]))
        {
            case 0: OpenAsked?.Invoke(); break;
            case 1: SettingsAsked?.Invoke(); break;
            case 2: host.Lock(); break;
            case 4: QuitAsked?.Invoke(); break;
        }
    }

    /// <summary>Place de l'icône à l'écran ; null si Windows la cache.</summary>
    public Native.Rect? Bounds()
    {
        var id = new Native.NotifyIconId { Size = Marshal.SizeOf<Native.NotifyIconId>(), Hwnd = hwnd, Id = Id };
        return Shown && Native.NotifyIconRect(ref id, out var r) == 0 ? r : null;
    }

    private void Remove()
    {
        if (!Shown) return;
        var data = Data(0);
        Native.ShellNotifyIcon(Native.NIM_DELETE, ref data);
        Shown = false; _look = "";
    }

    public void Dispose()
    {
        Remove();
        if (_icon != 0) { Native.DestroyIcon(_icon); _icon = 0; }
    }

    private Native.NotifyIconData Data(uint flags) => new()
    {
        Size = Marshal.SizeOf<Native.NotifyIconData>(), Hwnd = hwnd, Id = Id, Flags = flags, CallbackMessage = Message, Tip = "", Info = "", InfoTitle = "",
    };

    private static uint Dpi() => Native.FindWindow("Shell_TrayWnd", null) is var bar && bar != 0 && Native.GetDpiForWindow(bar) is > 0 and var dpi ? dpi : 96;

    private static bool LightTaskbar()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1; }
        catch (Exception e) when (e is IOException or System.Security.SecurityException) { return false; }
    }
}
