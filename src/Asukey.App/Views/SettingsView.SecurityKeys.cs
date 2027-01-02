using Asukey.App.Services;
using Asukey.Core.Passkeys;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Réglages 0.4.1 : clés de sécurité FIDO2 (Sécurité) et service d'alias e-mail (Générateur).
/// </summary>
public sealed partial class SettingsView
{
    /* ---------------- Clés de sécurité FIDO2 ---------------- */
    private void BuildSecurityKeys()
    {
        var keys = _host.SecurityKeysForVault;
        if (!SecurityKeyClient.IsAvailable)
        {
            Row(T("Clés de sécurité (FIDO2)"), T("Cette version de Windows ne gère pas le déverrouillage par clé de sécurité."), Ui.Text(T("Non disponible"), 13, muted: true));
            return;
        }
        var apiInfo = T("API WebAuthn v{0} (hmac-secret)", SecurityKeyClient.ApiVersion);
        Row(T("Clés de sécurité (FIDO2)"),
            (keys.Count == 0
                ? T("Déverrouille avec une YubiKey ou une autre clé FIDO2 : insère-la, saisis son code PIN et touche-la. Le mot de passe maître reste demandé tous les {0} jours.", _host.Policy.HelloPasswordMaxAgeDays ?? 14)
                : keys.Count == 1
                    ? T("1 clé enregistrée sur cet ordinateur. Enregistre une deuxième clé en secours en cas de perte.")
                    : Plural(keys.Count, "{0} clé enregistrée sur cet ordinateur pour ce coffre.", "{0} clés enregistrées sur cet ordinateur pour ce coffre."))
            + " · " + apiInfo,
            Ui.Button(T("Ajouter une clé…"), () => _host.Run(AddSecurityKeyAsync()), accent: keys.Count == 0));
        foreach (var k in keys)
        {
            var entry = k;
            var used = k.LastUsed > 0 ? T("Ajoutée le {0} · dernière utilisation le {1}", Ui.Date(k.Created), Ui.Date(k.LastUsed)) : T("Ajoutée le {0} · pas encore utilisée", Ui.Date(k.Created));
            var acts = Ui.H(6,
                Ui.Tonal(T("Tester"), () => _host.Run(TestSecurityKeyAsync(entry))),
                Ui.Subtle(T("Retirer"), () => _host.Run(RemoveSecurityKeyAsync(entry)), ""));
            Row(k.Name, used, acts);
        }
    }

    private async Task AddSecurityKeyAsync()
    {
        var pw = await Dialogs.PromptAsync(T("Ajouter une clé de sécurité"), T("Confirme ton mot de passe maître"), secret: true, action: "Continuer");
        if (pw == null) return;
        if (!await S.VerifyPasswordAsync(pw)) { await Dialogs.ErrorAsync(T("Mot de passe incorrect.")); return; }
        var count = _host.SecurityKeysForVault.Count;
        var name = await Dialogs.PromptAsync(T("Ajouter une clé de sécurité"),
            T("Nom de la clé, pour la reconnaître dans la liste. Windows va ensuite te demander de l'insérer, de saisir son code PIN et de la toucher, deux fois de suite."),
            count == 0 ? "YubiKey" : T("Clé de secours"), action: "Continuer");
        if (name == null) return;
        try
        {
            var entry = await _host.AddSecurityKeyAsync(name);
            _host.Notify(T("Clé « {0} » enregistrée. Elle déverrouille maintenant asukey sur cet ordinateur.", entry.Name));
            Build();
        }
        catch (OperationCanceledException) { }
        catch (SecurityKeyException e) { await Dialogs.ErrorAsync(e.Message); }
        catch (Exception e) when (e is VaultException or InvalidOperationException or IOException)
        {
            Diagnostics.Log("Clé de sécurité : " + e.Message);
            await Dialogs.ErrorAsync(T("La clé de sécurité n'a pas pu être enregistrée : {0}", e.Message));
        }
    }

    private async Task TestSecurityKeyAsync(SecurityKeyEntry entry)
    {
        try
        {
            await _host.VerifySecurityKeyAsync(entry);
            _host.Notify(T("Clé « {0} » vérifiée avec succès.", entry.Name));
            Build();
        }
        catch (OperationCanceledException) { }
        catch (SecurityKeyException e) { await Dialogs.ErrorAsync(e.Message); }
        catch (Exception e) when (e is VaultException or InvalidOperationException or IOException)
        {
            Diagnostics.Log("Test clé de sécurité : " + e.Message);
            await Dialogs.ErrorAsync(e.Message);
        }
    }

    private async Task RemoveSecurityKeyAsync(SecurityKeyEntry entry)
    {
        if (!await Dialogs.ConfirmAsync(null, T("Retirer « {0} » ?", entry.Name), T("Cette clé ne déverrouillera plus asukey sur cet ordinateur. Tu pourras l'enregistrer à nouveau."), T("Retirer"), destructive: true)) return;
        _host.RemoveSecurityKey(entry);
        Build();
    }

    /* ---------------- Alias e-mail ---------------- */
    private void BuildAliasSettings(AppSettings st)
    {
        if (st.AliasService.Length > 0 && !EmailAliases.Services.Contains(st.AliasService)) st.AliasService = ""; // valeur inconnue (réglages abîmés)
        var services = new List<(string, string)> { ("", T("Aucun")) };
        services.AddRange(EmailAliases.Services.Select(s => (s, EmailAliases.Label(s))));
        Row(T("Service d'alias e-mail"), T("Une adresse différente pour chaque site, qui transfère vers ta boîte. Tu la coupes chez le service si le site envoie du spam ou fuit."),
            Ui.Combo(services, st.AliasService, v =>
            {
                st.AliasService = v;
                if (v.Length == 0 && st.UsernameMode == "service") st.UsernameMode = "words";
                Save(); Build();
            }));
        if (st.AliasService.Length == 0) return;

        var token = new PasswordBox { Width = 260, PlaceholderText = _host.AliasToken.Length > 0 ? T("Jeton enregistré (••••)") : T("Colle ton jeton d'API") };
        token.LostFocus += (_, _) => { if (token.Password.Trim().Length > 0) { _host.AliasToken = token.Password; token.Password = ""; token.PlaceholderText = T("Jeton enregistré (••••)"); } };
        var where = new HyperlinkButton { Content = T("Créer un jeton chez {0}", EmailAliases.Label(st.AliasService)), Padding = new Thickness(0), FontSize = Theme.Caption };
        where.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(EmailAliases.TokenPage(st.AliasService)));
        var tokenBox = Ui.V(4, token, where);
        Row(T("Jeton d'API"), T("Chiffré par Windows sur cet ordinateur. asukey ne l'utilise que pour créer un alias, coffre ouvert, et n'envoie que le nom du site."), tokenBox);

        if (st.AliasService == EmailAliases.Addy)
        {
            var domain = new TextBox { Text = st.AliasDomain, PlaceholderText = "anonaddy.me", Width = 260 };
            domain.LostFocus += (_, _) => { st.AliasDomain = domain.Text.Trim(); Save(); };
            Row(T("Domaine des alias"), T("anonaddy.me par défaut, ou ton propre domaine configuré chez addy.io."), domain);
        }
        if (st.AliasService != EmailAliases.Fastmail)
        {
            var server = new TextBox { Text = st.AliasServer, PlaceholderText = EmailAliases.DefaultServer(st.AliasService), Width = 260 };
            server.LostFocus += (_, _) =>
            {
                var v = server.Text.Trim();
                try { if (v.Length > 0) EmailAliases.Server(st.AliasService, v); st.AliasServer = v; Save(); }
                catch (AliasException e) { server.Text = st.AliasServer; _host.NotifyError(e.Message); }
            };
            Row(T("Serveur auto-hébergé"), T("Laisse vide pour utiliser le service en ligne."), server);
        }
        var test = Ui.Button(T("Créer un alias d'essai"), () => { }, glyph: "");
        test.Click += async (_, _) =>
        {
            test.IsEnabled = false;
            try
            {
                var alias = await _host.CreateEmailAliasAsync("asukey.com");
                _host.CopyPublic(alias, T("Alias créé et copié : {0}", alias));
            }
            catch (AliasException e) { await Dialogs.ErrorAsync(e.Message); }
            finally { test.IsEnabled = true; }
        };
        Row(T("Vérifier le service"), T("Crée un vrai alias « asukey.com » pour vérifier le jeton. Tu pourras le supprimer chez le service."), test);
    }
}
