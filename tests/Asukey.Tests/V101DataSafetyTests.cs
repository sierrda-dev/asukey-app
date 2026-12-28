using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>1.0.1 : protection des données (clés, fichiers illisibles, partage, déplacements, pièces jointes, Mode voyage).</summary>
public static class V101DataSafetyTests
{
    private static string NewPath() => Path.Combine(Tmp.Dir(), "Coffre.vault");

    private static VaultItem Note(VaultSession s, string title, string? vaultId = null)
    {
        var it = s.NewItem(Categories.Note, vaultId);
        it.Title = title;
        s.Upsert(it);
        return it;
    }

    /// <summary>Un dossier à la place du fichier : l'écriture échoue sous Windows comme sous Linux.</summary>
    private static void WhileBlocked(string path, Action work)
    {
        var aside = path + ".cote";
        File.Move(path, aside);
        Directory.CreateDirectory(path);
        try { work(); }
        finally { Directory.Delete(path); File.Move(aside, path); }
    }

    private static Exception FileFailure(Action work)
    {
        try { work(); }
        catch (Exception e) when (SaveErrors.IsFileProblem(e)) { return e; }
        throw new AssertException("erreur d'écriture attendue");
    }

    private static void Touch(string path) => File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));

    private static (string VaultId, string File) Share(VaultSession s, string name = "Famille")
    {
        var v = s.AddVault(name, "#1a6ef5");
        return (v.Id, s.Shared.MakeShared(v.Id, Path.Combine(Path.GetDirectoryName(s.FilePath)!, name)));
    }

    private static string? Source(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        if (dir == null) return null;
        var file = Path.Combine([dir.FullName, .. parts]);
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }

    private static string Body(string src, string start, string end)
    {
        var a = src.IndexOf(start, StringComparison.Ordinal);
        Assert.True(a >= 0, start);
        var b = src.IndexOf(end, a + start.Length, StringComparison.Ordinal);
        Assert.True(b > a, end);
        return src[a..b];
    }

    [Test("D1 : un nouveau kit d'urgence créé ailleurs est repris, et la clé secrète suit l'enveloppe")]
    public static async Task RecoveryKeyIsAdopted()
    {
        var path = NewPath();
        using var a = VaultSession.Create(path, Tmp.Pw, null);
        var old = a.SetupRecovery();
        using var b = await VaultSession.OpenAsync(path, Tmp.Pw);
        var code = b.SetupRecovery();
        Note(a, "Après");
        Assert.Equal("RECOVERY_CODE", (await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenWithRecoveryAsync(path, old))).Code, "ancien kit refusé");
        using (var r = await VaultSession.OpenWithRecoveryAsync(path, code)) Assert.True(r.HasRecovery, "nouveau kit valable");

        a.SyncFromDisk();
        b.SyncFromDisk();
        await b.EnableSecretKeyAsync(Tmp.Pw);
        a.SyncFromDisk();
        Assert.True(a.HasSecretKey, "clé secrète rechargée");
        await a.ChangePasswordAsync(Tmp.Pw, Tmp.Pw + "-2");
        Assert.True(a.SecretKeyId != null, "clé secrète conservée");
        b.SyncFromDisk();
        await b.DisableSecretKeyAsync(Tmp.Pw + "-2");
        a.SyncFromDisk();
        Assert.False(a.HasSecretKey, "clé secrète retirée");
    }

    [Test("D2 : un changement de clé qui n'est pas écrit ne reste pas en mémoire")]
    public static void FailedKeyChangeIsReverted()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        WhileBlocked(path, () =>
        {
            var e = FileFailure(() => s.ChangePasswordAsync(Tmp.Pw, Tmp.Pw + "-2").GetAwaiter().GetResult());
            Assert.True(SaveErrors.WasReverted(e), "changement annulé");
            FileFailure(() => s.SetupRecovery());
            FileFailure(() => s.EnableSecretKeyAsync(Tmp.Pw).GetAwaiter().GetResult());
        });
        Assert.False(s.Unsaved, "rien en attente");
        Assert.False(s.HasRecovery, "pas de kit");
        Assert.False(s.HasSecretKey || s.SecretKeyId != null, "pas de clé secrète");
        Assert.True(s.VerifyPasswordAsync(Tmp.Pw).GetAwaiter().GetResult(), "ancien mot de passe");

        s.EnableSecretKeyAsync(Tmp.Pw).GetAwaiter().GetResult();
        var id = s.SecretKeyId!;
        WhileBlocked(path, () => FileFailure(() => s.DisableSecretKeyAsync(Tmp.Pw).GetAwaiter().GetResult()));
        Assert.True(s.HasSecretKey && VaultSession.SecretKeys.Get(id) != null, "clé secrète gardée");
        s.Save();
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(again.HasSecretKey, "réouverture avec la clé secrète");
    }

    [Test("D3 : un fichier illisible ou étranger n'est pas écrasé, et MergeFrom fusionne d'abord le disque")]
    public static void UnreadableFileIsKept()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var good = File.ReadAllBytes(path);

        File.WriteAllText(path, "{ abîmé");
        Touch(path);
        Assert.False(s.SyncFromDisk(), "synchronisation sans écriture");
        var it = s.NewItem(Categories.Note); it.Title = "En attente";
        Assert.Equal("UNREADABLE", Assert.Throws<VaultWriteRefusedException>(() => s.Upsert(it)).Code);
        Assert.Equal("{ abîmé", File.ReadAllText(path), "fichier illisible intact");
        Assert.True(s.Unsaved && s.Get(it.Id) != null, "modification en attente");

        var otherPath = NewPath();
        using (VaultSession.Create(otherPath, Tmp.Pw, null)) { }
        File.Copy(otherPath, path, true);
        Touch(path);
        var foreign = File.ReadAllBytes(path);
        Assert.Equal("SYNC_OTHER", Assert.Throws<VaultWriteRefusedException>(s.Save).Code);
        Assert.Bytes(foreign, File.ReadAllBytes(path), "autre coffre intact");

        File.WriteAllBytes(path, good);
        s.Save();

        var cloud = NewPath();
        File.Copy(path, cloud);
        using var b = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        var fromB = Note(b, "Depuis B");
        using (var c = VaultSession.OpenAsync(cloud, Tmp.Pw).GetAwaiter().GetResult()) Note(c, "Cloud");
        Assert.True(s.MergeFrom(cloud), "fusion");
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(again.Get(fromB.Id) != null, "changement local du disque gardé");
    }

    [Test("D4 : un nouveau coffre partagé n'écrase pas un fichier existant")]
    public static void MakeSharedRefusesExistingFile()
    {
        var path = NewPath();
        var dir = Path.GetDirectoryName(path)!;
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (_, file) = Share(s);
        var before = File.ReadAllBytes(file);
        var v = s.AddVault("Famille", "#1a6ef5");
        Assert.Equal("EXISTS", Assert.Throws<VaultException>(() => s.Shared.MakeShared(v.Id, file)).Code);
        Assert.Bytes(before, File.ReadAllBytes(file), "fichier existant intact");
        var free = SharedVaults.FreeFile(dir, "Famille");
        Assert.Equal(Path.Combine(dir, "Famille (2)" + SharedVaults.Extension), free, "nom libre");
        Assert.Equal(dir, Path.GetDirectoryName(SharedVaults.FreeFile(dir, "../ailleurs")), "nom dans le dossier choisi");

        var it = Note(s, "Wifi", v.Id);
        var att = s.AddAttachment(it.Id, "a.txt", "abc"u8);
        WhileBlocked(path, () => FileFailure(() => s.Shared.MakeShared(v.Id, free)));
        Assert.False(File.Exists(free), "fichier partagé retiré après l'échec");
        Assert.True(s.Data.Items.Any(i => i.Id == it.Id) && v.Share == null, "coffre resté personnel");
        Assert.True(File.Exists(Path.Combine(path + ".pj", att.Id + ".bin")), "pièce jointe gardée");
    }

    [Test("D5 : arrêter le partage enregistre d'abord le coffre principal")]
    public static void StopSharingSavesMainFirst()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var it = Note(s, "Wifi", vid);
        var att = s.AddAttachment(it.Id, "a.txt", "abc"u8);
        var shared = Path.Combine(file + ".pj", att.Id + ".bin");
        var main = Path.Combine(path + ".pj", att.Id + ".bin");

        WhileBlocked(path, () => FileFailure(() => s.Shared.StopSharing(vid)));
        Assert.True(File.Exists(file) && File.Exists(shared), "coffre partagé intact");
        Assert.False(File.Exists(main), "copie retirée");
        Assert.True(s.Data.Vaults.Single(v => v.Id == vid).Share != null, "partage toujours actif");
        Assert.False(s.Data.Items.Any(i => i.Id == it.Id), "rien ajouté au coffre principal");

        s.Shared.StopSharing(vid);
        Assert.False(File.Exists(file) || File.Exists(shared), "coffre partagé retiré");
        Assert.Bytes("abc"u8, s.ReadAttachment(it.Id, att.Id), "pièce jointe revenue");
    }

    [Test("D6 : les pièces jointes d'un coffre partagé suivent le fichier trouvé sur cet appareil")]
    public static void SharedAttachmentsFollowFoundFile()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var it = Note(s, "Wifi", vid);
        var away = Path.Combine(Path.GetDirectoryName(path)!, "Ailleurs" + SharedVaults.Extension);
        File.Move(file, away);
        s.Shared.Relocate(vid, away);
        var att = s.AddAttachment(it.Id, "a.txt", "abc"u8);
        Assert.True(File.Exists(Path.Combine(Path.GetFullPath(away) + ".pj", att.Id + ".bin")), "rangée à côté du fichier trouvé");
        if (Source("macos", "Sources", "CoffreKit", "Vault+Attachments.swift") is { } src)
        {
            var body = Body(src, "func attachmentDir", "var hasPersonalAttachments");
            Assert.True(body.Contains("shared[vaultId]?.url") && !body.Contains("shareRef"), "emplacement trouvé utilisé");
        }
    }

    [Test("D7 : un coffre partagé absent ou invalide n'est pas écrit, et une copie en conflit reste jusqu'à l'écriture")]
    public static void SharedWriteFailures()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var it = Note(s, "Wifi", vid);
        var good = File.ReadAllText(file);

        var edit = s.Get(it.Id)!.Clone(); edit.Title = "Perdu";
        File.WriteAllText(file, "invalide");
        Assert.Equal("SHARED_INVALID", Assert.Throws<VaultWriteRefusedException>(() => s.Upsert(edit)).Code);
        Assert.Equal("invalide", File.ReadAllText(file), "fichier invalide intact");
        Assert.Equal("Wifi", s.Get(it.Id)!.Title, "état précédent gardé");
        Assert.False(s.CanEdit(vid), "coffre invalide en lecture seule");

        File.WriteAllText(file, good);
        s.Shared.Tick(force: true);
        Assert.True(s.CanEdit(vid), "coffre de nouveau modifiable");
        File.Delete(file);
        var edit2 = s.Get(it.Id)!.Clone(); edit2.Title = "Perdu";
        Assert.Equal("SHARED_MISSING", Assert.Throws<VaultWriteRefusedException>(() => s.Upsert(edit2)).Code);
        Assert.Equal("Wifi", s.Get(it.Id)!.Title, "état précédent gardé");
        Assert.False(s.Shared.Get(vid)!.Dirty, "rien en attente");

        File.WriteAllText(file, good);
        s.Shared.Tick(force: true);
        var conflict = Path.Combine(Path.GetDirectoryName(file)!, "Famille (conflit)" + SharedVaults.Extension);
        File.WriteAllText(conflict, good);
        s.Shared.Tick();
        Assert.False(File.Exists(conflict), "copie en conflit retirée après l'écriture");
    }

    [Test("D8 : une clé d'accès non écrite n'est pas tenue pour rangée")]
    public static void UnwrittenPasskeyIsNotAdopted()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var rec = new PasskeyRecord { Id = "cle", RpId = "example.com", UserName = "ada" };
        WhileBlocked(file, () => FileFailure(() => Asukey.Core.Passkeys.PasskeyStore.Save(s, rec, vid)));
        Assert.False(s.Items.Any(i => i.Passkeys?.Any(p => p.Id == "cle") == true), "clé retirée de la mémoire");
        WhileBlocked(path, () => FileFailure(() => Asukey.Core.Passkeys.PasskeyStore.Save(s, rec)));
        Assert.True(s.Unsaved, "écriture en attente");
        if (Source("macos", "Sources", "CoffreMac", "AutoFill.swift") is { } mac)
            Assert.True(Body(mac, "func adopt(into", "MARK: Hors du fil principal").Contains("adoptPendingPasskeys"), "Mac vérifie l'écriture");
        if (Source("ios", "asukey", "AppModel.swift") is { } ios)
            Assert.True(Body(ios, "func adoptPasskeys", "func publishForAutoFill").Contains("removePending(result.written)"), "iPhone n'efface que les clés écrites");
    }

    [Test("D9 : seule une écriture du coffre principal en échec reste en attente")]
    public static void OnlyFailedMainWritesStayPending()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var it = Note(s, "Wifi", vid);
        WhileBlocked(file, () => Assert.True(SaveErrors.WasReverted(FileFailure(() => s.Archive(it.Id, true))), "partage annulé"));
        Assert.False(s.Unsaved, "rien en attente");
        WhileBlocked(path, () => Assert.False(SaveErrors.WasReverted(FileFailure(() => Note(s, "Perso"))), "gardée en attente"));
        Assert.True(s.Unsaved, "en attente");
        s.Save();
        Assert.False(s.Unsaved, "écrite");
        if (Source("ios", "asukey", "AppModel.swift") is { } ios)
        {
            var perform = Body(ios, "private func perform(", "func ");
            Assert.True(perform.Contains("v.apply") && perform.Contains("pendingSave = v.hasPendingWrite"), "attente suivie par le cœur");
            Assert.True(Body(ios, "func lock(", "func closeSheets").Contains("self.error"), "échec au verrouillage signalé");
        }
        if (Source("ios", "asukey", "AppModel+Features.swift") is { } f)
        {
            Assert.True(Body(f, "func readImport", "func updateCacheAfterImport").Contains("perform(nil"), "import par perform");
            var choose = Body(f, "func chooseSharedFile", "func invite");
            Assert.True(choose.IndexOf("setSharedFile", StringComparison.Ordinal) < choose.IndexOf("remember(", StringComparison.Ordinal), "fichier vérifié avant d'être retenu");
        }
    }

    [Test("D10 : un mot de passe en attente non écrit est réécrit au second essai")]
    public static void PendingPasswordIsRewritten()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var it = s.NewItem(Categories.Login); it.Title = "Site"; it.Fields["password"] = "ancien"; s.Upsert(it);
        WhileBlocked(path, () =>
        {
            FileFailure(() => s.SetPendingPassword(it.Id, "nouveau"));
            FileFailure(() => s.SetPendingPassword(it.Id, "nouveau"));
        });
        s.SetPendingPassword(it.Id, "nouveau");
        Assert.False(s.Unsaved, "écrit");
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.Equal("nouveau", again.Get(it.Id)!.Pending?.V, "relu dans le fichier");
    }

    [Test("D11 : un déplacement écrit la destination avant de retirer la source")]
    public static void MoveWritesDestinationFirst()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var personal = s.Data.Vaults[0].Id;
        var (vid, file) = Share(s);
        var it = Note(s, "Wifi", vid);
        var att = s.AddAttachment(it.Id, "a.txt", "abc"u8);

        VaultItem To(string target) { var c = s.Get(it.Id)!.Clone(); c.VaultId = target; return c; }

        WhileBlocked(path, () => FileFailure(() => s.Upsert(To(personal))));
        Assert.Equal(vid, s.Get(it.Id)!.VaultId, "élément resté à sa source");
        Assert.True(File.Exists(Path.Combine(file + ".pj", att.Id + ".bin")), "pièce jointe à sa source");

        s.Upsert(To(personal));
        Assert.Equal(personal, s.Get(it.Id)!.VaultId, "déplacé");
        Assert.Bytes("abc"u8, s.ReadAttachment(it.Id, att.Id), "pièce jointe déplacée");

        s.Upsert(To(vid));
        Assert.Equal(vid, s.Get(it.Id)!.VaultId, "retour dans le coffre partagé");
        var tomb = s.Data.Tombs![it.Id];
        var clock = Clock.Now;
        Clock.Now = () => tomb;
        try { s.Upsert(To(personal)); }
        finally { Clock.Now = clock; }
        Assert.True(s.Get(it.Id)!.Updated > tomb, "daté après sa tombe");

        var good = File.ReadAllText(file);
        File.WriteAllText(file, "invalide");
        Assert.Throws<VaultWriteRefusedException>(() => s.Upsert(To(vid)));
        Assert.True(s.Data.Items.Any(i => i.Id == it.Id), "source gardée si la destination échoue");
        File.WriteAllText(file, good);
    }

    [Test("D12 : identifiants de pièces jointes contrôlés, éléments partagés nettoyés, version restaurée au bon identifiant")]
    public static void AttachmentIdsAreChecked()
    {
        for (var i = 0; i < 200; i++) Assert.True(VaultSession.IsAttachmentId(Enc.Id()), "identifiant habituel accepté");
        foreach (var bad in new[] { "", "..", "../x", "a/b", "a\\b", "C:x", "a.b" }) Assert.False(VaultSession.IsAttachmentId(bad), bad);

        var path = NewPath();
        var dir = Path.GetDirectoryName(path)!;
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var it = Note(s, "Wifi", vid);
        var outside = Path.Combine(dir, "dehors.bin");
        File.WriteAllText(outside, "intact");

        var sv = s.Shared.Get(vid)!;
        var node = (JsonObject)sv.State!.Payload["items"]![0]!;
        node["attachments"] = new JsonArray(new JsonObject { ["id"] = "../dehors", ["name"] = "x", ["key"] = Enc.B64(new byte[32]) }, null);
        node["tags"] = null;
        File.WriteAllText(file, ShareCrypto.Encode(sv.State, s.Data.Identity!));
        s.Shared.Tick(force: true);
        var read = s.Get(it.Id)!;
        Assert.True(read.Tags != null && read.Attachments!.Count == 1, "élément partagé nettoyé");
        Assert.Equal("INVALID", Assert.Throws<VaultException>(() => s.ReadAttachment(it.Id, "../dehors")).Code);
        s.Shared.StopSharing(vid);
        s.Purge(it.Id);
        Assert.Equal("intact", File.ReadAllText(outside), "fichier extérieur intact");

        var a = Note(s, "A");
        var b = Note(s, "B");
        var c = s.Get(a.Id)!.Clone(); c.Title = "A2"; s.Upsert(c);
        s.Get(a.Id)!.Versions![0].Item["id"] = b.Id;
        s.RestoreVersion(a.Id, 0);
        Assert.Equal("A", s.Get(a.Id)!.Title, "version restaurée");
        Assert.Equal("B", s.Get(b.Id)!.Title, "autre élément intact");
        if (Source("macos", "Sources", "CoffreMac", "AppModel.swift") is { } mac)
        {
            Assert.True(Body(mac, "func openAttachment", "func removeAttachment").Contains("Vault.attachmentFileName(att.name)"), "nom réduit");
            Assert.True(Body(mac, "func lock()", "func forgetVault").Contains("eraseOpenedAttachments()"), "copies effacées au verrouillage");
        }
    }

    [Test("D13 : la sauvegarde contient les pièces jointes et la restauration lit l'archive d'abord")]
    public static void BackupAndRestoreAreSafe()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var it = Note(s, "A");
        var att = s.AddAttachment(it.Id, "a.txt", "abc"u8);
        var b = Asukey.Core.Tools.Backups.Run(path, Path.Combine(Path.GetDirectoryName(path)!, "Sauvegardes"));
        using (var zip = System.IO.Compression.ZipFile.OpenRead(b.Path))
            Assert.True(zip.GetEntry("asukey.vault.pj/" + att.Id + ".bin") != null, "pièce jointe sauvegardée");
        if (Source("ios", "asukey", "AppModel+Features.swift") is { } f)
        {
            Assert.True(Body(f, "func backupNow", "func restoreBackup").Contains("attachments: attachments"), "pièces jointes d'origine");
            var restore = Body(f, "func restoreBackup", "func deleteBackup");
            Assert.True(restore.IndexOf("Backups.contents", StringComparison.Ordinal) < restore.IndexOf("await backupNow", StringComparison.Ordinal), "archive lue avant la sauvegarde de sécurité");
            Assert.True(restore.Contains("else if !(await backupNow(quiet: true))"), "arrêt si la sauvegarde de sécurité échoue");
            Assert.True(restore.Contains("Backups.run(snapshot: pending"), "restauration possible malgré une écriture refusée");
        }
        if (Source("ios", "Shared", "Platform.swift") is { } p)
            Assert.True(p.Contains("cache.store(data, ticket: ticket"), "copie locale contrôlée et ordonnée");
    }

    [Test("D14 : un Mode voyage changé ailleurs n'est pas écrasé, et les pièces jointes partent après l'enregistrement")]
    public static void TravelConflictIsRefused()
    {
        var path = NewPath();
        var archive = Path.Combine(Path.GetDirectoryName(path)!, "v" + Travel.Extension);
        using var a = VaultSession.Create(path, Tmp.Pw, null);
        a.SetSafeForTravel(a.Data.Vaults[0].Id, true);
        var work = a.AddVault("Travail", "#7c4dff");
        var it = Note(a, "VPN", work.Id);
        var att = a.AddAttachment(it.Id, "plan.txt", "plan"u8);
        var pj = Path.Combine(path + ".pj", att.Id + ".bin");

        WhileBlocked(path, () => FileFailure(() => Travel.Enable(a, archive)));
        Assert.True(a.Data.Travel == null && a.Get(it.Id) != null && File.Exists(pj), "rien retiré après l'échec");

        using var b = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        a.SyncFromDisk();
        Travel.Enable(a, archive);
        Assert.False(File.Exists(pj), "pièce jointe retirée");
        var onDisk = File.ReadAllBytes(path);

        Assert.False(b.SyncFromDisk(), "pas de fusion");
        Assert.True(b.TravelConflict, "conflit signalé");
        var n = b.NewItem(Categories.Note, b.Data.Vaults[0].Id); n.Title = "B";
        Assert.Equal("TRAVEL_CONFLICT", Assert.Throws<VaultWriteRefusedException>(() => b.Upsert(n)).Code);
        Assert.Bytes(onDisk, File.ReadAllBytes(path), "fichier en voyage intact");
        b.AdoptDisk();
        Assert.True(b.Data.Travel != null && !b.TravelConflict && !b.Unsaved, "état de l'autre appareil repris");

        WhileBlocked(path, () => FileFailure(() => Travel.Disable(a, archive)));
        Assert.True(a.Data.Travel != null && a.Get(it.Id) == null, "retour annulé après l'échec");

        var cloud = NewPath();
        File.Copy(path, cloud);
        Travel.Disable(a, archive);
        a.MergeFrom(cloud);
        Assert.True(a.Data.Travel == null, "une copie cloud plus ancienne ne bloque pas");
    }

    [Test("D15 : export, Mode voyage et kit d'urgence demandent la confirmation du propriétaire")]
    public static async Task SensitiveActionsNeedOwner()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        Assert.True(await s.VerifyPasswordAsync(Tmp.Pw), "bon mot de passe");
        Assert.False(await s.VerifyPasswordAsync(Tmp.Pw + "x"), "mauvais mot de passe");
        if (Source("macos", "Sources", "CoffreMac", "ManageActions.swift") is { } mac)
        {
            Assert.True(Body(mac, "func exportCSV", "func exportAudit").Contains("withOwner("), "export Mac");
            Assert.True(Body(mac, "func startTravel", "func endTravel").Contains("withOwner("), "voyage Mac");
            Assert.True(Body(mac, "func makeEmergencyKit", "func writeEmergencyKit").Contains("withOwner("), "kit Mac");
        }
        if (Source("ios", "asukey", "DataViews.swift") is { } ios)
            foreach (var call in new[] { "model.exportCSV()", "model.exportCXF()", "model.makeEmergencyKit()", "pick(.travelFolder)" })
                Assert.True(ios.Split('\n').Where(l => l.Contains(call)).All(l => l.Contains("OwnerRequest(")), call);
        if (Source("ios", "asukey", "ToolsViews.swift") is { } tools)
            Assert.True(tools.Split('\n').Where(l => l.Contains("model.makeEmergencyKit()")).All(l => l.Contains("OwnerRequest(")), "kit de la Sentinelle");
    }

    [Test("D16 : un deuxième coffre reçoit un nom de fichier libre")]
    public static void SecondVaultGetsFreePath()
    {
        var path = NewPath();
        Assert.Equal(path, VaultSession.FreePath(path), "chemin libre gardé");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var next = VaultSession.FreePath(path);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(path)!, "Coffre (2).vault"), next, "nom voisin");
        using var t = VaultSession.Create(next, Tmp.Pw, null);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(path)!, "Coffre (3).vault"), VaultSession.FreePath(path), "suivant");
        if (Source("src", "Asukey.App", "Views", "OnboardingView.cs") is { } src)
        {
            var body = Body(src, "async void Create()", "private void AskKit");
            Assert.True(body.IndexOf("VaultSession.FreePath", StringComparison.Ordinal) >= 0, "chemin libre utilisé");
            Assert.True(body.IndexOf("_host.Settings.VaultPath = path", StringComparison.Ordinal) > body.IndexOf("VaultSession.Create", StringComparison.Ordinal), "réglage changé après la création");
        }
    }

    /// <summary>Réécrit le fichier comme le ferait un appareil resté ouvert avec une ancienne clé de récupération.</summary>
    private static void RewriteWithRecovery(VaultSession s, JsonObject? recovery, Action<VaultData>? change = null)
    {
        var f = VaultFile.Parse(File.ReadAllText(s.FilePath));
        var data = System.Text.Json.JsonSerializer.Deserialize<VaultData>(f.Decrypt(s.DataKey), Asukey.Core.Json.Canon.Options)!;
        data.Updated += 1000;
        change?.Invoke(data);
        var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data, Asukey.Core.Json.Canon.Options);
        var before = File.GetLastWriteTimeUtc(s.FilePath);
        File.WriteAllText(s.FilePath, VaultFile.Encrypt(json, s.DataKey, f.Salt, f.Kdf, f.Wrap!, recovery));
        File.SetLastWriteTimeUtc(s.FilePath, before.AddSeconds(5));
    }

    [Test("D1 : une ancienne clé de récupération réécrite par un appareil 1.0.0 ne revient pas")]
    public static async Task RetiredRecoveryKeyStaysRetired()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var old = s.SetupRecovery();
        var oldBlock = (JsonObject)VaultFile.Parse(File.ReadAllText(path)).Recovery!.DeepClone();
        var code = s.SetupRecovery();

        RewriteWithRecovery(s, oldBlock);
        Assert.True(s.SyncFromDisk(), "clé actuelle réécrite");
        RewriteWithRecovery(s, null);
        Assert.True(s.SyncFromDisk(), "clé absente réécrite");
        using (var again = await VaultSession.OpenAsync(path, Tmp.Pw))
        {
            RewriteWithRecovery(again, oldBlock, d => d.RetiredRecovery = null);
            again.SyncFromDisk();
        }
        Assert.Equal("RECOVERY_CODE", (await Assert.ThrowsAsync<VaultException>(() => VaultSession.OpenWithRecoveryAsync(path, old))).Code, "ancien kit refusé");
        using (var r = await VaultSession.OpenWithRecoveryAsync(path, code)) Assert.True(r.HasRecovery, "kit de cette session gardé");

        // Kit créé par un appareil 1.0.0 : sans liste des anciennes clés, le journal suffit.
        using var t = await VaultSession.OpenAsync(path, Tmp.Pw);
        t.Data.RetiredRecovery = null;
        var last = t.Data.Audit.Where(a => a.A == "recovery_setup").Max(a => a.T);
        RewriteWithRecovery(t, oldBlock, d => { d.RetiredRecovery = null; d.Audit.RemoveAll(a => a.A == "recovery_setup" && a.T == last); });
        t.SyncFromDisk();
        using (var r = await VaultSession.OpenWithRecoveryAsync(path, code)) Assert.True(r.HasRecovery, "kit gardé grâce au journal");

        t.SyncFromDisk();
        var newer = Recovery.NewCode();
        RewriteWithRecovery(t, Recovery.Wrap(t.DataKey, newer), d => d.Audit.Add(new AuditEntry { T = last + 10, A = "recovery_setup" }));
        Assert.True(t.SyncFromDisk(), "nouveau kit d'un appareil 1.0.0 repris");
        using (var r = await VaultSession.OpenWithRecoveryAsync(path, newer)) Assert.True(r.HasRecovery, "nouveau kit valable");
    }

    [Test("D3 : un fichier vide ou durablement illisible ne bloque pas l'enregistrement pour toujours")]
    public static void BlockedWriteCanBeResolved()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        Assert.False(s.SyncFromDisk(), "première synchronisation");
        var good = File.ReadAllBytes(path);
        File.WriteAllBytes(path, []);
        Touch(path);
        var it = s.NewItem(Categories.Note); it.Title = "En attente";
        Assert.Throws<VaultWriteRefusedException>(() => s.Upsert(it));
        Assert.False(s.WriteBlocked, "pas de question tout de suite");
        File.WriteAllBytes(path, good);
        s.Save();
        Assert.False(s.Unsaved, "repris dès que le fichier revient");

        File.WriteAllText(path, "{ abîmé");
        Touch(path);
        Assert.Throws<VaultWriteRefusedException>(s.Save);
        var clock = Clock.Now;
        Clock.Now = () => clock() + 31_000;
        try { Assert.True(s.WriteBlocked, "blocage durable signalé"); }
        finally { Clock.Now = clock; }
        var aside = s.SetAsideAndSave();
        Assert.Equal("{ abîmé", File.ReadAllText(aside!), "ancien fichier mis de côté");
        Assert.False(s.Unsaved || s.WriteBlocked, "enregistré");
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(again.Get(it.Id) != null, "modification enregistrée");
        Assert.True(s.SetAsideAndSave() == null, "rien à mettre de côté");
    }

    [Test("D7 : un coffre partagé revenu après une lecture ratée redevient modifiable tout seul")]
    public static void SharedVaultRecoversByItself()
    {
        var path = NewPath();
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var (vid, file) = Share(s);
        var good = File.ReadAllText(file);
        File.WriteAllText(file, "");
        s.Shared.Tick(force: true);
        Assert.False(s.CanEdit(vid), "lecture seule");
        File.WriteAllText(file, good);
        s.Shared.Tick();
        Assert.True(s.CanEdit(vid), "de nouveau modifiable");
        File.Delete(file);
        s.Shared.Tick();
        Assert.False(s.CanEdit(vid), "absent");
        File.WriteAllText(file, good);
        s.Shared.Tick();
        Assert.True(s.CanEdit(vid), "revenu");
        Note(s, "Wifi", vid);
    }

    [Test("D14 : un conflit de Mode voyage venu du cloud reste posé après une modification locale")]
    public static void CloudTravelConflictPersists()
    {
        var path = NewPath();
        using var a = VaultSession.Create(path, Tmp.Pw, null);
        a.SetSafeForTravel(a.Data.Vaults[0].Id, true);
        var work = a.AddVault("Travail", "#7c4dff");
        Note(a, "VPN", work.Id);
        var cloud = NewPath();
        File.Copy(path, cloud);
        using (var b = VaultSession.OpenAsync(cloud, Tmp.Pw).GetAwaiter().GetResult())
            Travel.Enable(b, Path.Combine(Path.GetDirectoryName(cloud)!, "v" + Travel.Extension));

        Assert.Equal("TRAVEL_CONFLICT", Assert.Throws<VaultWriteRefusedException>(() => a.MergeFrom(cloud)).Code);
        Thread.Sleep(5);
        Note(a, "Local", a.Data.Vaults[0].Id);
        Assert.True(a.TravelConflict, "conflit toujours posé");
        Assert.Equal("TRAVEL_CONFLICT", Assert.Throws<VaultWriteRefusedException>(() => a.MergeFrom(cloud)).Code);
        a.KeepOverTravelConflict();
        Assert.False(a.TravelConflict, "conflit réglé");
        a.MergeFrom(cloud);
        Assert.True(a.Data.Travel == null, "état de cet appareil gardé");
        if (Source("android", "Asukey.Android", "UI", "BaseActivity.cs") is { } android)
            Assert.True(android.Contains("Flows.ResolveTravelConflictAsync(this)"), "Android pose la question après une synchro automatique");
    }
}
