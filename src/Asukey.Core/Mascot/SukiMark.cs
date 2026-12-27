namespace Asukey.Core.Mascot;

/// <summary>
/// Suki en tout petit, pour la zone de notification de Windows (1.0.1) : une pilule pleine et ses deux yeux en creux,
/// ouverts quand le coffre l'est, fermés sinon. Dessinée point par point à la taille demandée (16 à 48 px), pour rester
/// nette à toutes les échelles d'affichage.
/// </summary>
public static class SukiMark
{
    private const int Sub = 6; // 6 × 6 mesures par pixel

    /// <summary>Pixels BGRA (alpha non prémultiplié), de haut en bas, d'un carré de <paramref name="size"/> px.</summary>
    public static byte[] Draw(int size, bool awake, byte red, byte green, byte blue)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);
        var px = new byte[size * size * 4];
        // Dessin sur une grille de 32 : pilule de 32 × 20, yeux plus grands que sur la vraie Suki pour se voir à 16 px.
        var unit = 32.0 / size;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var hits = 0;
                for (var sy = 0; sy < Sub; sy++)
                    for (var sx = 0; sx < Sub; sx++)
                        if (Inside((x + (sx + 0.5) / Sub) * unit, (y + (sy + 0.5) / Sub) * unit, awake)) hits++;
                var i = (y * size + x) * 4;
                px[i] = blue; px[i + 1] = green; px[i + 2] = red;
                px[i + 3] = (byte)(hits * 255 / (Sub * Sub));
            }
        return px;
    }

    private static bool Inside(double x, double y, bool awake)
    {
        if (ToSegment(x, y, 10, 16, 22, 16) > 10) return false; // la pilule
        return awake
            ? ToSegment(x, y, 11.5, 13.5, 11.5, 17.5) > 2 && ToSegment(x, y, 20.5, 13.5, 20.5, 17.5) > 2
            : ToLid(x, y, 11) > 1.3 && ToLid(x, y, 21) > 1.3;
    }

    private static double ToSegment(double x, double y, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay;
        var t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0, 1);
        return Math.Sqrt(Math.Pow(x - ax - t * dx, 2) + Math.Pow(y - ay - t * dy, 2));
    }

    /// <summary>Paupière baissée : deux petits traits en creux, comme un sourire.</summary>
    private static double ToLid(double x, double y, double cx) =>
        Math.Min(ToSegment(x, y, cx - 3, 15.5, cx, 17.2), ToSegment(x, y, cx, 17.2, cx + 3, 15.5));
}
