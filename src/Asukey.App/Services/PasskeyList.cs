using System.Net;
using Asukey.Core.Tools;

namespace Asukey.App.Services;

/// <summary>
/// Liste publique des sites qui acceptent les clés d'accès (0.3.1, <see cref="PasskeyDirectory"/>) : lue sur le disque
/// au lancement, puis retéléchargée en arrière-plan quand elle a plus d'une semaine. Une seule requête, sans cookie ni
/// identifiant, vers passkeys-api.2fa.directory : la liste est la même pour tout le monde et aucun de tes sites n'est
/// envoyé. Réglage : Confidentialité › « Sites qui acceptent les clés d'accès ».
/// </summary>
internal static class PasskeyList
{
    private static int _running;

    /// <summary>Lit la copie locale et la met à jour si besoin ; <paramref name="updated"/> est appelé (fil de l'interface) après un téléchargement.</summary>
    public static void Start(AppHost host, Microsoft.UI.Dispatching.DispatcherQueue ui, Action updated)
    {
        if (!host.Settings.PasskeyDirectory || Asukey.App.App.SmokeTest) return;
        if (!PasskeyDirectory.Loaded) PasskeyDirectory.LoadCache();
        if (!PasskeyDirectory.Stale() || Interlocked.Exchange(ref _running, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var n = await DownloadAsync();
                Diagnostics.Log($"Liste des sites à clés d'accès mise à jour : {n} sites.");
                ui.TryEnqueue(() => updated());
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
            {
                Diagnostics.Log("Liste des sites à clés d'accès : " + e.Message); // on réessaiera au prochain lancement
            }
            finally { Interlocked.Exchange(ref _running, 0); }
        });
    }

    private static async Task<int> DownloadAsync()
    {
        var handler = PublicNetwork.CreateHandler();
        handler.UseCookies = false; handler.AllowAutoRedirect = false; handler.AutomaticDecompression = DecompressionMethods.All;
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("asukey/" + UpdateInfo.Current);
        using var resp = await http.GetAsync(PasskeyDirectory.SourceUrl, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength > PasskeyDirectory.MaxBytes) throw new FormatException("Liste trop grande.");
        await using var stream = await resp.Content.ReadAsStreamAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > PasskeyDirectory.MaxBytes) throw new FormatException("Liste trop grande.");
        }
        return PasskeyDirectory.Store(System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
    }
}
