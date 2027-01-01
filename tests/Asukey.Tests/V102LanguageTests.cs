using System.Text;
using System.Text.RegularExpressions;
using Asukey.Core.L10n;
using Asukey.Core.Mascot;
using Asukey.Core.Model;
using Asukey.Core.Tools;

namespace Asukey.Tests;

/// <summary>Espagnol (1.0.2) : tables complètes, paramètres gardés, documents créés dans la langue de l'app.</summary>
public static class V102LanguageTests
{
    private static readonly Regex Entry = new("^\\s*\\[\"((?:[^\"\\\\]|\\\\.)*)\"\\] = \"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Multiline);

    private static string? Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    private static Dictionary<string, string> Table(string path) =>
        Entry.Matches(File.ReadAllText(path)).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value, StringComparer.Ordinal);

    private static string Holes(string text) => string.Join(',', Regex.Matches(text, "\\{(\\d)[:}]").Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));

    [Test("langues 1.0.2 : paramètres {0}, {1}… identiques en français, en anglais et en espagnol, sur Windows et Android")]
    public static void SameHoles()
    {
        if (Root() is not { } root) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var android = Path.Combine(root, "android", "Asukey.Android", "App"); var core = Path.Combine(root, "src", "Asukey.Core", "L10n");
        foreach (var file in new[] { Path.Combine(core, "Strings.Data.cs"), Path.Combine(core, "Strings.Es.cs"), Path.Combine(android, "L10n.En.cs"), Path.Combine(android, "L10n.Es.cs") })
        {
            var table = Table(file);
            Assert.True(table.Count > 400, file + " : " + table.Count);
            foreach (var (fr, text) in table) Assert.Equal(Holes(fr), Holes(text), Path.GetFileName(file) + " : " + fr);
        }
        var en = Table(Path.Combine(android, "L10n.En.cs")); var es = Table(Path.Combine(android, "L10n.Es.cs"));
        Assert.Equal("", string.Join(" | ", en.Keys.Except(es.Keys).Concat(es.Keys.Except(en.Keys))), "mêmes textes Android");
    }

    [Test("langues 1.0.2 : chaque texte T(\"…\") d'Android a ses versions anglaise et espagnole")]
    public static void AndroidComplete()
    {
        if (Root() is not { } root) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var android = Path.Combine(root, "android", "Asukey.Android");
        var es = Table(Path.Combine(android, "App", "L10n.Es.cs"));
        var missing = Directory.EnumerateFiles(android, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "\\bT\\(\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Select(m => m.Groups[1].Value)).Distinct()
            .Where(k => !es.ContainsKey(k) && !(Strings.HasEnglish(Regex.Unescape(k)) && Strings.HasSpanish(Regex.Unescape(k)))).ToList();
        Assert.Equal("", string.Join(" | ", missing));
    }

    [Test("langues 1.0.2 : kit d'urgence et envoi sécurisé dans la langue de l'app")]
    public static void Documents()
    {
        Strings.Language = "es";
        try
        {
            var pdf = Encoding.Latin1.GetString(EmergencyKit.Pdf("Ana", "C:\\Caja.vault", "AAAAA-BBBBB", new DateTime(2027, 1, 9)));
            Assert.True(pdf.Contains("Kit de emergencia de asukey", StringComparison.Ordinal) && pdf.Contains("Creado el 9 de enero de 2027 para Ana", StringComparison.Ordinal), "kit en espagnol");
            Assert.False(pdf.Contains("Kit d'urgence", StringComparison.Ordinal), "plus de français");
            var page = SecureSend.Create("Wi-Fi", [new SendField("Contraseña", "S3cret", true)], "", TimeSpan.FromDays(1), "Ana <a>");
            Assert.True(page.Html.Contains("<html lang=\"es\">", StringComparison.Ordinal) && page.Html.Contains("De parte de Ana &lt;a&gt;", StringComparison.Ordinal), "page en espagnol");
            var script = Regex.Match(page.Html, "<script>(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
            Assert.False(script.Contains('%', StringComparison.Ordinal), "tous les textes du script remplacés");
            var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(script)));
            Assert.True(page.Html.Contains("sha256-" + hash, StringComparison.Ordinal), "empreinte du script dans la règle de sécurité");
            Assert.Equal("Wi-Fi", SecureSend.Open(page.Html, page.Code)["title"]!.GetValue<string>());
        }
        finally { Strings.Language = "fr"; }
    }

    [Test("langues 1.0.2 : raccourci et recherche rapide en espagnol")]
    public static void Spanish()
    {
        Assert.Equal("Ctrl+Mayús+Espacio", HotKeyText.Display("Ctrl+Shift+Space", "es"));
        Assert.Equal("Ctrl+Shift+Space", HotKeyText.Normalize("ctrl+mayús+espacio"));
        var mail = new VaultItem { Id = "m", Title = "Nébula Mail" }; mail.Fields["password"] = "x";
        string Ask(string q) { var a = SukiAsk.Understand(q, [mail], "es"); return a.Intent + ":" + string.Join(',', a.Ids) + a.Category; }
        Assert.Equal("Password:m", Ask("contraseña de nébula"));
        Assert.Equal("Change:m", Ask("cambiar la contraseña de nebula"));
        Assert.Equal("Expiring:", Ask("¿Qué caduca pronto?"));
        Assert.Equal("Generate:", Ask("Una contraseña segura"));
        Assert.Equal("Lock:", Ask("Bloquear"));
        Assert.Equal("Create:" + Categories.Card, Ask("añadir una tarjeta"));
    }
}
