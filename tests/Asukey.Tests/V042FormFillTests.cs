using Asukey.Core.Bridge;
using Asukey.Core.Model;

namespace Asukey.Tests;

/// <summary>0.4.2 : remplissage des cartes et des identités sur Android, mêmes règles que l'extension.</summary>
public static class V042FormFillTests
{
    private static VaultItem Card() => new()
    {
        Id = "c", Category = Categories.Card, Title = "Visa",
        Fields = { ["holder"] = "Eric Test", ["number"] = "4242 4242 4242 4242", ["expiry"] = "3/2029", ["cvc"] = "123" },
    };

    private static VaultItem Identity() => new()
    {
        Id = "i", Category = Categories.Identity, Title = "Moi",
        Fields = { ["firstName"] = "Eric", ["lastName"] = "Test", ["email"] = "e@example.org", ["phone"] = "0600000000",
            ["address"] = "12 rue des Lilas\nBâtiment B\n75011 Paris\nFrance", ["birthDate"] = "1990-01-02" },
    };

    [Test("Formulaires : emplacement lu dans l'attribut autocomplete")]
    public static void Autocomplete()
    {
        Assert.Equal("cc-number", FormFill.SlotOfAutocomplete("cc-number"));
        Assert.Equal("cc-name", FormFill.SlotOfAutocomplete("billing cc-given-name"));
        Assert.Equal("address-line1", FormFill.SlotOfAutocomplete("shipping street-address"));
        Assert.Equal("tel", FormFill.SlotOfAutocomplete("tel-national"));
        Assert.Equal(null, FormFill.SlotOfAutocomplete("current-password"));
        Assert.Equal(null, FormFill.SlotOfAutocomplete(""));
    }

    [Test("Formulaires : emplacement deviné d'après le nom du champ (français et anglais)")]
    public static void Words()
    {
        Assert.Equal("cc-number", FormFill.SlotOfWords("cardNumber"));
        Assert.Equal("cc-number", FormFill.SlotOfWords("Numéro de carte"));
        Assert.Equal("cc-csc", FormFill.SlotOfWords("card_cvc"));
        Assert.Equal("cc-name", FormFill.SlotOfWords("Titulaire de la carte"));
        Assert.Equal("cc-exp", FormFill.SlotOfWords("Date d'expiration MM/AA"));
        Assert.Equal("given-name", FormFill.SlotOfWords("Prénom"));
        Assert.Equal("family-name", FormFill.SlotOfWords("last_name"));
        Assert.Equal("postal-code", FormFill.SlotOfWords("Code postal"));
        Assert.Equal("address-level2", FormFill.SlotOfWords("Ville"));
        Assert.Equal("address-line1", FormFill.SlotOfWords("Adresse"));
        Assert.Equal("address-line2", FormFill.SlotOfWords("Complément d'adresse"));
        Assert.Equal(null, FormFill.SlotOfWords("search"));
        Assert.Equal(null, FormFill.SlotOfWords("card login"));
    }

    [Test("Formulaires : valeurs d'une carte (numéro sans espaces, expiration selon la taille du champ)")]
    public static void CardValues()
    {
        var c = Card();
        Assert.Equal("4242424242424242", FormFill.Value(c, FormFill.CardNumber));
        Assert.Equal("03/29", FormFill.Value(c, FormFill.CardExp));
        Assert.Equal("0329", FormFill.Value(c, FormFill.CardExp, 4));
        Assert.Equal("03", FormFill.Value(c, FormFill.CardExpMonth));
        Assert.Equal("29", FormFill.Value(c, FormFill.CardExpYear, 2));
        Assert.Equal("2029", FormFill.Value(c, FormFill.CardExpYear));
        Assert.Equal("123", FormFill.Value(c, FormFill.CardCsc));
        Assert.Equal(null, FormFill.Value(c, FormFill.Email), "pas d'e-mail dans une carte");
        Assert.Equal("•••• 4242 · 3/2029", FormFill.Summary(c));
    }

    [Test("Formulaires : valeurs d'une identité (adresse découpée comme l'extension)")]
    public static void IdentityValues()
    {
        var i = Identity();
        Assert.Equal("Eric Test", FormFill.Value(i, FormFill.Name));
        Assert.Equal("12 rue des Lilas", FormFill.Value(i, FormFill.Line1));
        Assert.Equal("Bâtiment B", FormFill.Value(i, FormFill.Line2));
        Assert.Equal("75011", FormFill.Value(i, FormFill.PostalCode));
        Assert.Equal("Paris", FormFill.Value(i, FormFill.City));
        Assert.Equal("France", FormFill.Value(i, FormFill.Country));
        Assert.Equal("e@example.org", FormFill.Value(i, FormFill.Email));
        Assert.Equal(null, FormFill.Value(i, FormFill.CardNumber));
    }
}
