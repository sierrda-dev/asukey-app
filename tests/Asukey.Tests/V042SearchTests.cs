using Asukey.Core.Model;

namespace Asukey.Tests;

/// <summary>0.4.2 : recherche commune à Windows et Android (ItemSearch).</summary>
public static class V042SearchTests
{
    private static VaultItem Item(string category, string title, Action<VaultItem>? fill = null)
    {
        var it = new VaultItem { Id = Guid.NewGuid().ToString("N"), Category = category, Title = title, Updated = 1 };
        fill?.Invoke(it);
        return it;
    }

    [Test("Recherche : sans majuscules, sans accents, ligatures dépliées")]
    public static void FoldsCaseAndAccents()
    {
        var s = new ItemSearch();
        Assert.True(s.Matches(Item(Categories.Login, "Portail École"), "ecole"), "ecole → École");
        Assert.True(s.Matches(Item(Categories.Login, "Cœur de ville"), "COEUR"), "COEUR → Cœur");
        Assert.True(s.Matches(Item(Categories.Login, "Straße"), "strasse"), "strasse → Straße");
        Assert.True(s.Matches(Item(Categories.Login, "Banque"), ""), "recherche vide : tout");
        Assert.True(s.Matches(Item(Categories.Login, "Banque"), "   "), "espaces seuls : tout");
    }

    [Test("Recherche : plusieurs mots doivent tous se trouver, dans n'importe quel champ")]
    public static void AllTermsAnyField()
    {
        var s = new ItemSearch();
        var box = Item(Categories.Login, "Box internet", i => i.Tags.Add("famille"));
        Assert.True(s.Matches(box, "box famille"), "titre + tag");
        Assert.True(s.Matches(box, "famille   box"), "ordre et espaces indifférents");
        Assert.False(s.Matches(box, "box travail"), "un mot absent → pas de résultat");
    }

    [Test("Recherche : mêmes champs sur toutes les apps, jamais les secrets")]
    public static void SearchedFields()
    {
        var s = new ItemSearch(c => c == Categories.Card ? "Carte bancaire" : c);
        var login = Item(Categories.Login, "Intranet", i =>
        {
            i.Fields["username"] = "prenom.nom";
            i.Fields["email"] = "moi@exemple.fr";
            i.Fields["url"] = "https://intranet.exemple.org/login";
            i.Fields["password"] = "MotDePasseSecret42";
            i.Fields["totp"] = "JBSWY3DPEHPK3PXP";
            i.Notes = "badge au 3e étage";
            i.Custom.Add(new CustomField { Type = "text", Label = "Service", Value = "Comptabilité" });
            i.Custom.Add(new CustomField { Type = "secret", Label = "PIN", Value = "998877" });
            i.Custom.Add(new CustomField { Type = "url", Label = "Aide", Value = "https://aide.exemple.net/faq" });
        });
        Assert.True(s.Matches(login, "prenom"), "identifiant");
        Assert.True(s.Matches(login, "moi@exemple"), "e-mail");
        Assert.True(s.Matches(login, "intranet.exemple"), "site");
        Assert.True(s.Matches(login, "etage"), "notes (comme Windows)");
        Assert.True(s.Matches(login, "comptabilite"), "champ personnalisé texte (comme Android)");
        Assert.True(s.Matches(login, "aide.exemple"), "champ personnalisé adresse");
        Assert.False(s.Matches(login, "https"), "pas de « https » qui trouverait tout");
        Assert.False(s.Matches(login, "MotDePasse"), "jamais le mot de passe");
        Assert.False(s.Matches(login, "JBSWY3"), "jamais le code 2FA");
        Assert.False(s.Matches(login, "998877"), "jamais un champ secret");

        var card = Item(Categories.Card, "Pro", i => i.Fields["number"] = "4970 1000 0000 0063");
        Assert.True(s.Matches(card, "carte"), "nom de la catégorie (comme Android)");
        Assert.False(s.Matches(card, "0063"), "jamais le numéro de carte");

        var wifi = Item(Categories.Wifi, "Maison", i => i.Fields["ssid"] = "Reseau-Maison-5G");
        Assert.True(s.Matches(wifi, "reseau-maison"), "nom du réseau Wi-Fi");
    }

    [Test("Recherche : le texte préparé suit les modifications de l'élément")]
    public static void CacheFollowsUpdates()
    {
        var s = new ItemSearch();
        var it = Item(Categories.Login, "Ancien titre");
        Assert.True(s.Matches(it, "ancien"), "avant");
        it.Title = "Nouveau titre"; it.Updated = 2;
        Assert.True(s.Matches(it, "nouveau"), "après modification");
        Assert.False(s.Matches(it, "ancien"), "l'ancien texte est oublié");
    }
}
