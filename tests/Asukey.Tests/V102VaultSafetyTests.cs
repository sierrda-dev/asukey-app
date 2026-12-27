using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Sharing;
using Asukey.Core.Sync;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>Liaison cloud rattachée à un coffre, révision obligatoire, arrêt du partage et référence d'un coffre partagé.</summary>
public static class V102VaultSafetyTests
{
    private static CloudLink Link(string folder) => new() { Provider = "onedrive", FolderId = folder, FileName = "Coffre.vault" };

    private static async Task<(MemoryCloud Cloud, string Folder)> CloudAsync()
    {
        var cloud = new MemoryCloud();
        return (cloud, (await cloud.CreateFolderAsync(null, "Coffre")).Id);
    }

    private static void AddNote(VaultSession s, string title, string? vaultId = null)
    {
        var it = vaultId == null ? s.NewItem(Categories.Note) : s.NewItem(Categories.Note, vaultId);
        it.Title = title;
        s.Upsert(it);
    }

    [Test("Synchro cloud : changer de coffre n'envoie pas le nouveau coffre à la place de l'ancien")]
    public static async Task VaultSwitchKeepsCloudFile()
    {
        var (cloud, folder) = await CloudAsync();
        var pathA = Path.Combine(Tmp.Dir(), "Coffre.vault");
        var pathB = Path.Combine(Tmp.Dir(), "Autre.vault");
        using var a = VaultSession.Create(pathA, Tmp.Pw, null);
        using var b = VaultSession.Create(pathB, Tmp.Pw, null);

        var settings = AppSettings.Load(Path.Combine(Tmp.Dir(), "settings.json"));
        settings.VaultPath = pathA;
        settings.Cloud = Link(folder);
        settings.BindCloudToCurrentVault();
        var link = settings.CloudOf(pathA)!;
        var sync = new CloudSync(cloud, link);
        await sync.SyncAsync(a);
        var remote = await cloud.DownloadAsync(link.FileId!);

        settings.VaultPath = pathB;
        Assert.True(settings.CloudOf(settings.VaultPath) == null, "l'autre coffre n'hérite pas de la liaison");
        Assert.False(await sync.PushWhileLockedAsync(pathB), "aucun envoi coffre verrouillé");
        Assert.False(await sync.PullBeforeUnlockAsync(pathB), "aucune récupération vers l'autre coffre");
        Assert.Equal("SYNC_OTHER", (await Assert.ThrowsAsync<VaultException>(() => sync.SyncAsync(b))).Code, "synchronisation refusée");

        // Un autre coffre posé au même emplacement est refusé lui aussi.
        var copyA = File.ReadAllBytes(pathA);
        File.Copy(pathB, pathA, overwrite: true);
        Assert.False(await sync.PushWhileLockedAsync(pathA), "autre coffre au même emplacement : pas d'envoi verrouillé");
        using (var replaced = await VaultSession.OpenAsync(pathA, Tmp.Pw, allowOlder: true))
        {
            Assert.Equal("SYNC_OTHER", (await Assert.ThrowsAsync<VaultException>(() => sync.SyncAsync(replaced))).Code, "identité différente");
            // Liaison d'une version précédente, sans identité enregistrée : le fichier distant est vérifié.
            var legacy = new CloudSync(cloud, new CloudLink { Provider = "onedrive", FolderId = folder, FileName = "Coffre.vault", FileId = link.FileId, Rev = link.Rev, LocalHash = link.LocalHash });
            Assert.Equal("SYNC_OTHER", (await Assert.ThrowsAsync<VaultException>(() => legacy.SyncAsync(replaced))).Code, "ancienne liaison vérifiée");
        }
        var after = await cloud.DownloadAsync(link.FileId!);
        Assert.Bytes(remote, after, "fichier distant intact");

        // Chaque coffre garde sa propre liaison.
        var other = Link(folder);
        settings.SetCloudOf(pathB, other);
        Assert.True(ReferenceEquals(link, settings.CloudOf(pathA)) && ReferenceEquals(other, settings.CloudOf(pathB)), "deux liaisons distinctes");
        settings.Save();
        var reloaded = AppSettings.Load(settings.FilePath);
        Assert.Equal(link.FileId, reloaded.CloudOf(pathA)?.FileId, "liaison relue depuis les réglages");
        settings.SetCloudOf(pathB, null);
        Assert.True(ReferenceEquals(link, settings.Cloud) && settings.OtherClouds == null, "seule la liaison de ce coffre est retirée");

        // Le bon coffre continue d'être envoyé au verrouillage, même après un changement de mot de passe.
        File.WriteAllBytes(pathA, copyA);
        using var again = await VaultSession.OpenAsync(pathA, Tmp.Pw, allowOlder: true);
        await again.ChangePasswordAsync(Tmp.Pw, Tmp.Pw + "-2");
        CloudSync.RememberBeforeLock(link, again);
        Assert.True(await sync.PushWhileLockedAsync(pathA), "envoi du coffre lié au verrouillage");
    }

    [Test("Synchro cloud : une liaison ratée ne garde pas de révision vide et l'envoi verrouillé exige une révision")]
    public static async Task NoLinkWithoutRevision()
    {
        var (cloud, folder) = await CloudAsync();
        using var other = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        var remoteLink = Link(folder);
        await new CloudSync(cloud, remoteLink).LinkAsync(other);
        Assert.True(!string.IsNullOrEmpty(remoteLink.Rev), "révision connue après la liaison");
        var remote = await cloud.DownloadAsync(remoteLink.FileId!);

        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using var mine = VaultSession.Create(path, Tmp.Pw, null);
        var failed = new CloudSync(cloud, Link(folder));
        Assert.Equal("SYNC_OTHER", (await Assert.ThrowsAsync<VaultException>(() => failed.LinkAsync(mine))).Code, "liaison refusée");
        Assert.True(failed.Link.Rev == null, "pas de révision après l'échec");

        // Lien resté d'une ancienne version : aucun envoi sans révision.
        failed.Link.WrapHash = remoteLink.WrapHash;
        foreach (var rev in new string?[] { null, "" })
        {
            failed.Link.Rev = rev;
            Assert.False(await failed.PushWhileLockedAsync(other.FilePath), "pas d'envoi sans révision");
        }
        var after = await cloud.DownloadAsync(remoteLink.FileId!);
        Assert.Bytes(remote, after, "fichier distant intact");

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        if (dir != null)
        {
            var src = File.ReadAllText(Path.Combine(dir.FullName, "android", "Asukey.Android", "Vault", "CloudService.cs"));
            var body = src[src.IndexOf("public async Task LinkCurrentVaultAsync", StringComparison.Ordinal)..];
            body = body[..body.IndexOf("public void Disconnect", StringComparison.Ordinal)];
            var linked = body.IndexOf("sync.LinkAsync", StringComparison.Ordinal);
            Assert.True(linked > 0 && linked < body.IndexOf("App.Settings.Cloud = link", StringComparison.Ordinal), "Android garde le lien après la première synchronisation");
        }
    }

    [Test("Arrêt du partage : les éléments revenus survivent à la fusion suivante")]
    public static void StopSharingDatesItemsAfterTombs()
    {
        var dir = Tmp.Dir();
        var path = Path.Combine(dir, "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var v = s.AddVault("Famille", "#1a6ef5");
        AddNote(s, "Wifi", v.Id);
        var id = s.Items.Single().Id;
        s.Shared.MakeShared(v.Id, Path.Combine(dir, "Famille"));
        var tomb = s.Data.Tombs![id];
        var copy = Path.Combine(Tmp.Dir(), "copie.vault");
        File.Copy(path, copy);

        var clock = Clock.Now;
        Clock.Now = () => tomb; // même milliseconde que la tombe
        try { s.Shared.StopSharing(v.Id); }
        finally { Clock.Now = clock; }

        Assert.True(s.Data.Items.Single(i => i.Id == id).Updated > tomb, "élément daté après sa tombe");
        s.MergeFrom(copy);
        Assert.True(s.Data.Items.Any(i => i.Id == id), "élément gardé après la fusion");
    }

    [Test("Coffre partagé : après une fusion, la référence actuelle est utilisée")]
    public static async Task SharedVaultUsesCurrentRef()
    {
        var dir = Tmp.Dir();
        var path = Path.Combine(dir, "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "Alice" });
        using var bruno = VaultSession.Create(Path.Combine(Tmp.Dir(), "bruno.vault"), Tmp.Pw, new Profile { FirstName = "Bruno" });
        var v = s.AddVault("Famille", "#1a6ef5");
        AddNote(s, "Wifi", v.Id);
        var file = s.Shared.MakeShared(v.Id, Path.Combine(dir, "Famille"));
        VaultRef Current() => s.Data.Vaults.Single(x => x.Id == v.Id);

        async Task MergeNewerAsync()
        {
            var copy = Path.Combine(Tmp.Dir(), "copie.vault");
            File.Copy(path, copy);
            using (var elsewhere = await VaultSession.OpenAsync(copy, Tmp.Pw, allowOlder: true)) AddNote(elsewhere, "Ailleurs");
            var before = Current();
            Assert.True(s.MergeFrom(copy), "fusion faite");
            Assert.False(ReferenceEquals(before, Current()), "référence remplacée par la fusion");
            Assert.True(ReferenceEquals(Current(), s.Shared.Get(v.Id)!.Ref), "référence actuelle");
        }

        await MergeNewerAsync();
        var rev = Current().Share!.Rev;
        s.Shared.Invite(v.Id, ShareCrypto.ShareCode(bruno.Data.Identity!), "editor");
        Assert.True(Current().Share!.Rev > rev, "révision enregistrée dans les données");
        Assert.Equal(s.Shared.Get(v.Id)!.State!.Rev, Current().Share!.Rev, "révision à jour");

        await MergeNewerAsync();
        var moved = Path.Combine(dir, "Ailleurs" + SharedVaults.Extension);
        File.Copy(file, moved);
        s.Shared.Relocate(v.Id, moved);
        Assert.Equal(Path.GetFullPath(moved), s.Shared.Get(v.Id)!.Ref.Share!.Path, "nouvel emplacement utilisé");

        await MergeNewerAsync();
        s.Shared.StopSharing(v.Id);
        Assert.True(Current().Share == null, "coffre redevenu personnel");
        Assert.True(s.CanEdit(v.Id), "éléments revenus modifiables");
    }
}
