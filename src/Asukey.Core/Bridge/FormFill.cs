using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Asukey.Core.Model;

namespace Asukey.Core.Bridge;

/// <summary>
/// Remplissage des cartes bancaires et des identités hors de l'extension (Android, 0.4.2) : nature de chaque champ
/// (« emplacement », noms de l'attribut HTML autocomplete) et valeur à y écrire. Mêmes règles que
/// fillCard / fillIdentity de l'extension (autofill.js), pour que les deux apps remplissent pareil.
/// </summary>
public static partial class FormFill
{
    public const string CardNumber = "cc-number", CardName = "cc-name", CardCsc = "cc-csc", CardExp = "cc-exp",
        CardExpMonth = "cc-exp-month", CardExpYear = "cc-exp-year";
    public const string GivenName = "given-name", FamilyName = "family-name", Name = "name", Email = "email", Tel = "tel",
        PostalCode = "postal-code", City = "address-level2", Country = "country", Line1 = "address-line1", Line2 = "address-line2",
        Birthday = "bday";

    public static bool IsCard(string slot) => slot.StartsWith("cc-", StringComparison.Ordinal);

    /// <summary>Emplacement d'un jeton autocomplete HTML (« shipping street-address », « cc-exp »…), sinon null.</summary>
    public static string? SlotOfAutocomplete(string? autocomplete)
    {
        foreach (var token in (autocomplete ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token)
            {
                case CardNumber or CardName or CardCsc or CardExp or CardExpMonth or CardExpYear: return token;
                case "cc-given-name" or "cc-family-name" or "cc-additional-name": return CardName;
                case GivenName or FamilyName or Name or Email or Tel or PostalCode or City or Country or Line1 or Line2 or Birthday: return token;
                case "tel-national" or "tel-local": return Tel;
                case "country-name": return Country;
                case "street-address": return Line1;
                case "bday-day" or "bday-month" or "bday-year": return null; // date en morceaux : pas gérée
            }
        }
        return null;
    }

    /// <summary>
    /// Emplacement deviné d'après le nom, l'identifiant, l'indication ou le libellé du champ (en minuscules), comme
    /// l'extension. Les mots-clés de carte passent avant ceux de l'identité. Null si rien ne correspond.
    /// </summary>
    public static string? SlotOfWords(string words)
    {
        var a = Fold(words);
        if (a.Trim().Length == 0) return null;
        if (Card().IsMatch(a) && !LoginWords().IsMatch(a))
        {
            if (CardNumberRx().IsMatch(a)) return CardNumber;
            if (CardNameRx().IsMatch(a)) return CardName;
            if (CardCscRx().IsMatch(a)) return CardCsc;
            if (CardMonthRx().IsMatch(a)) return CardExpMonth;
            if (CardYearRx().IsMatch(a)) return CardExpYear;
            if (CardExpRx().IsMatch(a)) return CardExp;
            return null;
        }
        if (GivenRx().IsMatch(a)) return GivenName;
        if (FamilyRx().IsMatch(a)) return FamilyName;
        if (FullNameRx().IsMatch(a)) return Name;
        if (EmailRx().IsMatch(a)) return Email;
        if (TelRx().IsMatch(a)) return Tel;
        if (PostalRx().IsMatch(a)) return PostalCode;
        if (CityRx().IsMatch(a)) return City;
        if (CountryRx().IsMatch(a)) return Country;
        if (Line2Rx().IsMatch(a)) return Line2;
        if (StreetRx().IsMatch(a)) return Line1;
        if (BirthRx().IsMatch(a)) return Birthday;
        return null;
    }

    /// <summary>Adresse de la fiche identité découpée : rue, complément, code postal, ville, pays.</summary>
    public sealed record Address(string Line1, string Line2, string PostalCode, string City, string Country);

    public static Address SplitAddress(string? text)
    {
        var lines = (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        string line1 = lines.Count > 0 ? lines[0] : "", line2 = "", postal = "", city = "", country = "";
        foreach (var l in lines.Skip(1))
        {
            var m = PostalCity().Match(l);
            if (m.Success && postal.Length == 0) { postal = m.Groups[1].Value; city = m.Groups[2].Value; }
            else if (postal.Length == 0 && line2.Length == 0) line2 = l;
            else country = l;
        }
        return new Address(line1, line2, postal, city, country);
    }

    /// <summary>Mois (2 chiffres) et année (2 chiffres) d'une expiration « MM/AA » ou « MM/AAAA ».</summary>
    public static (string Month, string Year)? Expiry(string? expiry)
    {
        var m = ExpiryRx().Match(expiry ?? "");
        if (!m.Success) return null;
        var yy = m.Groups[2].Value;
        return (m.Groups[1].Value.PadLeft(2, '0'), yy[^2..]);
    }

    /// <summary>Valeur à écrire dans un champ de cet emplacement (maxLength = limite du champ, 0 si aucune), sinon null.</summary>
    public static string? Value(VaultItem it, string slot, int maxLength = 0)
    {
        string? v;
        if (it.Category == Categories.Card)
        {
            var exp = Expiry(it.Field("expiry"));
            v = slot switch
            {
                CardNumber => it.Field("number").Replace(" ", "", StringComparison.Ordinal),
                CardName => it.Field("holder"),
                CardCsc => it.Field("cvc"),
                CardExpMonth => exp?.Month,
                CardExpYear => exp is { } e ? (maxLength is > 0 and <= 2 ? e.Year : "20" + e.Year) : null,
                CardExp => exp is { } e2 ? (maxLength == 4 ? e2.Month + e2.Year : e2.Month + "/" + e2.Year) : null,
                _ => null,
            };
        }
        else if (it.Category == Categories.Identity)
        {
            var ad = SplitAddress(it.Field("address"));
            v = slot switch
            {
                GivenName => it.Field("firstName"),
                FamilyName => it.Field("lastName"),
                Name => $"{it.Field("firstName")} {it.Field("lastName")}".Trim(),
                Email => it.Field("email"),
                Tel => it.Field("phone"),
                PostalCode => ad.PostalCode,
                City => ad.City,
                Country => ad.Country,
                Line1 => ad.Line1,
                Line2 => ad.Line2,
                Birthday => it.Field("birthDate"),
                _ => null,
            };
        }
        else v = null;
        return string.IsNullOrEmpty(v) ? null : v;
    }

    /// <summary>Sous-titre d'une carte ou d'une identité dans une liste de choix (« •••• 4242 · 12/27 »).</summary>
    public static string Summary(VaultItem it)
    {
        if (it.Category == Categories.Card)
        {
            var n = it.Field("number").Replace(" ", "", StringComparison.Ordinal);
            var parts = new List<string>();
            if (n.Length >= 4) parts.Add("•••• " + n[^4..]);
            if (it.Field("expiry").Length > 0) parts.Add(it.Field("expiry"));
            return string.Join(" · ", parts);
        }
        var name = $"{it.Field("firstName")} {it.Field("lastName")}".Trim();
        return string.Join(" · ", new[] { name, it.Field("email") }.Where(s => s.Length > 0));
    }

    /// <summary>Minuscules sans accents, pour comparer « prénom » et « prenom ».</summary>
    private static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString();
    }

    [GeneratedRegex(@"cc-|card|carte|cvc|cvv|cryptogram|expir|holder|titulaire")] private static partial Regex Card();
    [GeneratedRegex(@"login|user")] private static partial Regex LoginWords();
    [GeneratedRegex(@"cc-number|card.?num|numero.?(de.?)?carte|cardnumber|\bnumero\b")] private static partial Regex CardNumberRx();
    [GeneratedRegex(@"cc-name|holder|titulaire|name.?on.?card|nom.?sur")] private static partial Regex CardNameRx();
    [GeneratedRegex(@"cc-csc|cvc|cvv|cryptogram|security.?code")] private static partial Regex CardCscRx();
    [GeneratedRegex(@"cc-exp-month|exp.?month|\bmois\b")] private static partial Regex CardMonthRx();
    [GeneratedRegex(@"cc-exp-year|exp.?year|\bannee\b")] private static partial Regex CardYearRx();
    [GeneratedRegex(@"cc-exp|expir|mm.?/.?aa|mm.?/.?yy")] private static partial Regex CardExpRx();
    [GeneratedRegex(@"given-name|first.?name|prenom")] private static partial Regex GivenRx();
    [GeneratedRegex(@"family-name|last.?name|surname|\bnom\b")] private static partial Regex FamilyRx();
    [GeneratedRegex(@"(^|[\s_-])name($|[\s_-])|full.?name|nom.?complet")] private static partial Regex FullNameRx();
    [GeneratedRegex(@"email|e-mail|courriel")] private static partial Regex EmailRx();
    [GeneratedRegex(@"\btel\b|phone|telephone|mobile")] private static partial Regex TelRx();
    [GeneratedRegex(@"postal|\bzip|code.?postal|\bcp\b")] private static partial Regex PostalRx();
    [GeneratedRegex(@"address-level2|\bcity\b|\bville\b|\btown\b")] private static partial Regex CityRx();
    [GeneratedRegex(@"country|\bpays\b")] private static partial Regex CountryRx();
    [GeneratedRegex(@"address-line2|complement|line.?2")] private static partial Regex Line2Rx();
    [GeneratedRegex(@"street|address-line1|adresse|address")] private static partial Regex StreetRx();
    [GeneratedRegex(@"bday|birth|naissance")] private static partial Regex BirthRx();
    [GeneratedRegex(@"\b(\d{4,5})\s+(.+)")] private static partial Regex PostalCity();
    [GeneratedRegex(@"^\s*(\d{1,2})\s*/\s*(\d{2,4})\s*$")] private static partial Regex ExpiryRx();
}
