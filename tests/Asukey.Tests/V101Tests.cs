using Asukey.Core.Model;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>1.0.1 : écriture qui échoue puis reprend, actions groupées en une seule écriture.</summary>
public static class V101Tests
{
    [Test("Écriture impossible : la modification reste en mémoire, puis s'enregistre")]
    public static void FailedSaveIsKeptAndRetried()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        Assert.True(!s.Unsaved, "rien en attente au départ");
        // Un dossier à la place du fichier : l'écriture échoue sous Windows comme sous Linux.
        var aside = path + ".cote";
        File.Move(path, aside);
        Directory.CreateDirectory(path);
        var it = s.NewItem(Categories.Login); it.Title = "Gardé";
        Exception? error = null;
        try { s.Upsert(it); } catch (Exception e) { error = e; }
        Assert.True(error != null && SaveErrors.IsFileProblem(error), "l'erreur d'écriture remonte");
        Assert.True(s.Unsaved, "écriture en attente");
        Assert.True(s.Get(it.Id) != null, "modification gardée en mémoire");
        Directory.Delete(path);
        File.Move(aside, path);
        s.Save();
        Assert.True(!s.Unsaved, "plus rien en attente");
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.Equal("Gardé", again.Get(it.Id)!.Title, "relu dans le fichier");
    }

    [Test("Action groupée : une seule écriture, même si un élément échoue")]
    public static void BatchSavesOnce()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        var ids = new List<string>();
        for (var i = 0; i < 20; i++) { var it = s.NewItem(Categories.Login); it.Title = "n" + i; s.Data.Items.Add(it); ids.Add(it.Id); }
        s.Save();
        var saves = 0;
        s.Changed += () => saves++;
        s.Batch(() => { foreach (var id in ids) s.Trash(id); });
        Assert.Equal(1, saves, "une écriture pour 20 éléments");
        s.Batch(() => { });
        Assert.Equal(1, saves, "aucune écriture s'il n'y a rien à faire");
        var failed = false;
        try { s.Batch(() => { s.Restore(ids[0]); s.Restore("inconnu"); }); } catch (VaultException) { failed = true; }
        Assert.True(failed, "l'erreur remonte");
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(again.Get(ids[0])!.DeletedAt == null, "ce qui était fait avant l'erreur est enregistré");
        Assert.True(again.Get(ids[1])!.DeletedAt != null, "le reste n'a pas bougé");
    }

    [Test("Erreurs d'écriture dites en clair")]
    public static void SaveErrorsAreReadable()
    {
        Assert.True(SaveErrors.Explain(new UnauthorizedAccessException("x")) != "x", "accès refusé");
        Assert.True(SaveErrors.Explain(new DirectoryNotFoundException("x")) != "x", "dossier absent");
        Assert.True(SaveErrors.Explain(new IOException("x", unchecked((int)0x80070070))) != "x", "disque plein");
        Assert.True(SaveErrors.Explain(new IOException("x", unchecked((int)0x80070020))) != "x", "fichier pris");
        Assert.Equal("x", SaveErrors.Explain(new VaultException("CODE", "x")), "message du coffre gardé tel quel");
    }
}
