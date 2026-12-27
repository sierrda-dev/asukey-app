using System.Globalization;

namespace Asukey.Core.Vault;

/// <summary>Une couleur bien différente pour chaque coffre (1.0.1, comme sur Mac et iPhone : VaultColors.swift).</summary>
public static class VaultColors
{
    /// <summary>En dessous de cet écart, deux couleurs se confondent dans une petite pilule (deux bleus voisins).</summary>
    private const double Same = 0.06;

    public static bool LookSame(string a, string b) => Distance(a, b) < Same;

    /// <summary>La couleur de <paramref name="palette"/> la plus éloignée de celles déjà prises. Palette épuisée : elles reviennent dans l'ordre.</summary>
    public static string Distinct(IReadOnlyList<string> palette, IReadOnlyCollection<string> used)
    {
        if (palette.Count == 0) return VaultSession.ValidColor(null);
        if (used.Count == 0) return palette[0];
        var (best, gap) = (0, -1.0);
        for (var i = 0; i < palette.Count; i++)
        {
            var near = used.Min(u => Distance(palette[i], u));
            if (near > gap) (best, gap) = (i, near);
        }
        return gap >= Same ? palette[best] : palette[used.Count % palette.Count];
    }

    /// <summary>Écart perçu entre deux couleurs (Oklab) : 0 pour la même, environ 1 entre le noir et le blanc.</summary>
    public static double Distance(string a, string b)
    {
        var x = Oklab(a); var y = Oklab(b);
        return Math.Sqrt(Math.Pow(x.L - y.L, 2) + Math.Pow(x.A - y.A, 2) + Math.Pow(x.B - y.B, 2));
    }

    private static (double L, double A, double B) Oklab(string hex)
    {
        var v = uint.Parse(VaultSession.ValidColor(hex).AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        double Linear(int shift)
        {
            var c = ((v >> shift) & 0xff) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        double r = Linear(16), g = Linear(8), b = Linear(0);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }
}
