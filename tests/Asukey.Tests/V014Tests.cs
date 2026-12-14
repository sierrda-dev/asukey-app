using System.Diagnostics;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.4 : garde-fou de performance sur un gros coffre (5 000 éléments).</summary>
public static class V014Tests
{
    [Test("Performance : 5 000 éléments — enregistrement, modification, Watchtower, réouverture")]
    public static void BigVault()
    {
        var path = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using (var s = VaultSession.Create(path, Tmp.Pw, null))
        {
            var rnd = new Random(42);
            for (var i = 0; i < 5000; i++)
            {
                var it = s.NewItem(Categories.Login);
                it.Title = "Site " + i; it.Fields["url"] = $"https://s{i % 900}.example"; it.Fields["username"] = "u" + i; it.Fields["password"] = "pw-" + rnd.Next(1_000_000);
                it.Tags.Add("t" + i % 20);
                s.Data.Items.Add(it);
            }
            var w = Stopwatch.StartNew();
            s.Save();
            Assert.True(w.ElapsedMilliseconds < 1500, $"enregistrement de 5 000 éléments en {w.ElapsedMilliseconds} ms (limite 1 500)");

            w.Restart();
            var x = s.Get(s.Data.Items[10].Id)!.Clone(); x.Title = "Modifié"; s.Upsert(x);
            Assert.True(w.ElapsedMilliseconds < 1500, $"une modification en {w.ElapsedMilliseconds} ms (limite 1 500)");

            w.Restart();
            var r = Watchtower.Analyse(s.Items.Where(i => i.IsActive));
            Assert.True(w.ElapsedMilliseconds < 6000, $"Watchtower en {w.ElapsedMilliseconds} ms (limite 6 000)");
            Assert.True(r.Weak.Count > 0, "analyse effectuée");

            w.Restart();
            for (var k = 0; k < 20; k++) s.SyncFromDisk();
            Assert.True(w.ElapsedMilliseconds < 200, $"20 surveillances du fichier sans changement en {w.ElapsedMilliseconds} ms (limite 200)");
        }
        var t = Stopwatch.StartNew();
        using var again = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult();
        Assert.Equal(5000, again.Items.Count(), "tous les éléments relus");
        Assert.True(t.ElapsedMilliseconds < 6000, $"déverrouillage en {t.ElapsedMilliseconds} ms (limite 6 000)");
    }

    [Test("Remplissage : tout le site, cet hôte seulement, jamais ; domaine enregistrable")]
    public static void AutofillBehaviour()
    {
        Assert.Equal("idlesteam.com", AutofillRules.SiteOf("login.idlesteam.com"), "domaine du site");
        Assert.Equal("exemple.co.uk", AutofillRules.SiteOf("www.shop.exemple.co.uk"), "suffixe à deux niveaux");
        Assert.Equal("moi.github.io", AutofillRules.SiteOf("moi.github.io"), "github.io : chaque sous-domaine est un site");
        var it = new VaultItem { Category = Categories.Login };
        it.Fields["url"] = "https://login.idlesteam.com/login/";
        Assert.True(BridgeServer.Matches(it, "https://www.idlesteam.com"), "par défaut : tout le site");
        Assert.True(BridgeServer.Matches(it, "https://idlesteam.com"), "domaine nu");
        Assert.False(BridgeServer.Matches(it, "https://idlesteam.com.evil.example"), "pas un autre site");
        Assert.False(BridgeServer.Matches(it, "http://login.idlesteam.com"), "jamais en http");
        it.UrlMatch = AutofillRules.Host;
        Assert.True(BridgeServer.Matches(it, "https://login.idlesteam.com"), "hôte exact");
        Assert.False(BridgeServer.Matches(it, "https://www.idlesteam.com"), "autre hôte refusé");
        it.UrlMatch = AutofillRules.Never;
        Assert.False(BridgeServer.Matches(it, "https://login.idlesteam.com"), "jamais");
        it.Custom.Add(new CustomField { Type = "url", Value = "https://store.steampowered.com" });
        Assert.True(BridgeServer.Matches(it, "https://help.steampowered.com"), "autre adresse de l'élément, comportement par défaut");
    }
}
