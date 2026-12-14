using Asukey.Core.Model;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.5.2 : partage plus simple (invitation en une étape, emplacement relatif, activité, empreinte emoji).</summary>
public static class V0152SharingTests
{
    private static (string dir, string oneA, string oneB) Clouds()
    {
        // Deux appareils : chacun son propre dossier OneDrive, synchronisé (même contenu, chemins différents).
        var dir = Tmp.Dir();
        var a = Path.Combine(dir, "PC-Alice", "OneDrive"); var b = Path.Combine(dir, "PC-Bruno", "OneDrive");
        Directory.CreateDirectory(a); Directory.CreateDirectory(b);
        return (dir, a, b);
    }

    private static void Sync(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dst = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(f, dst, true);
        }
        foreach (var f in Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).ToList())
            if (!File.Exists(Path.Combine(from, Path.GetRelativePath(to, f)))) File.Delete(f);
    }

    [Test("Invitation en une étape : code de six mots, lecture immédiate, adhésion confirmée par le propriétaire")]
    public static async Task InviteAndJoin()
    {
        var (dir, oneA, oneB) = Clouds();
        try
        {
            using var alice = VaultSession.Create(Path.Combine(dir, "alice.vault"), Tmp.Pw, new Profile { FirstName = "Alice" });
            using var bruno = VaultSession.Create(Path.Combine(dir, "bruno.vault"), Tmp.Pw, new Profile { FirstName = "Bruno" });
            var famille = alice.AddVault("Famille", "#1fa463");
            var it = alice.NewItem(Categories.Login, famille.Id); it.Title = "Netflix"; it.Fields["password"] = "N3tfl!x"; alice.Upsert(it);

            SharedVaults.Roots = () => [("OneDrive", oneA)];
            var file = alice.Shared.MakeShared(famille.Id, SharedVaults.SuggestedFile(oneA, "Famille"));
            Assert.Equal("OneDrive|asukey/Partagés/Famille.coffre-partage", alice.Data.Vaults.Single(v => v.Id == famille.Id).Share!.Hint, "emplacement relatif");
            var (code, invFile, invite) = alice.Shared.CreateInvitation(famille.Id, "Bruno", "editor");
            Assert.Equal(6, code.Split('-').Length, "six mots");
            Assert.True(File.Exists(invFile) && invFile.EndsWith(ShareInvitation.Extension, StringComparison.Ordinal), "fichier d'invitation à côté du coffre");
            Assert.True(alice.Shared.Invitations(famille.Id).Single().Open, "invitation en attente");

            // Bruno : son OneDrive reçoit les fichiers ; asukey trouve l'invitation tout seul.
            Sync(oneA, oneB);
            SharedVaults.Roots = () => [("OneDrive", oneB)];
            var found = bruno.Shared.FindInvitations().Single();
            Assert.Equal("Famille", found.Invitation.VaultName);
            Assert.Equal("Alice", found.Invitation.OwnerName);
            Assert.Equal(ShareCrypto.EmojiFingerprint(alice.Data.Identity!.Spub, alice.Data.Identity.Xpub), found.Invitation.OwnerEmojis, "empreinte emoji");
            var ex = Assert.Throws<ShareException>(() => bruno.Shared.AcceptInvitation(found.File, "faux-code-un-deux-trois-quatre"));
            Assert.Equal("CODE_WRONG", ex.Code);
            // Code tapé avec majuscules, espaces et accents : accepté.
            var typed = string.Join("  ", code.Split('-')).ToUpperInvariant().Replace("E", "É");
            var vid = bruno.Shared.AcceptInvitation(found.File, typed);
            Assert.Equal(famille.Id, vid);
            Assert.Equal("Netflix", bruno.Items.Single().Title, "lecture immédiate");
            Assert.False(bruno.CanEdit(famille.Id), "en attente : lecture seule");
            Assert.True(bruno.Data.Vaults.Single(v => v.Id == vid).Share!.Pending == true, "en attente");
            Assert.True(Directory.EnumerateFiles(Path.Combine(oneB, "asukey", "Partagés"), "*.json", SearchOption.AllDirectories).Any(), "demande d'adhésion déposée");

            // Alice : sa synchronisation reçoit la demande ; asukey ajoute Bruno comme éditeur.
            Sync(oneB, oneA);
            SharedVaults.Roots = () => [("OneDrive", oneA)];
            await Task.Delay(20);
            var (changes, _) = alice.Shared.Tick(force: true);
            Assert.True(changes.Any(c => c.Joined && c.By == "Bruno"), "« Bruno a rejoint »");
            Assert.True(alice.Shared.MemberList(famille.Id).Any(m => m.Name == "Bruno" && m.Role == "editor"), "Bruno membre éditeur");
            Assert.Equal("Bruno", alice.Shared.Invitations(famille.Id).Single().AcceptedBy, "invitation acceptée");
            Assert.False(File.Exists(invFile), "fichier d'invitation supprimé");

            // Bruno : confirmé, il peut modifier ; Alice reçoit la modification.
            Sync(oneA, oneB);
            SharedVaults.Roots = () => [("OneDrive", oneB)];
            bruno.Shared.Tick(force: true);
            Assert.True(bruno.CanEdit(famille.Id), "confirmé : éditeur");
            Assert.True(bruno.Data.Vaults.Single(v => v.Id == vid).Share!.Pending == null, "plus en attente");
            var e = bruno.Items.Single().Clone(); e.Fields["username"] = "famille@exemple.fr"; bruno.Upsert(e);
            Sync(oneB, oneA);
            SharedVaults.Roots = () => [("OneDrive", oneA)];
            await Task.Delay(20);
            alice.Shared.Tick(force: true);
            Assert.Equal("famille@exemple.fr", alice.Items.Single(i => i.Title == "Netflix").Field("username"));
            var act = alice.Shared.Activity(famille.Id);
            Assert.Equal("Bruno", act.First().By, "fil d'activité");
            Assert.Equal("Netflix", act.First().ItemTitle);
        }
        finally { SharedVaults.Roots = null; }
    }

    [Test("Emplacement relatif : le coffre partagé se retrouve sur un appareil où le chemin complet diffère")]
    public static async Task RelativeLocation()
    {
        var (dir, oneA, oneB) = Clouds();
        try
        {
            using var alice = VaultSession.Create(Path.Combine(dir, "alice.vault"), Tmp.Pw, new Profile { FirstName = "Alice" });
            var v = alice.AddVault("Maison", "#1fa463");
            SharedVaults.Roots = () => [("OneDrive", oneA)];
            alice.Shared.MakeShared(v.Id, SharedVaults.SuggestedFile(oneA, "Maison"));
            alice.Save();
            // Deuxième PC d'Alice : même coffre, autre dossier OneDrive.
            Sync(oneA, oneB);
            File.Copy(Path.Combine(dir, "alice.vault"), Path.Combine(dir, "alice2.vault"));
            SharedVaults.Roots = () => [("OneDrive", oneB)];
            Directory.Delete(oneA, true); // le chemin du premier PC n'existe pas sur le deuxième
            using var pc2 = await VaultSession.OpenAsync(Path.Combine(dir, "alice2.vault"), Tmp.Pw, allowOlder: true);
            Assert.Equal("ok", pc2.Shared.Get(v.Id)!.Status, "retrouvé par l'emplacement relatif");
            Assert.True(pc2.Data.Vaults.Single(x => x.Id == v.Id).Share!.Path.StartsWith(oneB, StringComparison.Ordinal), "chemin de cet appareil");
            // Fichier renommé dans le cloud : retrouvé par l'identifiant du coffre.
            var moved = Path.Combine(oneB, "asukey", "Partagés", "Maison (renommé).coffre-partage");
            File.Move(Path.Combine(oneB, "asukey", "Partagés", "Maison.coffre-partage"), moved);
            pc2.Shared.Tick(force: true);
            Assert.Equal(moved, pc2.Data.Vaults.Single(x => x.Id == v.Id).Share!.Path, "retrouvé après renommage");
        }
        finally { SharedVaults.Roots = null; }
    }

    [Test("Invitation annulée, expirée ou falsifiée : refusée")]
    public static void InvitationSafety()
    {
        var (dir, oneA, _) = Clouds();
        try
        {
            using var alice = VaultSession.Create(Path.Combine(dir, "alice.vault"), Tmp.Pw, new Profile { FirstName = "Alice" });
            using var eve = VaultSession.Create(Path.Combine(dir, "eve.vault"), Tmp.Pw, new Profile { FirstName = "Ève" });
            var v = alice.AddVault("Équipe", "#1a6ef5");
            SharedVaults.Roots = () => [("OneDrive", oneA)];
            alice.Shared.MakeShared(v.Id, SharedVaults.SuggestedFile(oneA, "Équipe"));
            var keyBefore = alice.Shared.Get(v.Id)!.State!.KeyId;
            var (code, invFile, invite) = alice.Shared.CreateInvitation(v.Id, "Ève", "viewer");
            var text = File.ReadAllText(invFile);

            // Invitation modifiée (rôle) : signature invalide.
            var forged = Path.Combine(dir, "falsifiee" + ShareInvitation.Extension);
            File.WriteAllText(forged, text.Replace("\"viewer\"", "\"editor\""));
            Assert.Equal("INVALID", Assert.Throws<ShareException>(() => SharedVaults.ReadInvitation(forged)).Code);

            // Annulée : la clé du coffre change, l'invitation ne permet plus de lire.
            var copy = Path.Combine(dir, "copie" + ShareInvitation.Extension);
            File.WriteAllText(copy, text);
            alice.Shared.CancelInvitation(invite.Id);
            Assert.False(File.Exists(invFile), "fichier supprimé");
            Assert.True(alice.Shared.Get(v.Id)!.State!.KeyId != keyBefore, "nouvelle clé");
            Assert.Equal("STALE", Assert.Throws<ShareException>(() => eve.Shared.AcceptInvitation(copy, code)).Code);

            // Demande d'adhésion sans le bon code : ignorée par le propriétaire.
            var (code2, _, invite2) = alice.Shared.CreateInvitation(v.Id, "Ève", "viewer");
            var reqDir = alice.Shared.Get(v.Id)!.Ref.Share!.Path + ShareInvitation.RequestsSuffix;
            Directory.CreateDirectory(reqDir);
            File.WriteAllText(Path.Combine(reqDir, "eve.json"), ShareInvitation.Request(invite2.Id, eve.Data.Identity!, new byte[32]));
            var (changes, _) = alice.Shared.Tick(force: true);
            Assert.False(changes.Any(c => c.Joined), "demande refusée");
            Assert.False(alice.Shared.MemberList(v.Id).Any(m => m.Name == "Ève"), "pas membre");
            Assert.Equal(6, code2.Split('-').Length);

            // Code normalisé : accents, majuscules, séparateurs.
            Assert.Equal("abeille-agneau", ShareInvitation.Normalize("  ABEILLE · Agneau "));
        }
        finally { SharedVaults.Roots = null; }
    }

    [Test("Empreinte emoji : six emojis, stable, différente d'une identité à l'autre")]
    public static void EmojiFingerprint()
    {
        var a = ShareCrypto.NewIdentity("A"); var b = ShareCrypto.NewIdentity("B");
        var ea = ShareCrypto.EmojiFingerprint(a.Spub, a.Xpub);
        Assert.Equal(6, ea.Split(' ').Length);
        Assert.Equal(ea, ShareCrypto.EmojiFingerprint(a.Spub, a.Xpub), "stable");
        Assert.True(ea != ShareCrypto.EmojiFingerprint(b.Spub, b.Xpub), "différente");
        Assert.Equal(64, ShareCrypto.Emojis.Distinct().Count(), "64 emojis distincts");
    }
}
