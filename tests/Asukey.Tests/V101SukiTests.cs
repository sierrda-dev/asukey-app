using Asukey.Core.Mascot;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>« Demande à Suki » et couleurs des coffres (1.0.1) : mêmes cas que sur Mac (SukiAskTests, VaultColorsTests).</summary>
public static class V101SukiTests
{
    private static VaultItem Item(string title, string category = Categories.Login, params (string Key, string Value)[] fields) =>
        new() { Id = title, Title = title, Category = category, Fields = fields.ToDictionary(f => f.Key, f => f.Value) };

    private static List<VaultItem> Items() =>
    [
        Item("Nébula Mail", Categories.Login, ("password", "a"), ("totp", "JBSWY3DPEHPK3PXP"), ("url", "https://mail.nebula.example")),
        Item("Banque Horizon", Categories.Login, ("password", "b")),
        Item("Carte Horizon Visa", Categories.Card, ("number", "4111111111111111")),
        Item("Ciné+ Streaming", Categories.Login, ("password", "c")),
    ];

    private static string Show(SukiAsk a) => $"{a.Intent}:{string.Join(',', a.Ids)}{a.Category}";
    private static string Ask(string q, List<VaultItem>? items = null, bool english = false) => Show(SukiAsk.Understand(q, items ?? Items(), english ? "en" : "fr"));

    [Test("Accueil : rubriques, éléments ouverts et champs épinglés")]
    public static void Home()
    {
        var home = new HomeLayout { Order = ["recent", "inconnue", "recent"], Hidden = null!, Pins = ["a|x", "sans barre"] }.Clean();
        Assert.Equal("recent,pinned,favorites,frequent,created", string.Join(',', home.Order));
        Assert.Equal(0, home.Hidden.Count);
        Assert.Equal("a|x", string.Join(',', home.Pins));
        Assert.False(HomeLayout.Move(home.Order, "recent", -1));
        Assert.True(HomeLayout.Move(home.Order, "recent", 1));
        Assert.Equal("pinned", home.Order[0]);

        var items = Items();
        items[1].Fav = true; items[3].Archived = true;
        home = new HomeLayout();
        foreach (var id in new[] { "Banque Horizon", "Nébula Mail", "Ciné+ Streaming", "Banque Horizon", "disparu" }) home.Viewed(id);
        string Of(string section) => string.Join(',', home.Items(section, items, 6).Select(i => i.Id));
        Assert.Equal("Banque Horizon,Nébula Mail", Of(HomeLayout.Recent)); // ni les archives, ni un élément supprimé
        Assert.Equal("Banque Horizon", Of(HomeLayout.Frequent)); // ouvert deux fois
        Assert.Equal("Banque Horizon", Of(HomeLayout.Favorites));
        items[0].Fav = items[2].Fav = true;
        var three = Of(HomeLayout.Favorites).Split(',');
        Assert.Equal(3, three.Length); // sans rangement : par ordre alphabétique
        home.ArrangeFavorites(items, [three[2], three[0]]); // seuls deux étaient affichés : le troisième garde sa place
        Assert.Equal($"{three[2]},{three[1]},{three[0]}", Of(HomeLayout.Favorites));
        var order = new List<string> { "a", "archivé", "b", "c" };
        HomeLayout.Arrange(order, ["c", "inconnu", "a", "b"]);
        Assert.Equal("c,archivé,a,b", string.Join(',', order));
        for (var i = 0; i < 220; i++) home.Viewed("n" + i);
        Assert.Equal(200, home.RecentItems.Count);

        items[0].Custom.Add(new CustomField { Id = "c1", Label = "PIN", Value = "0000" });
        Assert.True(home.TogglePin("Nébula Mail", "password"));
        home.TogglePin("Nébula Mail", "c1"); home.TogglePin("Banque Horizon", "username"); home.TogglePin("Ciné+ Streaming", "password");
        Assert.Equal("password=a,c1=0000", string.Join(',', home.PinnedFields(items).Select(p => p.Field + "=" + p.Value))); // champ vide et archive écartés
        Assert.False(home.TogglePin("Nébula Mail", "password"));
        Assert.False(home.IsPinned("Nébula Mail", "password"));

        // Le fichier des réglages ne reçoit que des identifiants.
        var saved = System.Text.Json.JsonSerializer.Deserialize<HomeLayout>(System.Text.Json.JsonSerializer.Serialize(home))!.Clean();
        Assert.Equal(string.Join(',', home.Pins), string.Join(',', saved.Pins));
        Assert.Equal(1, saved.Hidden.Count);
    }

    [Test("Liste : cinq tris, dans les deux sens, les éléments jamais ouverts à la fin")]
    public static void Sorting()
    {
        var items = new[] { ("b", "Été", 1, 9), ("a", "Abri", 3, 2), ("c", "zoo", 2, 5), ("d", "Mer", 4, 1) }
            .Select(x => new VaultItem { Id = x.Item1, Title = x.Item2, Created = x.Item3, Updated = x.Item4 }).ToList();
        var seen = new HomeLayout(); foreach (var id in new[] { "c", "c", "c", "a", "b", "b", "a", "c" }) seen.Viewed(id);
        string By(string sort, bool reverse) => string.Concat(ItemSort.Apply(items, sort, reverse, seen, System.Globalization.CultureInfo.GetCultureInfo("fr-FR")).Select(i => i.Id));
        Assert.Equal("abdc", By(ItemSort.Title, false)); Assert.Equal("cdba", By(ItemSort.Title, true));
        Assert.Equal("dacb", By(ItemSort.Created, false)); Assert.Equal("bcad", By(ItemSort.Created, true));
        Assert.Equal("bcad", By(ItemSort.Updated, false)); Assert.Equal("dacb", By(ItemSort.Updated, true));
        Assert.Equal("cabd", By(ItemSort.Recent, false)); Assert.Equal("bacd", By(ItemSort.Recent, true));
        Assert.Equal("cabd", By(ItemSort.Frequent, false)); Assert.Equal("abcd", By(ItemSort.Frequent, true));
    }

    [Test("Suki : trouve le bon élément, ou demande de choisir")]
    public static void Finds()
    {
        Assert.Equal("Code:Nébula Mail", Ask("code nebula"));
        Assert.Equal("Code:Nébula Mail", Ask("Donne-moi le code de Nébula Mail, s'il te plaît"));
        Assert.Equal("Code:Nébula Mail", Ask("mes codes"));
        Assert.Equal("Password:Banque Horizon", Ask("mot de passe banque horizon"));
        Assert.Equal("Password:Ciné+ Streaming", Ask("cine"));
        Assert.Equal("NoCode:Banque Horizon", Ask("code banque"));
        Assert.Equal("Item:Carte Horizon Visa", Ask("visa"));
        Assert.Equal("Several:Banque Horizon,Carte Horizon Visa", Ask("horizon"));
        Assert.Equal("Several:Banque Horizon,Carte Horizon Visa", Ask("code horizon"));
        // Seule la fiche qui a un code répond à « code », pas la note du même nom.
        List<VaultItem> withNote = [.. Items(), Item("Codes de secours Nébula", Categories.Note)];
        Assert.Equal("Code:Nébula Mail", Ask("code nébula", withNote));
        Assert.Equal("Several:Nébula Mail,Codes de secours Nébula", Ask("nébula", withNote));
    }

    [Test("Suki : jamais un autre élément que celui demandé")]
    public static void NeverGuesses()
    {
        foreach (var q in new[] { "mot de passe banque populaire", "code netflix", "changer le mot de passe de netflix", "bonjour", "" }) Assert.Equal("Nothing:", Ask(q), q);
        var items = Items(); items[1].DeletedAt = 1;
        Assert.Equal("Nothing:", Ask("banque horizon", items), "élément supprimé");
    }

    [Test("Suki : actions, création et code d'un champ personnalisé")]
    public static void Actions()
    {
        Assert.Equal("Create:card", Ask("Ajoute une carte"));
        Assert.Equal("Create:identity", Ask("nouvelle carte d'identité"));
        Assert.Equal("Create:wifi", Ask("ajoute le Wi-Fi"));
        Assert.Equal("Create:login", Ask("nouvel identifiant"));
        Assert.Equal("Expiring:", Ask("Qu’est-ce qui expire bientôt ?"));
        Assert.Equal("Generate:", Ask("Un mot de passe solide"));
        Assert.Equal("Generate:", Ask("nouveau mot de passe"));
        Assert.Equal("Generate:", Ask("enregistre un mot de passe"));
        Assert.Equal("Create:login", Ask("nouveau mot de passe pour Banque Horizon"));
        Assert.Equal("Generate:", Ask("génère un nouveau mot de passe pour Ciné+"));
        Assert.Equal("Change:", Ask("change mes mots de passe faibles"));
        Assert.Equal("Change:Ciné+ Streaming", Ask("changer le mot de passe de Ciné+"));
        Assert.Equal("Lock:", Ask("verrouille"));
        var items = Items(); items[1].Custom = [new CustomField { Label = "otp", Value = "JBSWY3DPEHPK3PXP", Type = "totp" }];
        Assert.Equal("Code:Banque Horizon", Ask("code banque horizon", items));
        Assert.Equal("Several:Nébula Mail,Banque Horizon", Ask("mes codes", items));
    }

    [Test("Suki : la demande de départ est gardée après un choix")]
    public static void Choice()
    {
        var items = Items();
        Assert.Equal("Code:Nébula Mail", Show(SukiAsk.Choose(items[0], "2fa")));
        Assert.Equal("NoCode:Banque Horizon", Show(SukiAsk.Choose(items[1], "otp horizon")));
        Assert.Equal("Change:Banque Horizon", Show(SukiAsk.Choose(items[1], "changer horizon")));
        Assert.Equal("Item:Carte Horizon Visa", Show(SukiAsk.Choose(items[2], "horizon")));
    }

    [Test("Suki : les phrases anglaises, seulement quand asukey est en anglais")]
    public static void English()
    {
        string En(string q) => Ask(q, english: true);
        Assert.Equal("Code:Nébula Mail", En("show me the code for nebula"));
        Assert.Equal("Password:Banque Horizon", En("password for Banque Horizon"));
        Assert.Equal("Create:card", En("add a card"));
        Assert.Equal("Create:identity", En("new passport"));
        Assert.Equal("Expiring:", En("What expires soon?"));
        Assert.Equal("Generate:", En("a strong password"));
        Assert.Equal("Generate:", En("generate a password"));
        Assert.Equal("Change:", En("change my weak passwords"));
        Assert.Equal("Change:Ciné+ Streaming", En("fix the password of cine"));
        Assert.Equal("Lock:", En("lock"));
        Assert.Equal("Nothing:", En("password for netflix"));
        var items = Items(); items[0].Title = "Lock & Add";
        Assert.Equal("Password:Nébula Mail", Ask("lock add", items), "en français, « lock » est un nom comme un autre");
    }

    [Test("Suki : son icône, éveillée ou endormie, reste lisible en 16 px")]
    public static void Mark()
    {
        foreach (var size in new[] { 16, 20, 24, 32, 48 })
        {
            var awake = SukiMark.Draw(size, true, 1, 2, 3); var asleep = SukiMark.Draw(size, false, 1, 2, 3);
            Assert.Equal(size * size * 4, awake.Length);
            Assert.Equal((byte)0, awake[3], "coin transparent");
            Assert.True(awake[(size / 2 * size + size / 2) * 4 + 3] == 255, "centre plein");
            Assert.False(awake.AsSpan().SequenceEqual(asleep), "les deux se distinguent");
        }
    }

    [Test("Coffres : toutes les couleurs servent avant qu'une revienne")]
    public static void EveryColor()
    {
        var used = new List<string>();
        foreach (var _ in VaultLook.Colors) used.Add(VaultColors.Distinct(VaultLook.Colors, used));
        Assert.Equal(VaultLook.Colors.Length, used.Distinct().Count());
        Assert.Equal(VaultLook.Colors[0], used[0]);
        Assert.True(VaultLook.Colors.Contains(VaultColors.Distinct(VaultLook.Colors, used)));
    }

    [Test("Coffres : deux couleurs trop proches sont séparées, un choix déjà fait reste")]
    public static async Task Twins()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using (var s = VaultSession.Create(path, Tmp.Pw, null))
        {
            var first = s.Vaults[0];
            var second = s.AddVault("LRDP", first.Color).Id; var third = s.AddVault("Voisin", "#0570EB").Id;
            Assert.True(s.SpreadColors([]));
            Assert.Equal(first.Color, s.Vaults[0].Color);
            Assert.True(VaultColors.Distance(s.Vaults[0].Color, s.Vaults[1].Color) > 0.2);
            Assert.True(VaultColors.Distance(s.Vaults[1].Color, s.Vaults[2].Color) > 0.1);
            Assert.False(s.SpreadColors([]), "rien à refaire");
            // Deux fois la même couleur, choisie exprès : elle reste.
            s.RenameVault(second, "LRDP", first.Color);
            Assert.False(s.SpreadColors([first.Id, second, third]));
            Assert.Equal(first.Color, s.Vaults[1].Color);
            Assert.Equal("L", s.Vaults[1].Initial);
            Assert.Equal("", s.Vaults[1].IconKey);
            s.SetVaultLook(second, first.Color, "home"); s.SetVaultLook(second, first.Color, VaultLook.Letter);
        }
        using var again = await VaultSession.OpenAsync(path, Tmp.Pw);
        Assert.Equal("", again.Vaults[1].IconKey, "retour à la première lettre");
        // Icône d'une version plus récente : la première lettre s'affiche, et changer la couleur ne l'efface pas.
        again.Data.Vaults[1].Icon = "icone-du-futur";
        again.SetVaultLook(again.Vaults[1].Id, "#e5484d", null);
        Assert.Equal("", again.Vaults[1].IconKey);
        Assert.Equal("icone-du-futur", again.Data.Vaults[1].Icon, "icône inconnue gardée");
        Assert.Equal("É", (again.Vaults[1] with { Name = "« école »" }).Initial);
    }
}
