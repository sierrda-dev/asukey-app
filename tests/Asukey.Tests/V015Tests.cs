using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.5 : optimisations sans changement de comportement.</summary>
public static class V015Tests
{
    private static readonly JsonSerializerOptions Reflection = new(Canon.Options) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    [Test("Sérialisation générée : octet pour octet identique à l'ancienne, champs inconnus conservés")]
    public static void SourceGeneratedJsonIsIdentical()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, new Profile { FirstName = "Éric", LastName = "R", Phone = "06" });
        foreach (var c in Categories.All)
        {
            var it = s.NewItem(c); it.Title = "Élément « " + c + " »"; it.Tags.Add("perso"); it.Fav = true;
            it.Fields["username"] = "moi"; it.Fields["password"] = "Mot-de-passe-1!"; it.Fields["url"] = "https://exemple.fr";
            it.Custom.Add(new CustomField { Id = "c1", Label = "API_KEY", Value = "x\"y\\z", Type = "secret" });
            it.Custom.Add(new CustomField { Id = "c2", Label = "site", Value = "https://a.fr", Type = "url", Match = "host" });
            it.UrlMatch = "never"; it.Ignore = ["weak"]; it.Notes = "ligne 1\nligne 2 — é";
            s.Upsert(it);
        }
        var x = s.Items.First(); s.Trash(x.Id); s.Purge(x.Id);
        // Champs inconnus (version future) : conservés à la relecture.
        var raw = JsonSerializer.SerializeToNode(s.Data, Reflection)!.AsObject();
        raw["champFutur"] = new System.Text.Json.Nodes.JsonObject { ["a"] = 1 };
        raw["items"]![0]!.AsObject()["autreChamp"] = "valeur";
        var text = raw.ToJsonString();

        var viaGen = JsonSerializer.Deserialize<VaultData>(text, Canon.Options)!;
        var viaRefl = JsonSerializer.Deserialize<VaultData>(text, Reflection)!;
        var a = JsonSerializer.Serialize(viaGen, Canon.Options);
        var b = JsonSerializer.Serialize(viaRefl, Reflection);
        Assert.Equal(b, a, "même JSON par les deux chemins");
        Assert.True(a.Contains("\"champFutur\"") && a.Contains("\"autreChamp\""), "champs inconnus conservés");
        Assert.True(a.Contains("\"urlMatch\":\"never\"") && a.Contains("\"match\":\"host\""), "noms camelCase");
        Assert.False(a.Contains(":null"), "valeurs nulles omises");

        var settings = new AppSettings { VaultPath = "C:\\x.vault", LockPhoto = "data:image/png;base64,AAA" };
        Assert.Equal(JsonSerializer.Serialize(settings, Reflection), JsonSerializer.Serialize(settings, Canon.Options), "réglages identiques");
        var item = s.Items.First();
        Assert.Equal(JsonSerializer.Serialize(item, Reflection), JsonSerializer.Serialize(item.Clone(), Canon.Options), "copie d'élément identique");
    }

    [Test("Sentinelle et catalogue : mêmes résultats, beaucoup plus rapides sur 5 000 éléments")]
    public static void FastWatchtower()
    {
        Assert.Equal("GitHub", ServiceCatalog.ForUrl("https://gist.github.com/x")?.Name ?? "", "sous-domaine d'un service du catalogue");
        Assert.True(ServiceCatalog.ForUrl("https://exemple-inconnu.fr") == null, "site inconnu");
        Assert.Equal(Strength.Evaluate("azerty123").Score, Strength.Evaluate("azerty123").Score, "résultat mémorisé identique");
        Strength.ClearCache();

        var items = new List<VaultItem>();
        var rnd = new Random(7);
        for (var i = 0; i < 5000; i++)
        {
            var it = new VaultItem { Id = "i" + i, Category = Categories.Login, Title = "Site " + i, Created = 1, Updated = 1 };
            it.Fields["url"] = i % 3 == 0 ? "https://accounts.google.com" : $"https://s{i}.example"; it.Fields["password"] = i % 10 == 0 ? "azerty" : "pw-" + rnd.Next();
            items.Add(it);
        }
        var w = Stopwatch.StartNew();
        var r = Watchtower.Analyse(items);
        var first = w.ElapsedMilliseconds; w.Restart();
        Watchtower.Analyse(items);
        Assert.True(first < 1500, $"première analyse en {first} ms (limite 1 500)");
        Assert.True(w.ElapsedMilliseconds < 600, $"analyse suivante en {w.ElapsedMilliseconds} ms (limite 600)");
        Assert.True(r.TwoFactor.Count > 0 && r.Weak.Count >= 500 && r.Reused.Count >= 500, "alertes détectées");
    }
}
