using static Asukey.Core.L10n.Strings;

namespace Asukey.Core.Vault;

/// <summary>Erreurs d'écriture dites en clair (1.0.1), au lieu du texte technique de Windows.</summary>
public static class SaveErrors
{
    /// <summary>Le fichier du coffre n'a pas pu être lu ou écrit : disque plein, accès refusé, fichier pris, dossier absent.</summary>
    public static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException;

    public static string Explain(Exception e) => e switch
    {
        UnauthorizedAccessException => T("Windows refuse l'accès au fichier. Vérifie qu'il n'est pas en lecture seule et que ton antivirus autorise asukey."),
        DirectoryNotFoundException or DriveNotFoundException => T("Le dossier du coffre est introuvable. Rebranche le disque ou vérifie ton dossier synchronisé."),
        // Codes de Windows : disque plein (39, 112), fichier pris par une autre application (32, 33).
        IOException { HResult: unchecked((int)0x80070027) or unchecked((int)0x80070070) } => T("Il n'y a plus de place sur le disque."),
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => T("Le fichier est utilisé par une autre application."),
        _ => e.Message,
    };
}
