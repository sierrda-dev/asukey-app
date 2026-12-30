using System.Runtime.InteropServices;

namespace Asukey.App.Services;

/// <summary>Pixels de l'écran (1.0.1) : lecture d'un QR code 2FA, à la demande, et captures de contrôle.</summary>
internal static partial class Native
{
    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleBitmap(nint dc, int w, int h);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint o);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint op);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint dc, nint bmp, uint start, uint lines, [Out] byte[] bits, [In, Out] int[] info, uint usage);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);

    /// <summary>Tous les écrans réunis (SM_XVIRTUALSCREEN…), en pixels réels.</summary>
    public static (int X, int Y, int Width, int Height) AllScreens() => (GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

    /// <summary>Pixels BGRA d'une partie de l'écran, de haut en bas ; vide si Windows refuse (session distante coupée, mémoire).</summary>
    public static byte[] ScreenPixels(int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0 || (long)w * h * 4 > int.MaxValue) return [];
        nint screen = GetDC(0), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        try
        {
            if (screen == 0 || dc == 0 || bmp == 0) return [];
            var old = SelectObject(dc, bmp);
            var ok = BitBlt(dc, 0, 0, w, h, screen, x, y, 0x40CC0020); // SRCCOPY | CAPTUREBLT
            SelectObject(dc, old);
            if (!ok) return [];
            var bits = new byte[w * h * 4];
            // BITMAPINFOHEADER, 32 bits, de haut en bas
            return GetDIBits(dc, bmp, 0, (uint)h, bits, [40, w, -h, 1 | (32 << 16), 0, 0, 0, 0, 0, 0], 0) == h ? bits : [];
        }
        finally
        {
            if (bmp != 0) DeleteObject(bmp);
            if (dc != 0) DeleteDC(dc);
            if (screen != 0) _ = ReleaseDC(0, screen);
        }
    }
}
