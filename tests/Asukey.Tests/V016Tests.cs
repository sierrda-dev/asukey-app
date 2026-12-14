using System.Net;
using System.Text;
using Asukey.Core.Settings;
using Asukey.Core.Tools;

namespace Asukey.Tests;

/// <summary>0.1.6 : logos des sites.</summary>
public static class V016Tests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D, 0x49, 0x48, 0x44, 0x52];
    private static readonly byte[] Ico = [0, 0, 1, 0, 1, 0, 16, 16, 0, 0, 1, 0, 32, 0, 0, 0];

    [Test("Logos des sites : seuls les domaines publics sont interrogés")]
    public static void PublicHosts()
    {
        Assert.True(SiteIcons.IsPublicHost("github.com"), "github.com");
        Assert.True(SiteIcons.IsPublicHost("impots.gouv.fr"), "impots.gouv.fr");
        Assert.True(SiteIcons.IsPublicHost("café.fr"), "nom accentué");
        Assert.False(SiteIcons.IsPublicHost("localhost"), "localhost");
        Assert.False(SiteIcons.IsPublicHost("192.168.1.1"), "adresse IP");
        Assert.False(SiteIcons.IsPublicHost("nas"), "nom sans domaine");
        Assert.False(SiteIcons.IsPublicHost("routeur.local"), ".local");
        Assert.False(SiteIcons.IsPublicHost("intranet.corp"), ".corp");
        Assert.False(SiteIcons.IsPublicHost(""), "vide");
        Assert.False(SiteIcons.IsPublicHost("a b.com"), "espace");
    }

    [Test("Logos des sites : formats d'image reconnus, le reste refusé")]
    public static void ImageKinds()
    {
        Assert.Equal("png", SiteIcons.ImageKind(Png), "png");
        Assert.Equal("ico", SiteIcons.ImageKind(Ico), "ico");
        Assert.Equal<string?>(null, SiteIcons.ImageKind(Encoding.UTF8.GetBytes("<!doctype html><html>")), "page HTML");
        Assert.Equal<string?>(null, SiteIcons.ImageKind([1, 2, 3]), "trop court");
    }

    [Test("Logos des sites : icônes de la page d'accueil, la plus grande d'abord, sans SVG ni http")]
    public static void ParseIcons()
    {
        const string html = """
            <head>
            <link rel="icon" href="/favicon-16.png" sizes="16x16">
            <link rel='apple-touch-icon' href='/apple.png'>
            <link rel="icon" type="image/svg+xml" href="/logo.svg">
            <link href="https://cdn.exemple.com/icon-192.png" rel="shortcut icon" sizes="192x192">
            <link rel="mask-icon" href="/mask.png">
            <link rel="icon" href="http://exemple.com/insecure.png" sizes="512x512">
            <link rel="stylesheet" href="/style.css">
            </head>
            """;
        var list = SiteIcons.ParseIcons(html, new Uri("https://exemple.com/accueil/"));
        Assert.Equal(3, list.Count, "trois icônes retenues");
        Assert.Equal("https://cdn.exemple.com/icon-192.png", list[0].ToString(), "192 px en premier");
        Assert.Equal("https://exemple.com/apple.png", list[1].ToString(), "apple-touch-icon (180 px)");
        Assert.Equal("https://exemple.com/favicon-16.png", list[2].ToString(), "16 px en dernier");
    }

    [Test("Logos des sites : téléchargement depuis le site lui-même, repli sur /favicon.ico")]
    public static async Task Fetch()
    {
        var seen = new List<string>();
        var http = new HttpClient(new FakeSite(seen, req => req.RequestUri!.AbsolutePath switch
        {
            "/" => Html("<head><link rel=\"icon\" href=\"/absent.png\" sizes=\"64x64\"></head>"),
            "/favicon.ico" => Bytes(Ico),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var bytes = await SiteIcons.FetchAsync("exemple.com", http);
        Assert.True(bytes != null && SiteIcons.ImageKind(bytes) == "ico", "favicon.ico récupéré");
        Assert.True(seen.All(u => u.StartsWith("https://exemple.com/", StringComparison.Ordinal)), "seul le site lui-même est interrogé");
        Assert.True(seen.Contains("https://exemple.com/absent.png"), "icône annoncée essayée d'abord");

        seen.Clear();
        Assert.True(await SiteIcons.FetchAsync("192.168.1.10", http) == null && seen.Count == 0, "adresse locale : aucune requête");

        var notImage = new HttpClient(new FakeSite([], _ => Html("<html>erreur</html>")));
        Assert.True(await SiteIcons.FetchAsync("exemple.com", notImage) == null, "une page HTML n'est pas un logo");
    }

    [Test("Logos des sites : cache sur disque, noms de fichiers sans le nom du site")]
    public static void Cache()
    {
        var dir = Path.Combine(Tmp.Dir(), "icones");
        Assert.True(SiteIcons.ReadCache(dir, "github.com") is { Bytes: null, Missing: false }, "rien au départ");
        SiteIcons.WriteCache(dir, "github.com", Png);
        var c = SiteIcons.ReadCache(dir, "github.com");
        Assert.True(c.Bytes != null && c.Fresh, "logo relu");
        Assert.False(Directory.GetFiles(dir).Any(f => f.Contains("github", StringComparison.Ordinal)), "nom du site absent du dossier");
        SiteIcons.WriteCache(dir, "inconnu.fr", null);
        Assert.True(SiteIcons.ReadCache(dir, "inconnu.fr") is { Missing: true, Fresh: true }, "site sans logo retenu");
        SiteIcons.WriteCache(dir, "github.com", null);
        Assert.True(SiteIcons.ReadCache(dir, "github.com").Bytes != null, "un échec passager garde l'ancien logo");
        SiteIcons.ClearCache(dir);
        Assert.False(Directory.Exists(dir), "cache effacé");
    }

    [Test("Comptes : le compte ouvert passe en tête, sans doublon, et se retire de la liste")]
    public static void Accounts()
    {
        var path = Path.Combine(Tmp.Dir(), "settings.json");
        var st = AppSettings.Load(path);
        Assert.Equal(0, st.Accounts.Count, "aucun compte au départ");
        var a = Path.Combine(Tmp.Dir(), "perso.vault");
        var b = Path.Combine(Tmp.Dir(), "travail.vault");
        st.RememberAccount(a, "Eric", "eric@exemple.fr");
        st.RememberAccount(b, "Eric (travail)", "");
        st.RememberAccount(a.ToUpperInvariant(), "Eric R.", "eric@exemple.fr");
        Assert.Equal(2, st.Accounts.Count, "pas de doublon (même fichier, casse différente)");
        Assert.Equal("Eric R.", st.Accounts[0].Name, "le dernier ouvert en tête, nom à jour");
        st.Save();
        var again = AppSettings.Load(path);
        Assert.Equal(2, again.Accounts.Count, "liste relue");
        again.ForgetAccount(b);
        Assert.Equal(1, again.Accounts.Count, "compte retiré");
    }

    private static HttpResponseMessage Html(string s) => new(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "text/html") };
    private static HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };

    private sealed class FakeSite(List<string> seen, Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            seen.Add(request.RequestUri!.ToString());
            var r = answer(request);
            r.RequestMessage = request;
            return Task.FromResult(r);
        }
    }
}
