using System.Runtime.InteropServices;

namespace Asukey.App.Services;

/// <summary>Appels Win32 de Suki partout (1.0.1) : icône près de l'heure, son menu, fenêtre de la pilule.</summary>
internal static partial class Native
{
    public const uint WM_APP = 0x8000, WM_SETTINGCHANGE = 0x1A, WM_QUERYENDSESSION = 0x11, WM_ENDSESSION = 0x16, WM_ERASEBKGND = 0x14, WM_NCCALCSIZE = 0x83, WM_NCPAINT = 0x85, WM_NCACTIVATE = 0x86, WM_CONTEXTMENU = 0x7B, NIN_SELECT = 0x400, NIN_KEYSELECT = 0x401;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    /* ---------- Icône de la zone de notification ---------- */
    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    public const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_SHOWTIP = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NotifyIconData
    {
        public int Size; public nint Hwnd; public uint Id, Flags, CallbackMessage; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NotifyIconId { public int Size; public nint Hwnd; public uint Id; public Guid Guid; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    public static extern int NotifyIconRect(ref NotifyIconId id, out Rect rect);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindow(string cls, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32.dll", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadImage(nint instance, string name, uint type, int w, int h, uint flags);

    public static nint LoadIconFile(string path, int size) => LoadImage(0, path, 1, size, size, 0x10); // IMAGE_ICON, LR_LOADFROMFILE

    [LibraryImport("user32.dll")]
    private static partial nint CreateIconFromResourceEx([In] byte[] bits, uint size, [MarshalAs(UnmanagedType.Bool)] bool icon, uint version, int w, int h, uint flags);

    /// <summary>Icône 32 bits à partir de pixels BGRA, de haut en bas.</summary>
    public static nint IconFromPixels(byte[] bgra, int size)
    {
        // Une ressource d'icône : en-tête de bitmap (hauteur double), lignes de bas en haut, puis un masque vide.
        var mask = (size + 31) / 32 * 4 * size;
        var res = new byte[40 + bgra.Length + mask];
        void Put(int at, int v) => BitConverter.TryWriteBytes(res.AsSpan(at), v);
        Put(0, 40); Put(4, size); Put(8, size * 2); Put(12, 1 | (32 << 16)); Put(20, bgra.Length);
        for (var y = 0; y < size; y++) Buffer.BlockCopy(bgra, (size - 1 - y) * size * 4, res, 40 + y * size * 4, size * 4);
        return CreateIconFromResourceEx(res, (uint)res.Length, true, 0x30000, size, size, 0);
    }

    /* ---------- Menu ---------- */
    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [LibraryImport("user32.dll")] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostMessage(nint hwnd, uint msg, nint w, nint l);

    /// <summary>Menu de Windows à cet endroit ; renvoie la position du choix, ou -1. Un texte vide est un trait.</summary>
    public static int PopupMenu(nint hwnd, int x, int y, IReadOnlyList<(string Text, bool Enabled)> entries)
    {
        var menu = CreatePopupMenu();
        try
        {
            for (var i = 0; i < entries.Count; i++)
            {
                var (text, enabled) = entries[i];
                if (text.Length == 0) AppendMenu(menu, 0x800, 0, null);
                else AppendMenu(menu, enabled ? 0u : 1u, (nuint)(i + 1), text.Replace("&", "&&", StringComparison.Ordinal));
            }
            SetForegroundWindow(hwnd); // sans cela, un clic ailleurs ne referme pas le menu
            var picked = TrackPopupMenuEx(menu, 0x100 | 0x80 | 0x20, x, y, hwnd, 0); // TPM_RETURNCMD | TPM_NONOTIFY | TPM_BOTTOMALIGN
            PostMessage(hwnd, 0, 0, 0);
            return picked - 1;
        }
        finally { DestroyMenu(menu); }
    }

    /* ---------- Fenêtre de la pilule ---------- */
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetCursorPos(out Point p);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint hwnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint hwnd, uint attribute, in uint value, int size);
    [LibraryImport("dwmapi.dll")] private static partial int DwmExtendFrameIntoClientArea(nint hwnd, in Rect margins);
    [LibraryImport("dwmapi.dll")] private static partial int DwmEnableBlurBehindWindow(nint hwnd, in BlurBehind blur);
    [LibraryImport("gdi32.dll")] private static partial nint CreateRectRgn(int l, int t, int r, int b);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint o);
    [LibraryImport("gdi32.dll")] private static partial nint GetStockObject(int i);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetClientRect(nint hwnd, out Rect r);
    [LibraryImport("user32.dll")] private static partial int FillRect(nint dc, in Rect r, nint brush);

    [StructLayout(LayoutKind.Sequential)]
    private struct BlurBehind { public uint Flags; public int Enable; public nint Region; public int Transition; }

    /// <summary>Avec <paramref name="on"/>, un clic dans la fenêtre laisse le clavier à l'application d'à côté.</summary>
    public static void KeepKeyboardElsewhere(nint hwnd, bool on)
    {
        const int exStyle = -20; const nint noActivate = 0x08000000;
        var now = GetWindowLongPtr(hwnd, exStyle);
        var next = on ? now | noActivate : now & ~noActivate;
        if (next != now) SetWindowLongPtr(hwnd, exStyle, next);
    }

    /// <summary>Ni cadre, ni ombre rectangulaire, ni fond : seule la pilule dessinée se voit.</summary>
    public static void ClearWindow(nint hwnd)
    {
        _ = DwmSetWindowAttribute(hwnd, 33, 1, 4);          // coins : ne pas arrondir
        _ = DwmSetWindowAttribute(hwnd, 34, 0xFFFFFFFE, 4); // contour : aucun
        _ = DwmExtendFrameIntoClientArea(hwnd, default);
        var region = CreateRectRgn(-2, -2, -1, -1);
        _ = DwmEnableBlurBehindWindow(hwnd, new BlurBehind { Flags = 3, Enable = 1, Region = region });
        DeleteObject(region);
        // Les bordures classiques restent même sans barre de titre ; le dernier appel fait recalculer le cadre.
        const nint borders = 0xC00000 | 0x40000, edges = 0x1 | 0x100 | 0x200; // WS_CAPTION, WS_THICKFRAME ; bords étendus
        SetWindowLongPtr(hwnd, -16, GetWindowLongPtr(hwnd, -16) & ~borders);
        SetWindowLongPtr(hwnd, -20, GetWindowLongPtr(hwnd, -20) & ~edges);
        SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x37); // sans bouger ni activer, SWP_FRAMECHANGED
    }

    /// <summary>Fond noir, que Windows rend transparent dans une fenêtre passée par <see cref="ClearWindow"/>.</summary>
    public static void EraseClear(nint hwnd, nint dc) { if (GetClientRect(hwnd, out var r)) _ = FillRect(dc, r, GetStockObject(4)); }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueueOptions { public int Size, ThreadType, Apartment; }

    [DllImport("coremessaging.dll")]
    private static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);

    private static nint _queue;

    /// <summary>Windows.UI.Composition a besoin de la file de messages de Windows, en plus de celle du Windows App SDK.</summary>
    public static void EnsureSystemQueue()
    {
        if (_queue != 0 || Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(new QueueOptions { Size = 12, ThreadType = 2 }, out _queue));
    }
}
