using System.Globalization;
using System.Text;
using Asukey.Core.L10n;

namespace Asukey.Core.Tools;

/// <summary>Kit d'urgence : PDF d'une page à imprimer, avec la clé de récupération et une case pour le mot de passe maître. Dans la langue d'asukey.</summary>
public static class EmergencyKit
{
    public static byte[] Pdf(string ownerName, string vaultPath, string recoveryCode, DateTime created, string? secretKey = null)
    {
        var pdf = new MiniPdf();
        var c = pdf.Content;
        var day = created.ToString(Strings.Language == "es" ? "d 'de' MMMM 'de' yyyy" : "d MMMM yyyy", Strings.Culture);
        // Bandeau
        c.Rect(0, 762, 595, 80, 0.10, 0.43, 0.96, fill: true);
        c.Text(48, 806, "Helvetica-Bold", 24, Strings.T("Kit d'urgence asukey"), 1, 1, 1);
        c.Text(48, 784, "Helvetica", 11, ownerName.Length > 0 ? Strings.T("Créé le {0} pour {1}", day, ownerName) : Strings.T("Créé le {0}", day), 1, 1, 1);

        var y = 730.0;
        foreach (var line in Wrap(Strings.T("Ce document te permet de retrouver l'accès à ton coffre si tu oublies ton mot de passe maître ou si ton ordinateur est perdu. Imprime-le, puis range-le en lieu sûr : coffre-fort, chez un proche de confiance ou un notaire. Ne le prends pas en photo et ne l'enregistre pas en clair sur un ordinateur."), 92))
        { c.Text(48, y, "Helvetica", 11, line); y -= 15; }

        y -= 14;
        Box(c, ref y, Strings.T("1. Emplacement du fichier du coffre"), 58);
        var py = y + 30;
        foreach (var line in Wrap(vaultPath, 80)) { c.Text(62, py, "Courier", 10, line); py -= 12; }

        Box(c, ref y, Strings.T("2. Mot de passe maître (à écrire à la main)"), 70);
        c.Line(62, y + 22, 533, y + 22, 0.6);

        Box(c, ref y, Strings.T("3. Clé de récupération"), 70);
        c.Text(62, y + 22, "Courier-Bold", 20, recoveryCode, 0.10, 0.43, 0.96);

        if (secretKey != null)
        {
            Box(c, ref y, Strings.T("4. Clé secrète (avec le mot de passe, sur un nouvel appareil)"), 50);
            c.Text(62, y + 50, "Courier-Bold", 15, secretKey, 0.10, 0.43, 0.96);
        }

        y -= 8;
        c.Text(48, y, "Helvetica-Bold", 12, Strings.T("Comment l'utiliser")); y -= 18;
        string[] steps =
        [
            Strings.T("Installe asukey, puis sur l'écran de déverrouillage choisis « Mot de passe oublié ? »."),
            Strings.T("Ouvre le fichier du coffre (sauvegarde ou copie synchronisée), puis saisis la clé de récupération."),
            Strings.T("Choisis un nouveau mot de passe maître. La clé de récupération reste valable ensuite."),
            .. (secretKey != null ? new[] { Strings.T("Sur un nouvel ordinateur, asukey demande aussi la clé secrète : saisis-la une fois, elle est ensuite mémorisée sur cet appareil.") } : []),
        ];
        for (var i = 0; i < steps.Length; i++)
        {
            var first = true;
            foreach (var line in Wrap(steps[i], 86)) { c.Text(48, y, "Helvetica", 11, (first ? $"{i + 1}. " : "    ") + line); first = false; y -= 15; }
        }
        y -= 10;
        c.Rect(48, y - 44, 499, 50, 1.0, 0.95, 0.85, fill: true);
        var wy = y - 14;
        foreach (var line in Wrap(Strings.T("Attention : toute personne qui possède cette clé et une copie du fichier du coffre peut l'ouvrir. Si ce document est perdu ou compromis, crée une nouvelle clé dans asukey (Réglages, Sécurité) : l'ancienne cessera de fonctionner."), 88))
        { c.Text(56, wy, "Helvetica", 10, line, 0.45, 0.30, 0.0); wy -= 13; }
        c.Text(48, 40, "Helvetica", 9, Strings.T("asukey, chiffrement AES-256-GCM et Argon2id. Ce document ne contient aucun mot de passe enregistré."), 0.45, 0.45, 0.5);
        return pdf.Build();
    }

    private static void Box(MiniPdf.ContentBuilder c, ref double y, string title, double h)
    {
        c.Text(48, y, "Helvetica-Bold", 12, title);
        c.Rect(48, y - h - 8, 499, h, 0.6, 0.6, 0.65, fill: false);
        y -= h + 8;
        y -= 22;
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new StringBuilder();
        foreach (var word in text.Split(' '))
        {
            if (line.Length + word.Length + 1 > width && line.Length > 0) { yield return line.ToString(); line.Clear(); }
            while (word.Length > width && line.Length == 0) { yield return word[..width]; break; }
            if (line.Length > 0) line.Append(' ');
            line.Append(word.Length > width ? word[width..] : word);
        }
        if (line.Length > 0) yield return line.ToString();
    }
}

/// <summary>Générateur PDF minimal (une page A4, polices standard en WinAnsi).</summary>
public sealed class MiniPdf
{
    public ContentBuilder Content { get; } = new();

    public sealed class ContentBuilder
    {
        internal readonly StringBuilder Sb = new();
        private static string F(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);

        public void Text(double x, double y, string font, double size, string text, double r = 0.1, double g = 0.1, double b = 0.12)
        {
            var key = font switch { "Helvetica-Bold" => "F2", "Courier" => "F3", "Courier-Bold" => "F4", _ => "F1" };
            Sb.Append(F(r)).Append(' ').Append(F(g)).Append(' ').Append(F(b)).Append(" rg BT /").Append(key).Append(' ').Append(F(size))
              .Append(" Tf ").Append(F(x)).Append(' ').Append(F(y)).Append(" Td (").Append(Escape(text)).Append(") Tj ET\n");
        }

        public void Rect(double x, double y, double w, double h, double r, double g, double b, bool fill)
        {
            Sb.Append(F(r)).Append(' ').Append(F(g)).Append(' ').Append(F(b)).Append(fill ? " rg " : " RG 0.8 w ")
              .Append(F(x)).Append(' ').Append(F(y)).Append(' ').Append(F(w)).Append(' ').Append(F(h)).Append(fill ? " re f\n" : " re S\n");
        }

        public void Line(double x1, double y1, double x2, double y2, double gray)
            => Sb.Append(F(gray)).Append(' ').Append(F(gray)).Append(' ').Append(F(gray)).Append(" RG 0.8 w ").Append(F(x1)).Append(' ').Append(F(y1)).Append(" m ").Append(F(x2)).Append(' ').Append(F(y2)).Append(" l S\n");

        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (var ch in s)
            {
                var b = WinAnsi(ch);
                if (b is (byte)'(' or (byte)')' or (byte)'\\') sb.Append('\\').Append((char)b);
                else if (b < 32 || b > 126) sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                else sb.Append((char)b);
            }
            return sb.ToString();
        }

        private static byte WinAnsi(char c) => c switch
        {
            '€' => 0x80, '‚' => 0x82, '„' => 0x84, '…' => 0x85, '‘' => 0x91, '’' => 0x92, '“' => 0x93, '”' => 0x94, '•' => 0x95, '–' => 0x96, '—' => 0x97,
            'œ' => 0x9C, 'Œ' => 0x8C, ' ' or ' ' => 0x20,
            _ => c < 256 ? (byte)c : (byte)'?',
        };
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    public byte[] Build()
    {
        var content = Encoding.Latin1.GetBytes(Content.Sb.ToString());
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R /F2 5 0 R /F3 6 0 R /F4 7 0 R >> >> /Contents 8 0 R >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"),
            Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier-Bold /Encoding /WinAnsiEncoding >>"),
            Concat(Encoding.ASCII.GetBytes($"<< /Length {content.Length} >>\nstream\n"), content, Encoding.ASCII.GetBytes("\nendstream")),
        };
        using var ms = new MemoryStream();
        void W(string s) => ms.Write(Encoding.ASCII.GetBytes(s));
        W("%PDF-1.4\n%âãÏÓ\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            W($"{i + 1} 0 obj\n"); ms.Write(objects[i]); W("\nendobj\n");
        }
        var xref = ms.Position;
        W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info << /Producer (asukey) /Title ({Strings.T("Kit d'urgence asukey")}) >> >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }
}
