namespace Asukey.Droid.UI;

/// <summary>Passage en mémoire process vers l'éditeur (évite les extras Intent pour les secrets).</summary>
static class EditHandoff
{
    static string? password;

    public static void SetPassword(string? value) => password = value;

    public static string? TakePassword()
    {
        var p = password;
        password = null;
        return p;
    }
}
