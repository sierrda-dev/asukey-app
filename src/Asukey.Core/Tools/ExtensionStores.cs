namespace Asukey.Core.Tools;

/// <summary>
/// Pages de l'extension asukey dans les boutiques des navigateurs (0.1.6.1). Tant qu'une adresse est vide, asukey
/// installe l'extension livrée avec l'application (mode développeur du navigateur). Une fois l'extension publiée
/// (docs/WEBSTORE.md), colle ici l'adresse de sa page : « Installer l'extension » ouvre alors la boutique, ce qui
/// évite le mode développeur et l'avertissement des navigateurs — et c'est ce qu'attend la certification du
/// Microsoft Store pour une application qui en dépend.
/// </summary>
public static class ExtensionStores
{
    public const string ChromeWebStore = "https://chromewebstore.google.com/detail/enifbmdemcmalcmdpbhpjjenhoaepmhc"; // publiée le 30 nov. 2026
    public const string EdgeAddons = "https://microsoftedge.microsoft.com/addons/detail/logfbppofeiooccdndjnipidfghlnnbp"; // publiée le 30 nov. 2026
    public const string FirefoxAddons = "https://addons.mozilla.org/firefox/addon/asukey-mots-de-passe/"; // publiée le 30 nov. 2026

    /// <summary>Page de la boutique pour ce navigateur (chrome, edge, brave, firefox), ou null si non publiée.</summary>
    public static Uri? For(string browserId)
    {
        var url = browserId switch
        {
            "chrome" or "brave" => ChromeWebStore,
            "edge" => EdgeAddons.Length > 0 ? EdgeAddons : ChromeWebStore, // Edge accepte aussi le Chrome Web Store
            "firefox" => FirefoxAddons,
            _ => "",
        };
        return url.Length > 0 && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u : null;
    }
}
