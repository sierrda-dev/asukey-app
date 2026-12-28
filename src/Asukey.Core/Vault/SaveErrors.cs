using static Asukey.Core.L10n.Strings;

namespace Asukey.Core.Vault;

/// <summary>Écriture refusée pour ne pas écraser un fichier illisible, étranger ou dans un autre état de Mode voyage.</summary>
public sealed class VaultWriteRefusedException(string code, string message, Exception? inner = null) : IOException(message, inner)
{
    public string Code { get; } = code;
}

/// <summary>Erreurs d'écriture dites en clair (1.0.1), au lieu du texte technique de Windows.</summary>
public static class SaveErrors
{
    /// <summary>Le fichier du coffre n'a pas pu être lu ou écrit : disque plein, accès refusé, fichier pris, dossier absent.</summary>
    public static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Exception, object> Reverted = [];

    /// <summary>La modification a été annulée en mémoire : elle n'attend pas de nouvel essai.</summary>
    internal static void MarkReverted(Exception e) => Reverted.AddOrUpdate(e, e);

    public static bool WasReverted(Exception e) => Reverted.TryGetValue(e, out _);

    public static string Explain(Exception e) => e switch
    {
        VaultWriteRefusedException r => T(r.Message),
        UnauthorizedAccessException => T("Windows refuse l'accès au fichier. Vérifie qu'il n'est pas en lecture seule et que ton antivirus autorise asukey."),
        DirectoryNotFoundException or DriveNotFoundException => T("Le dossier du coffre est introuvable. Rebranche le disque ou vérifie ton dossier synchronisé."),
        // Codes de Windows : disque plein (39, 112), fichier pris par une autre application (32, 33).
        IOException { HResult: unchecked((int)0x80070027) or unchecked((int)0x80070070) } => T("Il n'y a plus de place sur le disque."),
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => T("Le fichier est utilisé par une autre application."),
        _ => e.Message,
    };
}
