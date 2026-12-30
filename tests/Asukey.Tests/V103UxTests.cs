using Asukey.Core.Security;
using Asukey.Core.Settings;

namespace Asukey.Tests;

/// <summary>1.0.1 : sept corrections d'usage après la revue, Suki restant hors de cette version.</summary>
public static class V103UxTests
{
    [Test("Suki reste hors de cette version")]
    public static void SukiStaysOut()
    {
        Assert.False(AppSettings.SukiAvailable, "SukiAvailable reste faux");
        Assert.False(new AppSettings().HasSuki, "aucun visage");
    }

    [Test("Liste : un mot court à côté du point, jamais un secret")]
    public static void ListWords()
    {
        Assert.Equal("Fuite", ListIssues.Word(["breached"]));
        Assert.Equal("Faible", ListIssues.Word(["weak"]));
        Assert.Equal("Réutilisé", ListIssues.Word(["reused"]));
        Assert.Equal("À corriger", ListIssues.Word(["old"]));
        Assert.Equal("À corriger", ListIssues.Word(["breached", "weak"]));
        Assert.Equal(null, ListIssues.Word(["twofa"]));
        Assert.Equal(null, ListIssues.Word([]));
        Assert.False(ListIssues.Word(["breached", "reused"])!.Contains("motdepasse", StringComparison.OrdinalIgnoreCase), "aucun secret");
    }

    [Test("Accueil : le conseil navigateur revient une fois si le premier remplissage n'a pas eu lieu")]
    public static void BrowserTipReturnsOnce()
    {
        var home = new HomeLayout();
        Assert.True(home.ShowBrowserTip(unpaired: true, firstFill: false), "visible tant que rien n'est associé");
        Assert.False(home.ShowBrowserTip(unpaired: false, firstFill: false), "associé : plus de conseil");
        home.CloseBrowserTip();
        Assert.True(home.TipClosed && !home.TipReturned, "fermé une première fois");
        Assert.True(home.ShowBrowserTip(unpaired: true, firstFill: false), "revient une fois");
        home.NoteBrowserTipShown();
        Assert.True(home.TipReturned, "le retour est noté");
        Assert.True(home.ShowBrowserTip(unpaired: true, firstFill: false), "revenu : il reste jusqu'à sa fermeture");
        home.CloseBrowserTip();
        Assert.False(home.ShowBrowserTip(unpaired: true, firstFill: false), "refermé : il ne revient plus");

        var filled = new HomeLayout();
        filled.CloseBrowserTip();
        Assert.False(filled.ShowBrowserTip(unpaired: true, firstFill: true), "déjà rempli : pas de retour");
    }

    [Test("Interface Windows : les sept corrections sont dans le code, sans secret sur l'accueil ni le verrouillage")]
    public static void WindowsSources()
    {
        if (!Sources(out var read)) return;

        var home = read("src/Asukey.App/Views/HomeView.cs");
        Assert.True(home.Contains("Installer ou associer", StringComparison.Ordinal), "action navigateur sur l'accueil");
        Assert.True(home.Contains("ShowBrowserTip", StringComparison.Ordinal), "le conseil peut revenir");
        Assert.True(home.Contains("mots de passe à changer", StringComparison.Ordinal), "nombre de mots de passe à changer");
        Assert.True(home.Contains("watchtower", StringComparison.Ordinal), "Voir mène à la Sentinelle");
        var change = home[home.IndexOf("private Grid? ChangeLine", StringComparison.Ordinal)..home.IndexOf("private async Task ConnectAsync", StringComparison.Ordinal)];
        Assert.False(change.Contains(".Title", StringComparison.Ordinal), "pas de titre de fiche en difficulté");
        Assert.True(home.Contains("secret && !totp ? \"••••••••••\"", StringComparison.Ordinal), "mot de passe épinglé masqué");

        var onboard = read("src/Asukey.App/Views/OnboardingView.cs");
        Assert.True(onboard.Contains("Installer ou associer l'extension", StringComparison.Ordinal), "action à la fin du premier démarrage");
        Assert.False(onboard.Contains("SukiAvailable = true", StringComparison.Ordinal), "Suki ne revient pas au premier démarrage");

        var list = read("src/Asukey.App/Views/ItemList.cs");
        Assert.True(list.Contains("ListIssues.Word", StringComparison.Ordinal), "mot à côté du point");
        Assert.True(list.Contains("NameRow", StringComparison.Ordinal), "lecteur d'écran");
        Assert.False(list.Contains("password", StringComparison.OrdinalIgnoreCase) && list.Contains("Field(\"password\")", StringComparison.Ordinal), "pas de mot de passe dans la liste");

        var detail = read("src/Asukey.App/Views/ItemDetail.cs");
        Assert.True(detail.Contains("keepCopy", StringComparison.Ordinal), "Copier peut rester visible");
        Assert.True(detail.Contains("d.Key is \"username\" or \"email\" or \"password\"", StringComparison.Ordinal), "identifiant et mot de passe");
        Assert.True(detail.Contains("keepCopy: _it.Category == Categories.Login", StringComparison.Ordinal), "code 2FA");
        Assert.True(detail.Contains("Révéler", StringComparison.Ordinal), "l'œil révèle encore");

        var locked = read("src/Asukey.App/Views/LockView.cs");
        Assert.True(locked.Contains("Entrée lance Windows Hello.", StringComparison.Ordinal), "Entrée est dite");
        Assert.True(locked.Contains("_hello.Focus(FocusState.Programmatic)", StringComparison.Ordinal), "Hello est le premier geste après un verrouillage");
        Assert.True(locked.Contains("if (!afterLock) { _ = HelloAsync(); return; }", StringComparison.Ordinal), "Hello ne se relance pas tout seul après un verrouillage manuel");
        Assert.False(locked.Contains("Session.Items", StringComparison.Ordinal), "aucun élément sur l'écran de verrouillage");

        var narrow = read("src/Asukey.App/Views/ShellView.Narrow.cs");
        Assert.True(narrow.Contains("Dest(\"home\"", StringComparison.Ordinal) && narrow.Contains("Dest(\"all\"", StringComparison.Ordinal) && narrow.Contains("Dest(\"watchtower\"", StringComparison.Ordinal), "Accueil, liste, Sentinelle");
        Assert.True(narrow.Contains("ShowNarrowList", StringComparison.Ordinal) && narrow.Contains("VirtualKey.Escape", StringComparison.Ordinal), "retour liste et Échap");

        var settings = read("src/Asukey.App/Views/SettingsView.cs");
        Assert.True(settings.Contains("Retour au coffre", StringComparison.Ordinal), "retour au coffre");
        Assert.True(settings.Contains("[\"Sécurité\", \"Confidentialité\", \"Accès d'urgence\"]", StringComparison.Ordinal), "Sécurité d'abord");
        Assert.True(settings.Contains("[\"Navigateur\", \"Clés d'accès\"]", StringComparison.Ordinal), "Navigateur ensuite");
        Assert.True(settings.Contains("[\"Synchronisation\", \"Sauvegardes\", \"Importer et exporter\"]", StringComparison.Ordinal), "Données");
        Assert.True(settings.Contains("[\"Générateur\", \"Apparence\", \"À propos\"]", StringComparison.Ordinal), "Préférences");
        Assert.True(settings.Contains("[\"Mode voyage\", \"Clés SSH\", \"Journal d'activité\"]", StringComparison.Ordinal), "voyage, SSH et journal plus bas");
        Assert.True(settings.Contains("Confirme ton mot de passe maître", StringComparison.Ordinal), "l'export redemande le mot de passe maître");

        var shell = read("src/Asukey.App/Views/ShellView.Menus.cs");
        Assert.True(shell.Contains("LeaveSettings", StringComparison.Ordinal), "sortie des réglages");
        Assert.True(read("src/Asukey.App/Views/ShellView.cs").Contains("ShowSettings", StringComparison.Ordinal), "Ctrl+, ouvre toujours les Réglages");

        var suki = read("src/Asukey.Core/Settings/AppSettings.cs");
        Assert.True(suki.Contains("SukiAvailable = false", StringComparison.Ordinal), "Suki reste désactivée");
        Assert.False(read("src/Asukey.App/Views/LockView.cs").Contains("SukiFace", StringComparison.Ordinal), "pas de visage au verrouillage");
        Assert.False(read("extension/autofill.js").Contains("SukiFace", StringComparison.Ordinal), "pas de visage dans l'extension");
    }

    [Test("Premier remplissage : noté sans enregistrer de secret")]
    public static void FirstFillFlag()
    {
        if (!Sources(out var read)) return;
        var bridge = read("src/Asukey.Core/Bridge/BridgeServer.cs");
        Assert.True(bridge.Contains("NoteFirstFill()", StringComparison.Ordinal), "le pont note le premier remplissage");
        Assert.True(bridge.Contains("FirstBrowserFill = true", StringComparison.Ordinal), "drapeau seulement");
        Assert.False(bridge.Contains("FirstBrowserFill = it.Field", StringComparison.Ordinal), "aucun secret dans le drapeau");
        var fill = bridge[bridge.IndexOf("private JsonObject LoginFill", StringComparison.Ordinal)..bridge.IndexOf("private JsonObject LoginMatch", StringComparison.Ordinal)];
        Assert.True(fill.Contains("ORIGIN_MISMATCH", StringComparison.Ordinal), "pas de remplissage hors du site");
        Assert.True(fill.Contains("NoteFirstFill", StringComparison.Ordinal), "après un remplissage demandé");
    }

    private static string? SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    private static bool Sources(out Func<string, string> read)
    {
        var root = SourceRoot();
        read = rel => File.ReadAllText(Path.Combine(root!, rel));
        if (root == null) Console.WriteLine("     (ignoré : sources absentes)");
        return root != null;
    }
}
