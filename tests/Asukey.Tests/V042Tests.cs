using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.4.2 : file de réparation guidée de la Sentinelle (compromis → réutilisés → faibles).</summary>
public static class V042Tests
{
    [Test("Sentinelle : file de réparation ordonnée, dédoublonnée, sans lecture seule ni mot de passe vide")]
    public static void RepairQueueOrder()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        VaultItem Login(string title, string url, string user, string pw)
        {
            var it = s.NewItem(Categories.Login);
            it.Title = title; it.Fields["url"] = url; it.Fields["username"] = user; it.Fields["password"] = pw;
            s.Upsert(it);
            return it;
        }

        var weak = Login("Forum", "https://forum.example", "erc", "azerty");
        var reusedA = Login("Banque", "https://banque.example", "erc", "SamePass-Everywhere-99!");
        var reusedB = Login("Mail", "https://mail.example", "erc", "SamePass-Everywhere-99!");
        var strong = Login("Unique", "https://unique.example", "erc", "Q7#vLm2!pR9$wXz4@kT8&nB3");
        var empty = Login("Sans mdp", "https://empty.example", "erc", "");
        empty.Fields.Remove("password");
        s.Upsert(empty);

        // Compromis simulé : le mot de passe faible apparaît aussi dans une fuite → priorité « breached ».
        var breaches = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["azerty"] = 1200,
            ["SamePass-Everywhere-99!"] = 0,
        };
        var report = Watchtower.Analyse(s.Items, breaches);
        Assert.True(report.Breached.Contains(weak.Id), "faible + fuite → compromis");
        Assert.True(report.Weak.Contains(weak.Id), "aussi listé comme faible dans le rapport");
        Assert.True(report.Reused.Contains(reusedA.Id) && report.Reused.Contains(reusedB.Id), "réutilisés");

        var queue = Watchtower.RepairQueue(report, s.Get, s.CanEdit);
        Assert.True(queue.Count >= 3, $"au moins compromis + 2 réutilisés (obtenu {queue.Count})");
        Assert.Equal("breached", queue[0].Kind, "d'abord les compromis");
        Assert.Equal(weak.Id, queue[0].Id, "le compromis en tête");
        Assert.Equal(1, queue.Count(q => q.Id == weak.Id), "un seul passage pour un élément multi-alerte");
        var reusedSteps = queue.Where(q => q.Kind == "reused").Select(q => q.Id).ToList();
        Assert.True(reusedSteps.Contains(reusedA.Id) && reusedSteps.Contains(reusedB.Id), "les deux réutilisés suivent");
        Assert.False(queue.Any(q => q.Id == strong.Id), "mot de passe solide exclu");
        Assert.False(queue.Any(q => q.Id == empty.Id), "sans mot de passe exclu");

        // Ordre global : tous les breached, puis reused, puis weak (jamais un weak avant un reused, etc.).
        var rank = (string k) => k switch { "breached" => 0, "reused" => 1, "weak" => 2, _ => 9 };
        for (var i = 1; i < queue.Count; i++)
            Assert.True(rank(queue[i - 1].Kind) <= rank(queue[i].Kind), $"ordre de gravité cassé à {i}: {queue[i - 1].Kind} puis {queue[i].Kind}");
    }

    [Test("Sentinelle : StillNeedsRepair suit le rapport live après correction")]
    public static void StillNeedsRepairAfterFix()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        var a = s.NewItem(Categories.Login);
        a.Title = "A"; a.Fields["url"] = "https://a.example"; a.Fields["username"] = "u"; a.Fields["password"] = "azerty";
        s.Upsert(a);
        var b = s.NewItem(Categories.Login);
        b.Title = "B"; b.Fields["url"] = "https://b.example"; b.Fields["username"] = "u"; b.Fields["password"] = "azerty";
        s.Upsert(b);

        var before = Watchtower.Analyse(s.Items);
        Assert.True(Watchtower.StillNeedsRepair(before, a.Id) && Watchtower.StillNeedsRepair(before, b.Id), "réutilisés + faibles");

        var fixedA = a.Clone();
        fixedA.Fields["password"] = "Q7#vLm2!pR9$wXz4@kT8&nB3-unique";
        s.Upsert(fixedA);
        var after = Watchtower.Analyse(s.Items);
        Assert.False(Watchtower.StillNeedsRepair(after, a.Id), "A réparé");
        Assert.True(Watchtower.StillNeedsRepair(after, b.Id), "B encore faible (plus réutilisé)");
        Assert.False(after.Reused.Contains(b.Id), "plus de réutilisation");
        Assert.True(after.Weak.Contains(b.Id), "B reste faible");
    }

    [Test("Sentinelle : le nouveau mot de passe attend la confirmation, l'ancien reste dans la fiche (1.0.0)")]
    public static async Task PendingPassword()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        const string next = "Q7#vLm2!pR9$wXz4@kT8", other = "Nouveau-1!aBcDeFgHiJk";
        string id, twin;
        using (var s = VaultSession.Create(path, Tmp.Pw, null))
        {
            VaultItem Login(string title, string pw)
            {
                var it = s.NewItem(Categories.Login);
                it.Title = title; it.Fields["url"] = $"https://{title}.example"; it.Fields["username"] = "u"; it.Fields["password"] = pw;
                s.Upsert(it);
                return it;
            }
            Login("compromis", "azerty-fuite");
            id = Login("mail", "Meme-mot-de-passe-77!").Id;
            twin = Login("banque", "Meme-mot-de-passe-77!").Id;
            var updated = s.Get(id)!.Updated;
            s.SetPendingPassword(id, next);
            Assert.Equal("Meme-mot-de-passe-77!", s.Get(id)!.Field("password"), "l'ancien sert toujours");
            Assert.True(s.Get(id)!.Updated >= updated, "daté : la synchronisation garde le changement en cours");
            var report = Watchtower.Analyse(s.Items, new Dictionary<string, int>(StringComparer.Ordinal) { ["azerty-fuite"] = 3 });
            Assert.True(Watchtower.StillNeedsRepair(report, id), "alerte maintenue tant que ce n'est pas confirmé");
            Assert.Equal(id, Watchtower.RepairQueue(report, s.Get, s.CanEdit)[0].Id, "un changement commencé passe en premier");
            Assert.Equal(twin, Watchtower.SamePassword(s.Items, s.Get(id)!).Single().Id, "jumeau trouvé");
        }

        // Après fermeture : le changement en cours est retrouvé, puis confirmé.
        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw))
        {
            Assert.Equal(next, s.Get(id)!.Pending?.V, "gardé après réouverture");
            s.ConfirmPendingPassword(id);
            var it = s.Get(id)!;
            Assert.Equal(next, it.Field("password"), "confirmé");
            Assert.True(it.Pending == null, "plus rien en attente");
            Assert.Equal("Meme-mot-de-passe-77!", it.History[^1].V, "l'ancien rejoint l'historique");
            Assert.False(it.Versions!.Any(v => v.Item.ContainsKey("pending")), "les versions ne gardent pas l'attente");

            // Abandon, puis mot de passe changé autrement (éditeur, extension) : rien ne reste en attente.
            s.SetPendingPassword(twin, other);
            s.SetPendingPassword(twin, null);
            Assert.True(s.Get(twin)!.Pending == null, "abandonné");
            s.ConfirmPendingPassword(twin);
            Assert.Equal("Meme-mot-de-passe-77!", s.Get(twin)!.Field("password"), "confirmer sans attente ne change rien");
            s.SetPendingPassword(twin, other);
            var edited = s.Get(twin)!.Clone();
            edited.Notes = "note"; s.Upsert(edited);
            Assert.Equal(other, s.Get(twin)!.Pending?.V, "une autre modification garde l'attente");
            edited = s.Get(twin)!.Clone();
            edited.Fields["password"] = "Change-ailleurs-42!xyz"; s.Upsert(edited);
            Assert.True(s.Get(twin)!.Pending == null, "changé ailleurs");
        }
    }
}
