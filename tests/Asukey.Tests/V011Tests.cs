using System.Text.Json.Nodes;
using Asukey.Core.Model;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.1 : synchronisation du coffre personnel par dossier partagé.</summary>
public static class V011Tests
{
    [Test("Synchronisation : deux appareils sur le même fichier, fusion, suppressions, copie en conflit, mot de passe")]
    public static void FolderSync()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        using var a = VaultSession.Create(path, Tmp.Pw, null);
        var x = a.NewItem(Categories.Login); x.Title = "Commun"; a.Upsert(x);
        using var b = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(b.Get(x.Id) != null, "B voit l'élément");

        // Chacun ajoute un élément sans voir l'autre : rien n'est perdu.
        var ia = a.NewItem(Categories.Note); ia.Title = "Depuis A"; a.Upsert(ia);
        Thread.Sleep(20);
        var ib = b.NewItem(Categories.Note); ib.Title = "Depuis B"; b.Upsert(ib);
        Assert.True(b.Get(ia.Id) != null, "B a fusionné l'ajout de A avant d'écrire");
        Assert.True(a.SyncFromDisk(), "A détecte le changement");
        Assert.True(a.Get(ib.Id) != null && a.Get(ia.Id) != null, "A a les deux");

        // Modification concurrente : la plus récente gagne.
        Thread.Sleep(20);
        var ea = a.Get(x.Id)!.Clone(); ea.Title = "Titre A"; a.Upsert(ea);
        Thread.Sleep(20);
        var eb = b.Get(x.Id)!.Clone(); eb.Title = "Titre B"; b.Upsert(eb);
        a.SyncFromDisk();
        Assert.Equal("Titre B", a.Get(x.Id)!.Title, "dernière modification gagnante");

        // Suppression définitive sur A : ne réapparaît pas depuis B.
        a.Trash(ia.Id); a.Purge(ia.Id);
        b.SyncFromDisk();
        Assert.True(b.Get(ia.Id) == null, "suppression propagée");
        var nb = b.NewItem(Categories.Note); nb.Title = "Encore B"; b.Upsert(nb);
        a.SyncFromDisk();
        Assert.True(a.Get(ia.Id) == null && a.Get(nb.Id) != null, "l'élément supprimé ne revient pas");

        // Copie en conflit (OneDrive) : fusionnée puis renommée.
        var conflict = Path.Combine(dir, "Coffre-PC-BUREAU.vault");
        File.Copy(path, conflict);
        using (var c = VaultSession.OpenAsync(conflict, Tmp.Pw).GetAwaiter().GetResult())
        {
            var ic = c.NewItem(Categories.Note); ic.Title = "Dans le conflit"; c.Upsert(ic);
        }
        Assert.True(a.SyncFromDisk(), "conflit fusionné");
        Assert.True(a.Items.Any(i => i.Title == "Dans le conflit"), "élément récupéré");
        Assert.False(File.Exists(conflict), "copie renommée");
        Assert.True(Directory.GetFiles(dir, "Coffre-PC-BUREAU.vault.fusionne-*").Length == 1, "copie conservée sous un autre nom");

        // Mot de passe changé sur B : A adopte la nouvelle clé enveloppée au lieu de l'écraser.
        b.SyncFromDisk();
        b.ChangePasswordAsync(Tmp.Pw, "Nouveau-mot-de-passe-2026!").GetAwaiter().GetResult();
        var ia2 = a.NewItem(Categories.Note); ia2.Title = "Après changement"; a.Upsert(ia2);
        a.Dispose(); b.Dispose();
        using var d = VaultSession.OpenAsync(path, "Nouveau-mot-de-passe-2026!").GetAwaiter().GetResult();
        Assert.True(d.Get(ia2.Id) != null, "nouveau mot de passe valable et écriture de A conservée");
    }

    [Test("Accès d'urgence : fichier pour un contact, ouverture par lui seul, copie et nouveau mot de passe")]
    public static void EmergencyAccess()
    {
        var dir = Tmp.Dir();
        using var owner = VaultSession.Create(Path.Combine(dir, "Moi.vault"), Tmp.Pw, new Profile { FirstName = "Eric" });
        var it = owner.NewItem(Categories.Login); it.Title = "Banque"; it.Fields["password"] = "Code-Banque-1234"; owner.Upsert(it);
        using var friend = VaultSession.Create(Path.Combine(dir, "Ami.vault"), Tmp.Pw, new Profile { FirstName = "Ami" });
        using var other = VaultSession.Create(Path.Combine(dir, "Autre.vault"), Tmp.Pw, null);
        var pkg = owner.CreateEmergencyAccess(ShareCrypto.ShareCode(friend.Data.Identity!), "En cas de besoin");
        Assert.Equal(1, owner.EmergencyContacts.Count, "contact enregistré");
        Assert.False(pkg.Contains("Code-Banque-1234"), "rien en clair");
        Assert.Throws<VaultException>(() => owner.CreateEmergencyAccess(ShareCrypto.ShareCode(owner.Data.Identity!)), "pas pour soi-même");
        Assert.Throws<VaultException>(() => VaultSession.OpenEmergency(pkg, other.Data.Identity!, Path.Combine(dir, "x.vault")), "un autre contact ne peut pas l'ouvrir");
        var dest = Path.Combine(dir, "Copie.vault");
        using (var copy = VaultSession.OpenEmergency(pkg, friend.Data.Identity!, dest))
        {
            Assert.True(copy.MustChangePassword, "nouveau mot de passe exigé");
            Assert.Equal("Code-Banque-1234", copy.Items.First(i => i.Title == "Banque").Field("password"), "contenu lisible");
            copy.ChangePasswordAsync(null, "Mot-de-passe-du-contact-2026").GetAwaiter().GetResult();
        }
        using var reopened = VaultSession.OpenAsync(dest, "Mot-de-passe-du-contact-2026").GetAwaiter().GetResult();
        Assert.True(reopened.Items.Any(i => i.Title == "Banque"), "copie rouverte avec le nouveau mot de passe");
        Assert.False(reopened.HasRecovery, "pas de kit d'urgence du propriétaire");
        using var ownerAgain = VaultSession.OpenAsync(Path.Combine(dir, "Moi.vault"), Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(ownerAgain.Items.Any(i => i.Title == "Banque"), "le coffre du propriétaire est intact");
    }
}
