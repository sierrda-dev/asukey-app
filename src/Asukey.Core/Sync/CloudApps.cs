namespace Asukey.Core.Sync;

/// <summary>
/// Applications asukey inscrites chez les services cloud (docs/CLOUD.md). Ce fichier est public et ne contient aucun
/// identifiant (0.2.0) : les valeurs viennent de CloudApps.Local.cs, fichier local de l'éditeur, jamais publié
/// (.gitignore) ni livré dans les archives. Sans lui (CI, contributeurs), tout compile et chaque service reste
/// « pas encore activé » dans Réglages › Synchronisation.
/// </summary>
public static partial class CloudApps
{
    private static readonly (string OneDrive, string GoogleId, string GoogleSecret) Ids = Read();

    // OneDrive : identifiant public (application de bureau, PKCE), pas de secret.
    public static string OneDriveClientId => Ids.OneDrive;
    // Google Drive : « Application de bureau », champ d'application drive.file.
    public static string GoogleClientId => Ids.GoogleId;
    public static string GoogleClientSecret => Ids.GoogleSecret;
    // Dropbox (0.3.1) : « App key » d'une application « Scoped access » › « App folder », PKCE, pas de secret.
    public static string DropboxAppKey { get; } = ReadDropbox();

    private static string ReadDropbox()
    {
        var key = "";
        LocalDropbox(ref key);
        return key;
    }

    /// <summary>
    /// Rempli par CloudApps.Dropbox.Local.cs (0.3.1), fichier local facultatif et à part : CloudApps.Local.cs n'est pas
    /// touché. Modèle complet : CloudApps.Dropbox.Local.cs.example, à copier sans « .example » puis à compléter.
    /// </summary>
    static partial void LocalDropbox(ref string dropbox);

    private static (string, string, string) Read()
    {
        string oneDrive = "", googleId = "", googleSecret = "";
        Local(ref oneDrive, ref googleId, ref googleSecret);
        return (oneDrive, googleId, googleSecret);
    }

    /// <summary>Rempli par CloudApps.Local.cs quand il existe ; sinon l'appel disparaît à la compilation.</summary>
    static partial void Local(ref string oneDrive, ref string googleId, ref string googleSecret);

    public static bool Configured(string provider) => provider switch
    {
        "onedrive" => OneDriveClientId.Length > 0,
        "gdrive" => GoogleClientId.Length > 0 && GoogleClientSecret.Length > 0,
        "dropbox" => DropboxAppKey.Length > 0,
        "webdav" => true, // ton propre serveur : rien à inscrire
        _ => false,
    };

    public static string Name(string provider) => provider switch { "onedrive" => "OneDrive", "gdrive" => "Google Drive", "dropbox" => "Dropbox", "webdav" => "WebDAV", _ => provider };

    /// <summary>Services à connexion directe, dans l'ordre d'affichage.</summary>
    public static readonly string[] Direct = ["onedrive", "gdrive", "dropbox", "webdav"];

    /// <summary>Connexion par le navigateur (OAuth) ; WebDAV se connecte avec une adresse, un identifiant et un mot de passe.</summary>
    public static bool UsesBrowser(string provider) => provider != "webdav";
}
