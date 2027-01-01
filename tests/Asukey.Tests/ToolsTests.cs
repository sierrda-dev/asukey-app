using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Ssh;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Asukey.Core.L10n;

namespace Asukey.Tests;

internal static class Vec
{
    public static string P(string name) => Path.Combine(AppContext.BaseDirectory, "Vectors", name);
}

public static class ImportTests
{
    [Test("KeePass KDBX 4 (Argon2, AES) : entrées, champs perso, 2FA, dossiers, mauvais mot de passe")]
    public static void KeePass()
    {
        var file = File.ReadAllBytes(Vec.P("test.kdbx"));
        Assert.Throws<ImportException>(() => Importers.KeePass(file, "mauvais"), "mauvais mot de passe");
        var r = Importers.KeePass(file, "KeePass-Test-2026");
        Assert.Equal(2, r.Items.Count, "nombre d'entrées");
        var gh = r.Items.Single(i => i.Title == "GitHub");
        Assert.Equal("erc", gh.Field("username"));
        Assert.Equal("gh-nouveau", gh.Field("password"), "mot de passe courant (pas l'historique)");
        Assert.True(gh.Field("totp").StartsWith("otpauth://", StringComparison.Ordinal), "totp");
        Assert.True(gh.Tags.Contains("Internet"), "dossier → tag");
        var pin = gh.Custom.Single(c => c.Label == "Code PIN");
        Assert.Equal("1234", pin.Value); Assert.Equal("secret", pin.Type);
        var bank = r.Items.Single(i => i.Title == "Banque");
        Assert.Equal("moi", bank.Field("username")); Assert.Equal("B4nque!", bank.Field("password"));
    }

    [Test("CSV (Chrome, guillemets, retours à la ligne) et export CSV")]
    public static void Csv()
    {
        var csv = "name,url,username,password,note\r\nExemple,https://exemple.fr/login,alice,\"p,a\"\"ss\",\"ligne1\nligne2\"\r\n,https://sans-titre.org,bob,x,\r\n";
        var r = Importers.Csv(csv);
        Assert.Equal(2, r.Items.Count);
        Assert.Equal("p,a\"ss", r.Items[0].Field("password"));
        Assert.Equal("ligne1\nligne2", r.Items[0].Notes);
        Assert.Equal("sans-titre.org", r.Items[1].Title, "titre déduit de l'URL");
        var back = Importers.Csv(Importers.ToCsv(r.Items));
        Assert.Equal("p,a\"ss", back.Items[0].Field("password"), "aller-retour");
        Assert.Throws<ImportException>(() => Importers.Csv("a,b\n1,2"), "colonne password absente");
    }

    [Test("Bitwarden JSON : connexion, carte, dossier, champs, refus du JSON chiffré")]
    public static void Bitwarden()
    {
        const string json = """
        {"encrypted":false,"folders":[{"id":"f1","name":"Perso"}],"items":[
          {"type":1,"name":"Mail","folderId":"f1","favorite":true,"notes":"n","login":{"username":"u","password":"p","totp":"JBSWY3DPEHPK3PXP","uris":[{"uri":"https://mail.fr"}]},
           "fields":[{"name":"Q","value":"R","type":1}]},
          {"type":3,"name":"Visa","card":{"cardholderName":"E R","number":"4111111111111111","code":"123","expMonth":"3","expYear":"2029"}}]}
        """;
        var r = Importers.Bitwarden(json);
        var m = r.Items[0];
        Assert.Equal("p", m.Field("password")); Assert.True(m.Fav); Assert.True(m.Tags.Contains("Perso"));
        Assert.Equal("https://mail.fr", m.Field("url")); Assert.Equal("secret", m.Custom[0].Type);
        Assert.Equal(Categories.Card, r.Items[1].Category); Assert.Equal("03/29", r.Items[1].Field("expiry"));
        Assert.Throws<ImportException>(() => Importers.Bitwarden("{\"encrypted\":true,\"items\":[]}"));
    }

    [Test("1Password .1pux : connexion, 2FA, carte, éléments archivés ignorés")]
    public static void OnePux()
    {
        const string data = """
        {"accounts":[{"vaults":[{"attrs":{"name":"Privé"},"items":[
          {"categoryUuid":"001","favIndex":1,"overview":{"title":"Shop","url":"https://shop.fr","tags":["achats"]},
           "details":{"loginFields":[{"designation":"username","value":"e"},{"designation":"password","value":"s3cr3t"}],"notesPlain":"hi",
           "sections":[{"fields":[{"title":"one-time password","value":{"totp":"otpauth://totp/x?secret=JBSWY3DPEHPK3PXP"}},{"title":"PIN client","value":{"concealed":"0000"}}]}]}},
          {"categoryUuid":"002","overview":{"title":"CB"},"details":{"sections":[{"fields":[{"title":"number","value":{"creditCardNumber":"5500000000000004"}},{"title":"expiry date","value":{"monthYear":202812}}]}]}},
          {"categoryUuid":"001","state":"archived","overview":{"title":"Vieux"},"details":{}}]}]}]}
        """;
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true)) using (var w = new StreamWriter(z.CreateEntry("export.data").Open())) w.Write(data);
        ms.Position = 0;
        var r = Importers.OnePux(ms);
        Assert.Equal(2, r.Items.Count, "archivé ignoré");
        var s = r.Items[0];
        Assert.Equal("s3cr3t", s.Field("password")); Assert.True(s.Field("totp").Contains("JBSWY3DPEHPK3PXP", StringComparison.Ordinal));
        Assert.True(s.Tags.Contains("Privé") && s.Tags.Contains("achats") && s.Fav);
        Assert.Equal("0000", s.Custom.Single().Value);
        Assert.Equal("5500000000000004", r.Items[1].Field("number")); Assert.Equal("12/28", r.Items[1].Field("expiry"));
    }
}

public static class ToolTests
{
    [Test("kit d'urgence : PDF valide contenant la clé de récupération")]
    public static void Kit()
    {
        var code = Recovery.NewCode();
        var pdf = EmergencyKit.Pdf("Erc Martin", @"C:\Users\erc\Documents\Coffre.vault", code, new DateTime(2026, 11, 9));
        Assert.True(Encoding.ASCII.GetString(pdf, 0, 8).StartsWith("%PDF-1.4", StringComparison.Ordinal));
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "kit.pdf"); File.WriteAllBytes(path, pdf);
        if (File.Exists("/usr/bin/qpdf"))
        {
            var (rc, _) = Run("qpdf", $"--check \"{path}\"");
            Assert.Equal(0, rc, "qpdf --check");
        }
        if (File.Exists("/usr/bin/pdftotext"))
        {
            var (_, text) = Run("pdftotext", $"\"{path}\" -");
            Assert.True(text.Contains(code, StringComparison.Ordinal), "clé lisible dans le PDF");
            Assert.True(text.Contains("Kit d'urgence", StringComparison.Ordinal) && text.Contains("Créé le 9 novembre 2026", StringComparison.Ordinal), "accents WinAnsi");
        }
    }

    [Test("sauvegardes : archive vérifiée, rotation, restauration avec pièces jointes")]
    public static async Task BackupsWork()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault"); var bk = Path.Combine(dir, "bk");
        string attId;
        using (var s = VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "A" }))
        {
            var it = s.NewItem(Categories.Document); it.Title = "Passeport"; s.Upsert(it);
            attId = s.AddAttachment(it.Id, "scan.txt", Encoding.UTF8.GetBytes("contenu secret"), "text/plain").Id;
        }
        var first = Backups.Run(path, bk, keep: 2);
        for (var i = 0; i < 3; i++) { await Task.Delay(1100); Backups.Run(path, bk, keep: 2); }
        Assert.Equal(2, Backups.List(bk).Count, "rotation");
        Assert.False(File.Exists(first.Path), "la plus ancienne est supprimée");
        using (var z = ZipFile.OpenRead(Backups.List(bk)[0].Path))
            foreach (var e in z.Entries) { using var r = new StreamReader(e.Open()); Assert.False(r.ReadToEnd().Contains("Passeport", StringComparison.Ordinal), "rien en clair"); }
        File.Delete(path); Directory.Delete(path + ".pj", true);
        Backups.Restore(Backups.List(bk)[0].Path, path);
        using var s2 = await VaultSession.OpenAsync(path, Tmp.Pw);
        var item = s2.Items.Single();
        Assert.Equal("contenu secret", Encoding.UTF8.GetString(s2.ReadAttachment(item.Id, attId)));
        Assert.True(Backups.IsDue(null, "daily") && !Backups.IsDue(DateTime.Now, "daily") && !Backups.IsDue(null, "off"));
    }

    [Test("restaurer deux fois de suite garde le coffre d'origine (1.0.1)")]
    public static void RestoreTwice()
    {
        var dir = Directory.CreateTempSubdirectory("asukey-restore").FullName;
        try
        {
            var path = Path.Combine(dir, "A.vault"); var bk = Path.Combine(dir, "bk");
            using (VaultSession.Create(path, Tmp.Pw, null)) { }
            var zip = Backups.Run(path, bk).Path;
            using (var s = VaultSession.Create(Path.Combine(dir, "B.vault"), Tmp.Pw, null)) File.Copy(s.FilePath, path, true); // le coffre a changé depuis
            var original = File.ReadAllBytes(path);
            for (var i = 0; i < 3; i++) Backups.Restore(zip, path);
            var kept = Directory.GetFiles(dir, "A.vault.avant-restauration*");
            Assert.Equal(3, kept.Length, "une copie par restauration");
            Assert.True(File.ReadAllBytes(path + ".avant-restauration").AsSpan().SequenceEqual(original), "la première copie est intacte");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Test("envoi sécurisé : page autonome, déchiffrement avec le code, refus d'un mauvais code")]
    public static void Send()
    {
        var pkg = SecureSend.Create("Wi-Fi bureau", [new SendField("Réseau", "Bureau", false), new SendField("Mot de passe", "S3cret<script>", true)], "Bienvenue", TimeSpan.FromDays(7), "Erc <test>");
        Assert.False(pkg.Html.Contains("S3cret", StringComparison.Ordinal) || pkg.Html.Contains("Bienvenue", StringComparison.Ordinal), "rien en clair");
        Assert.True(pkg.Html.Contains("Erc &lt;test&gt;", StringComparison.Ordinal), "expéditeur échappé");
        Assert.True(pkg.Html.Contains("<title>Envoi sécurisé asukey</title>", StringComparison.Ordinal), "titre d'onglet asukey");
        Assert.False(pkg.Html.Contains("Envoi sécurisé Coffre", StringComparison.Ordinal), "plus de nom Coffre dans l'onglet");
        var d = SecureSend.Open(pkg.Html, pkg.Code.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal));
        Assert.Equal("S3cret<script>", d["fields"]![1]!["value"]!.GetValue<string>());
        var bad = Assert.Throws<VaultException>(() => SecureSend.Open(pkg.Html, "AAAAA-AAAAA-AAAAA-AAAAA"));
        Assert.Equal("PASSWORD", bad.Code);
    }

    [Test("traductions : chaque texte T(\"…\") de l'application Windows a ses versions anglaise et espagnole")]
    public static void L10n()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        if (dir == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var re = new System.Text.RegularExpressions.Regex("\\bT\\(\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        var missing = new List<string>(); var count = 0;
        foreach (var f in Directory.EnumerateFiles(Path.Combine(dir.FullName, "src", "Asukey.App"), "*.cs", SearchOption.AllDirectories))
            foreach (System.Text.RegularExpressions.Match m in re.Matches(File.ReadAllText(f)))
            {
                count++;
                var key = System.Text.RegularExpressions.Regex.Unescape(m.Groups[1].Value);
                if (!Strings.HasEnglish(key) || !Strings.HasSpanish(key)) missing.Add(key);
            }
        // Plural(n, "un", "plusieurs") : les deux formes.
        var plural = new System.Text.RegularExpressions.Regex("\\bPlural\\([^\"]*\"((?:[^\"\\\\]|\\\\.)*)\",\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        foreach (var f in Directory.EnumerateFiles(Path.Combine(dir.FullName, "src", "Asukey.App"), "*.cs", SearchOption.AllDirectories))
            foreach (System.Text.RegularExpressions.Match m in plural.Matches(File.ReadAllText(f)))
                foreach (var key in new[] { m.Groups[1].Value, m.Groups[2].Value })
                    if (!Strings.HasEnglish(key) || !Strings.HasSpanish(key)) missing.Add(key);
        Assert.True(count > 300, "textes trouvés : " + count);
        Assert.Equal(0, missing.Count, "traductions manquantes : " + string.Join(" | ", missing.Distinct().Take(10)));
        foreach (var label in new[] { "Très faible", "Faible", "Correct", "Fort", "Excellent" }) Assert.True(Strings.HasEnglish(label) && Strings.HasSpanish(label), label);
        Strings.Language = "en";
        try { Assert.Equal("Unlock", Strings.T("Déverrouiller")); Assert.Equal("PIN copied", Strings.T("{0} copié", "PIN")); }
        finally { Strings.Language = "fr"; }
        Strings.Language = "es";
        try
        {
            Assert.Equal("Desbloquear", Strings.T("Déverrouiller")); Assert.Equal("0 elementos", Strings.Plural(0, "{0} élément", "{0} éléments"));
            Assert.Equal("«Wi-Fi» caduca pronto", Strings.T("« {0} » expire bientôt", "Wi-Fi"));
            Assert.Equal("es-ES", Strings.Culture.Name);
            // Le temps pour casser un mot de passe se dit en entier dans la langue choisie, quelle que soit sa durée.
            for (var bits = 0; bits < 200; bits++) Assert.True(!Strength.CrackTime(bits).Contains("cass"), Strength.CrackTime(bits));
            Assert.Equal("se descifra al instante", Strength.CrackTime(10));
            Assert.Equal("millones de siglos para descifrarla", Strength.CrackTime(190));
        }
        finally { Strings.Language = "fr"; }
        Assert.Equal("es", Strings.For("es")); Assert.Equal("en", Strings.For("de")); Assert.Equal("fr", Strings.For("fr"));
        Assert.Equal("Déverrouiller", Strings.T("Déverrouiller"));
        // Singulier, pluriel et espaces insécables (1.0.2).
        Assert.Equal("0 élément", Strings.Plural(0, "{0} élément", "{0} éléments"));
        Assert.Equal("2 éléments", Strings.Plural(2, "{0} élément", "{0} éléments"));
        Assert.Equal("Rien ne correspond à «\u00A0Wi-Fi\u00A0».", Strings.T("Rien ne correspond à « {0} ».", "Wi-Fi"));
        Strings.Language = "en";
        try { Assert.Equal("0 items", Strings.Plural(0, "{0} élément", "{0} éléments")); Assert.Equal("1 item", Strings.Plural(1, "{0} élément", "{0} éléments")); }
        finally { Strings.Language = "fr"; }
    }

    internal static (int, string) Run(string exe, string args, string? stdin = null, Dictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin != null, UseShellExecute = false };
        if (env != null) foreach (var (k, v) in env) psi.Environment[k] = v;
        using var p = Process.Start(psi)!;
        if (stdin != null) { p.StandardInput.Write(stdin); p.StandardInput.Close(); }
        var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        return (p.ExitCode, o.Result + e.Result);
    }
}

public static class SshTests
{
    [Test("clés SSH : lecture des clés ssh-keygen (Ed25519, ECDSA, RSA, PEM), signature, réexport")]
    public static void Keys()
    {
        foreach (var name in new[] { "ssh_ed25519", "ssh_ecdsa", "ssh_rsa", "ssh_rsa_pem" })
        {
            var k = SshKey.Parse(File.ReadAllText(Vec.P(name)));
            var pub = File.ReadAllText(Vec.P(name + ".pub")).Trim().Split(' ');
            Assert.Equal(pub[0] + " " + pub[1], string.Join(' ', k.PublicKeyLine.Split(' ').Take(2)), name + " : clé publique");
            if (name != "ssh_rsa_pem") Assert.Equal(pub[2], k.Comment, name + " : commentaire");
            var data = Encoding.UTF8.GetBytes("bonjour");
            var sig = k.Sign(data, SshKey.RsaSha256);
            Assert.True(SshKey.Verify(k.PublicBlob, data, sig), name + " : signature");
            Assert.False(SshKey.Verify(k.PublicBlob, Encoding.UTF8.GetBytes("autre"), sig), name + " : signature falsifiée");
            var again = SshKey.Parse(k.ToOpenSsh());
            Assert.Equal(k.PublicKeyLine, again.PublicKeyLine, name + " : réexport");
        }
        foreach (var t in new[] { "ed25519", "ecdsa" })
        {
            var g = SshKey.Generate(t, "gen"); var d = Encoding.UTF8.GetBytes("x");
            Assert.True(SshKey.Verify(g.PublicBlob, d, g.Sign(d)), t + " générée");
        }
        Assert.Throws<SshException>(() => SshKey.Parse("-----BEGIN OPENSSH PRIVATE KEY-----\nAAAA\n-----END OPENSSH PRIVATE KEY-----"));
    }

    [Test("agent SSH : ssh-add -l et ssh-keygen -Y sign via le socket, refus si non approuvé")]
    public static async Task Agent()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/usr/bin/ssh-add")) { Console.WriteLine("     (ignoré : OpenSSH absent)"); return; }
        var dir = Tmp.Dir(); var sock = Path.Combine(dir, "agent.sock");
        var ed = SshKey.Generate("ed25519", "coffre-ed"); var ec = SshKey.Parse(File.ReadAllText(Vec.P("ssh_ecdsa")));
        var allow = true;
        var agent = new SshAgent(() => [ed, ec], (_, _) => Task.FromResult(allow));
        using var cts = new CancellationTokenSource();
        var serve = agent.ServeUnixAsync(sock, cts.Token);
        for (var i = 0; i < 50 && !File.Exists(sock); i++) await Task.Delay(20);
        var env = new Dictionary<string, string> { ["SSH_AUTH_SOCK"] = sock };
        var (rc, list) = ToolTests.Run("ssh-add", "-l", env: env);
        Assert.Equal(0, rc, "ssh-add -l : " + list);
        Assert.True(list.Contains(ed.Fingerprint, StringComparison.Ordinal) && list.Contains(ec.Fingerprint, StringComparison.Ordinal), "empreintes listées");

        var pubFile = Path.Combine(dir, "id.pub"); File.WriteAllText(pubFile, ed.PublicKeyLine + "\n");
        var msg = Path.Combine(dir, "msg.txt"); File.WriteAllText(msg, "message signé");
        (rc, var outp) = ToolTests.Run("ssh-keygen", $"-Y sign -f \"{pubFile}\" -n file \"{msg}\"", env: env);
        Assert.Equal(0, rc, "signature via l'agent : " + outp);
        var signers = Path.Combine(dir, "allowed"); File.WriteAllText(signers, "erc " + ed.PublicKeyLine + "\n");
        (rc, outp) = ToolTests.Run("ssh-keygen", $"-Y verify -f \"{signers}\" -I erc -n file -s \"{msg}.sig\"", stdin: "message signé");
        Assert.Equal(0, rc, "ssh-keygen vérifie la signature : " + outp);

        allow = false; File.Delete(msg + ".sig");
        (rc, _) = ToolTests.Run("ssh-keygen", $"-Y sign -f \"{pubFile}\" -n file \"{msg}\"", env: env);
        Assert.True(rc != 0, "refus quand l'usage n'est pas approuvé");
        await cts.CancelAsync(); await serve;
    }
}

public static class BridgeTests
{
    [Test("pont : correspondance d'origine pour le remplissage (sous-domaines, http refusé, sosie refusé)")]
    public static void Matching()
    {
        var it = new VaultItem { Id = "a", Category = Categories.Login };
        it.Fields["url"] = "https://www.exemple.fr/connexion";
        Assert.True(Asukey.Core.Bridge.BridgeServer.Matches(it, "https://exemple.fr"), "même hôte sans www");
        Assert.True(Asukey.Core.Bridge.BridgeServer.Matches(it, "https://compte.exemple.fr"), "sous-domaine");
        Assert.False(Asukey.Core.Bridge.BridgeServer.Matches(it, "http://exemple.fr"), "http refusé");
        Assert.False(Asukey.Core.Bridge.BridgeServer.Matches(it, "https://exemple.fr.evil.com"), "sosie refusé");
        Assert.False(Asukey.Core.Bridge.BridgeServer.Matches(it, "https://monexemple.fr"), "suffixe sans point refusé");
        it.Custom.Add(new CustomField { Id = "c", Label = "Autre site", Type = "url", Value = "autre.org" });
        Assert.True(Asukey.Core.Bridge.BridgeServer.Matches(it, "https://autre.org"), "adresse supplémentaire");
    }
}

public static class V006Tests
{
    [Test("0.0.6 : générateur de noms d'utilisateur (mots, aléatoire, alias +site)")]
    public static void Usernames()
    {
        var w = UsernameGenerator.Generate();
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(w, "^[a-zà-ÿ]+-[a-zà-ÿ]+[0-9]{2}$"), "mots : " + w);
        var r = UsernameGenerator.Generate(UsernameGenerator.RandomChars, 12);
        Assert.True(r.Length == 12 && char.IsLetter(r[0]), "aléatoire : " + r);
        Assert.Equal("erc+netflix@exemple.fr", UsernameGenerator.Generate(UsernameGenerator.EmailAlias, email: "erc+ancien@exemple.fr", site: "https://www.netflix.com/login"));
        Assert.Equal("erc+societe-generale@x.fr", UsernameGenerator.Generate(UsernameGenerator.EmailAlias, email: "erc@x.fr", site: "Société Générale"));
        Assert.Throws<FormatException>(() => UsernameGenerator.Generate(UsernameGenerator.EmailAlias, email: "pas-une-adresse"));
        Assert.Equal(3, UsernameGenerator.SecurityAnswer().Split(' ').Length);
    }

    [Test("0.0.6 : catalogue de services, Watchtower « passkeys disponibles »")]
    public static void Catalog()
    {
        Assert.Equal("Netflix", ServiceCatalog.Search("netf").First().Name);
        Assert.Equal("GitHub", ServiceCatalog.ForUrl("https://github.com/login")!.Name);
        Assert.True(ServiceCatalog.ForUrl("https://inconnu.example") == null);
        var gh = new VaultItem { Id = "g", Category = Categories.Login, Title = "GitHub" };
        gh.Fields["url"] = "https://github.com"; gh.Fields["password"] = "Tr3s-Long-Mot-de-Passe-Unique!";
        var r = Watchtower.Analyse([gh]);
        Assert.True(r.PasskeyAvailable.Contains("g") && r.TwoFactor.Contains("g"), "GitHub : passkey et 2FA disponibles");
    }

    [Test("0.0.6 : brouillons chiffrés, supprimés à l'enregistrement de l'élément")]
    public static async Task Drafts()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        string id;
        using (var s = VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "A" }))
        {
            var it = s.NewItem(Categories.Login); it.Title = "Brouillon secret"; it.Fields["password"] = "abc";
            s.SaveDraft(it); id = it.Id;
        }
        Assert.False(File.ReadAllText(path).Contains("Brouillon secret", StringComparison.Ordinal), "chiffré");
        using var s2 = await VaultSession.OpenAsync(path, Tmp.Pw);
        Assert.Equal(1, s2.Drafts.Count);
        var d = s2.Drafts[0].Clone();
        s2.Upsert(d);
        Assert.Equal(0, s2.Drafts.Count, "supprimé après enregistrement");
        Assert.Equal("Brouillon secret", s2.Get(id)!.Title);
    }
}
