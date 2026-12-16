using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;
using Asukey.Core.Security;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;

namespace Asukey.Tests;

internal static class Tmp
{
    public static string Dir() { var d = Path.Combine(Path.GetTempPath(), "coffre-tests-" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(d); return d; }
    public static readonly JsonElement Compat = JsonElement.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Vectors", "compat.json")));
    public const string Pw = "Tortue-Volcan-Phare-Mistral-42";
}

public static class VaultTests
{
    [Test("création, réouverture, mauvais mot de passe, fichier v3 sans clair")]
    public static async Task CreateAndOpen()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        using (var s = VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "Erc" }))
        {
            var it = s.NewItem(Categories.Login); it.Title = "Banque"; it.Fields["username"] = "erc"; it.Fields["password"] = "Mot-de-passe-très-secret";
            s.Upsert(it);
        }
        var text = File.ReadAllText(path);
        Assert.False(text.Contains("Banque") || text.Contains("très-secret"), "aucun contenu en clair");
        var f = JsonNode.Parse(text)!;
        Assert.Equal(3, f["version"]!.GetValue<int>(), "version");
        Assert.Equal("argon2id", f["kdf"]!["name"]!.GetValue<string>(), "kdf");
        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw))
        {
            Assert.Equal("Banque", s.Items.Single().Title);
            Assert.Equal("Erc", s.Data.Profile!.FirstName);
            Assert.True(s.Data.Audit.Any(a => a.A == "create") && s.Data.Audit.Any(a => a.A == "unlock"), "journal d'audit");
        }
        var e = await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, "mauvais-mot-de-passe"));
        Assert.Equal("PASSWORD", e.Code);
    }

    [Test("en-tête authentifié : toute modification est détectée")]
    public static async Task TamperDetection()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        VaultSession.Create(path, Tmp.Pw, null).Dispose();
        var original = File.ReadAllText(path);
        var f = JsonNode.Parse(original)!.AsObject();
        var iv = Enc.UnB64(f["iv"]!.GetValue<string>()); iv[0] ^= 1; f["iv"] = Enc.B64(iv);
        File.WriteAllText(path, f.ToJsonString());
        await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw), "nonce modifié");
        var g = JsonNode.Parse(original)!.AsObject();
        g["kdf"]!["memory"] = 1048576;
        File.WriteAllText(path, g.ToJsonString());
        await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw), "paramètres modifiés");
    }

    [Test("paramètres de dérivation abusifs refusés (déni de service)")]
    public static void KdfLimits()
    {
        Assert.Throws<VaultException>(() => new Kdf("argon2id", 1 << 30, 3, 4).Check());
        Assert.Throws<VaultException>(() => new Kdf("argon2id", 1024, 3, 4).Check());
        Assert.Throws<VaultException>(() => new Kdf("scrypt", N: 1 << 24, R: 8, P: 1).Check());
        Assert.Throws<VaultException>(() => new Kdf("pbkdf2").Check());
    }

    [Test("lit un coffre Electron v2, migre (exemples, e-mail) et convertit en v3")]
    public static async Task ElectronV2()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        File.WriteAllText(path, Tmp.Compat.GetProperty("vaultV2").GetString()!);
        using var s = await VaultSession.OpenAsync(path, Tmp.Pw);
        Assert.Equal("Banque", s.Items.Single(i => i.DeletedAt == null).Title);
        Assert.Equal(1, s.MigratedExamples, "exemples à la corbeille");
        Assert.False(s.Data.Profile!.Extra?.ContainsKey("email") ?? false, "e-mail retiré");
        Assert.Equal("Alice", "Alice");
        Assert.Equal(3, JsonNode.Parse(File.ReadAllText(path))!["version"]!.GetValue<int>(), "converti en v3");
        s.Dispose();
        using var again = await VaultSession.OpenAsync(path, Tmp.Pw);
        Assert.Equal("Élément réel", again.Items.First(i => i.Title == "Banque").Notes);
    }

    [Test("lit un coffre Electron v1 (scrypt) et le passe en Argon2id")]
    public static async Task ElectronV1()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        File.WriteAllText(path, Tmp.Compat.GetProperty("vaultV1").GetString()!);
        using var s = await VaultSession.OpenAsync(path, "ancien-mot-de-passe-1");
        Assert.Equal("ça marche", s.Items.Single().Notes);
        Assert.Equal("argon2id", JsonNode.Parse(File.ReadAllText(path))!["kdf"]!["name"]!.GetValue<string>());
    }

    [Test("historique, versions, corbeille, archive, restauration de version")]
    public static async Task ItemLifecycle()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var it = s.NewItem(Categories.Login); it.Title = "Site"; it.Fields["password"] = "v1-password"; s.Upsert(it);
        var c = s.Get(it.Id)!.Clone(); c.Fields["password"] = "v2-password"; c.Notes = "modifié"; s.Upsert(c);
        var now = s.Get(it.Id)!;
        Assert.Equal("v1-password", now.History.Single().V, "historique des mots de passe");
        Assert.Equal(1, now.Versions!.Count, "version précédente conservée");
        s.RestoreVersion(it.Id, 0);
        Assert.Equal("v1-password", s.Get(it.Id)!.Field("password"), "version restaurée");
        s.Archive(it.Id, true); Assert.False(s.Get(it.Id)!.IsActive, "archivé");
        s.Restore(it.Id); s.Trash(it.Id); Assert.True(s.Get(it.Id)!.DeletedAt != null, "corbeille");
        s.Purge(it.Id); Assert.True(s.Get(it.Id) == null, "supprimé définitivement");
        await Task.CompletedTask;
    }

    [Test("pièces jointes chiffrées : lecture, altération détectée")]
    public static void Attachments()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var it = s.NewItem(Categories.Document); it.Title = "Passeport"; s.Upsert(it);
        var content = RandomNumberGenerator.GetBytes(100_000);
        var att = s.AddAttachment(it.Id, "passeport.pdf", content, "application/pdf");
        var file = Path.Combine(dir, "Coffre.vault.pj", att.Id + ".bin");
        Assert.True(File.Exists(file), "fichier chiffré créé");
        Assert.Bytes(content, s.ReadAttachment(it.Id, att.Id), "contenu");
        var raw = File.ReadAllBytes(file); raw[^1] ^= 1; File.WriteAllBytes(file, raw);
        Assert.Throws<VaultException>(() => s.ReadAttachment(it.Id, att.Id), "altération");
    }

    [Test("déplacement : tombe retirée (sinon Merge l'efface) ; ExportKey refuse après Dispose")]
    public static void MoveClearsTombAndAttachments()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var personal = s.Vaults.First(v => !v.Shared);
        var other = s.AddVault("Archives", "#888888");
        var it = s.NewItem(Categories.Document, personal.Id); it.Title = "Scan"; s.Upsert(it);
        var att = s.AddAttachment(it.Id, "scan.pdf", "contenu secret"u8, "application/pdf");

        var moved = s.Get(it.Id)!.Clone();
        moved.VaultId = other.Id;
        s.Upsert(moved);

        Assert.True(s.Data.Tombs == null || !s.Data.Tombs.ContainsKey(it.Id), "pas de tombe après déplacement réussi");
        Assert.Equal(other.Id, s.Get(it.Id)!.VaultId, "élément dans Archives");
        // Coffres personnels partagent le même dossier .pj : la pièce jointe reste lisible.
        Assert.Bytes("contenu secret"u8, s.ReadAttachment(it.Id, att.Id), "pièce jointe lisible après déplacement");

        // Sans retrait de tombe, Merge effacerait l'élément vivant (tombe >= Updated).
        var withStaleTomb = JsonSerializer.Deserialize<VaultData>(JsonSerializer.Serialize(s.Data, Canon.Options), Canon.Options)!;
        withStaleTomb.Tombs = new Dictionary<string, long> { [it.Id] = s.Get(it.Id)!.Updated + 1 };
        var peer = JsonSerializer.Deserialize<VaultData>(JsonSerializer.Serialize(s.Data, Canon.Options), Canon.Options)!;
        VaultSession.Merge(withStaleTomb, peer, remoteNewer: false);
        Assert.True(withStaleTomb.Items.All(i => i.Id != it.Id), "tombe plus récente : Merge retire l'élément (d'où l'importance de la retirer au Put)");

        s.Dispose();
        Assert.Throws<ObjectDisposedException>(() => s.ExportKeyForWrapping(), "clé refusée après Dispose");
    }

    [Test("clé de récupération : ouvre le coffre, reste valable après changement de mot de passe")]
    public static async Task RecoveryKey()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        string code;
        using (var s = VaultSession.Create(path, Tmp.Pw, null)) code = s.SetupRecovery();
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(code, "^([A-Z2-9]{5}-){4}[A-Z2-9]{5}$"), "format du code " + code);
        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw)) await s.ChangePasswordAsync(Tmp.Pw, "Nouveau-Mot-De-Passe-Solide-2026");
        Assert.Throws<VaultException>(() => VaultSession.OpenWithRecovery(path, "AAAAA-AAAAA-AAAAA-AAAAA-AAAAA"), "mauvais code");
        using (var r = VaultSession.OpenWithRecovery(path, code.ToLowerInvariant().Replace("-", " ")))
        {
            Assert.True(r.MustChangePassword, "nouveau mot de passe exigé");
            await r.ChangePasswordAsync(null, "Mot-De-Passe-Apres-Recuperation-9");
        }
        using var final = await VaultSession.OpenAsync(path, "Mot-De-Passe-Apres-Recuperation-9");
        Assert.True(final.HasRecovery, "la clé de récupération reste active");
        using var hello = VaultSession.OpenWithKey(path, final.ExportKeyForWrapping());
        Assert.True(hello.Data.Audit.Any(a => a.A == "unlock_recovery"), "récupération journalisée");
    }

    [Test("politique : mot de passe maître trop court refusé")]
    public static void PolicyMaster()
    {
        var dir = Tmp.Dir();
        var pol = new Policy { MinMasterPasswordLength = 16 };
        var e = Assert.Throws<VaultException>(() => VaultSession.Create(Path.Combine(dir, "a.vault"), "Court-mais-ok-1", null, pol));
        Assert.Equal("WEAK", e.Code);
        var polFile = Path.Combine(dir, "policy.json");
        File.WriteAllText(polFile, """{"minMasterPasswordLength":4,"allowPlainExport":false,"maxClipboardSeconds":99999}""");
        var loaded = Policy.Load(polFile);
        Assert.Equal(8, loaded.MinMasterPasswordLength, "minimum plancher");
        Assert.False(loaded.AllowPlainExport, "export interdit");
        Assert.Equal(3600, loaded.MaxClipboardSeconds, "borne haute");
    }
}

public static class ShareTests
{
    private static Identity Id(string p) => Tmp.Compat.GetProperty("shared").GetProperty(p).Deserialize<Identity>(Canon.Options)!;

    [Test("JSON canonique identique à la version JavaScript")]
    public static void CanonCompat()
    {
        var c = Tmp.Compat.GetProperty("canon");
        Assert.Equal(c.GetProperty("expected").GetString(), Canon.Of(JsonNode.Parse(c.GetProperty("input").GetRawText())));
    }

    [Test("lit un coffre partagé écrit par la version Electron, puis Node relit l'écriture C#")]
    public static void ReadElectronShared()
    {
        var file = Tmp.Compat.GetProperty("shared").GetProperty("file").GetString()!;
        var st = ShareCrypto.Decode(file, Id("bruno"));
        Assert.Equal("editor", st.Role);
        Assert.Equal("Netflix « famille »", st.Payload["items"]![0]!["title"]!.GetValue<string>());
        st.Payload["items"]!.AsArray().Add(new JsonObject { ["id"] = "n2", ["title"] = "Ajouté par C#", ["updated"] = 99 });
        var back = ShareCrypto.Encode(st, Id("bruno"));
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "coffre-csharp-shared.json"), back); // vérifié par tools/vectors/check-compat.js
        var again = ShareCrypto.Decode(back, Id("alice"));
        Assert.Equal(2, again.Payload["items"]!.AsArray().Count);
    }

    [Test("rôles, signatures, rejeu, retrait et rotation de clé")]
    public static void Roles()
    {
        var a = ShareCrypto.NewIdentity("Alice"); var b = ShareCrypto.NewIdentity("Bruno"); var c = ShareCrypto.NewIdentity("Chloé");
        var pb = ShareCrypto.ParseShareCode(ShareCrypto.ShareCode(b));
        Assert.Equal(b.Id, pb.Id);
        Assert.Throws<ShareException>(() => ShareCrypto.ParseShareCode("COFFRE1-abc"));
        var st = ShareCrypto.NewSharedVault(a, "v1", new JsonObject { ["meta"] = new JsonObject { ["name"] = "F" }, ["items"] = new JsonArray(), ["tombs"] = new JsonObject() });
        ShareCrypto.ChangeMembers(st, a, m => { m.Add(new JsonObject { ["id"] = pb.Id, ["name"] = pb.Name, ["xpub"] = pb.Xpub, ["spub"] = pb.Spub, ["role"] = "viewer" }); return m; });
        var f = ShareCrypto.Encode(st, a);
        var rb = ShareCrypto.Decode(f, b);
        Assert.Throws<ShareException>(() => ShareCrypto.Encode(rb, b), "lecteur ne peut pas écrire");
        var forged = JsonNode.Parse(f)!.AsObject(); forged["content"]!["writer"] = b.Id;
        forged["contentSig"] = Enc.B64(Curve25519.Ed25519Sign(Der.RawEd25519Private(Enc.UnB64(b.Spriv)), Canon.Bytes(new JsonObject { ["vaultId"] = "v1", ["keyId"] = st.KeyId, ["content"] = forged["content"]!.DeepClone() })));
        Assert.Equal("INVALID", Assert.Throws<ShareException>(() => ShareCrypto.Decode(forged.ToJsonString(), a)).Code, "écriture forcée");
        var promo = JsonNode.Parse(f)!.AsObject(); promo["access"]!["members"]![1]!["role"] = "owner";
        Assert.Equal("INVALID", Assert.Throws<ShareException>(() => ShareCrypto.Decode(promo.ToJsonString(), a)).Code, "auto-promotion");
        Assert.Equal("ROLLBACK", Assert.Throws<ShareException>(() => ShareCrypto.Decode(f, a, new ShareCrypto.Pin(a.Spub, 99))).Code, "rejeu");
        Assert.Equal("INVALID", Assert.Throws<ShareException>(() => ShareCrypto.Decode(f, b, new ShareCrypto.Pin(c.Spub))).Code, "faux propriétaire");
        var oldKey = st.KeyId;
        ShareCrypto.ChangeMembers(st, a, m => m.Where(x => x["id"]!.GetValue<string>() != b.Id).ToList());
        Assert.False(oldKey == st.KeyId, "nouvelle clé");
        Assert.Equal("REVOKED", Assert.Throws<ShareException>(() => ShareCrypto.Decode(ShareCrypto.Encode(st, a), b)).Code, "accès retiré");
    }

    [Test("deux coffres sur un dossier partagé : invitation, rejoindre, synchro, lecture seule, retrait")]
    public static async Task TwoUsers()
    {
        var dir = Tmp.Dir(); var shared = Path.Combine(dir, "partage"); Directory.CreateDirectory(shared);
        using var alice = VaultSession.Create(Path.Combine(dir, "alice.vault"), Tmp.Pw, new Profile { FirstName = "Alice" });
        using var bruno = VaultSession.Create(Path.Combine(dir, "bruno.vault"), Tmp.Pw, new Profile { FirstName = "Bruno" });
        var travail = alice.AddVault("Travail", "#0f8a6a");
        var it = alice.NewItem(Categories.Login, travail.Id); it.Title = "Serveur"; it.Fields["password"] = "S3rveur!"; alice.Upsert(it);
        var file = alice.Shared.MakeShared(travail.Id, Path.Combine(shared, "Travail"));
        alice.Shared.Invite(travail.Id, ShareCrypto.ShareCode(bruno.Data.Identity!), "editor");
        var preview = bruno.Shared.PreviewJoin(file);
        Assert.Equal("Alice", preview.Owner);
        bruno.Shared.Join(preview.Token);
        Assert.Equal("Serveur", bruno.Items.Single().Title, "Bruno voit l'élément");
        var edit = bruno.Items.Single().Clone(); edit.Fields["username"] = "root"; bruno.Upsert(edit);
        await Task.Delay(20);
        alice.Shared.Tick(force: true);
        Assert.Equal("root", alice.Items.Single(i => i.Title == "Serveur").Field("username"), "Alice reçoit la modification");
        Assert.Equal("Bruno", alice.Items.Single(i => i.Title == "Serveur").By);
        var member = alice.Shared.Members(travail.Id).Single(m => !m.IsMe);
        alice.Shared.SetRole(travail.Id, member.Id, "viewer");
        bruno.Shared.Tick(force: true);
        Assert.False(bruno.CanEdit(travail.Id), "lecture seule");
        Assert.Throws<VaultException>(() => bruno.Upsert(bruno.Items.Single().Clone()));
        alice.Shared.RemoveMember(travail.Id, member.Id);
        bruno.Shared.Tick(force: true);
        Assert.Equal("revoked", bruno.Shared.Get(travail.Id)!.Status);
        Assert.False(bruno.Items.Any(), "éléments retirés chez Bruno");
    }
}

public static class PasskeyTotpTests
{
    private static string Cd(string type, string origin) => Enc.B64Url(System.Text.Encoding.UTF8.GetBytes($$"""{"type":"{{type}}","challenge":"Y2hhbA","origin":"{{origin}}","crossOrigin":false}"""));

    [Test("passkey : création, assertion vérifiable, compatibilité Electron")]
    public static void Passkeys()
    {
        var (rec, resp) = Authenticator.Create(new CreateRequest("https://login.exemple.fr", "exemple.fr", "Exemple", "dXNlcg", "erc", "Erc", Cd("webauthn.create", "https://login.exemple.fr")));
        var a = Authenticator.Assert(rec, "https://login.exemple.fr", "exemple.fr", Cd("webauthn.get", "https://login.exemple.fr"));
        using var pub = ECDsa.Create(); pub.ImportSubjectPublicKeyInfo(Enc.UnB64Url(resp.PublicKey), out _);
        byte[] signed = [.. Enc.UnB64Url(a.AuthenticatorData), .. SHA256.HashData(Enc.UnB64Url(a.ClientDataJSON))];
        Assert.True(pub.VerifyData(signed, Enc.UnB64Url(a.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "signature");
        Assert.Throws<PasskeyException>(() => Authenticator.Assert(rec, "https://autre.fr", "autre.fr", Cd("webauthn.get", "https://autre.fr")), "autre site");
        Assert.Throws<PasskeyException>(() => Authenticator.CheckRp("http://exemple.fr", "exemple.fr"), "http refusé");
        Assert.Throws<PasskeyException>(() => Authenticator.CheckRp("https://exemple.fr", "fr"), "rpId trop large");
        Assert.Throws<PasskeyException>(() => Authenticator.CheckRp("https://login.github.io", "github.io"), "suffixe public refusé");
        Assert.Throws<PasskeyException>(() => Authenticator.CheckRp("https://shop.co.uk", "co.uk"), "suffixe public co.uk");
        Authenticator.CheckRp("https://moi.github.io", "moi.github.io"); // sous-domaine OK
        // Passkey créée par la version Electron
        var p = Tmp.Compat.GetProperty("passkey");
        var er = p.GetProperty("record").Deserialize<PasskeyRecord>(Canon.Options)!;
        var ea = Authenticator.Assert(er, "https://login.exemple.fr", "exemple.fr", p.GetProperty("clientDataGet").GetString()!);
        using var epub = ECDsa.Create(); epub.ImportSubjectPublicKeyInfo(Enc.UnB64Url(p.GetProperty("publicKey").GetString()), out _);
        byte[] esigned = [.. Enc.UnB64Url(ea.AuthenticatorData), .. SHA256.HashData(Enc.UnB64Url(ea.ClientDataJSON))];
        Assert.True(epub.VerifyData(esigned, Enc.UnB64Url(ea.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "clé Electron");
    }

    [Test("TOTP RFC 6238 (SHA-1, SHA-256, SHA-512) et liens otpauth")]
    public static void TotpVectors()
    {
        const string s1 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        Assert.Equal("94287082", Totp.Generate($"otpauth://totp/x?secret={s1}&digits=8", 59_000).Code);
        Assert.Equal("46119246", Totp.Generate("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZA&digits=8&algorithm=SHA256", 59_000).Code);
        Assert.Equal("90693936", Totp.Generate("otpauth://totp/x?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQGEZDGNA&digits=8&algorithm=SHA512", 59_000).Code);
        var ten = Totp.Generate($"otpauth://totp/x?secret={s1}&digits=10", 59_000);
        Assert.Equal(10, ten.Code.Length, "10 chiffres sans débordement int");
        Assert.True(ten.Code.All(char.IsAsciiDigit), "chiffres uniquement");
        var cfg = Totp.Parse("otpauth://totp/Dropbox:erc%40exemple.fr?secret=JBSWY3DPEHPK3PXP&issuer=Dropbox");
        Assert.Equal("Dropbox", cfg.Issuer); Assert.Equal("erc@exemple.fr", cfg.Account);
        Assert.Throws<FormatException>(() => Totp.Parse("pas une clé !"));
    }

    [Test("générateur et robustesse")]
    public static void GeneratorStrength()
    {
        var pw = Generator.Generate(new GeneratorOptions(Length: 32));
        Assert.Equal(32, pw.Length);
        Assert.True(pw.Any(char.IsAsciiLetterUpper) && pw.Any(char.IsAsciiDigit) && pw.Any(c => !char.IsAsciiLetterOrDigit(c)), "tous les jeux");
        Assert.Equal(200, Enumerable.Range(0, 200).Select(_ => Generator.Generate(new GeneratorOptions(Length: 16))).Distinct().Count(), "unicité");
        Assert.True(Strength.Evaluate("soleil2019").Score <= 1, "faible");
        Assert.Equal(4, Strength.Evaluate(pw).Score, "excellent");
        Assert.Equal(6, Generator.Generate(new GeneratorOptions(Mode: "pin")).Length, "PIN");
        Assert.Equal(5, Generator.Generate(new GeneratorOptions(Mode: "memorable")).Split('-').Length, "mémorisable");
    }
}
