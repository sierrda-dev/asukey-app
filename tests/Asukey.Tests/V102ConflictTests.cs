using System.Text.Json.Nodes;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Sharing;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>1.0.2 : deux modifications de la même fiche faites sans se voir sont gardées toutes les deux.</summary>
public static class V102ConflictTests
{
    private sealed class Pair : IDisposable
    {
        public string Dir = Tmp.Dir();
        public VaultSession A, B;
        public string Id;
        private string PathA => Path.Combine(Dir, "a", "Coffre.vault");
        private string PathB => Path.Combine(Dir, "b", "Coffre.vault");

        /// <summary>Deux appareils avec chacun son fichier, comme hors connexion.</summary>
        public Pair()
        {
            Directory.CreateDirectory(Path.Combine(Dir, "a")); Directory.CreateDirectory(Path.Combine(Dir, "b"));
            A = VaultSession.Create(PathA, Tmp.Pw, null);
            var x = A.NewItem(Categories.Login); x.Title = "Banque"; x.Fields["password"] = "depart"; x.Notes = "n0"; A.Upsert(x);
            Id = x.Id;
            File.Copy(PathA, PathB);
            B = VaultSession.OpenAsync(PathB, Tmp.Pw).GetAwaiter().GetResult();
            Thread.Sleep(5);
        }

        public static void Set(VaultSession s, string id, Action<VaultItem> change)
        {
            var c = s.Get(id)!.Clone(); change(c); s.Upsert(c); Thread.Sleep(5);
        }

        /// <summary>Échange les fichiers jusqu'à ce que plus rien ne change ; échoue si les appareils se renvoient la balle.</summary>
        public void Sync()
        {
            for (var i = 0; i < 6; i++) if (!(A.MergeFrom(PathB) | B.MergeFrom(PathA))) return;
            throw new AssertException("la synchronisation ne se stabilise pas");
        }

        public void Same()
        {
            Assert.Equal(Canon.Of(ItemConflicts.Node(A.Get(Id)!)), Canon.Of(ItemConflicts.Node(B.Get(Id)!)), "même fiche des deux côtés");
        }

        public void Dispose() { A.Dispose(); B.Dispose(); }
    }

    private static string Pw(ItemVersion v) => VaultSession.ConflictItem(v).Field("password");

    [Test("Conflit : deux modifications hors connexion, les deux versions sont gardées et identiques partout")]
    public static void BothKept()
    {
        using var p = new Pair();
        Pair.Set(p.A, p.Id, x => x.Fields["password"] = "depuis A");
        Pair.Set(p.B, p.Id, x => x.Notes = "depuis B");
        p.Sync(); p.Same();
        var it = p.A.Get(p.Id)!;
        Assert.Equal("depuis B", it.Notes, "la plus récente reste la fiche");
        Assert.Equal(1, it.Conflicts!.Count, "l'autre est gardée");
        Assert.Equal("depuis A", Pw(it.Conflicts[0]), "avec son mot de passe");
    }

    [Test("Conflit : pas de fausse alerte quand une fiche suit l'autre")]
    public static void NoFalseAlarm()
    {
        using var p = new Pair();
        for (var i = 0; i < 3; i++) { var n = i; Pair.Set(p.A, p.Id, x => x.Notes = "a" + n); }
        p.Sync();
        Assert.True(p.B.Get(p.Id)!.Conflicts == null, "plusieurs modifications d'un seul côté");
        for (var i = 0; i < 25; i++) { var n = i; Pair.Set(p.A, p.Id, x => x.Notes = "b" + n); }
        p.Sync();
        Assert.True(p.B.Get(p.Id)!.Conflicts == null, "plus de modifications que l'historique n'en garde");
        // Ranger ou archiver change la date sans changer le contenu.
        p.A.Archive(p.Id, true); Thread.Sleep(5);
        Pair.Set(p.B, p.Id, x => x.Notes = "c");
        p.Sync(); p.Same();
        Assert.True(p.A.Get(p.Id)!.Conflicts == null, "archivé d'un côté, modifié de l'autre");
        // Même changement des deux côtés.
        Pair.Set(p.A, p.Id, x => x.Notes = "pareil"); Pair.Set(p.B, p.Id, x => x.Notes = "pareil");
        p.Sync(); p.Same();
        Assert.True(p.A.Get(p.Id)!.Conflicts == null, "même modification");
        // Pièce retirée puis ancienne copie : rien à signaler.
        p.A.RestoreVersion(p.Id, 0); Thread.Sleep(5); p.Sync();
        Assert.True(p.B.Get(p.Id)!.Conflicts == null, "version restaurée");
    }

    [Test("Conflit : les trois choix le règlent sur tous les appareils, sans rien effacer")]
    public static void Settling()
    {
        foreach (var choice in new[] { "current", "other", "both" })
        {
            using var p = new Pair();
            Pair.Set(p.A, p.Id, x => x.Fields["password"] = "depuis A");
            Pair.Set(p.B, p.Id, x => x.Fields["password"] = "depuis B");
            p.Sync();
            var t = p.A.Get(p.Id)!.Conflicts![0].T;
            string? extra = null;
            if (choice == "current") p.A.KeepCurrentVersion(p.Id, t);
            else if (choice == "other") p.A.UseOtherVersion(p.Id, t);
            else extra = p.A.KeepBothVersions(p.Id, t, "Banque (autre version)");
            p.Sync(); p.Same();
            var it = p.B.Get(p.Id)!;
            Assert.True(it.Conflicts == null, choice + " : réglé partout");
            Assert.Equal(choice == "other" ? "depuis A" : "depuis B", it.Field("password"), choice);
            var lost = choice == "other" ? "depuis B" : "depuis A";
            Assert.True(it.Versions!.Any(v => Pw(v) == lost), choice + " : l'autre est dans l'historique");
            if (extra != null) Assert.Equal("depuis A", p.B.Get(extra)!.Field("password"), "deuxième fiche");
            Assert.Throws<VaultException>(() => p.A.KeepCurrentVersion(p.Id, t), "déjà réglé");
        }
    }

    [Test("Conflit : modifier la fiche avant de choisir garde le conflit ; un troisième appareil en retard n'en crée pas")]
    public static void StaysUntilSettled()
    {
        using var p = new Pair();
        var late = ItemConflicts.Node(p.A.Get(p.Id)!);
        Pair.Set(p.A, p.Id, x => x.Notes = "a1");
        var middle = ItemConflicts.Node(p.A.Get(p.Id)!);
        Pair.Set(p.A, p.Id, x => x.Notes = "a2");
        Pair.Set(p.B, p.Id, x => x.Notes = "b1");
        Pair.Set(p.B, p.Id, x => x.Notes = "b2");
        // B modifie encore pendant que A a déjà vu le conflit.
        p.A.MergeFrom(p.B.FilePath);
        Pair.Set(p.B, p.Id, x => x.Notes = "b3");
        p.Sync(); p.Same();
        var it = p.A.Get(p.Id)!;
        Assert.Equal("b3", it.Notes, "dernière version");
        Assert.Equal("a2", string.Join(",", it.Conflicts!.Select(c => VaultSession.ConflictItem(c).Notes)), "un seul conflit");
        foreach (var old in new[] { late, middle })
            Assert.Equal(1, ((JsonArray)ItemConflicts.Merge(old, ItemConflicts.Node(it))["conflicts"]!).Count, "appareil en retard");
        Pair.Set(p.A, p.Id, x => x.Notes = "suite");
        Assert.Equal(1, p.A.Get(p.Id)!.Conflicts!.Count, "toujours à régler");
    }

    [Test("Conflit : fiche modifiée ailleurs pendant qu'elle est ouverte dans l'éditeur")]
    public static void WhileEditing()
    {
        using var p = new Pair();
        var editing = p.A.Get(p.Id)!.Clone(); editing.Notes = "saisie longue";
        Pair.Set(p.B, p.Id, x => x.Fields["password"] = "nouveau");
        p.A.MergeFrom(p.B.FilePath);
        p.A.Upsert(editing);
        var it = p.A.Get(p.Id)!;
        Assert.Equal("saisie longue", it.Notes, "la saisie est enregistrée");
        Assert.Equal("nouveau", Pw(it.Conflicts!.Single()), "l'autre version n'est pas rangée en silence");
        Thread.Sleep(5); p.Sync(); p.Same();
    }

    [Test("Conflit : un nouveau mot de passe proposé sur un appareil n'est pas perdu")]
    public static void PendingPassword()
    {
        using var p = new Pair();
        p.A.SetPendingPassword(p.Id, "choisi sur A"); Thread.Sleep(5);
        Pair.Set(p.B, p.Id, x => x.Notes = "autre chose");
        p.Sync(); p.Same();
        Assert.Equal("choisi sur A", VaultSession.ConflictItem(p.B.Get(p.Id)!.Conflicts!.Single()).Pending!.V, "gardé");
    }

    [Test("Conflit : coffre partagé, mêmes règles, et fusion identique dans les deux sens")]
    public static void SharedVault()
    {
        using var p = new Pair();
        var start = ItemConflicts.Node(p.A.Get(p.Id)!);
        Pair.Set(p.A, p.Id, x => x.Notes = "a"); Pair.Set(p.B, p.Id, x => x.Notes = "b");
        JsonObject Load(VaultItem it) => new() { ["items"] = new JsonArray(ItemConflicts.Node(it)) };
        var ab = ShareCrypto.Merge(Load(p.A.Get(p.Id)!), Load(p.B.Get(p.Id)!));
        var ba = ShareCrypto.Merge(Load(p.B.Get(p.Id)!), Load(p.A.Get(p.Id)!));
        Assert.Equal(Canon.Of(ab["items"]), Canon.Of(ba["items"]), "même résultat dans les deux sens");
        Assert.Equal(1, ((JsonArray)ab["items"]![0]!["conflicts"]!).Count, "les deux versions");
        var again = ShareCrypto.Merge(ab, new JsonObject { ["items"] = new JsonArray(start) });
        Assert.Equal(Canon.Of(ab["items"]), Canon.Of(again["items"]), "copie en retard sans effet");
    }
}
