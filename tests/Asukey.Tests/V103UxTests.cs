using System.Text.Json;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>1.0.1 : corrections d'usage et de design, vérifiées sur leur comportement et non sur le texte du code.</summary>
public static class V103UxTests
{
    [Test("Suki reste hors de cette version")]
    public static void SukiStaysOut()
    {
        Assert.False(AppSettings.SukiAvailable, "SukiAvailable reste faux");
        Assert.False(new AppSettings().HasSuki, "aucun visage");
    }

    [Test("Liste : le problème le plus grave est nommé, même s'il y en a plusieurs")]
    public static void ListWords()
    {
        Assert.Equal("Fuite", ListIssues.Word(["breached"]));
        Assert.Equal("Fuite", ListIssues.Word(["weak", "reused", "insecure", "breached"]), "une fuite passe avant tout");
        Assert.Equal("Réutilisé", ListIssues.Word(["weak", "reused"]), "même ordre que « Réparer ma sécurité »");
        Assert.Equal("Faible", ListIssues.Word(["old", "weak"]));
        Assert.Equal("À corriger", ListIssues.Word(["old"]));
        Assert.Equal("À corriger", ListIssues.Word(["insecure", "duplicate"]));
        Assert.Equal(null, ListIssues.Word(["twofa"]), "2FA disponible : une suggestion");
        Assert.Equal(null, ListIssues.Word([]));
    }

    private static HomeLayout Restart(HomeLayout home) => JsonSerializer.Deserialize<HomeLayout>(JsonSerializer.Serialize(home))!.Clean();

    [Test("Accueil : fermer le conseil navigateur le ferme tout de suite ; il revient une seule fois, au démarrage suivant")]
    public static void BrowserTipCloses()
    {
        var home = new HomeLayout();
        Assert.True(home.ShowBrowserTip(unpaired: true, firstFill: false), "visible tant que rien n'est associé");
        Assert.False(home.ShowBrowserTip(unpaired: false, firstFill: false), "associé : plus de conseil");
        home.CloseBrowserTip();
        Assert.False(home.ShowBrowserTip(unpaired: true, firstFill: false), "fermé : il disparaît au premier clic");

        home = Restart(home);
        Assert.True(home.ShowBrowserTip(unpaired: true, firstFill: false), "il revient au démarrage suivant");
        home.NoteBrowserTipShown();
        Assert.True(Restart(home).ShowBrowserTip(unpaired: true, firstFill: false), "et reste jusqu'à sa fermeture");
        home.CloseBrowserTip();
        Assert.False(home.ShowBrowserTip(unpaired: true, firstFill: false), "refermé");
        Assert.False(Restart(home).ShowBrowserTip(unpaired: true, firstFill: false), "il ne revient plus jamais");

        var filled = new HomeLayout();
        filled.CloseBrowserTip();
        Assert.False(Restart(filled).ShowBrowserTip(unpaired: true, firstFill: true), "déjà rempli une fois : pas de retour");
    }

    private static ScrollCut.Row[] Lines(double from, int count, double height) =>
        [.. Enumerable.Range(0, count).Select(i => new ScrollCut.Row(from + i * height, from + (i + 1) * height))];

    [Test("Boîtes : la zone s'arrête au-dessus d'une ligne coupée, sans jamais perdre plus d'une ligne")]
    public static void ScrollEndsBetweenLines()
    {
        Assert.Equal(null, ScrollCut.At(500, Lines(0, 5, 60)), "tout tient : rien à faire");
        Assert.Equal(480d, ScrollCut.At(500, Lines(0, 20, 60)), "la ligne coupée est masquée");
        Assert.Equal(null, ScrollCut.At(480, Lines(0, 20, 60)), "la coupe tombe déjà entre deux lignes");
        // Le défaut corrigé : une longue note ou un grand bloc commence vers 100 px, la zone se réduisait à ces 100 px.
        Assert.Equal(null, ScrollCut.At(450, [new(0, 104), new(104, 900)]), "grand bloc : la zone reste entière");
        Assert.Equal(null, ScrollCut.At(180, Lines(0, 10, 100)), "zone déjà petite : on ne la réduit pas");
        for (var view = 160; view <= 720; view++)
            Assert.True((ScrollCut.At(view, [new(0, 104), .. Lines(104, 12, 58)]) ?? view) >= view - ScrollCut.MaxLoss, $"perte bornée à {view} px");
    }

    [Test("Boîtes : un titre de groupe ne reste pas seul en bas")]
    public static void ScrollKeepsHeadingWithRows()
    {
        Assert.Equal(400d, ScrollCut.At(460, [.. Lines(0, 10, 40), new(400, 424, Heading: true), new(428, 464), new(464, 500)]), "titre masqué avec sa première ligne");
        Assert.Equal(428d, ScrollCut.At(460, [.. Lines(0, 10, 40), new(400, 424), new(428, 464)]), "ligne ordinaire gardée");
    }

    [Test("Raccourci : « Ctrl+Maj+Espace » et « Ctrl+Shift+Space » sont le même, dans les deux langues")]
    public static void HotKeyForms()
    {
        var standard = new AppSettings().QuickAccessHotKey;
        Assert.Equal((HotKeyText.Control | HotKeyText.Shift, 0x20u), HotKeyText.Parse(standard)!.Value, "raccourci d'origine");
        Assert.Equal(HotKeyText.Parse(standard), HotKeyText.Parse("ctrl + maj + espace"), "saisie française");
        Assert.Equal(standard, HotKeyText.Normalize("Ctrl+Maj+Espace"), "gardé sous une seule forme");
        Assert.Equal("Ctrl+Maj+Espace", HotKeyText.Display(standard, "fr"));
        Assert.Equal("Ctrl+Shift+Space", HotKeyText.Display("Ctrl+Maj+Espace", "en"), "réglage français lu en anglais");
        Assert.Equal("Alt+Win+K", HotKeyText.Normalize("win+alt+k"));
        foreach (var bad in new[] { "", "Espace", "Ctrl", "Ctrl+Maj", "Ctrl+Entrée", "K" })
            Assert.Equal(null, HotKeyText.Normalize(bad), $"« {bad} » refusé");
    }

    [Test("Premier remplissage : noté seulement quand le navigateur a vraiment rempli, sur le bon site")]
    public static async Task FirstFillFlag()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        var it = s.NewItem(Categories.Login);
        it.Title = "Mail"; it.Fields["url"] = "https://mail.example"; it.Fields["username"] = "camille"; it.Fields["password"] = "Vague-Lune-88"; s.Upsert(it);
        var host = new V020Tests.Host(s); var port = V020Tests.FreePort();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        var (code, _) = bridge.NewPairingCode();
        async Task<string> Call(string route, string body, string? token = null)
        {
            var r = await V020Tests.Http(port, V020Tests.Post(port, route, body, token));
            return r[r.IndexOf('{', StringComparison.Ordinal)..];
        }
        var token = JsonElement.Parse(await Call("pair", "{\"code\":\"" + code + "\",\"name\":\"Test\"}")).GetProperty("token").GetString();

        var wrong = await Call("login/fill", "{\"origin\":\"https://evil.example\",\"id\":\"" + it.Id + "\"}", token);
        Assert.False(wrong.Contains("Vague-Lune-88", StringComparison.Ordinal), "rien pour un autre site");
        Assert.False(host.Settings.FirstBrowserFill, "refus : rien n'est noté");
        var right = await Call("login/fill", "{\"origin\":\"https://mail.example\",\"id\":\"" + it.Id + "\"}", token);
        Assert.True(right.Contains("Vague-Lune-88", StringComparison.Ordinal), "rempli sur le bon site");
        Assert.True(host.Settings.FirstBrowserFill, "premier remplissage noté");
        Assert.False(JsonSerializer.Serialize(host.Settings).Contains("Vague-Lune-88", StringComparison.Ordinal), "aucun secret dans les réglages");
    }
}
