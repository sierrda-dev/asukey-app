using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Champs proposés pour chaque catégorie d'élément.</summary>
internal sealed record FieldDef(string Key, string Label, FieldKind Kind = FieldKind.Text);

internal enum FieldKind { Text, Secret, Url, Email, Totp, Multiline, Generated, SignIn }

internal static class FieldDefs
{
    public static IReadOnlyList<FieldDef> For(string category) => category switch
    {
        "login" => new FieldDef[] { new("signin", T("Se connecte avec"), FieldKind.SignIn), new("username", T("Nom d'utilisateur")), new("email", T("Adresse e-mail"), FieldKind.Email), new("password", T("Mot de passe"), FieldKind.Generated), new("url", T("Site web"), FieldKind.Url), new("totp", T("Code 2FA (TOTP)"), FieldKind.Totp) },
        "password" => new FieldDef[] { new("password", T("Mot de passe"), FieldKind.Generated), new("url", T("Site web"), FieldKind.Url) },
        "card" => new FieldDef[] { new("holder", T("Titulaire")), new("number", T("Numéro"), FieldKind.Secret), new("expiry", T("Expiration (MM/AA)")), new("cvc", T("Cryptogramme"), FieldKind.Secret), new("pin", T("Code PIN"), FieldKind.Secret) },
        "identity" => new FieldDef[] { new("firstName", T("Prénom")), new("lastName", T("Nom")), new("birthDate", T("Date de naissance")), new("email", T("Adresse e-mail"), FieldKind.Email), new("phone", T("Téléphone")), new("address", T("Adresse"), FieldKind.Multiline), new("idNumber", T("N° de pièce d'identité"), FieldKind.Secret), new("idExpires", T("Expiration de la pièce (AAAA-MM-JJ)")) },
        "wifi" => new FieldDef[] { new("ssid", T("Nom du réseau")), new("password", T("Mot de passe"), FieldKind.Generated), new("security", T("Sécurité (WPA2, WPA3…)")) },
        "bank" => new FieldDef[] { new("bank", T("Banque")), new("holder", T("Titulaire")), new("iban", T("IBAN"), FieldKind.Secret), new("bic", T("BIC")), new("pin", T("Code"), FieldKind.Secret) },
        "apikey" => new FieldDef[] { new("service", T("Service")), new("credential", T("Clé"), FieldKind.Secret), new("secret", T("Secret"), FieldKind.Secret), new("url", T("Adresse"), FieldKind.Url), new("expires", T("Expiration (AAAA-MM-JJ)")) },
        "sshkey" => new FieldDef[] { new("publicKey", T("Clé publique"), FieldKind.Multiline), new("fingerprint", T("Empreinte")), new("keyType", T("Type")), new("privateKey", T("Clé privée"), FieldKind.Secret) },
        "document" => new FieldDef[] { new("expires", T("Expiration (AAAA-MM-JJ)")) },
        "environment" => new FieldDef[] { new("project", T("Projet ou service")), new("stage", T("Environnement (dev, préprod, prod…)")) },
        _ => Array.Empty<FieldDef>(),
    };

    /// <summary>
    /// Connexion par un autre compte (0.2.0, « Continuer avec Google ») : on note par quel service on s'inscrit, souvent
    /// oublié. L'élément n'a alors généralement pas de mot de passe.
    /// </summary>
    public static readonly string[] SignInProviders = ["Google", "Apple", "Microsoft", "Facebook", "GitHub", "X", "LinkedIn", "Amazon", "Discord", "Steam"];

    public static bool IsSecret(FieldDef d) => d.Kind is FieldKind.Secret or FieldKind.Generated or FieldKind.Totp;
}
