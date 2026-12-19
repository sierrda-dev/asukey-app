using System.Runtime.InteropServices;
using Asukey.App.Views;
using Asukey.Core.Tools;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;
using Windows.Management.Deployment;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// Mises à jour (0.1.2). Coffre lit version.json sur son site (https://sierrda-dev.github.io/asukey) au déverrouillage
/// puis toutes les 24 heures ; si une version plus récente existe, une fenêtre propose de l'installer.
/// « Mettre à jour maintenant » confie le fichier .appinstaller du site à Windows, qui télécharge le paquet, vérifie
/// qu'il est signé par le même certificat, ferme Coffre, installe et le relance. Après cette première mise à jour,
/// Windows vérifie aussi en arrière-plan. La version portable ouvre simplement la page de téléchargement.
/// 0.1.6.1 : la version GitHub ne contient plus que le kit (un seul zip). Si version.json l'annonce (« kit » et son
/// empreinte signée), asukey le télécharge, vérifie l'empreinte, en extrait le paquet et le confie à Windows
/// (UpdatePackage) ; sinon il garde l'ancien chemin par le fichier .appinstaller.
/// 0.1.5 : version.json doit porter la signature de l'éditeur (version.sig, voir ReleaseKey) ; sinon rien n'est proposé.
/// </summary>
internal static partial class Updates
{
    public static string Version => UpdateInfo.Current;

    private static readonly HttpClient Http = new() { DefaultRequestHeaders = { { "User-Agent", "asukey/" + Version } } };
    private static int _busy;

    public static bool IsPackaged
    {
        get { try { _ = Package.Current.Id; return true; } catch (InvalidOperationException) { return false; } }
    }

    /// <summary>
    /// Installé depuis le Microsoft Store (0.1.5) : le Store s'occupe des mises à jour ; Coffre ne vérifie rien
    /// et ne propose rien lui-même (règle du Store : une application ne se met pas à jour seule).
    /// </summary>
    public static bool IsStore
    {
        get { try { return Package.Current.SignatureKind == PackageSignatureKind.Store; } catch (InvalidOperationException) { return false; } }
    }

    /// <summary>Vérification automatique (appelée par le minuteur de l'application) : au plus une fois par 24 heures.</summary>
    public static async Task AutoCheckAsync(AppHost host)
    {
        var st = host.Settings;
        if (IsStore || !st.UpdatesCheck || st.LastUpdateCheck is { } last && DateTime.UtcNow - last < TimeSpan.FromHours(24)) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            st.LastUpdateCheck = DateTime.UtcNow; host.SaveSettings();
            UpdateInfo info;
            try { info = await UpdateInfo.FetchAsync(Http); }
            catch (UpdateSignatureException e) { Diagnostics.Log("Mises à jour : ANNONCE REFUSÉE, " + e.Message); return; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException) { Diagnostics.Log("Mises à jour : " + e.Message); return; }
            if (!UpdateInfo.IsNewer(info.Version, Version)) return;
            var required = info.MinimumVersion.Length > 0 && UpdateInfo.IsNewer(info.MinimumVersion, Version);
            if (!required && st.LaterVersion == info.Version && st.LaterUntil is { } until && DateTime.UtcNow < until) return;
            await OfferAsync(host, info, required);
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>
    /// Premier déverrouillage après une mise à jour (0.1.3) : « Coffre a été mis à jour », avec les nouveautés
    /// de la version installée (lues dans version.json si c'est elle, sinon un lien vers le journal des versions).
    /// </summary>
    public static async Task ShowWhatsNewAsync(AppHost host)
    {
        var st = host.Settings;
        var previous = st.LastRunVersion;
        if (previous == Version) return;
        st.LastRunVersion = Version; host.SaveSettings();
        // Réglages sans LastRunVersion : versions antérieures à 0.1.3 (déjà utilisées si une vérification ou une
        // sauvegarde a eu lieu) ; sinon, première installation : rien à annoncer.
        var upgraded = previous.Length > 0 ? UpdateInfo.IsNewer(Version, previous) : st.LastUpdateCheck != null || st.LastBackup != null;
        if (!upgraded) return;
        IReadOnlyList<string> notes = Array.Empty<string>();
        try { var info = await UpdateInfo.FetchAsync(Http); if (info.Version == Version) notes = info.Notes; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException) { }
        var list = new StackPanel { Spacing = 6 };
        foreach (var n in notes) list.Children.Add(Ui.Text("•  " + n, 13.5));
        var d = new ContentDialog
        {
            Title = T("asukey a été mis à jour"),
            Content = Ui.V(12,
                Ui.Text(previous.Length > 0
                    ? T("asukey a été mis à jour vers la version {0} (avant : {1}).", Version, previous)
                    : T("asukey a été mis à jour vers la version {0}.", Version)),
                notes.Count > 0 ? Ui.Text(T("Nouveautés"), 14, bold: true) : new Border(),
                new ScrollViewer { Content = list, MaxHeight = 280 }),
            PrimaryButtonText = T("Toutes les nouveautés"),
            CloseButtonText = T("OK"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await Dialogs.ShowAsync(d) == ContentDialogResult.Primary) await Windows.System.Launcher.LaunchUriAsync(new Uri(UpdateInfo.ChangelogUrl));
    }

    /// <summary>« Rechercher une mise à jour » (menus et Réglages).</summary>
    public static async Task CheckAsync(AppHost host)
    {
        if (IsStore)
        {
            // Page « Téléchargements et mises à jour » du Microsoft Store.
            await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-windows-store://downloadsandupdates"));
            return;
        }
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            UpdateInfo info;
            try { info = await UpdateInfo.FetchAsync(Http); }
            catch (UpdateSignatureException e)
            {
                // Signature absente ou fausse (0.1.5) : rien n'est proposé ni installé.
                Diagnostics.Log("Mises à jour : ANNONCE REFUSÉE, " + e.Message);
                await Dialogs.InfoAsync(T("Mise à jour refusée"), T("Mise à jour ignorée : sa signature ne correspond pas à l'éditeur d'asukey. Rien n'a été installé. Si ce message revient, ne télécharge rien depuis le site."));
                return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException)
            {
                await Dialogs.InfoAsync(T("Mises à jour"), T("Impossible de joindre le site d'asukey : {0}", e.Message));
                return;
            }
            host.Settings.LastUpdateCheck = DateTime.UtcNow; host.SaveSettings();
            if (!UpdateInfo.IsNewer(info.Version, Version)) { await Dialogs.InfoAsync(T("Mises à jour"), T("asukey {0} est à jour.", Version)); return; }
            await OfferAsync(host, info, info.MinimumVersion.Length > 0 && UpdateInfo.IsNewer(info.MinimumVersion, Version));
        }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    private static async Task OfferAsync(AppHost host, UpdateInfo info, bool required)
    {
        var notes = new StackPanel { Spacing = 6 };
        foreach (var n in info.Notes) notes.Children.Add(Ui.Text("•  " + n, 13.5));
        var body = Ui.V(12,
            Ui.Text(T("asukey {0} est disponible. Tu utilises la version {1}.", info.Version, Version)),
            required ? Ui.Text(T("Mise à jour de sécurité. Installe-la dès que possible."), 13.5, bold: true) : new Border(),
            info.Notes.Count > 0 ? Ui.Text(T("Nouveautés"), 14, bold: true) : new Border(),
            new ScrollViewer { Content = notes, MaxHeight = 260 },
            Ui.Text(IsPackaged
                ? T("asukey va redémarrer. Ton coffre et tes réglages sont conservés.")
                : T("Version portable : remplace le dossier d'asukey par celui du nouveau zip. Ton coffre est conservé."), 12.5, muted: true));
        var d = new ContentDialog
        {
            Title = T("Mise à jour disponible"),
            Content = body,
            PrimaryButtonText = IsPackaged ? T("Mettre à jour maintenant") : T("Télécharger"),
            CloseButtonText = T("Plus tard"),
            DefaultButton = ContentDialogButton.Primary,
        };
        host.ShowWindow();
        if (await Dialogs.ShowAsync(d) != ContentDialogResult.Primary)
        {
            // « Plus tard » : on n'en reparle pas avant trois jours (sauf si une version encore plus récente sort).
            host.Settings.LaterVersion = info.Version; host.Settings.LaterUntil = DateTime.UtcNow.AddDays(3); host.SaveSettings();
            return;
        }
        if (!IsPackaged) { await Windows.System.Launcher.LaunchUriAsync(new Uri(info.Download)); return; }
        await InstallAsync(host, info);
    }

    private static async Task InstallAsync(AppHost host, UpdateInfo info)
    {
        var progress = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Width = 360 };
        var status = Ui.Text(T("Téléchargement…"), 13.5, muted: true);
        var wait = new ContentDialog { Title = T("Mise à jour d'asukey"), Content = Ui.V(12, status, progress) };
        string? fail = null;
        await Dialogs.RunWithProgressAsync(wait, async () =>
        {
            try
            {
                var pm = new PackageManager();
                var ui = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                Windows.Foundation.IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> op;
                if (UpdatePackage.PackageAvailable(info))
                {
                    // EXE d'abord ; le kit zip reste le secours si l'annonce n'a pas d'installateur.
                    // Téléchargé et vérifié avant de verrouiller quoi que ce soit. L'EXE n'est pas lancé.
                    var folder = Path.Combine(Path.GetTempPath(), "asukey-mise-a-jour");
                    try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                    var downloaded = new Progress<double>(v => { progress.Value = v * 100; status.Text = T("Téléchargement : {0} %", (int)(v * 100)); });
                    var zip = UpdatePackage.SetupAvailable(info)
                        ? await UpdatePackage.DownloadSetupAsync(info, Http, folder, downloaded)
                        : await UpdatePackage.DownloadAsync(info, Http, folder, downloaded);
                    status.Text = T("Préparation…");
                    var package = await Task.Run(() => UpdatePackage.Extract(zip, info.Version, UpdatePackage.Architecture, Path.Combine(folder, "paquet")));
                    host.Lock(); // le coffre est verrouillé avant que Windows ferme l'application
                    RegisterApplicationRestart("", 0); // Windows relance asukey après l'installation
                    progress.Value = 0;
                    op = pm.AddPackageAsync(new Uri(package.MainPackage), package.Dependencies.Select(d => new Uri(d)).ToList(), DeploymentOptions.ForceTargetApplicationShutdown);
                }
                else
                {
                    host.Lock();
                    RegisterApplicationRestart("", 0);
                    op = pm.AddPackageByAppInstallerFileAsync(new Uri(info.AppInstaller), AddPackageByAppInstallerOptions.ForceTargetAppShutdown, pm.GetDefaultPackageVolume());
                }
                op.Progress = (_, p) => ui.TryEnqueue(() =>
                {
                    progress.Value = p.percentage;
                    status.Text = p.state == DeploymentProgressState.Queued ? T("En attente…") : T("Installation : {0} %", p.percentage);
                });
                var r = await op;
                if (r.ExtendedErrorCode != null && r.ExtendedErrorCode.HResult != 0)
                    fail = r.ErrorText is { Length: > 0 } t ? t : r.ExtendedErrorCode.Message;
            }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or ArgumentException or UpdatePackageException
                or HttpRequestException or TaskCanceledException or IOException or InvalidDataException)
            {
                fail = e.Message;
            }
        });
        if (fail != null) await FailedAsync(info, fail);
    }

    private static async Task FailedAsync(UpdateInfo info, string error)
    {
        Diagnostics.Log("Mise à jour : " + error);
        var d = new ContentDialog
        {
            Title = T("La mise à jour n'a pas pu s'installer"),
            Content = Ui.V(10, Ui.Text(error, 13), Ui.Text(T("Télécharge l'installateur de la nouvelle version et double-clique dessus. Ton coffre et tes réglages sont conservés."), 13.5)),
            PrimaryButtonText = T("Ouvrir la page de téléchargement"),
            CloseButtonText = T("Fermer"),
        };
        if (await Dialogs.ShowAsync(d) == ContentDialogResult.Primary) await Windows.System.Launcher.LaunchUriAsync(new Uri(info.Download));
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int RegisterApplicationRestart(string commandLine, int flags);
}
