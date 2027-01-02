using Asukey.Core.Model;

namespace Asukey.Core.Bridge;

/// <summary>
/// Correspondance entre une application de bureau Windows au premier plan et un élément du coffre :
/// reconnaît les adresses « app://nom.exe » et les logiciels de bureau courants pour proposer un remplissage ciblé.
/// </summary>
public static class AppMatch
{
    private static readonly HashSet<string> GenericProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "cmd", "powershell", "pwsh", "conhost", "wt", "windowsterminal",
        "svchost", "taskmgr", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
        "applicationframehost", "systemsettings", "lockapp",
        "chrome", "chromium", "msedge", "msedgewebview2", "iexplore", "firefox", "librewolf", "waterfox", "zen", "floorp", "palemoon", "tor",
        "brave", "opera", "opera_gx", "vivaldi", "arc", "dia", "comet", "thorium", "duckduckgo", "maxthon", "yandex", "browser",
        // Outils généraux dont le nom est un mot courant (« Code de la porte ») ou un simple moteur d'exécution.
        "code", "notepad", "notepad++", "java", "javaw", "python", "pythonw", "node", "electron", "word", "winword", "excel", "powerpnt",
        "asukey", "coffre",
    };

    /// <summary>Logiciels qui ouvrent plusieurs serveurs : le titre de leur fenêtre dit lequel. Ailleurs, n'importe quelle page,
    /// discussion ou fichier peut porter le nom d'une banque : le titre ne prouve rien.</summary>
    private static readonly HashSet<string> RemoteClients = new(StringComparer.OrdinalIgnoreCase) { "mstsc", "putty", "winscp", "filezilla" };

    private static readonly Dictionary<string, string[]> KnownAppAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mstsc"] = ["mstsc", "rdp", "remote desktop", "bureau a distance", "connexion bureau"],
        ["putty"] = ["putty"],
        ["winscp"] = ["winscp"],
        ["filezilla"] = ["filezilla"],
        ["openvpn-gui"] = ["openvpn"],
        ["openvpn"] = ["openvpn"],
        ["wireguard"] = ["wireguard"],
        ["tailscale-ipn"] = ["tailscale"],
        ["anydesk"] = ["anydesk"],
        ["teamviewer"] = ["teamviewer"],
        ["steam"] = ["steam"],
        ["epicgameslauncher"] = ["epic games", "epicgames"],
        ["battle.net"] = ["battle.net", "blizzard"],
        ["ubisoftconnect"] = ["ubisoft"],
        ["ea desktop"] = ["ea app", "electronic arts"],
        ["eadesktop"] = ["ea app", "electronic arts"],
        ["discord"] = ["discord"],
        ["slack"] = ["slack"],
        ["spotify"] = ["spotify"],
        ["dbeaver"] = ["dbeaver"],
        ["heidisql"] = ["heidisql"],
        ["pgadmin4"] = ["pgadmin"],
        ["postman"] = ["postman"],
        ["insomnia"] = ["insomnia"],
        ["obs64"] = ["obs"],
        ["outlook"] = ["outlook"],
        ["olk"] = ["outlook"],
        ["thunderbird"] = ["thunderbird"],
        ["notion"] = ["notion"],
        ["obsidian"] = ["obsidian"],
        ["figma"] = ["figma"],
        ["linear"] = ["linear"],
        ["1password"] = ["1password"],
    };

    /// <summary>Nom de processus normalisé sans extension .exe ni chemin, en minuscules.</summary>
    public static string NormalizeProcess(string? exeOrName)
    {
        if (string.IsNullOrWhiteSpace(exeOrName)) return "";
        var name = Path.GetFileName(exeOrName.Trim());
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return ItemSearch.Fold(name).Trim();
    }

    /// <summary>Nom lisible de l'application pour l'interface (« mstsc » → « Bureau à distance » ou nom du processus).</summary>
    public static string DisplayName(string? exeOrName, string? windowTitle = null)
    {
        var proc = NormalizeProcess(exeOrName);
        if (proc.Length == 0) return "";
        if (proc == "mstsc") return L10n.Strings.T("Bureau à distance");
        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            var title = windowTitle.Trim();
            if (title.Length <= 32) return title;
        }
        return char.ToUpperInvariant(proc[0]) + proc[1..];
    }

    /// <summary>Vrai si le processus est un vrai client bureau ciblable (hors shell Windows et navigateurs gérés par l'extension).</summary>
    public static bool IsTargetableProcess(string? exeOrName)
    {
        var p = NormalizeProcess(exeOrName);
        return p.Length >= 2 && !GenericProcesses.Contains(p);
    }

    /// <summary>Vrai si <paramref name="item"/> correspond au processus Windows <paramref name="exeOrName"/>.</summary>
    public static bool Matches(VaultItem item, string? exeOrName, string? windowTitle = null)
    {
        var proc = NormalizeProcess(exeOrName);
        if (proc.Length == 0) return false;

        // « app://nom.exe » est un choix de la personne : il vaut aussi pour une application trop générale pour être devinée.
        foreach (var rawUrl in UrlsOf(item))
            if (TryAppProcess(rawUrl, out var target) && target == proc) return true;

        if (!IsTargetableProcess(proc) || item.Category is not (Categories.Login or Categories.Password)) return false;

        var foldedTitle = ItemSearch.Fold(item.Title);
        if (KnownAppAliases.TryGetValue(proc, out var aliases))
        {
            foreach (var alias in aliases)
                if (ContainsToken(foldedTitle, alias)) return true;
        }

        if (proc.Length >= 3 && ContainsToken(foldedTitle, proc)) return true;

        // Accès à distance : le titre de la fenêtre contient celui de l'élément (ex. « Serveur OVH - Connexion Bureau à distance »).
        if (RemoteClients.Contains(proc) && !string.IsNullOrWhiteSpace(windowTitle) && foldedTitle.Length >= 4)
        {
            var foldedWin = ItemSearch.Fold(windowTitle);
            if (ContainsToken(foldedWin, foldedTitle)) return true;
        }

        return false;
    }

    private static IEnumerable<string> UrlsOf(VaultItem item)
    {
        if (item.Field("url") is { Length: > 0 } u) yield return u;
        foreach (var c in item.Custom)
            if (c.Type == "url" && c.Value.Length > 0) yield return c.Value;
    }

    public static bool TryAppProcess(string? url, out string processName)
    {
        processName = "";
        if (string.IsNullOrWhiteSpace(url)) return false;
        var s = url.Trim();
        if (!s.StartsWith("app://", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = s[6..].Trim().Trim('/');
        var cut = rest.IndexOfAny(['/', '?', '#']);
        if (cut >= 0) rest = rest[..cut];
        processName = NormalizeProcess(rest);
        return processName.Length > 0;
    }

    private static bool ContainsToken(string haystack, string needle)
    {
        if (haystack.Length == 0 || needle.Length == 0) return false;
        var idx = haystack.IndexOf(needle, StringComparison.Ordinal);
        while (idx >= 0)
        {
            var leftOk = idx == 0 || !char.IsLetterOrDigit(haystack[idx - 1]);
            var right = idx + needle.Length;
            var rightOk = right == haystack.Length || !char.IsLetterOrDigit(haystack[right]);
            if (leftOk && rightOk) return true;
            idx = haystack.IndexOf(needle, idx + 1, StringComparison.Ordinal);
        }
        return false;
    }
}
