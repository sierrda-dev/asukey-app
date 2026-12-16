using System.Runtime.InteropServices;

namespace Asukey.App.Services;

/// <summary>Appels Win32 : exclusion des captures d'écran, raccourci global, verrouillage de session, inactivité.</summary>
internal static partial class Native
{
    public const uint WDA_NONE = 0x0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    public const int WM_HOTKEY = 0x0312, WM_WTSSESSION_CHANGE = 0x02B1;
    public const int WTS_SESSION_LOCK = 0x7;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    /// <summary>Couleur du contour de la fenêtre (Windows 11) : 0xBBGGRR, ou DWMWA_COLOR_DEFAULT.</summary>
    public const int DWMWA_BORDER_COLOR = 34;
    public const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref uint value, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hwnd, int id);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LASTINPUTINFO info);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSRegisterSessionNotification(nint hwnd, uint flags);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool WTSUnRegisterSessionNotification(nint hwnd);

    public delegate nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint refData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    public static extern nint DefSubclassProc(nint hwnd, uint msg, nint wParam, nint lParam);

    /// <summary>Temps écoulé depuis la dernière saisie clavier/souris (toute la session Windows).</summary>
    public static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    /// <summary>Analyse « Ctrl+Shift+Space » en modificateurs + touche virtuelle.</summary>
    public static (uint Mods, uint Vk)? ParseHotKey(string text)
    {
        uint mods = MOD_NOREPEAT, vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL": case "CONTROL": mods |= MOD_CONTROL; break;
                case "SHIFT": case "MAJ": mods |= MOD_SHIFT; break;
                case "ALT": mods |= MOD_ALT; break;
                case "WIN": mods |= MOD_WIN; break;
                case "SPACE": case "ESPACE": vk = 0x20; break;
                case var k when k.Length == 1 && char.IsAsciiLetterOrDigit(k[0]): vk = k[0]; break;
                default: return null;
            }
        }
        return vk == 0 || mods == MOD_NOREPEAT ? null : (mods, vk);
    }

    /* ---------- Saisie automatique dans l'application précédente (0.0.9) ---------- */
    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    /// <summary>Arrêt immédiat du processus (garde-fou du lancement de contrôle, 0.2.0).</summary>
    [LibraryImport("kernel32.dll")]
    public static partial void ExitProcess(uint code);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int Dx, Dy; public uint Data, Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeybdInput Key; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputUnion U; }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    private const uint InputKeyboard = 1, KeyUp = 0x2, KeyUnicode = 0x4;

    /// <summary>Tape un texte (caractères Unicode, « \t » = touche Tab, « \n » = Entrée) dans la fenêtre active.</summary>
    public static bool TypeText(string text)
    {
        var list = new List<Input>();
        foreach (var ch in text)
        {
            if (ch is '\t' or '\n')
            {
                var vk = (ushort)(ch == '\t' ? 0x09 : 0x0D);
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Vk = vk } } });
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Vk = vk, Flags = KeyUp } } });
                continue;
            }
            list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Scan = ch, Flags = KeyUnicode } } });
            list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Scan = ch, Flags = KeyUnicode | KeyUp } } });
        }
        var arr = list.ToArray();
        var sent = SendInput((uint)arr.Length, arr, Marshal.SizeOf<Input>());
        Array.Clear(arr);
        return sent == arr.Length;
    }
}
