using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.0 : Watchtower (doublons, alertes ignorées, robustesse globale).</summary>
public static class V010Tests
{
    [Test("Watchtower : doublons, alertes ignorées puis rétablies, répartition de la robustesse")]
    public static void WatchtowerRedesign()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        VaultItem Login(string title, string url, string user, string pw)
        {
            var it = s.NewItem(Categories.Login); it.Title = title; it.Fields["url"] = url; it.Fields["username"] = user; it.Fields["password"] = pw; s.Upsert(it); return it;
        }
        var a = Login("Netflix", "https://www.netflix.com", "erc@x.fr", "Q7#vLm2!pR9$wXz4@kT8&nB3");
        var b = Login("Netflix (ancien)", "https://netflix.com/login", "ERC@x.fr", "autre-Chose-Tres-Long-2026!");
        var c = Login("Forum", "https://forum.example", "erc", "azerty");
        var d = Login("Forum 2", "https://autre.example", "erc", "azerty");
        Login("Sans site", "", "", "Mot-De-Passe-Unique-4242");

        var r = Watchtower.Analyse(s.Items);
        Assert.True(r.Duplicates.Contains(b.Id) && !r.Duplicates.Contains(a.Id), "le plus récent est le doublon");
        Assert.Equal(1, r.Duplicates.Count, "un seul doublon (même site, même identifiant, casse ignorée)");
        Assert.True(r.Weak.Contains(c.Id) && r.Reused.Contains(c.Id) && r.Reused.Contains(d.Id), "faible et réutilisé");
        Assert.Equal(5, r.StrengthBuckets.Sum(), "chaque mot de passe dans une tranche");
        Assert.True(r.StrengthBuckets[4] >= 2, "« azerty » très faible");
        Assert.True(r.StrengthBuckets[0] + r.StrengthBuckets[1] >= 1, "un mot de passe fantastique ou très bon");

        var updated = s.Get(c.Id)!.Updated;
        var versions = s.Get(c.Id)!.Versions?.Count ?? 0;
        s.SetAlertIgnored(c.Id, "weak", true);
        r = Watchtower.Analyse(s.Items);
        Assert.False(r.Weak.Contains(c.Id), "alerte ignorée");
        Assert.True(r.Reused.Contains(c.Id), "les autres alertes restent");
        Assert.True(r.Ignored.Contains((c.Id, "weak")), "listée dans les alertes ignorées");
        Assert.Equal(updated, s.Get(c.Id)!.Updated, "la date de modification ne change pas");
        Assert.Equal(versions, s.Get(c.Id)!.Versions?.Count ?? 0, "pas de nouvelle version");
        s.SetAlertIgnored(c.Id, "weak", false);
        Assert.True(Watchtower.Analyse(s.Items).Weak.Contains(c.Id), "alerte rétablie");
        Assert.True(s.Get(c.Id)!.Ignore == null, "liste vide supprimée");
    }
}
