namespace Asukey.Core.Tools;

/// <summary>Raccourci global écrit en toutes lettres (« Ctrl+Maj+Espace » ou « Ctrl+Shift+Space ») : lecture, forme gardée, affichage.</summary>
public static class HotKeyText
{
    // Valeurs de RegisterHotKey (Windows).
    public const uint Alt = 0x1, Control = 0x2, Shift = 0x4, Win = 0x8;

    /// <summary>Touches de contrôle et touche principale ; null si le texte n'est pas un raccourci utilisable.</summary>
    public static (uint Mods, uint Vk)? Parse(string text)
    {
        uint mods = 0, vk = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL": case "CONTROL": mods |= Control; break;
                case "SHIFT": case "MAJ": case "MAYÚS": case "MAYUS": mods |= Shift; break;
                case "ALT": mods |= Alt; break;
                case "WIN": mods |= Win; break;
                case "SPACE": case "ESPACE": case "ESPACIO": vk = 0x20; break;
                case var k when k.Length == 1 && char.IsAsciiLetterOrDigit(k[0]): vk = k[0]; break;
                default: return null;
            }
        }
        return vk == 0 || mods == 0 ? null : (mods, vk);
    }

    /// <summary>Forme gardée dans les réglages, la même quelle que soit la langue de la saisie ; null si ce n'est pas un raccourci.</summary>
    public static string? Normalize(string text)
    {
        if (Parse(text) is not { } k) return null;
        var parts = new List<string>();
        if ((k.Mods & Control) != 0) parts.Add("Ctrl");
        if ((k.Mods & Alt) != 0) parts.Add("Alt");
        if ((k.Mods & Shift) != 0) parts.Add("Shift");
        if ((k.Mods & Win) != 0) parts.Add("Win");
        parts.Add(k.Vk == 0x20 ? "Space" : ((char)k.Vk).ToString());
        return string.Join('+', parts);
    }

    /// <summary>Raccourci tel qu'on le lit sur le clavier : « Ctrl+Maj+Espace » en français, « Ctrl+Shift+Space » en anglais, « Ctrl+Mayús+Espacio » en espagnol.</summary>
    public static string Display(string text, string language)
    {
        var keys = Normalize(text) ?? text;
        return language switch
        {
            "en" => keys,
            "es" => keys.Replace("Shift", "Mayús", StringComparison.Ordinal).Replace("Space", "Espacio", StringComparison.Ordinal),
            _ => keys.Replace("Shift", "Maj", StringComparison.Ordinal).Replace("Space", "Espace", StringComparison.Ordinal),
        };
    }
}
