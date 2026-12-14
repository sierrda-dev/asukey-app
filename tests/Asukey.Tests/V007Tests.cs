using System.Text.Json.Nodes;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.0.7 « Partager et protéger » : clé secrète, Mode voyage, envoi sécurisé nominatif, échéances.</summary>
public static class V007Tests
{
    [Test("clé secrète : format, normalisation, identifiant stable")]
    public static void SecretKeyFormat()
    {
        var k = SecretKey.New();
        var f = SecretKey.Format(k);
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(f, "^C7-[A-Z2-9]{6}(-[A-Z2-9]{5}){4}$"), "format " + f);
        Assert.Equal(SecretKey.Normalize(k), SecretKey.Normalize(f.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal)), "normalisation");
        Assert.Equal(SecretKey.IdOf(k), SecretKey.IdOf(f), "identifiant");
        Assert.Throws<VaultException>(() => SecretKey.Normalize("C7-ABC"), "trop courte");
        Assert.Throws<VaultException>(() => SecretKey.Normalize("C7" + new string('O', 26)), "lettre hors alphabet");
    }

    [Test("clé secrète : exigée sur un nouvel appareil, mémorisée ensuite, désactivable")]
    public static async Task SecretKeyFlow()
    {
        var store = new MemorySecretKeyStore();
        var previous = VaultSession.SecretKeys;
        VaultSession.SecretKeys = store;
        try
        {
            var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
            string key;
            using (var s = VaultSession.Create(path, Tmp.Pw, null))
            {
                var it = s.NewItem(Categories.Login); it.Title = "Banque"; s.Upsert(it);
                key = await s.EnableSecretKeyAsync(Tmp.Pw);
                Assert.True(s.HasSecretKey, "clé active");
                Assert.True(await s.VerifyPasswordAsync(Tmp.Pw), "vérification avec la clé");
            }
            Assert.False(File.ReadAllText(path).Contains(SecretKey.Normalize(key), StringComparison.Ordinal), "clé absente du fichier");
            // Même appareil : la clé est dans le magasin.
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw)) Assert.Equal("Banque", s.Items.Single().Title);

            // Nouvel appareil : magasin vide.
            VaultSession.SecretKeys = new MemorySecretKeyStore();
            var e = await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw));
            Assert.Equal("SECRET_KEY", e.Code);
            var wrong = await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw, null, SecretKey.Format(SecretKey.New())));
            Assert.Equal("SECRET_KEY_WRONG", wrong.Code);
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw, null, key.ToLowerInvariant()))
            {
                Assert.Equal("Banque", s.Items.Single().Title);
                // Changer le mot de passe conserve la clé secrète.
                await s.ChangePasswordAsync(Tmp.Pw, Tmp.Pw + "-2");
            }
            var bad = await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw));
            Assert.Equal("PASSWORD", bad.Code);
            VaultSession.SecretKeys = new MemorySecretKeyStore();
            await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw + "-2"), "toujours exigée après changement");
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw + "-2", null, key))
            {
                // La clé de récupération ne dépend pas de la clé secrète.
                var code = s.SetupRecovery();
                await s.DisableSecretKeyAsync(Tmp.Pw + "-2");
                Assert.Equal(null, s.SecretKeyId, "désactivée");
                _ = code;
            }
            VaultSession.SecretKeys = new MemorySecretKeyStore();
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw + "-2")) Assert.Equal(1, s.Items.Count(), "ouverture sans clé après désactivation");
        }
        finally { VaultSession.SecretKeys = previous; }
    }

    [Test("Mode voyage : archive chiffrée, coffres retirés puis réintégrés avec leurs pièces jointes")]
    public static async Task TravelMode()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        var archive = Path.Combine(dir, "voyage" + Travel.Extension);
        string workId, personalId, attId;
        using (var s = VaultSession.Create(path, Tmp.Pw, null))
        {
            var personal = s.NewItem(Categories.Login); personal.Title = "Messagerie perso"; personal.Fields["password"] = "perso-123"; s.Upsert(personal);
            personalId = personal.Id;
            var work = s.AddVault("Travail", "#7c4dff");
            var w = s.NewItem(Categories.Login); w.VaultId = work.Id; w.Title = "VPN Travail"; w.Fields["password"] = "Secret-VPN-Travail"; s.Upsert(w);
            workId = w.Id;
            attId = s.AddAttachment(w.Id, "plan.txt", "plan confidentiel"u8).Id;

            Assert.Throws<VaultException>(() => Travel.Enable(s, archive), "aucun coffre sûr");
            s.SetSafeForTravel(personal.VaultId, true);
            var plan = Travel.Preview(s);
            Assert.Equal(1, plan.Leaving.Count, "un coffre retiré");
            Assert.Equal(1, plan.Items, "un élément retiré");
            Assert.Equal(1, plan.Attachments, "une pièce jointe retirée");

            var st = Travel.Enable(s, archive);
            Assert.Equal(1, st.Items);
            Assert.True(s.Get(workId) == null, "élément retiré de la session");
            Assert.True(s.Get(personalId) != null, "coffre sûr conservé");
            Assert.Throws<VaultException>(() => s.SetSafeForTravel(personal.VaultId, false), "réglage figé pendant le voyage");
        }
        Assert.False(File.ReadAllText(path).Contains("Travail", StringComparison.Ordinal), "rien en clair");
        Assert.False(File.Exists(Path.Combine(path + ".pj", attId + ".bin")), "pièce jointe retirée du disque");
        var raw = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(archive));
        Assert.False(raw.Contains("VPN", StringComparison.Ordinal) || raw.Contains("Secret-VPN", StringComparison.Ordinal), "archive chiffrée");

        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw))
        {
            Assert.True(s.Data.Travel != null, "état enregistré");
            Assert.Equal(1, s.Data.Vaults.Count, "un seul coffre sur l'appareil");
            // Une archive d'un autre coffre est refusée.
            var otherPath = Path.Combine(dir, "Autre.vault");
            using (var o = VaultSession.Create(otherPath, Tmp.Pw, null))
            {
                var e = Assert.Throws<VaultException>(() => Travel.Disable(o, archive));
                Assert.Equal("TRAVEL_OFF", e.Code);
            }
            var n = Travel.Disable(s, archive);
            Assert.Equal(1, n, "réintégré");
            Assert.Equal("Secret-VPN-Travail", s.Get(workId)!.Field("password"));
            Assert.Equal("plan confidentiel", System.Text.Encoding.UTF8.GetString(s.ReadAttachment(workId, attId)), "pièce jointe restaurée");
            Assert.True(s.Data.Travel == null, "voyage terminé");
            Assert.Throws<VaultException>(() => Travel.Disable(s, archive), "pas deux fois");
        }
    }

    [Test("Mode voyage : une archive modifiée est refusée")]
    public static void TravelTamper()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        var archive = Path.Combine(dir, "v" + Travel.Extension);
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        s.SetSafeForTravel(s.NewItem(Categories.Login).VaultId, true);
        var work = s.AddVault("Travail", "#7c4dff");
        var w = s.NewItem(Categories.Note); w.VaultId = work.Id; w.Title = "Note"; s.Upsert(w);
        Travel.Enable(s, archive);
        using (var zip = System.IO.Compression.ZipFile.Open(archive, System.IO.Compression.ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("voyage.json")!;
            string json; using (var r = new StreamReader(entry.Open())) json = r.ReadToEnd();
            var node = JsonNode.Parse(json)!.AsObject();
            var ct = Asukey.Core.Crypto.Enc.UnB64(node["ct"]!.GetValue<string>()); ct[0] ^= 1; node["ct"] = Asukey.Core.Crypto.Enc.B64(ct);
            entry.Delete();
            using var wr = new StreamWriter(zip.CreateEntry("voyage.json").Open()); wr.Write(node.ToJsonString());
        }
        Assert.Throws<VaultException>(() => Travel.Disable(s, archive), "archive modifiée");
        Assert.True(s.Data.Travel != null, "toujours en voyage");
    }

    [Test("envoi sécurisé v2 : un code par destinataire, historique des envois")]
    public static void SendRecipients()
    {
        var pkg = SecureSend.Create("Wi-Fi", [new SendField("Mot de passe", "Wifi-Secret-42", true)], "", TimeSpan.FromHours(1), "Erc", ["Marie", "Paul", "marie", " "]);
        Assert.Equal(2, pkg.Codes.Count, "doublons et vides retirés");
        Assert.False(pkg.Html.Contains("Wifi-Secret", StringComparison.Ordinal), "rien en clair");
        Assert.False(pkg.Html.Contains(pkg.Codes["Marie"], StringComparison.Ordinal), "codes absents de la page");
        var m = SecureSend.Open(pkg.Html, pkg.Codes["Marie"]);
        Assert.Equal("Marie", m["recipient"]!.GetValue<string>());
        Assert.Equal("Wifi-Secret-42", m["fields"]![0]!["value"]!.GetValue<string>());
        Assert.Equal("Paul", SecureSend.Open(pkg.Html, pkg.Codes["Paul"])["recipient"]!.GetValue<string>());
        Assert.Equal("PASSWORD", Assert.Throws<VaultException>(() => SecureSend.Open(pkg.Html, "AAAAA-AAAAA-AAAAA-AAAAA")).Code);
        Assert.True(pkg.Expires - DateTimeOffset.UtcNow < TimeSpan.FromMinutes(61), "expiration d'une heure");

        // Sans destinataire : un seul code (compatibilité avec la 0.0.6).
        var anon = SecureSend.Create("x", [new SendField("a", "b", false)], "", TimeSpan.FromDays(1), "Erc");
        Assert.Equal(1, anon.Codes.Count);
        Assert.Equal("", anon.Codes.Keys.Single());
        Assert.Equal("b", SecureSend.Open(anon.Html, anon.Code)["fields"]![0]!["value"]!.GetValue<string>());

        var dir = Tmp.Dir();
        using var s = VaultSession.Create(Path.Combine(dir, "Coffre.vault"), Tmp.Pw, null);
        var it = s.NewItem(Categories.Wifi); it.Title = "Wi-Fi"; s.Upsert(it);
        s.RecordSend(it, pkg.Codes.Keys.ToList(), pkg.Expires, Path.Combine(dir, "envoi.html"));
        Assert.Equal(1, s.Sends.Count);
        Assert.Equal("Marie, Paul", string.Join(", ", s.Sends[0].Recipients));
        Assert.Equal("envoi.html", s.Sends[0].File, "nom de fichier seul");
        Assert.True(s.Data.Audit.Any(a => a.A == "send" && a.D == "Marie, Paul"), "journal");
        s.ForgetSends(it.Id);
        Assert.Equal(0, s.Sends.Count);
    }

    [Test("échéances : cartes, documents, pièces d'identité, formats de date")]
    public static void Expiries()
    {
        static VaultItem Item(string cat, string key, string value) { var i = new VaultItem { Id = Guid.NewGuid().ToString("N"), Category = cat, Title = cat }; i.Fields[key] = value; return i; }
        var soon = DateTime.Today.AddDays(10);
        var card = Item(Categories.Card, "expiry", DateTime.Today.ToString("MM/yy", System.Globalization.CultureInfo.InvariantCulture));
        var passport = Item(Categories.Identity, "idExpires", soon.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture));
        var doc = Item(Categories.Document, "expires", soon.AddDays(5).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var later = Item(Categories.Document, "expires", DateTime.Today.AddYears(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var old = Item(Categories.Document, "expires", "2001-01-01");
        var junk = Item(Categories.Document, "expires", "bientôt");
        var up = Watchtower.Upcoming([card, passport, doc, later, old, junk], 30);
        Assert.Equal(3, up.Count, "trois échéances");
        Assert.Equal(soon, Watchtower.ExpiryOf(passport), "JJ/MM/AAAA");
        Assert.True(up[0].When <= up[1].When && up[1].When <= up[2].When, "triées par date");
        var report = Watchtower.Analyse([card, passport, doc, later]);
        Assert.True(report.Expiring.Contains(passport.Id) && report.Expiring.Contains(doc.Id) && !report.Expiring.Contains(later.Id), "Watchtower");
    }

    [Test("kit d'urgence : la clé secrète apparaît quand elle est fournie")]
    public static void KitWithSecretKey()
    {
        var sk = SecretKey.Format(SecretKey.New());
        var pdf = System.Text.Encoding.Latin1.GetString(EmergencyKit.Pdf("Erc", @"C:\Coffre.vault", "AAAAA-BBBBB", DateTime.Now, sk));
        Assert.True(pdf.Contains(sk, StringComparison.Ordinal), "clé secrète présente");
        var without = System.Text.Encoding.Latin1.GetString(EmergencyKit.Pdf("Erc", @"C:\Coffre.vault", "AAAAA-BBBBB", DateTime.Now));
        Assert.False(without.Contains("C7-", StringComparison.Ordinal), "absente sinon");
    }
}
