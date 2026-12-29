namespace Asukey.Core.Mascot;

/// <summary>
/// Suki en tout petit, pour la zone de notification de Windows (1.0.1) : la serrure et ses deux yeux en
/// creux, ouverts quand le coffre l'est, fermés sinon. Dessinée point par point à la taille demandée (16 à 48 px), pour
/// rester nette à toutes les échelles d'affichage.
/// </summary>
public static class SukiMark
{
    private const int Sub = 6; // 6 × 6 mesures par pixel

    /// <summary>Pixels BGRA (alpha non prémultiplié), de haut en bas, d'un carré de <paramref name="size"/> px.</summary>
    public static byte[] Draw(int size, bool awake, byte red, byte green, byte blue)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 8);
        var px = new byte[size * size * 4];
        // Dessin sur une grille de 32, yeux plus écartés que sur la vraie Suki pour se voir à 16 px.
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
        // Tête ronde, puis le corps penché, séparé d'elle par un filet.
        var head = Far(x, y, 16, 10.5);
        var body = head >= 12.2 && y is >= 15 and <= 32 && x >= 11.5 - (y - 17) * 0.13 && x <= 20.5 + (y - 17) * 0.42;
        if (head > 10.5 && !body) return false;
        // Éveillée : deux pastilles debout en creux. Endormie : deux traits.
        return awake ? ToSegment(x, y, 12, 9.1, 12, 11.9) > 1.6 && ToSegment(x, y, 20, 9.1, 20, 11.9) > 1.6
            : ToSegment(x, y, 10.6, 11.4, 13, 11.4) > 1.1 && ToSegment(x, y, 19, 11.4, 21.4, 11.4) > 1.1;
    }

    private static double Far(double x, double y, double cx, double cy) => Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));

    private static double ToSegment(double x, double y, double ax, double ay, double bx, double by)
    {
        double dx = bx - ax, dy = by - ay;
        var t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0, 1);
        return Math.Sqrt(Math.Pow(x - ax - t * dx, 2) + Math.Pow(y - ay - t * dy, 2));
    }
}
