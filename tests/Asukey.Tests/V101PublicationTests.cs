using System.Text.RegularExpressions;
using Asukey.Core.Tools;

namespace Asukey.Tests;

/// <summary>1.0.1 : publication sûre, nouveautés, fiche du Store et confidentialité sur Mac et iPhone.</summary>
public static class V101PublicationTests
{
    private static string? SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    private static string Read(string root, string rel) => File.ReadAllText(Path.Combine(root, rel)).Replace("\r\n", "\n");

    private static string Section(string text, string version)
    {
        var m = Regex.Match(text, @"^## " + Regex.Escape(version) + @"(?:[ \t][^\n]*)?\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        return m.Success ? m.Groups[1].Value : "";
    }

    private static int TopLevel(string section) => Regex.Count(section, "^- ", RegexOptions.Multiline);

    [Test("Publication : dmg Mac de la bonne version et signé, identité du Store conservée")]
    public static void ReleaseScriptIsStrict()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var release = Read(root, "tools/release.ps1");
        var checks = Read(root, "tools/release-checks.ps1");
        Assert.True(release.Contains("release-checks.ps1", StringComparison.Ordinal), "contrôles chargés par release.ps1");
        Assert.False(release.Contains("Downloads", StringComparison.Ordinal) || checks.Contains("Downloads", StringComparison.Ordinal), "aucun dmg cherché dans Téléchargements");
        var find = release.IndexOf("Find-MacDmg", StringComparison.Ordinal);
        var clear = release.IndexOf("Clear-ReleaseFolder $out", StringComparison.Ordinal);
        Assert.True(find > 0 && find < clear, "dmg contrôlé avant la compilation");
        Assert.False(release.Contains("Remove-Item $out", StringComparison.Ordinal), "release n'est plus effacé en entier");
        Assert.True(release.IndexOf("Move-LegacyStoreIdentity", StringComparison.Ordinal) is var move && move > 0 && move < clear, "identité du Store reprise avant le nettoyage");
        Assert.True(release.Contains("Assert-MacDmgSigned (Join-Path $assets $macAssetName)", StringComparison.Ordinal), "copie publiée du dmg contrôlée");
        Assert.True(checks.Contains("store-identite.json", StringComparison.Ordinal) && checks.Contains("Coffre-publication", StringComparison.Ordinal), "identité du Store hors de release");
        Assert.True(Read(root, "tools/store.ps1").Contains("$identityFile = Move-LegacyStoreIdentity $root", StringComparison.Ordinal), "store.ps1 lit le nouvel emplacement");
        Assert.True(Read(root, "tools/verifier-publication.ps1").Contains("Assert-MacManifest $info", StringComparison.Ordinal), "nom du dmg vérifié en ligne");
        Assert.True(release.Contains("Update-MacLinks $html", StringComparison.Ordinal), "liens Mac du site mis à jour");
        Assert.True(release.Contains("Assert-MacManifest ($utf8.GetString($versionBytes)", StringComparison.Ordinal), "version.json conforme à ce que le site lit");
        Assert.True(Read(root, ".github/workflows/ci.yml").Contains("release-checks-selftest.ps1", StringComparison.Ordinal), "contrôles testés en CI");
    }

    [Test("Publication : mode publication du dmg Mac et essais rangés à part")]
    public static void MacBuildHasPublicationMode()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var build = Read(root, "macos/scripts/build-app.sh");
        var check = Read(root, "macos/scripts/check-publication.sh");
        Assert.True(build.Contains("--publication", StringComparison.Ordinal), "mode publication");
        Assert.True(build.Contains("-mac-essai.dmg", StringComparison.Ordinal), "nom distinct pour les essais");
        Assert.True(build.Contains("asukey-$VERSION-mac-publication", StringComparison.Ordinal)
            && Read(root, "tools/release-checks.ps1").Contains("asukey-$Version-mac-publication", StringComparison.Ordinal), "même identifiant de signature des deux côtés");
        Assert.True(build.Contains("check-publication.sh notary", StringComparison.Ordinal) && check.Contains("spctl", StringComparison.Ordinal), "spctl exigé");
        Assert.False(build.Contains("-v \"$DMG\" || true", StringComparison.Ordinal), "échec de spctl signalé");
        var workflow = Read(root, ".github/workflows/mac-dmg.yml");
        Assert.True(Regex.IsMatch(workflow, @"skip_tests:\n(?:\s+\w+:.*\n)*?\s+default: false"), "tests lancés par défaut");
        Assert.True(workflow.Contains("name: asukey-mac-dmg-essai", StringComparison.Ordinal), "artefact d'essai à part");
        Assert.True(workflow.Contains("check-publication.sh dmg", StringComparison.Ordinal), "reprise contrôlée");
    }

    [Test("Nouveautés : 12 points au plus, notes Mac signées, lecture locale après une mise à jour")]
    public static void ReleaseNotes()
    {
        var log = "\uFEFF# Journal\r\n\r\n## 1.0.1.1\r\n- Correctif\r\n\r\n## 1.0.1 — date\r\n\r\n- **Un** `point` [lien](https://exemple.fr)\r\n  - sous-point\r\n- Deux\r\n\r\n## 1.0.0\r\n- Ancien\r\n";
        var notes = UpdateInfo.ChangelogNotes(log, "1.0.1");
        Assert.Equal(2, notes.Count, "points de premier niveau de la bonne section");
        Assert.Equal("Un point lien (https://exemple.fr)", notes[0], "même texte que version.json");
        Assert.Equal(0, UpdateInfo.ChangelogNotes(log, "2.0.0").Count, "version absente");
        Assert.Equal(12, UpdateInfo.ChangelogNotes("## 3.0.0\n" + string.Concat(Enumerable.Repeat("- x\n", 20)), "3.0.0").Count, "12 points au plus");
        var info = UpdateInfo.Parse("""{"version":"1.0.1","notes":["Windows"],"macNotes":["Mac"]}""");
        Assert.Equal("Windows", info.Notes.Single(), "Windows garde ses notes");

        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var version = UpdateInfo.Current;
        var changelog = Read(root, "CHANGELOG.md");
        var count = TopLevel(Section(changelog, version));
        Assert.True(count is > 0 and <= 12, $"CHANGELOG.md : {count} points pour {version}, 12 au plus");
        Assert.Equal(count, UpdateInfo.ChangelogNotes(changelog, version).Count, "tous les points sont lus");
        var mac = TopLevel(Section(Read(root, "macos/NOTES-VERSION-MAC.md"), version));
        Assert.True(mac <= 12, $"macos/NOTES-VERSION-MAC.md : {mac} points, 12 au plus");
        if (version == "1.0.1") Assert.True(mac > 0, "notes Mac de la 1.0.1");

        var release = Read(root, "tools/release.ps1");
        var added = release.IndexOf("$info.macNotes", StringComparison.Ordinal);
        Assert.True(added > 0 && added < release.IndexOf("$versionBytes =", StringComparison.Ordinal), "macNotes couvert par la signature");

        var updates = Read(root, "src/Asukey.App/Services/Updates.cs");
        var start = updates.IndexOf("ShowWhatsNewAsync", StringComparison.Ordinal);
        var body = updates[start..updates.IndexOf("CheckAsync", start, StringComparison.Ordinal)];
        Assert.False(body.Contains("FetchAsync", StringComparison.Ordinal) || body.Contains("Http", StringComparison.Ordinal), "nouveautés sans connexion au site");
        Assert.True(body.Contains("UpdateInfo.ChangelogNotes", StringComparison.Ordinal) && body.Contains("CHANGELOG.md", StringComparison.Ordinal), "nouveautés lues dans le journal livré");
        Assert.True(Regex.IsMatch(Read(root, "src/Asukey.App/Asukey.App.csproj"), @"Include=""[^""]*\.\.\\CHANGELOG\.md[^""]*"" Link=""docs\\"), "journal livré avec l'application");
    }

    [Test("Store : nouveautés de 1 500 caractères au plus par langue")]
    public static void StoreNotes()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var store = Read(root, "docs/STORE.md");
        var m = Regex.Match(store, @"\nFR :\n(.*?)\n\nEN :\n(.*?)\n\n", RegexOptions.Singleline);
        Assert.True(m.Success, "nouveautés en français et en anglais");
        foreach (var g in new[] { m.Groups[1].Value, m.Groups[2].Value })
            Assert.True(g.Length is > 0 and <= 1500, $"{g.Length} caractères");
        Assert.False(store.Contains("Suki anywhere", StringComparison.Ordinal) || store.Contains("Suki partout", StringComparison.Ordinal), "fiche sans Suki, absente de la 1.0.1");
        Assert.False(store.Contains("clés d’accès à un service", StringComparison.Ordinal), "fiche française à jour");
    }

    [Test("Confidentialité : Mac et iPhone décrits, lien et licence MIT dans les deux apps")]
    public static void ApplePrivacy()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        foreach (var f in new[] { "docs/PRIVACY.md", "packaging/confidentialite.html" })
        {
            var text = Read(root, f);
            foreach (var word in new[] { "Mac et iPhone : données sur ton appareil", "Mac et iPhone : connexions réseau", "Remplissage automatique", "Spotlight", "Raccourcis", "Siri", "Copie locale de l’iPhone" })
                Assert.True(text.Contains(word, StringComparison.Ordinal), $"{f} : {word}");
        }
        foreach (var f in new[] { "macos/Sources/CoffreMac/SettingsView.swift", "ios/asukey/SettingsView.swift" })
        {
            var text = Read(root, f);
            Assert.True(text.Contains("ThirdPartyNotices.privacyURL", StringComparison.Ordinal), $"{f} : lien de confidentialité");
            Assert.True(text.Contains("ThirdPartyNotices.appleResourcesLicense", StringComparison.Ordinal), $"{f} : licence MIT");
        }
        var swift = Read(root, "macos/Sources/CoffreKit/ThirdPartyNotices.swift");
        var license = string.Join("\n", Read(root, "tools/apple/LICENSE-apple-password-manager-resources.md").Trim().Split('\n').Select(l => l.Length > 0 ? "    " + l : l));
        Assert.True(swift.Contains(license, StringComparison.Ordinal), "texte complet de la licence MIT");
        var readme = Read(root, "packaging/README-depot.md");
        var script = Read(root, "tools/release.ps1");
        foreach (Match token in Regex.Matches(readme, @"\{\{\w+\}\}"))
            Assert.True(script.Contains($"'{token.Value}'", StringComparison.Ordinal), $"README du site : {token.Value} rempli");
        Assert.True(readme.Contains("{{MACINSTALL}}", StringComparison.Ordinal) && script.Contains("## Installer sur Mac", StringComparison.Ordinal), "README du site : Mac");
    }
}
