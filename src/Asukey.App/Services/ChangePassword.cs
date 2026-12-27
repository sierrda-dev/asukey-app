using System.Net;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// « Changer sur le site » (0.4.0) : ouvre la page du site où l'on change son mot de passe (voir
/// <see cref="ChangePasswordPage"/>). Le site n'est contacté qu'au clic, sans cookie, jamais sur le réseau local.
/// </summary>
internal static class ChangePassword
{
    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var handler = PublicNetwork.CreateHandler();
        handler.UseCookies = false; handler.AllowAutoRedirect = true; handler.MaxAutomaticRedirections = 5;
        handler.ConnectTimeout = TimeSpan.FromSeconds(5); handler.AutomaticDecompression = DecompressionMethods.All;
        var h = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) asukey/" + UpdateInfo.Current);
        return h;
    });

    /// <summary>L'élément a-t-il un site où changer son mot de passe ?</summary>
    public static bool Available(VaultItem it) =>
        it.Category is Categories.Login or Categories.Password && ChangePasswordPage.CanOpen(it.Field("url"));

    /// <summary>Un mot de passe neuf que ce site acceptera, selon ses règles connues et les réglages du générateur.</summary>
    public static string Propose(AppHost host, VaultItem it)
    {
        var site = Watchtower.HostOf(it.Field("url"));
        return PasswordRules.For(site.Length > 0 ? site : null, null) is { } rules ? PasswordRules.Generate(rules, host.Settings.Generator) : Generator.Generate(host.Settings.Generator);
    }

    public static async Task OpenAsync(AppHost host, VaultItem it)
    {
        var url = it.Field("url");
        if (!ChangePasswordPage.CanOpen(url)) return;
        if (ChangePasswordPage.KnownFor(url) == null) host.Notify(T("Recherche de la page du site…"));
        var page = await ChangePasswordPage.ResolveAsync(url, Http.Value);
        if (page == null || !Uri.TryCreate(page, UriKind.Absolute, out var u)) return;
        await Windows.System.Launcher.LaunchUriAsync(u);
    }
}
