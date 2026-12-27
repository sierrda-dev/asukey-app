using System.Collections.Concurrent;
using Asukey.Core.Model;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>1.0.0 : les modifications en mémoire du coffre sont sérialisées avec l'écriture et la fusion.</summary>
public static class V100VaultLockTests
{
    [Test("Verrou d'écriture : modifications concurrentes, enregistrement et surveillance ne perdent rien")]
    public static void ConcurrentMutationsSurviveSaveAndSync()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using var s = VaultSession.Create(path, Tmp.Pw, null);
        for (var i = 0; i < 2000; i++)
        {
            var seed = s.NewItem(Categories.Login);
            seed.Title = "seed " + i;
            seed.Fields["password"] = "pw-" + i;
            s.Data.Items.Add(seed);
        }
        s.Save();

        const int rounds = 2;
        const int threads = 16;
        const int perThread = 50;
        var ids = new ConcurrentBag<string>();
        for (var round = 0; round < rounds; round++)
            RunMutationRound(s, threads, perThread, ids);

        var changed = 0;
        s.Changed += () => { changed++; _ = s.Get(ids.First()); };
        s.Save();
        Assert.True(changed > 0, "Changed levé sans interblocage");

        var expectedAdds = rounds * threads * perThread;
        Assert.Equal(expectedAdds, ids.Count, "tous les ajouts ont un identifiant");
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.Equal(2000 + expectedAdds, again.Data.Items.Count, "tous les éléments relus après écritures concurrentes");
        foreach (var id in ids)
        {
            var it = again.Get(id);
            Assert.True(it != null, "élément " + id + " présent");
            Assert.True(it!.Fav, "favori conservé pour " + id);
        }
    }

    /// <summary>
    /// Attend la fin tant que le travail avance ; faux après 90 secondes sans un seul pas. Un interblocage n'avance plus du
    /// tout, une machine de CI lente avance : une durée totale ne permettait pas de les distinguer.
    /// </summary>
    private static bool Finish(Task[] tasks, Func<int> steps)
    {
        var last = steps(); var idle = System.Diagnostics.Stopwatch.StartNew();
        while (!Task.WaitAll(tasks, TimeSpan.FromSeconds(1)))
        {
            if (steps() is var now && now != last) { last = now; idle.Restart(); }
            else if (idle.Elapsed > TimeSpan.FromSeconds(90)) return false;
        }
        return true;
    }

    private static void RunMutationRound(VaultSession s, int threads, int perThread, ConcurrentBag<string> ids)
    {
        var errors = new ConcurrentBag<Exception>();
        using var start = new ManualResetEventSlim(false);
        var steps = 0;
        var workers = new Task[threads + 2];
        for (var t = 0; t < threads; t++)
        {
            var tid = t;
            workers[t] = Task.Run(() =>
            {
                start.Wait();
                try
                {
                    for (var i = 0; i < perThread; i++)
                    {
                        var it = s.NewItem(Categories.Login);
                        it.Title = $"T{tid}-{i}-{Guid.NewGuid():N}";
                        it.Fields["username"] = $"u{tid}-{i}";
                        s.Upsert(it);
                        s.SetFavorite(it.Id, true);
                        s.Log("lock_test", it);
                        ids.Add(it.Id);
                        Interlocked.Increment(ref steps);
                    }
                }
                catch (Exception e) { errors.Add(e); }
            });
        }
        workers[threads] = Task.Run(() =>
        {
            start.Wait();
            try { for (var i = 0; i < 180; i++) { s.Save(); s.SyncFromDisk(); Interlocked.Increment(ref steps); } }
            catch (Exception e) { errors.Add(e); }
        });
        workers[threads + 1] = Task.Run(() =>
        {
            start.Wait();
            try
            {
                for (var i = 0; i < 80; i++)
                {
                    var draft = s.NewItem(Categories.Note);
                    draft.Title = "brouillon " + i;
                    s.KeepDraft(draft);
                    s.LogAccess("copy", draft);
                    Interlocked.Increment(ref steps);
                }
            }
            catch (Exception e) { errors.Add(e); }
        });

        start.Set();
        Assert.True(Finish(workers, () => Volatile.Read(ref steps)), "les accès concurrents se terminent (pas d'interblocage)");
        Assert.True(errors.IsEmpty, "aucune exception pendant les accès concurrents : " + string.Join(" | ", errors.Select(e => e.GetType().Name + " " + e.Message)));
        s.Save();
    }

    [Test("Verrou d'écriture : fusion cloud concurrente avec une modification locale")]
    public static void ConcurrentMergeKeepsLocalEdits()
    {
        var dir = Tmp.Dir();
        var path = Path.Combine(dir, "Coffre.vault");
        var remote = Path.Combine(dir, "Coffre-cloud.vault");
        using var local = VaultSession.Create(path, Tmp.Pw, null);
        for (var i = 0; i < 1200; i++)
        {
            var seed = local.NewItem(Categories.Note);
            seed.Title = "seed " + i;
            local.Data.Items.Add(seed);
        }
        local.Save();
        var seedId = local.Data.Items[0].Id;
        File.Copy(path, remote, overwrite: true);

        using var other = VaultSession.OpenAsync(remote, Tmp.Pw).GetAwaiter().GetResult();
        var remoteItem = other.NewItem(Categories.Note); remoteItem.Title = "distant"; other.Upsert(remoteItem);

        var added = new ConcurrentBag<string>();
        for (var round = 0; round < 3; round++)
            RunMergeRound(local, remote, added);

        local.Save();
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.True(again.Get(seedId) != null, "élément local d'origine");
        Assert.True(again.Get(remoteItem.Id) != null, "élément distant fusionné");
        foreach (var id in added) Assert.True(again.Get(id) != null, "ajout local pendant la fusion " + id);
    }

    private static void RunMergeRound(VaultSession local, string remote, ConcurrentBag<string> added)
    {
        var errors = new ConcurrentBag<Exception>();
        using var start = new ManualResetEventSlim(false);
        var steps = 0;
        var edit = Task.Run(() =>
        {
            start.Wait();
            try
            {
                for (var i = 0; i < 80; i++)
                {
                    var it = local.NewItem(Categories.Login);
                    it.Title = "pendant-fusion-" + Guid.NewGuid().ToString("N");
                    local.Upsert(it);
                    added.Add(it.Id);
                    Interlocked.Increment(ref steps);
                }
            }
            catch (Exception e) { errors.Add(e); }
        });
        var merge = Task.Run(() =>
        {
            start.Wait();
            try { for (var i = 0; i < 50; i++) { local.MergeFrom(remote); Interlocked.Increment(ref steps); } }
            catch (Exception e) { errors.Add(e); }
        });
        start.Set();
        Assert.True(Finish([edit, merge], () => Volatile.Read(ref steps)), "fusion concurrente terminée (pas d'interblocage)");
        Assert.True(errors.IsEmpty, "fusion concurrente sans exception : " + string.Join(" | ", errors.Select(e => e.GetType().Name + " " + e.Message)));
    }
}
