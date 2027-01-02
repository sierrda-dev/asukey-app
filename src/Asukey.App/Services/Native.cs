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
    public static (uint Mods, uint Vk)? ParseHotKey(string text) =>
        Asukey.Core.Tools.HotKeyText.Parse(text) is { } k ? (k.Mods | MOD_NOREPEAT, k.Vk) : null;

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

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint hWndNewOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int vKey);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint hMem);

    private const uint InputKeyboard = 1, KeyUp = 0x2, KeyUnicode = 0x4, CfUnicodeText = 13;

    /// <summary>Efface le presse-papiers de façon synchrone s'il contient encore exactement <paramref name="expected"/>.</summary>
    public static bool ClearClipboardIfEquals(nint hwnd, string expected)
    {
        for (var i = 0; i < 4; i++)
        {
            if (OpenClipboard(hwnd))
            {
                try
                {
                    var handle = GetClipboardData(CfUnicodeText);
                    if (handle == 0) return false;
                    var ptr = GlobalLock(handle);
                    if (ptr == 0) return false;
                    string? current;
                    try { current = Marshal.PtrToStringUni(ptr); }
                    finally { GlobalUnlock(handle); }
                    if (string.Equals(current, expected, StringComparison.Ordinal))
                        return EmptyClipboard();
                    return false;
                }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(25);
        }
        return false;
    }

    /// <summary>Tape un texte (caractères Unicode, « \t » = touche Tab, « \n » = Entrée) dans la fenêtre active.</summary>
    public static bool TypeText(string text)
    {
        var list = new List<Input>();
        // Relâche les modificateurs physiques (ex. Ctrl+Maj après le raccourci d'appel) pour éviter les collisions.
        foreach (var mod in new ushort[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
        {
            if ((GetAsyncKeyState(mod) & 0x8000) != 0)
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Vk = mod, Flags = KeyUp } } });
        }
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is '\t' or '\n')
            {
                var vk = (ushort)(ch == '\t' ? 0x09 : 0x0D);
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Vk = vk } } });
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Vk = vk, Flags = KeyUp } } });
                continue;
            }
            if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                var low = text[++i];
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Scan = ch, Flags = KeyUnicode } } });
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Scan = low, Flags = KeyUnicode } } });
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Scan = ch, Flags = KeyUnicode | KeyUp } } });
                list.Add(new Input { Type = InputKeyboard, U = new InputUnion { Key = new KeybdInput { Scan = low, Flags = KeyUnicode | KeyUp } } });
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
