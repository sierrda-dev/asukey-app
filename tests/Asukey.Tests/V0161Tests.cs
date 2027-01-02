using System.Text.Json;
using System.Text.RegularExpressions;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Settings;

namespace Asukey.Tests;

/// <summary>0.1.6.1 : fiabilité et Microsoft Store.</summary>
public static class V0161Tests
{
    private static string Vector(string name) => Path.Combine(AppContext.BaseDirectory, "Vectors", name);

    private static string? SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    /// <summary>Ancienne installation simulée : %LOCALAPPDATA%\Packages\&lt;paquet&gt;_hash\LocalCache\Local\Coffre.</summary>
    private static string OldInstall(string localAppData, string family, string? helloBlob = "AQID")
    {
        var folder = Path.Combine(localAppData, "Packages", family, "LocalCache", "Local", "Coffre");
        Directory.CreateDirectory(Path.Combine(folder, "Logos"));
        var s = AppSettings.Load(Path.Combine(folder, "settings.json"));
        s.HelloBlob = helloBlob; s.Theme = "dark";
        s.Browsers.Add(new PairedBrowser { Id = "b1", Name = "Chrome", Hash = "abc" });
        s.Save();
        File.WriteAllText(Path.Combine(folder, "secret-keys.dat"), "dpapi");
        File.WriteAllText(Path.Combine(folder, "Logos", "x.png"), "png");
        File.WriteAllText(Path.Combine(folder, "demarrage-en-cours"), "1");
        return folder;
    }

    [Test("Changement d'éditeur : les réglages de l'ancien paquet sont repris une fois, sans Windows Hello")]
    public static void PackageMigrationCopiesSettings()
    {
        var local = Tmp.Dir();
        OldInstall(local, "Erc.Coffre_8wekyb3d8bbwe");
        var target = Path.Combine(Tmp.Dir(), "Coffre");
        var r = PackageMigration.Run(local, target, "sierrda-dev.asukey_abcdef");
        Assert.True(r != null, "reprise effectuée");
        Assert.Equal("Erc.Coffre_8wekyb3d8bbwe", r!.SourcePackage, "paquet d'origine");
        Assert.True(r.HelloWasEnabled, "Windows Hello signalé");
        var s = AppSettings.Load(Path.Combine(target, "settings.json"));
        Assert.Equal<string?>(null, s.HelloBlob, "Windows Hello désactivé (clé liée à l'ancien paquet)");
        Assert.Equal("dark", s.Theme, "réglages repris");
        Assert.Equal(1, s.Browsers.Count, "navigateur associé repris");
        Assert.True(File.Exists(Path.Combine(target, "secret-keys.dat")), "clé secrète mémorisée reprise");
        Assert.True(File.Exists(Path.Combine(target, "Logos", "x.png")), "sous-dossiers repris");
        Assert.False(File.Exists(Path.Combine(target, "demarrage-en-cours")), "témoin de démarrage non repris");
        Assert.True(File.Exists(Path.Combine(target, PackageMigration.MarkerName)), "témoin de reprise posé");

        // Deuxième lancement : rien n'est refait, même si l'ancien paquet change encore.
        File.WriteAllText(Path.Combine(target, "settings.json"), File.ReadAllText(Path.Combine(target, "settings.json")).Replace("dark", "light", StringComparison.Ordinal));
        Assert.Equal<PackageMigration.Result?>(null, PackageMigration.Run(local, target, "sierrda-dev.asukey_abcdef"), "une seule reprise");
        Assert.Equal("light", AppSettings.Load(Path.Combine(target, "settings.json")).Theme, "réglages actuels conservés");
    }

    [Test("Changement d'éditeur : réglages existants conservés, paquet courant et inconnus ignorés")]
    public static void PackageMigrationGuards()
    {
        var local = Tmp.Dir();
        // Rien à reprendre.
        Assert.Equal<PackageMigration.Result?>(null, PackageMigration.Run(local, Path.Combine(Tmp.Dir(), "Coffre"), null), "pas de dossier Packages");
        // Le paquet courant n'est jamais sa propre source ; un paquet inconnu non plus.
        OldInstall(local, "sierrda-dev.asukey_abcdef");
        OldInstall(local, "Autre.Appli_123");
        Assert.Equal<PackageMigration.Result?>(null, PackageMigration.Run(local, Path.Combine(Tmp.Dir(), "Coffre"), "sierrda-dev.asukey_abcdef"), "paquet courant exclu");
        // Une installation qui a déjà ses réglages ne les remplace pas.
        OldInstall(local, "Erc.Coffre_8wekyb3d8bbwe");
        var target = Path.Combine(Tmp.Dir(), "Coffre");
        var mine = AppSettings.Load(Path.Combine(target, "settings.json")); mine.Theme = "light"; mine.Save();
        Assert.Equal<PackageMigration.Result?>(null, PackageMigration.Run(local, target, "sierrda-dev.asukey_abcdef"), "réglages existants");
        Assert.Equal("light", AppSettings.Load(Path.Combine(target, "settings.json")).Theme, "pas écrasés");
        // Réglages « réels » de la ligne de commande visibles à travers la virtualisation : la reprise a lieu quand même.
        var merged = Path.Combine(Tmp.Dir(), "Coffre");
        var cli = AppSettings.Load(Path.Combine(merged, "settings.json")); cli.Theme = "system"; cli.Save();
        var r0 = PackageMigration.Run(local, merged, "nouveau.paquet_xyz");
        Assert.True(r0 != null, "reprise malgré les réglages de la ligne de commande");
        Assert.Equal("dark", AppSettings.Load(Path.Combine(merged, "settings.json")).Theme, "réglages de l'application repris");
        // Futur passage au Microsoft Store : la version installée hors Store (sierrda-dev.asukey) devient la source.
        var store = Path.Combine(Tmp.Dir(), "Coffre");
        File.SetLastWriteTimeUtc(Path.Combine(local, "Packages", "Erc.Coffre_8wekyb3d8bbwe", "LocalCache", "Local", "Coffre", "settings.json"), DateTime.UtcNow.AddDays(-30));
        var r = PackageMigration.Run(local, store, "12345sierrda-dev.asukey_store");
        Assert.True(r != null && r.SourcePackage.StartsWith("sierrda-dev.asukey_", StringComparison.Ordinal), "reprise depuis la version installée hors Store, la plus récente");
        // Sans Windows Hello, rien n'est signalé.
        var local2 = Tmp.Dir();
        OldInstall(local2, "Erc.Coffre_x", helloBlob: null);
        Assert.False(PackageMigration.Run(local2, Path.Combine(Tmp.Dir(), "Coffre"), null)!.HelloWasEnabled, "pas de Hello à réactiver");
    }

    private sealed class BytesHandler(byte[] body) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    /// <summary>Archive telle que la fabrique Compress-Archive (noms avec « \ »).</summary>
    private static byte[] FakePayload(string version, bool arm64)
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string content) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(content); }
            Add("Installer asukey.cmd", "@echo off");
            Add("LISEZ-MOI.txt", "x");
            Add($"fichiers\\Coffre_{version}_x64.msix", "MSIX-x64");
            if (arm64) Add($"fichiers\\Coffre_{version}_arm64.msix", "MSIX-arm64");
            Add("fichiers\\Coffre.cer", "cer");
            Add("fichiers\\dependances\\x64\\Microsoft.VCLibs.x64.appx", "dep");
            Add("fichiers\\dependances\\x64\\..\\..\\evil.msix", "piège");
            Add("fichiers\\dependances\\x64\\notes.txt", "ignoré");
        }
        return ms.ToArray();
    }

    [Test("Annonce sans installateur : le zip seul ne permet plus la mise à jour")]
    public static void ZipOnlyAnnouncementRefused()
    {
        var payload = FakePayload("0.4.2", arm64: false);
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(payload));
        var info = Asukey.Core.Tools.UpdateInfo.Parse(
            "{\"version\":\"0.4.2\",\"kit\":\"https://github.com/sierrda-dev/asukey/releases/download/v0.4.2/asukey-0.4.2-kit.zip\",\"sha256\":{\"asukey-0.4.2-kit.zip\":\"" + sha + "\"}}") with { Signed = true };
        Assert.False(Asukey.Core.Tools.UpdatePackage.SetupAvailable(info), "pas d'EXE annoncé");
        Assert.False(Asukey.Core.Tools.UpdatePackage.PackageAvailable(info), "le zip seul n'est plus un chemin de mise à jour");
        Assert.Equal<string?>(null, Asukey.Core.Tools.UpdateInfo.Parse("""{"version":"0.4.2","kit":"http://evil.example/k.zip"}""").Setup, "le zip n'est plus lu");
    }

    [Test("Zip interne de l'installateur : paquet extrait, noms dangereux ignorés")]
    public static void InternalZipExtract()
    {
        var payload = FakePayload("0.1.7", arm64: false);
        var path = Path.Combine(Tmp.Dir(), "interne.zip"); File.WriteAllBytes(path, payload);
        var dir = Tmp.Dir();
        var x = Asukey.Core.Tools.UpdatePackage.Extract(path, "0.1.7", "arm64", Path.Combine(dir, "paquet"));
        Assert.Equal("MSIX-x64", File.ReadAllText(x.MainPackage), "PC ARM sans paquet ARM : paquet x64");
        Assert.Equal(1, x.Dependencies.Count, "une dépendance, le reste ignoré");
        Assert.False(Directory.EnumerateFiles(dir, "evil.msix", SearchOption.AllDirectories).Any(), "nom avec « .. » ignoré");

        var both = FakePayload("0.1.7", arm64: true);
        var bothPath = Path.Combine(Tmp.Dir(), "k.zip"); File.WriteAllBytes(bothPath, both);
        Assert.Equal("MSIX-arm64", File.ReadAllText(Asukey.Core.Tools.UpdatePackage.Extract(bothPath, "0.1.7", "arm64", Path.Combine(Tmp.Dir(), "p")).MainPackage), "PC ARM : paquet ARM");
        Assert.Throws<Asukey.Core.Tools.UpdatePackageException>(() => Asukey.Core.Tools.UpdatePackage.Extract(bothPath, "0.1.8", "x64", Tmp.Dir()), "autre version : refusée");
    }

    [Test("Mise à jour par l'installateur : EXE lu sans être lancé, zip seulement à l'intérieur")]
    public static async Task SetupUpdate()
    {
        var payload = FakePayload("0.4.3", arm64: false);
        var setup = FakeSetup(payload);
        var shaSetup = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(setup));
        var info = Asukey.Core.Tools.UpdateInfo.Parse(
            "{\"version\":\"0.4.3\",\"setup\":\"https://github.com/sierrda-dev/asukey/releases/download/v0.4.3/asukey-0.4.3-setup.exe\",\"sha256\":{\"asukey-0.4.3-setup.exe\":\"" + shaSetup + "\"}}") with { Signed = true };
        Assert.True(Asukey.Core.Tools.UpdatePackage.SetupAvailable(info), "EXE annoncé");
        Assert.True(Asukey.Core.Tools.UpdatePackage.PackageAvailable(info), "mise à jour par l'installateur possible");
        Assert.False(Asukey.Core.Tools.UpdatePackage.SetupAvailable(info with { Signed = false }), "annonce non signée : refusée");
        Assert.Equal("asukey-0.4.3-setup.exe", Asukey.Core.Tools.UpdatePackage.SetupName(info), "nom de l'EXE");
        Assert.Equal<string?>(null, Asukey.Core.Tools.UpdateInfo.Parse("""{"version":"0.4.3","setup":"http://evil.example/a.exe"}""").Setup, "adresse http refusée");

        var dir = Tmp.Dir();
        using (var http = new HttpClient(new BytesHandler(setup)))
        {
            var zip = await Asukey.Core.Tools.UpdatePackage.DownloadSetupAsync(info, http, dir);
            Assert.False(File.Exists(Path.Combine(dir, "setup.exe")), "EXE supprimé après extraction");
            var x = Asukey.Core.Tools.UpdatePackage.Extract(zip, "0.4.3", "x64", Path.Combine(dir, "paquet"));
            Assert.Equal("MSIX-x64", File.ReadAllText(x.MainPackage), "paquet tiré de l'EXE");
        }

        var tampered = (byte[])setup.Clone();
        tampered[20] ^= 0xFF;
        var dir2 = Tmp.Dir();
        using var http2 = new HttpClient(new BytesHandler(tampered));
        await Assert.ThrowsAsync<Asukey.Core.Tools.UpdatePackageException>(() => Asukey.Core.Tools.UpdatePackage.DownloadSetupAsync(info, http2, dir2), "EXE modifié refusé");
        Assert.False(File.Exists(Path.Combine(dir2, "setup.exe")), "EXE modifié supprimé");
    }

    /// <summary>EXE factice : quelques octets, puis l'archive, la marque et la longueur, puis une fausse signature.</summary>
    private static byte[] FakeSetup(byte[] payload)
    {
        using var ms = new MemoryStream();
        ms.Write("MZ-stub"u8);
        ms.Write(payload);
        ms.Write("ASUKEYPL"u8);
        ms.Write(BitConverter.GetBytes((long)payload.Length));
        ms.Write("SIGNATURE"u8);
        return ms.ToArray();
    }

    [Test("Publication : installateur EXE sur GitHub, dmg Mac facultatif, sans ancien zip ni version portable")]
    public static void SingleReleaseFile()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var script = File.ReadAllText(Path.Combine(root, "tools/release.ps1"));
        var toAssets = Regex.Matches(script, @"Copy-Item [^\n]*\$assets").Select(m => m.Value).ToList();
        Assert.True(toAssets.Count is 2, "fichiers joints à la version GitHub : " + string.Join(" | ", toAssets));
        Assert.True(toAssets.Any(l => l.Contains("setup.exe", StringComparison.OrdinalIgnoreCase)), "l'installateur EXE");
        Assert.False(toAssets.Any(l => l.Contains("kit.zip", StringComparison.Ordinal)), "plus d'ancien zip public");
        Assert.True(toAssets.Any(l => l.Contains("macDmgPath", StringComparison.Ordinal) || l.Contains("mac.dmg", StringComparison.OrdinalIgnoreCase)), "dmg Mac facultatif");
        Assert.False(script.Contains("kit.zip", StringComparison.OrdinalIgnoreCase), "plus de kit.zip dans le script de publication");
        Assert.False(script.Contains("kit = \"$releaseUrl/asukey-$version-kit.zip\"", StringComparison.Ordinal), "plus d'adresse de l'ancien zip dans version.json");
        Assert.False(script.Contains("tools\\kit\\", StringComparison.OrdinalIgnoreCase), "plus de dossier tools\\kit dans le script");
        Assert.True(script.Contains("setup = \"$releaseUrl/asukey-$version-setup.exe\"", StringComparison.Ordinal), "adresse de l'EXE dans version.json");
        Assert.True(script.Contains("$info.mac", StringComparison.Ordinal) || script.Contains("info.mac =", StringComparison.Ordinal), "champ mac dans version.json quand le dmg est présent");
        Assert.True(Regex.Count(script, "portable", RegexOptions.IgnoreCase) <= 1, "plus de version portable (seule la mention « pas de version portable »)");
        Assert.False(script.Contains("appinstaller", StringComparison.OrdinalIgnoreCase), "plus de fichier .appinstaller");
        Assert.False(File.Exists(Path.Combine(root, "tools/build-portable.ps1")), "script de version portable retiré");
        Assert.False(script.Contains("Extension navigateur\"", StringComparison.Ordinal) || script.Contains("Guide de démarrage.md", StringComparison.Ordinal), "pas d'extension ni de guide en double dans les fichiers d'installation");
        Assert.False(Directory.Exists(Path.Combine(root, "tools/kit")), "dossier tools/kit retiré");
        Assert.True(File.Exists(Path.Combine(root, "tools/setup/Make-SetupExe.ps1")), "enveloppe EXE");
        Assert.True(File.Exists(Path.Combine(root, "tools/setup/SetupStub.cs")), "programme extrait par l'installateur EXE");
        Assert.False(Regex.IsMatch(script, @"\$pages[^\n]*Remove-Item"), "la publication n'efface pas les fichiers du site déjà en ligne");
        // Un dépôt pour tout : main porte le code, GitHub Pages sert la branche site lue par les apps installées.
        foreach (var s in new[] { script, File.ReadAllText(Path.Combine(root, "tools/publier-mac.ps1")) })
        {
            Assert.True(s.Contains("$siteBranch = 'site'", StringComparison.Ordinal) && s.Contains("push origin \"HEAD:$siteBranch\"", StringComparison.Ordinal), "le site est envoyé sur la branche site");
            Assert.False(s.Contains("HEAD:main", StringComparison.Ordinal), "rien n'est envoyé sur main");
        }
        var site = File.ReadAllText(Path.Combine(root, "packaging/index.html"));
        Assert.False(site.Contains("kit.zip", StringComparison.OrdinalIgnoreCase), "la page du site ne propose plus le zip");
        Assert.True(site.Contains("setup.exe", StringComparison.OrdinalIgnoreCase), "la page du site propose l'installateur");
        var readmeSite = File.ReadAllText(Path.Combine(root, "packaging/README-depot.md"));
        Assert.False(readmeSite.Contains("kit.zip", StringComparison.OrdinalIgnoreCase), "le README du site ne propose plus le zip");
        Assert.False(script.Contains("Length -gt 280", StringComparison.Ordinal), "les puces du journal ne sont plus coupées à 280 caractères");
        Assert.False(script.Contains("Substring(0, 277)", StringComparison.Ordinal), "plus de troncature des nouveautés");
        Assert.True(script.Contains("function Note-Html", StringComparison.Ordinal), "un lien Markdown devient un vrai lien sur la page");
        Assert.True(script.Contains("function Note-Plain", StringComparison.Ordinal), "version.json garde un texte lisible, sans lien Markdown brut");
        var guide = File.ReadAllText(Path.Combine(root, "docs/GUIDE.md"));
        Assert.False(guide.Contains("asukey 0.4.2", StringComparison.Ordinal), "le guide ne nomme plus la 0.4.2");
        var updates = File.ReadAllText(Path.Combine(root, "src/Asukey.App/Services/Updates.cs"));
        Assert.False(updates.Contains("nouveau zip", StringComparison.Ordinal), "copie non installée : plus de message sur le zip");
        Assert.True(updates.Contains("asukey-<version>-setup.exe", StringComparison.Ordinal), "copie non installée : message sur l'installateur EXE");
    }

    [Test("0.1.7 : coffre de démonstration pour les captures du Store, entièrement inventé")]
    public static async Task DemoVaultForScreenshots()
    {
        var path = Path.Combine(Tmp.Dir(), "asukey-demo.vault");
        using (Asukey.Core.Tools.DemoVault.Create(path)) { }
        using var s = await Asukey.Core.Vault.VaultSession.OpenAsync(path, Asukey.Core.Tools.DemoVault.DefaultPassword);
        var items = s.Items.Where(i => i.IsActive).ToList();
        Assert.True(items.Count >= 15, $"{items.Count} éléments");
        Assert.Equal(3, s.Vaults.Count, "trois coffres (Personnel, Famille, Travail)");
        Assert.True(items.Select(i => i.Category).Distinct().Count() >= 7, "toutes sortes d'éléments");
        Assert.True(items.Count(i => i.Fav) >= 3, "des favoris");
        Assert.True(items.Count(i => i.Field("totp").Length > 0) >= 3, "des codes 2FA");
        foreach (var i in items)
        {
            var url = i.Field("url");
            Assert.True(url.Length == 0 || Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.EndsWith(".example", StringComparison.Ordinal), $"{i.Title} : domaine inventé (.example)");
            Assert.False(Asukey.Core.Tools.SiteIcons.IsPublicHost(Asukey.Core.Security.Watchtower.HostOf(url)) && url.Length > 0, $"{i.Title} : aucun logo téléchargé");
        }
        var report = Asukey.Core.Security.Watchtower.Analyse(items);
        Assert.True(report.Reused.Count >= 2 && report.Weak.Count >= 1 && report.Insecure.Count >= 1, "la Sentinelle a de quoi s'afficher");
    }

    [Test("Versions alignées : application, paquet, extensions, VS Code, README et journal")]
    public static void VersionsAligned()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        string Read(string rel) => File.ReadAllText(Path.Combine(root, rel));
        var version = Regex.Match(Read("Directory.Build.props"), "<Version>([0-9.]+)</Version>").Groups[1].Value;
        Assert.True(version.Length > 0, "version de Directory.Build.props");
        var v4 = version.Split('.').Length >= 4 ? version : version + ".0";
        Assert.Equal(v4, Regex.Match(Read("src/Asukey.App/Package.appxmanifest"), "<Identity [^>]*Version=\"([0-9.]+)\"").Groups[1].Value, "Package.appxmanifest");
        string JsonVersion(string rel) => JsonElement.Parse(Read(rel)).GetProperty("version").GetString() ?? "";
        Assert.Equal(version, JsonVersion("extension/manifest.json"), "extension Chrome/Edge");
        Assert.Equal(version, JsonVersion("extension/manifest.firefox.json"), "extension Firefox");
        Assert.True(Read("README.md").StartsWith("# asukey " + version + "\n", StringComparison.Ordinal) || Read("README.md").StartsWith("# asukey " + version + "\r", StringComparison.Ordinal), "titre du README");
        Assert.True(Regex.IsMatch(Read("CHANGELOG.md"), "^## " + Regex.Escape(version) + "\\b", RegexOptions.Multiline), "section du journal des versions");
        Assert.Equal(version, Asukey.Core.Tools.UpdateInfo.Current, "version de l'assemblage");
    }

    [Test("Éditeur : sierrda-dev partout (paquet, assemblage), plus aucune trace de « Erc » comme éditeur")]
    public static void PublisherIsSierrdaDev()
    {
        var root = SourceRoot();
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var manifest = File.ReadAllText(Path.Combine(root, "src/Asukey.App/Package.appxmanifest"));
        Assert.True(manifest.Contains("Publisher=\"CN=sierrda-dev\"", StringComparison.Ordinal), "certificat CN=sierrda-dev");
        Assert.True(manifest.Contains("<PublisherDisplayName>sierrda-dev</PublisherDisplayName>", StringComparison.Ordinal), "nom affiché");
        Assert.True(manifest.Contains("Name=\"sierrda-dev.asukey\"", StringComparison.Ordinal), "identité du paquet");
        Assert.True(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<Company>sierrda-dev</Company>", StringComparison.Ordinal), "société de l'assemblage");
        Assert.True(PackageMigration.KnownPackageNames.Contains("Erc.Coffre"), "ancienne identité reprise");
        Assert.True(File.ReadAllText(Path.Combine(root, "tools/setup/Install-asukey.ps1")).Contains("$PackageName = 'sierrda-dev.asukey'", StringComparison.Ordinal), "script d'installation");
    }

    [Test("Suffixes publics : tests officiels de publicsuffix.org et cas d'asukey")]
    public static void PublicSuffixConformance()
    {
        Assert.True(PublicSuffixList.RuleCount > 9000, $"liste complète chargée ({PublicSuffixList.RuleCount} règles)");
        using var doc = JsonDocument.Parse(File.ReadAllText(Vector("psl.json")));
        var n = 0;
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            var host = c[0].GetString();
            var expected = c[1].GetString()?.ToLowerInvariant();
            if (host is null) continue;
            Assert.Equal(expected, PublicSuffixList.RegistrableDomain(host), $"domaine enregistrable de « {host} »");
            n++;
        }
        Assert.True(n > 80, "assez de cas vérifiés");
    }

    [Test("Remplissage : deux sites hébergés sur le même service ne partagent pas leurs identifiants")]
    public static void SharedHostingIsolated()
    {
        var it = new VaultItem { Id = "a", Category = Categories.Login };
        it.Fields["url"] = "https://tortues.myshopify.com/admin";
        Assert.True(BridgeServer.Matches(it, "https://tortues.myshopify.com"), "même boutique");
        Assert.True(BridgeServer.Matches(it, "https://admin.tortues.myshopify.com"), "sous-domaine de la même boutique");
        Assert.False(BridgeServer.Matches(it, "https://pirate.myshopify.com"), "autre boutique Shopify refusée");
        Assert.False(BridgeServer.Matches(it, "https://myshopify.com"), "le service lui-même refusé");

        it.Fields["url"] = "https://moi.github.io";
        Assert.False(BridgeServer.Matches(it, "https://autre.github.io"), "autre page GitHub refusée");
        it.Fields["url"] = "https://exemple.co.uk";
        Assert.False(BridgeServer.Matches(it, "https://autre.co.uk"), "autre site en .co.uk refusé");
        Assert.True(BridgeServer.Matches(it, "https://compte.exemple.co.uk"), "sous-domaine en .co.uk accepté");
        it.Fields["url"] = "https://moncompte.s3.amazonaws.com";
        Assert.False(BridgeServer.Matches(it, "https://autre.s3.amazonaws.com"), "autre espace S3 refusé");
        it.Fields["url"] = "https://192.168.1.10:5001";
        Assert.False(BridgeServer.Matches(it, "https://192.168.1.11"), "autre adresse IP refusée");
    }

    [Test("Suffixes publics : noms accentués et punycode donnent le même site")]
    public static void InternationalNames()
    {
        Assert.Equal("café.fr", AutofillRules.SiteOf("www.boutique.café.fr"), "nom accentué conservé");
        Assert.Equal("xn--caf-dma.fr", AutofillRules.SiteOf("boutique.xn--caf-dma.fr"), "punycode conservé");
        Assert.True(AutofillRules.HostMatches("boutique.café.fr", "café.fr", AutofillRules.Site), "accentué ↔ accentué");
        Assert.True(PublicSuffixList.IsPublicSuffix("github.io"), "github.io est public");
        Assert.True(PublicSuffixList.IsPublicSuffix("公司.cn"), "公司.cn est public");
        Assert.False(PublicSuffixList.IsPublicSuffix("exemple.fr"), "exemple.fr n'est pas public");
    }

    [Test("Catalogue : un service en .co.uk ne couvre pas tous les sites .co.uk")]
    public static void CatalogUsesPublicSuffixes()
    {
        Assert.Equal<Asukey.Core.Tools.CatalogEntry?>(null, Asukey.Core.Tools.ServiceCatalog.ForUrl("https://inconnu.co.uk"), "aucun service pour un site inconnu");
        Assert.Equal<Asukey.Core.Tools.CatalogEntry?>(null, Asukey.Core.Tools.ServiceCatalog.ForUrl("https://quelquun.github.io"), "github.io n'est pas GitHub");
    }
}
