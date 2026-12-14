using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Core.Tools;

/// <summary>
/// Coffre de démonstration pour les captures d'écran du Microsoft Store (0.1.7) : des services, des personnes et des
/// numéros entièrement inventés (domaines en .example, réservés et jamais contactés : aucun logo n'est téléchargé),
/// avec de quoi remplir chaque écran — favoris, codes 2FA, cartes, partage, et quelques alertes pour la Sentinelle.
/// À ne jamais confondre avec un vrai coffre : son titre de profil et son nom de fichier le signalent.
/// </summary>
public static class DemoVault
{
    public const string DefaultPassword = "demo-asukey-captures";

    public static VaultSession Create(string path, string password = DefaultPassword)
    {
        var s = VaultSession.Create(path, password, new Profile { FirstName = "Camille", LastName = "Martin" });
        var perso = s.Data.Vaults[0].Id;
        var famille = s.AddVault("Famille", "#16a34a").Id;
        var travail = s.AddVault("Travail", "#9333ea").Id;
        string Strong() => Generator.Generate(new GeneratorOptions(Length: 20));
        string Memorable() => Generator.Generate(new GeneratorOptions(Mode: "memorable", Words: 4));
        string Totp() => "otpauth://totp/Demo?secret=" + Base32(Enc.Random(20)) + "&issuer=Demo";

        void Add(string category, string title, string vault, Dictionary<string, string> fields, bool fav = false, string? notes = null, params string[] tags)
        {
            var it = s.NewItem(category, vault);
            it.Title = title; it.Fav = fav; it.Notes = notes ?? "";
            foreach (var kv in fields) it.Fields[kv.Key] = kv.Value;
            it.Tags.AddRange(tags);
            s.Upsert(it);
        }

        var reused = "Soleil2019!";
        Add("login", "Nébula Mail", perso, new() { ["username"] = "camille.martin", ["email"] = "camille.martin@nebula.example", ["password"] = Strong(), ["url"] = "https://mail.nebula.example", ["totp"] = Totp() }, fav: true, tags: "essentiel");
        Add("login", "Banque Horizon", perso, new() { ["username"] = "4815162342", ["password"] = Strong(), ["url"] = "https://client.banque-horizon.example", ["totp"] = Totp() }, fav: true, tags: "finances");
        Add("login", "Ciné+ Streaming", famille, new() { ["email"] = "famille.martin@nebula.example", ["password"] = Memorable(), ["url"] = "https://www.cineplus.example" }, tags: "loisirs");
        Add("login", "Marché Vert", perso, new() { ["email"] = "camille.martin@nebula.example", ["password"] = reused, ["url"] = "https://www.marche-vert.example" }, tags: "courses");
        Add("login", "Forum Rando", perso, new() { ["username"] = "camille_rando", ["password"] = reused, ["url"] = "https://forum-rando.example" }, tags: "loisirs");
        Add("login", "Portail RH", travail, new() { ["username"] = "cmartin", ["password"] = Strong(), ["url"] = "https://rh.atelier-lumen.example", ["totp"] = Totp() }, tags: "travail");
        Add("login", "Atelier Lumen — Git", travail, new() { ["username"] = "cmartin-lumen", ["password"] = Strong(), ["url"] = "https://git.atelier-lumen.example" }, fav: true, tags: "travail");
        Add("login", "Mutuelle Azur", famille, new() { ["username"] = "MARTIN-0042", ["password"] = "azur123", ["url"] = "http://espace.mutuelle-azur.example" }, tags: "santé");
        Add("login", "Voyages Alizé", famille, new() { ["email"] = "famille.martin@nebula.example", ["password"] = Strong(), ["url"] = "https://www.voyages-alize.example" }, notes: "Numéro de client : AZ-77812", tags: "voyage");
        Add("card", "Carte Horizon Visa", perso, new() { ["holder"] = "CAMILLE MARTIN", ["number"] = "4111 1111 1111 1111", ["expiry"] = "09/29", ["cvc"] = "123", ["pin"] = "0000" }, fav: true, tags: "finances");
        Add("card", "Carte famille", famille, new() { ["holder"] = "ALEX MARTIN", ["number"] = "5555 5555 5555 4444", ["expiry"] = "03/27", ["cvc"] = "456" }, tags: "finances");
        Add("identity", "Camille Martin", perso, new() { ["firstName"] = "Camille", ["lastName"] = "Martin", ["birthDate"] = "1990-04-12", ["email"] = "camille.martin@nebula.example", ["phone"] = "06 00 00 00 00", ["address"] = "12 rue des Lilas\n45000 Exempleville" });
        Add("wifi", "Wi-Fi maison", famille, new() { ["ssid"] = "Maison-Martin", ["password"] = Memorable(), ["security"] = "WPA3" }, tags: "maison");
        Add("bank", "Compte courant", perso, new() { ["bank"] = "Banque Horizon", ["holder"] = "Camille Martin", ["iban"] = "FR76 3000 6000 0112 3456 7890 189", ["bic"] = "HORZFRPPXXX" }, tags: "finances");
        Add("apikey", "API Météo", travail, new() { ["service"] = "Météo Ciel", ["credential"] = "mc_live_" + Base32(Enc.Random(15)).ToLowerInvariant(), ["url"] = "https://api.meteo-ciel.example", ["expires"] = DateTime.UtcNow.AddDays(20).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }, tags: "travail");
        Add("note", "Codes de l'alarme", famille, new(), notes: "Code principal : 4 chiffres, voir avec Alex.\nCode de secours rangé dans le kit d'urgence.", tags: "maison");
        Add("password", "Disque de sauvegarde", perso, new() { ["password"] = Strong() });
        return s;
    }

    private static string Base32(byte[] data)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var sb = new System.Text.StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }
}
