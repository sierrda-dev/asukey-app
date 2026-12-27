using Windows.UI.StartScreen;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// Clic droit sur asukey dans la barre des tâches ou le menu Démarrer (1.0.1) : demander à Suki, générer un mot de passe,
/// verrouiller. Aucun nom de fiche n'est donné à Windows, et aucune de ces actions ne sort un secret du coffre : une autre
/// application pourrait aussi les lancer.
/// </summary>
internal static class TaskbarJumps
{
    public const string Ask = "--suki", Generate = "--generer", Lock = "--verrouiller";

    /// <summary>L'action demandée par cette ligne de commande, ou null.</summary>
    public static string? Find(string? commandLine) =>
        commandLine?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim('"')).FirstOrDefault(a => a is Ask or Generate or Lock);

    public static async Task RefreshAsync(bool suki)
    {
        if (!Updates.IsPackaged) return; // Windows ne le permet qu'à l'app installée
        try
        {
            if (!JumpList.IsSupported()) return;
            var list = await JumpList.LoadCurrentAsync();
            list.Items.Clear();
            list.Items.Add(JumpListItem.CreateWithArguments(Ask, suki ? T("Demander à Suki") : T("Demander quelque chose")));
            list.Items.Add(JumpListItem.CreateWithArguments(Generate, T("Générer un mot de passe")));
            list.Items.Add(JumpListItem.CreateWithArguments(Lock, T("Verrouiller asukey")));
            await list.SaveAsync();
        }
        catch (Exception e) { Diagnostics.Log("Barre des tâches : " + e.Message); }
    }
}
