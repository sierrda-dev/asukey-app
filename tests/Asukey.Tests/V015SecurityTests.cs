using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.5 : sécurité des données (signature des versions, retour en arrière, Argon2id, robustesse).</summary>
public static class V015SecurityTests
{
    private static readonly Kdf Cheap = new("argon2id", Memory: 19456, Passes: 2, Parallelism: 1);

    private static async Task<T> WithTarget<T>(Kdf? target, Func<Task<T>> f)
    {
        var before = Kdf.TargetOverride;
        Kdf.TargetOverride = target;
        try { return await f(); } finally { Kdf.TargetOverride = before; }
    }

    private static JsonObject Header(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    /* ---------------- Argon2id réglé selon l'appareil ---------------- */

    [Test("Argon2id : réglage calibré parmi les paliers, jamais sous 64 Mio")]
    public static async Task CalibratedKdf()
    {
        var k = await WithTarget(null, () => Task.FromResult(Kdf.Target));
        Assert.True(Kdf.Ladder.Contains(k), "palier connu : " + k);
        Assert.True(k.Memory >= 65536, "au moins 64 Mio");
        Assert.True(Kdf.Default.IsWeakerThan(Kdf.Ladder[0]) && !Kdf.Ladder[0].IsWeakerThan(Kdf.Default), "comparaison");
        Assert.False(Kdf.Default.IsWeakerThan(Kdf.Default), "égal : pas plus faible");
        Assert.True(new Kdf("scrypt", N: 1 << 15, R: 8, P: 1).IsWeakerThan(Kdf.Default), "scrypt toujours plus faible");
        foreach (var l in Kdf.Ladder) l.Check();
    }

    [Test("Argon2id : un coffre plus faible est ré-enveloppé au déverrouillage, sans rien casser")]
    public static async Task KdfUpgradeOnUnlock()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        byte[] dek;
        using (var s = await WithTarget(Cheap, () => Task.FromResult(VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "A" }))))
        {
            var it = s.NewItem(Categories.Login); it.Title = "Banque"; it.Fields["password"] = "x-Y-z-123!"; s.Upsert(it);
            dek = s.ExportKeyForWrapping();
        }
        Assert.Equal(19456, Header(path)["kdf"]!["memory"]!.GetValue<int>(), "créé au réglage faible");

        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw)) // cible des tests : 64 Mio
            Assert.True(s.Data.Audit.Any(a => a.A == "kdf_upgrade"), "noté dans le journal");
        var h = Header(path);
        Assert.Equal(65536, h["kdf"]!["memory"]!.GetValue<int>(), "ré-enveloppé à 64 Mio");
        Assert.Equal(3, h["kdf"]!["passes"]!.GetValue<int>(), "3 passes");

        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw))
            Assert.Equal("Banque", s.Items.Single(i => i.IsActive).Title, "même mot de passe, mêmes données");
        using (var s = VaultSession.OpenWithKey(path, dek))
            Assert.Equal(1, s.Items.Count(i => i.IsActive), "clé des données inchangée (Windows Hello)");
        await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, "mauvais mot de passe"), "mauvais mot de passe refusé");
        CryptographicOperations.ZeroMemory(dek);
    }

    [Test("Argon2id : la clé secrète est conservée lors du ré-enveloppement")]
    public static async Task KdfUpgradeKeepsSecretKey()
    {
        var store = new MemorySecretKeyStore();
        var previous = VaultSession.SecretKeys; VaultSession.SecretKeys = store;
        try
        {
            var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
            string sk;
            using (var s = await WithTarget(Cheap, async () =>
            {
                var x = VaultSession.Create(path, Tmp.Pw, null);
                return x;
            }))
            {
                sk = await WithTarget(Cheap, () => s.EnableSecretKeyAsync(Tmp.Pw));
            }
            Assert.Equal(19456, Header(path)["kdf"]!["memory"]!.GetValue<int>(), "réglage faible");
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw)) Assert.True(s.HasSecretKey, "clé secrète");
            var h = Header(path);
            Assert.Equal(65536, h["kdf"]!["memory"]!.GetValue<int>(), "ré-enveloppé");
            Assert.True(h["wrap"]!["sk"] != null, "clé secrète toujours exigée");
            VaultSession.SecretKeys = new MemorySecretKeyStore(); // autre appareil
            await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw), "sans la clé secrète : refusé");
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw, secretKey: sk)) Assert.True(s.HasSecretKey, "avec la clé secrète");
        }
        finally { VaultSession.SecretKeys = previous; }
    }

    /* ---------------- Retour à une ancienne copie ---------------- */

    [Test("Retour en arrière : une ancienne copie du coffre est détectée à l'ouverture")]
    public static async Task RollbackDetected()
    {
        var previous = VaultSession.SeenStore; VaultSession.SeenStore = new MemorySeenStore();
        try
        {
            var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault"); var old = Path.Combine(dir, "ancien.vault");
            using (var s = VaultSession.Create(path, Tmp.Pw, null))
            {
                File.Copy(path, old);
                await Task.Delay(5);
                var it = s.NewItem(Categories.Login); it.Title = "Nouveau"; s.Upsert(it);
            }
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw)) Assert.Equal(1, s.Items.Count(), "version actuelle : ouverte");

            File.Copy(old, path, overwrite: true); // ancienne copie remise à la place
            var e = await Assert.ThrowsAsync<VaultRollbackException>(() => VaultSession.OpenAsync(path, Tmp.Pw), "ancienne copie refusée");
            Assert.True(e.FileUpdated < e.LastSeen, "dates");
            Assert.True(File.ReadAllText(path) == File.ReadAllText(old), "le fichier n'a pas été réécrit avant la confirmation");

            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw, allowOlder: true)) Assert.Equal(0, s.Items.Count(), "ouverte après confirmation");
            using (var s = await VaultSession.OpenAsync(path, Tmp.Pw)) Assert.Equal(0, s.Items.Count(), "acceptée : plus d'alerte ensuite");
        }
        finally { VaultSession.SeenStore = previous; }
    }

    [Test("Retour en arrière : une ancienne copie (ancien mot de passe) ne remplace pas l'enveloppe à la synchronisation")]
    public static async Task RollbackDoesNotRestoreOldPassword()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault"); var old = Path.Combine(dir, "ancien.vault");
        const string newPw = "Nouveau-Mot-De-Passe-Maitre-77";
        using (var s = VaultSession.Create(path, Tmp.Pw, null))
        {
            File.Copy(path, old);
            await s.ChangePasswordAsync(Tmp.Pw, newPw);
            await Task.Delay(1100); // horodatage du fichier différent
            File.Copy(old, path, overwrite: true); // l'attaquant remet l'ancien fichier (ancien mot de passe)
            s.SyncFromDisk();
            var it = s.NewItem(Categories.Note); it.Title = "Après"; s.Upsert(it);
        }
        using (var s = await VaultSession.OpenAsync(path, newPw)) Assert.Equal("Après", s.Items.Single().Title, "nouveau mot de passe conservé");
        await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenAsync(path, Tmp.Pw), "l'ancien mot de passe n'ouvre plus le coffre");
    }

    /* ---------------- Signature des versions ---------------- */

    private static (string Pub, Func<byte[], string> Sign) NewReleaseKey()
    {
        var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(false);
        var pub = Convert.ToBase64String([4, .. p.Q.X!, .. p.Q.Y!]);
        return (pub, b => Convert.ToBase64String(ec.SignData(b, HashAlgorithmName.SHA256)));
    }

    [Test("Signature des versions : version.json signé accepté, modifié ou non signé refusé")]
    public static void SignedManifest()
    {
        var (pub, sign) = NewReleaseKey();
        var dmgSha = new string('a', 64);
        var json = Encoding.UTF8.GetBytes("""{"version":"0.1.6","date":"2026-11-20","notes":["Sécurité"],"appinstaller":"https://sierrda-dev.github.io/asukey/Coffre.appinstaller","mac":"https://github.com/sierrda-dev/asukey/releases/download/v0.1.6/Coffre-0.1.6-mac.dmg","sha256":{"Coffre-0.1.6-mac.dmg":"DMG"}}""".Replace("DMG", dmgSha));
        var info = UpdateInfo.FromSigned(json, sign(json), pub);
        Assert.True(info.Signed, "signée");
        Assert.Equal("0.1.6", info.Version, "version");
        Assert.Equal(dmgSha, info.Sha256["Coffre-0.1.6-mac.dmg"], "empreinte du dmg");
        Assert.True(info.Mac!.EndsWith("-mac.dmg", StringComparison.Ordinal), "lien Mac");

        var tampered = (byte[])json.Clone(); tampered[14] ^= 1; // 0.1.6 → 0.1.7
        Assert.Throws<UpdateSignatureException>(() => UpdateInfo.FromSigned(tampered, sign(json), pub), "contenu modifié");
        Assert.Throws<UpdateSignatureException>(() => UpdateInfo.FromSigned(json, null, pub), "pas de signature");
        Assert.Throws<UpdateSignatureException>(() => UpdateInfo.FromSigned(json, "pas du base64 !", pub), "signature illisible");
        var (other, signOther) = NewReleaseKey();
        Assert.Throws<UpdateSignatureException>(() => UpdateInfo.FromSigned(json, signOther(json), pub), "signée par une autre clé");
        Assert.True(UpdateInfo.FromSigned(json, signOther(json), other).Signed, "acceptée avec la bonne clé publique");
        Assert.False(ReleaseKey.Verify(json, new byte[64], pub), "signature nulle");
        Assert.Equal(64, ReleaseKey.Sha256("abc"u8).Length, "empreinte hexadécimale");
    }

    [Test("Signature des versions : vecteur commun avec la version Mac")]
    public static void SharedSignatureVector()
    {
        // Même vecteur dans CoffreKitTests.swift : clé publique, message, signature (P-256, SHA-256, r‖s).
        const string pub = "BHQIK0t/viO/jQ7jugMPXPhW5aIOZs6BcDeQ/U7hKv3nSkGviQdEB6am9AvwNFu36L6Dd7FZ8VFkPZEK16Mhar8=";
        const string sig = "Z+knQoESAg6vw9u+flr0s7gwEfiiNdkBrj6JuU+0Z+AU70QrQjR5weMuDoOsUD+LsNx1F+vgmlNXA1nz6Q8AKg==";
        var msg = "coffre-release-test"u8.ToArray();
        Assert.True(ReleaseKey.Verify(msg, Convert.FromBase64String(sig), pub), "vecteur valide");
        msg[0] ^= 1;
        Assert.False(ReleaseKey.Verify(msg, Convert.FromBase64String(sig), pub), "message modifié");
    }

    /* ---------------- Robustesse (fichiers corrompus ou piégés) ---------------- */

    private static readonly Type[] Clean = [typeof(VaultException), typeof(VaultRollbackException)];

    private static void Survives(Action a, string what, params Type[] allowed)
    {
        try { a(); }
        catch (Exception e) when (allowed.Any(t => t.IsInstanceOfType(e))) { }
        catch (Exception e) { throw new AssertException($"{what} : {e.GetType().Name} non gérée ({e.Message})"); }
    }

    private static byte[] Mutate(byte[] src, Random r)
    {
        var b = new List<byte>(src);
        var n = r.Next(1, 6);
        for (var i = 0; i < n && b.Count > 0; i++)
        {
            switch (r.Next(5))
            {
                case 0: b[r.Next(b.Count)] ^= (byte)(1 << r.Next(8)); break;               // bit inversé
                case 1: { var at = r.Next(b.Count); b.RemoveRange(at, Math.Min(b.Count - at, r.Next(1, 40))); break; } // morceau retiré
                case 2: b.Insert(r.Next(b.Count), (byte)"{}[]\",:0-e.n\\"[r.Next(13)]); break; // caractère JSON
                case 3: b[r.Next(b.Count)] = (byte)r.Next(256); break;                      // octet au hasard
                default: { var at = r.Next(b.Count); b.RemoveRange(at, b.Count - at); break; } // tronqué
            }
        }
        return [.. b];
    }

    [Test("Robustesse : 3 000 en-têtes de coffre corrompus refusés proprement")]
    public static void FuzzVaultHeader()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using (VaultSession.Create(path, Tmp.Pw, null)) { }
        var valid = File.ReadAllBytes(path);
        var r = new Random(1505);
        for (var i = 0; i < 3000; i++)
        {
            var text = Encoding.UTF8.GetString(Mutate(valid, r));
            Survives(() => VaultFile.Parse(text), "en-tête n° " + i, Clean);
        }
        // Cas piégés : réglages de dérivation démesurés (déni de service), types inattendus.
        foreach (var evil in new[]
        {
            """{"format":"coffre-vault","version":3,"kdf":{"name":"argon2id","memory":2147483647,"passes":3,"parallelism":4,"salt":"AAAA"},"wrap":{},"iv":"","tag":"","data":""}""",
            """{"format":"coffre-vault","version":3,"kdf":{"name":"argon2id","memory":65536,"passes":1000000,"parallelism":4,"salt":"AAAA"},"wrap":{},"iv":"","tag":"","data":""}""",
            """{"format":"coffre-vault","version":3,"kdf":{"name":"argon2id","memory":65536,"passes":3,"parallelism":4,"salt":"%%%"},"wrap":{},"iv":"","tag":"","data":""}""",
            """{"format":"coffre-vault","version":"3","kdf":[],"wrap":1,"iv":2,"tag":3,"data":4}""",
            """{"format":["coffre-vault"],"version":3}""", "[]", "null", "", "\"coffre-vault\"", new string('[', 100_000),
        })
            Survives(() => VaultFile.Parse(evil), "cas piégé " + evil[..Math.Min(40, evil.Length)], Clean);
    }

    [Test("Robustesse : 1 500 coffres corrompus avec la bonne clé refusés proprement")]
    public static void FuzzVaultWithKey()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault"); var probe = Path.Combine(dir, "essai.vault");
        byte[] dek;
        using (var s = VaultSession.Create(path, Tmp.Pw, null)) { var it = s.NewItem(Categories.Login); it.Title = "A"; s.Upsert(it); dek = s.ExportKeyForWrapping(); }
        var valid = File.ReadAllBytes(path);
        var r = new Random(77);
        for (var i = 0; i < 1500; i++)
        {
            File.WriteAllBytes(probe, Mutate(valid, r));
            Survives(() => VaultSession.OpenWithKey(probe, dek).Dispose(), "coffre n° " + i, Clean);
        }
    }

    [Test("Robustesse : 1 500 contenus déchiffrés malformés refusés proprement")]
    public static void FuzzDecryptedContent()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault"); var probe = Path.Combine(dir, "essai.vault");
        byte[] dek;
        using (var s = VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "É" }))
        {
            foreach (var c in Categories.All) { var it = s.NewItem(c); it.Title = c; it.Fields["password"] = "p"; it.Tags.Add("t"); s.Upsert(it); }
            dek = s.ExportKeyForWrapping();
        }
        var f = VaultFile.Parse(File.ReadAllText(path));
        var plain = f.Decrypt(dek);
        var salt = f.Salt; var wrap = f.Wrap!;
        var r = new Random(2026);
        var samples = new List<byte[]>();
        for (var i = 0; i < 1500; i++) samples.Add(Mutate(plain, r));
        samples.Add("{}"u8.ToArray()); samples.Add("[]"u8.ToArray()); samples.Add("null"u8.ToArray());
        samples.Add("""{"items":[null,1,"x",{"id":null,"fields":{"password":12}}],"vaults":[null],"audit":"x","tombs":{"a":"b"}}"""u8.ToArray());
        samples.Add("""{"items":{},"vaults":{},"profile":7,"created":"x","updated":1e400}"""u8.ToArray());
        samples.Add("""{"items":[null],"vaults":[null],"audit":[null],"sends":[null],"drafts":[null]}"""u8.ToArray());
        samples.Add("""{"items":[{"id":null,"vaultId":null,"category":null,"title":null,"fields":null,"tags":null,"custom":null,"history":null,"versions":null}],"vaults":[{"id":null,"name":null}]}"""u8.ToArray());
        samples.Add("""{"items":[{"id":"a","fields":{"password":null},"tags":[null],"custom":[null],"history":[null],"passkeys":[null],"attachments":[null]}],"tombs":null,"profile":null,"identity":null}"""u8.ToArray());
        foreach (var (pt, i) in samples.Select((p, i) => (p, i)))
        {
            File.WriteAllText(probe, VaultFile.Encrypt(pt, dek, salt, f.Kdf, wrap, null));
            Survives(() =>
            {
                // Ouvert : le coffre doit aussi être utilisable (liste, coffres, Sentinelle, enregistrement).
                using var s = VaultSession.OpenWithKey(probe, dek);
                _ = s.Items.Count(x => x.IsActive); _ = s.Vaults.Count; _ = Asukey.Core.Security.Watchtower.Analyse(s.Items.ToList());
                var it = s.NewItem(Categories.Note); it.Title = "n"; s.Upsert(it);
            }, "contenu n° " + i + " : " + Encoding.UTF8.GetString(pt[..Math.Min(60, pt.Length)]), Clean);
        }
    }

    [Test("Robustesse : imports et annonces de version corrompus refusés proprement")]
    public static void FuzzImportsAndManifest()
    {
        var r = new Random(3);
        var csv = "﻿name,url,username,password,note\nGitHub,https://github.com,moi,\"mot,de\"\"passe\",\"ligne 1\nligne 2\"\n"u8.ToArray();
        var bw = """{"encrypted":false,"folders":[{"id":"f","name":"Perso"}],"items":[{"type":1,"name":"A","folderId":"f","login":{"username":"u","password":"p","uris":[{"uri":"https://a.fr"}],"totp":null},"fields":[{"name":"n","value":"v","type":1}]},{"type":3,"name":"Carte","card":{"number":"4111"}}]}"""u8.ToArray();
        var manifest = """{"version":"0.1.6","date":"2026-11-20","notes":["a"],"appinstaller":"https://x.fr/a","download":"https://x.fr","minimum":"","mac":"https://x.fr/m.dmg","sha256":{"m.dmg":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}"""u8.ToArray();
        Type[] importOk = [typeof(ImportException), typeof(JsonException), typeof(InvalidDataException), typeof(IOException)];
        for (var i = 0; i < 1500; i++)
        {
            var c = Encoding.UTF8.GetString(Mutate(csv, r));
            Survives(() => Importers.Csv(c), "CSV n° " + i, importOk);
            var b = Encoding.UTF8.GetString(Mutate(bw, r));
            Survives(() => Importers.Bitwarden(b), "Bitwarden n° " + i, importOk);
            var m = Mutate(manifest, r);
            Survives(() => UpdateInfo.FromSigned(m, null, null), "version.json n° " + i, typeof(FormatException));
        }
        // Archive .1pux et .kdbx aléatoires.
        for (var i = 0; i < 300; i++)
        {
            var junk = new byte[r.Next(0, 4096)]; r.NextBytes(junk);
            if (i % 3 == 0 && junk.Length > 4) { junk[0] = (byte)'P'; junk[1] = (byte)'K'; junk[2] = 3; junk[3] = 4; }
            Survives(() => Importers.OnePux(new MemoryStream(junk)), "1pux n° " + i, importOk);
            if (i % 3 == 1 && junk.Length > 12) { BitConverter.GetBytes(0x9AA2D903u).CopyTo(junk, 0); BitConverter.GetBytes(0xB54BFB67u).CopyTo(junk, 4); }
            Survives(() => Importers.KeePass(junk, "x"), "kdbx n° " + i, importOk);
        }
    }
}
