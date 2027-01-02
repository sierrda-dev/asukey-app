using Asukey.App.Services;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Confidentialité (0.2.0) : la liste complète de ce qui peut passer par Internet, avec pour chaque fonction ce qui est
/// envoyé, à qui, et un interrupteur quand elle est facultative. Le reste est marqué « Sur cet ordinateur ».
/// </summary>
public sealed partial class SettingsView
{
    private void BuildPrivacy(AppSettings st)
    {
        if (!_active) return;
        var intro = Ui.Text(T("Tout ce qui peut passer par Internet, et ce qui est envoyé."), 14, muted: true);
        intro.Margin = new Thickness(0, -4, 0, 12);
        _root.Children.Add(intro);

        SubHeading(T("Facultatif")); _group = null; // nouveau groupe sous l'intertitre
        Row(T("Logos des sites"), T("Demandés directement à chaque site enregistré. Seul le nom du site est envoyé."),
            Ui.Toggle(st.SiteLogos, v => { st.SiteLogos = v; SiteLogos.Enabled = v; if (!v) SiteLogos.Clear(); Save(); ApplyAppearance(); }));
        Row(T("Vérifier les fuites de mots de passe"), T("Via Have I Been Pwned. Seuls les 5 premiers caractères d'une empreinte SHA-1 sont envoyés, jamais un mot de passe."),
            Ui.Toggle(st.BreachCheck, v => { st.BreachCheck = v; Save(); if (!v) { _host.Breaches = null; if (_host.Session is { } s) _host.Run(_host.VaultAsync(s.ClearBreaches)); _shell.InvalidateReport(); } }));
        Row(T("Sites qui acceptent les clés d'accès"), T("Une fois par semaine, la liste publique de passkeys.2fa.directory est téléchargée en entier. Elle est la même pour tout le monde : aucun de tes sites n'est envoyé."),
            Ui.Toggle(st.PasskeyDirectory, v =>
            {
                st.PasskeyDirectory = v; Save();
                if (!v) Asukey.Core.Tools.PasskeyDirectory.Clear();
                else PasskeyList.Start(_host, DispatcherQueue, _shell.InvalidateReport);
            }));
        if (!Updates.IsStore)
            Row(T("Mises à jour"), T("Une fois par jour, seul le numéro de la dernière version est demandé au site d'asukey."),
                Ui.Toggle(st.UpdatesCheck, v => { st.UpdatesCheck = v; Save(); }));
        var cloud = _host.Cloud.Link is { } link ? T("Activée avec {0}. Seul le fichier chiffré du coffre est envoyé.", Asukey.Core.Sync.CloudApps.Name(link.Provider)) : T("Désactivée. Une fois activée, seul le fichier chiffré du coffre est envoyé au service choisi (OneDrive, Google Drive, Dropbox ou WebDAV).");
        Row(T("Synchronisation"), cloud, Ui.Button(T("Régler…"), () => ShowSection(T("Synchronisation"))));
        var alias = st.AliasService.Length > 0
            ? T("Activé avec {0}. Seul le nom du site est envoyé pour créer un alias ; le jeton d'API reste sur cet ordinateur.", EmailAliases.Label(st.AliasService))
            : T("Désactivé. Une fois activé (Réglages › Générateur), seul le nom du site est envoyé au service choisi.");
        Row(T("Service d'alias e-mail"), alias, Ui.Button(T("Régler…"), () => ShowSection(T("Générateur"))));
        Row(T("Changer sur le site"), T("Seulement quand tu cliques : asukey demande au site l'adresse de sa page de changement de mot de passe, sans cookie ni identifiant."), LocalChip(T("À la demande")));

        SubHeading(T("Sur cet ordinateur uniquement")); _group = null;
        Row(T("Extension de navigateur"), T("Communique uniquement avec asukey sur cet ordinateur (127.0.0.1)."), LocalChip(T("Local")));
        Row(T("Analyses de la Sentinelle"), T("Mots de passe faibles ou réutilisés, sites avec 2FA ou clés d'accès : analysé sur cet ordinateur."), LocalChip(T("Local")));
        Row(T("Alerte de site trompeur"), T("L'adresse de la page est comparée aux sites de ton coffre sur cet ordinateur. Rien n'est envoyé."), LocalChip(T("Local")));
        Row(T("Règles de mot de passe des sites"), T("La liste des exigences de plus de 400 sites est intégrée à asukey. Rien n'est téléchargé."), LocalChip(T("Local")));
        Row(T("Statistiques et rapports d'erreur"), T("Aucune statistique d'utilisation, aucun rapport d'erreur, aucun identifiant d'appareil."), LocalChip(T("Jamais")));

        var policy = new HyperlinkButton { Content = T("Lire la politique de confidentialité"), Foreground = Theme.AccentText, Padding = new Thickness(0), Margin = new Thickness(0, 12, 0, 0) };
        policy.Click += (_, _) => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(SiteUrl + "/confidentialite.html"));
        _root.Children.Add(policy);
    }

    private static TextBlock LocalChip(string text) => Ui.Text(text, Theme.Caption, muted: true, wrap: false);
}
