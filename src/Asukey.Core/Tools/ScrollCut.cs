namespace Asukey.Core.Tools;

/// <summary>
/// Où arrêter une zone qui défile pour ne pas couper une ligne en deux au-dessus du pied d'une boîte (1.0.1).
/// Le calcul est ici, sans interface, pour être testé.
/// </summary>
public static class ScrollCut
{
    /// <summary>Ce qu'on accepte de perdre : une ligne, avec son titre. Au-delà, mieux vaut une ligne coupée qu'une zone minuscule.</summary>
    public const double MaxLoss = 96;

    /// <summary>Hauteur en dessous de laquelle on ne raccourcit plus rien.</summary>
    public const double MinHeight = 160;

    /// <summary>Une ligne à l'écran : son haut et son bas depuis le haut de la zone, et si c'est un titre de groupe.</summary>
    public readonly record struct Row(double Top, double Bottom, bool Heading = false);

    /// <summary>
    /// Hauteur à donner à la zone, ou null pour la laisser entière. <paramref name="rows"/> va de haut en bas.
    /// Un titre resté seul juste au-dessus de la coupe part avec les lignes qu'il annonce.
    /// </summary>
    public static double? At(double view, IReadOnlyList<Row> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Bottom <= view + 1) continue;
            var cut = Math.Min(row.Top, view);
            if (i > 0 && rows[i - 1].Heading) cut = rows[i - 1].Top;
            return cut < view - 1 && view - cut <= MaxLoss && cut >= MinHeight ? cut : null;
        }
        return null;
    }
}
