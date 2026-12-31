using Asukey.Core.Settings;

namespace Asukey.Tests;

/// <summary>1.0.1 : neuf défauts de design Windows, Suki restant hors de cette version.</summary>
public static class V104DesignTests
{
    [Test("Suki reste hors de cette version")]
    public static void SukiStaysOut()
    {
        Assert.False(AppSettings.SukiAvailable, "SukiAvailable reste faux");
        Assert.False(new AppSettings().HasSuki, "aucun visage");
    }

    [Test("Raccourci : la forme française reste le même geste")]
    public static void FrenchHotKeyForm()
    {
        // ParseHotKey vit dans l'app Windows ; on vérifie seulement que le cœur n'impose pas l'anglais à l'affichage.
        Assert.Equal("Ctrl+Shift+Space", new AppSettings().QuickAccessHotKey);
    }

    [Test("Interface Windows : les neuf corrections de design sont dans le code")]
    public static void WindowsSources()
    {
        if (!Sources(out var read)) return;

        var slim = read("src/Asukey.App/Views/SlimScroll.cs");
        Assert.True(slim.Contains("thumb.Opacity = 1", StringComparison.Ordinal), "barre fine visible dès le dépassement");
        Assert.False(slim.Contains("thumb.Opacity = 0", StringComparison.Ordinal), "plus d'opacité nulle hors survol");
        Assert.True(slim.Contains("EndAbovePartialLine", StringComparison.Ordinal), "pas de ligne tranchée au bas du défilement");

        var editor = read("src/Asukey.App/Views/ItemEditor.cs");
        Assert.True(editor.Contains("layout.MaxHeight = room", StringComparison.Ordinal), "éditeur borné au-dessus du pied");
        Assert.True(editor.Contains("scroll.MaxHeight", StringComparison.Ordinal), "zone de défilement recalée");
        Assert.True(editor.Contains("EndAbovePartialLine", StringComparison.Ordinal), "éditeur : ligne entière au-dessus du pied");
        Assert.True(read("src/Asukey.App/Views/Ui.cs").Contains("EndAbovePartialLine", StringComparison.Ordinal), "raccourcis : ligne entière au-dessus du pied");

        var ui = read("src/Asukey.App/Views/Ui.cs");
        Assert.True(ui.Contains("root.Size.Height - 220", StringComparison.Ordinal), "raccourcis : défilement au-dessus du pied");

        var shell = read("src/Asukey.App/Views/ShellView.cs");
        Assert.True(shell.Contains("FitListHead", StringComparison.Ordinal), "titre de liste entier");
        var menus = read("src/Asukey.App/Views/ShellView.Menus.cs");
        Assert.True(menus.Contains("FitListHead", StringComparison.Ordinal), "libellé du filtre raccourci si besoin");
        Assert.True(menus.Contains("ToolTipService.SetToolTip(_filterButton", StringComparison.Ordinal), "infobulle du filtre");

        var empty = read("src/Asukey.App/Views/ShellView.Empty.cs");
        Assert.True(empty.Contains("ShowEmptyListDetail", StringComparison.Ordinal), "liste vide : panneau dédié");
        Assert.True(empty.Contains("Aucun élément archivé", StringComparison.Ordinal), "archives vides");
        Assert.True(empty.Contains("_itemIds.Count == 0", StringComparison.Ordinal), "pas d'invitation si la liste est vide");

        var list = read("src/Asukey.App/Views/ItemList.cs");
        Assert.True(list.Contains("titleRow", StringComparison.Ordinal), "mot de problème sur la ligne du titre");
        Assert.True(list.Contains("ListIssues.Word", StringComparison.Ordinal), "le mot reste");

        var locked = read("src/Asukey.App/Views/LockView.cs");
        Assert.True(locked.Contains("TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center", StringComparison.Ordinal), "erreur et Verr. Maj centrées");

        var rows = read("src/Asukey.App/Views/ShellView.List.cs");
        Assert.True(rows.Contains("Theme.Muted", StringComparison.Ordinal), "icône de liste vide en texte secondaire");
        Assert.False(rows.Contains("40, Theme.Line2", StringComparison.Ordinal), "plus d'icône trop pâle");

        var theme = read("src/Asukey.App/Views/Theme.cs");
        Assert.True(theme.Contains("IdleBar", StringComparison.Ordinal), "traits inactifs plus visibles");
        Assert.True(theme.Contains("BlockIdle", StringComparison.Ordinal), "blocs restants distincts");
        Assert.True(read("src/Asukey.App/Views/ItemDetail.cs").Contains("Theme.IdleBar", StringComparison.Ordinal), "carte de connexion");
        Assert.True(read("src/Asukey.App/Views/OnboardingView.cs").Contains("Theme.IdleBar", StringComparison.Ordinal), "jauge du premier démarrage");
        Assert.True(read("src/Asukey.App/Views/WatchtowerView.cs").Contains("Theme.BlockIdle", StringComparison.Ordinal), "Sentinelle");

        var settings = read("src/Asukey.App/Views/SettingsView.cs");
        Assert.True(settings.Contains("TrayIcon.Shortcut(st.QuickAccessHotKey)", StringComparison.Ordinal), "raccourci affiché en français");
        Assert.True(read("src/Asukey.App/Services/Native.cs").Contains("MAJ", StringComparison.Ordinal), "saisie Maj acceptée");
        Assert.True(read("src/Asukey.App/Services/Native.cs").Contains("ESPACE", StringComparison.Ordinal), "saisie Espace acceptée");

        Assert.True(read("src/Asukey.Core/Settings/AppSettings.cs").Contains("SukiAvailable = false", StringComparison.Ordinal), "Suki reste désactivée");
        Assert.False(locked.Contains("SukiFace", StringComparison.Ordinal), "pas de visage au verrouillage");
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
