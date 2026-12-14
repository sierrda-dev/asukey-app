using System.Net;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Asukey.App.Services;

/// <summary>
/// Logos des sites dans les tuiles (0.1.6) : téléchargés directement depuis chaque site enregistré (voir
/// <see cref="SiteIcons"/>), gardés dans %LOCALAPPDATA%\asukey\Logos, puis affichés à la place de l'initiale.
/// Quatre téléchargements au plus en même temps ; un site sans logo garde sa tuile colorée.
/// À utiliser depuis le fil de l'interface.
/// </summary>
internal static class SiteLogos
{
    /// <summary>Réglages › Apparence › Logos des sites.</summary>
    public static bool Enabled { get; set; } = true;
    public static readonly string Folder = Path.Combine(AppSettings.Folder, "Logos");

    private static readonly HttpClient Http = CreateHttp();
    private static readonly SemaphoreSlim Gate = new(4);
    private static readonly Dictionary<string, BitmapImage> Images = [];
    private static readonly Dictionary<string, List<Action<BitmapImage>>> Waiting = [];
    private static readonly HashSet<string> Missing = [];

    private static HttpClient CreateHttp()
    {
        // Aucun cookie, aucun identifiant : seulement la page d'accueil et l'icône du site. Jamais d'adresse du réseau
        // local, même si le nom ou une redirection y mène (0.1.6.1, PublicNetwork).
        var handler = PublicNetwork.CreateHandler();
        handler.UseCookies = false; handler.AllowAutoRedirect = true; handler.MaxAutomaticRedirections = 4;
        handler.ConnectTimeout = TimeSpan.FromSeconds(5); handler.AutomaticDecompression = DecompressionMethods.All;
        var h = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) asukey/" + UpdateInfo.Current);
        h.DefaultRequestHeaders.Accept.ParseAdd("text/html,image/avif,image/webp,image/png,image/*;q=0.8,*/*;q=0.5");
        return h;
    }

    /// <summary>
    /// Donne le logo du site à <paramref name="ready"/> (sur le fil de l'interface), tout de suite s'il est déjà chargé,
    /// sinon dès qu'il est lu ou téléchargé. Rien n'est appelé si le site n'a pas de logo utilisable.
    /// </summary>
    public static void Request(string host, Action<BitmapImage> ready)
    {
        if (!Enabled || !SiteIcons.IsPublicHost(host) || Missing.Contains(host)) return;
        if (Images.TryGetValue(host, out var img)) { ready(img); return; }
        if (Waiting.TryGetValue(host, out var list)) { list.Add(ready); return; }
        Waiting[host] = [ready];
        var dq = DispatcherQueue.GetForCurrentThread();
        _ = Task.Run(async () =>
        {
            var (bytes, _, fresh) = SiteIcons.ReadCache(Folder, host);
            if (!fresh)
            {
                await Gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    // 15 s au plus par site, toutes adresses essayées : un site lent ne retient pas la file des autres logos.
                    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    var got = await SiteIcons.FetchAsync(host, Http, limit.Token).ConfigureAwait(false);
                    SiteIcons.WriteCache(Folder, host, got);
                    bytes = got ?? bytes;
                }
                // Logo facultatif : hors ligne, DNS en échec, site injoignable… on garde la tuile, sans jamais faire planter l'app.
                catch (Exception e) { Diagnostics.Log("Logo de site indisponible : " + e.GetType().Name); } // jamais le nom du site dans le journal
                finally { Gate.Release(); }
            }
            dq?.TryEnqueue(() => _ = DeliverAsync(host, bytes));
        });
    }

    private static async Task DeliverAsync(string host, byte[]? bytes)
    {
        var waiting = Waiting.Remove(host, out var l) ? l : [];
        if (bytes == null) { Missing.Add(host); return; }
        try
        {
            var bmp = new BitmapImage { DecodePixelWidth = 112 };
            await bmp.SetSourceAsync(new MemoryStream(bytes).AsRandomAccessStream());
            Images[host] = bmp;
            foreach (var w in waiting) w(bmp);
        }
        catch (Exception e)
        {
            Missing.Add(host);
            Diagnostics.Log("Logo de site illisible : " + e.GetType().Name); // jamais le nom du site dans le journal
        }
    }

    /// <summary>Option désactivée ou « Effacer les logos » : oublie tout et vide le dossier.</summary>
    public static void Clear()
    {
        Images.Clear(); Missing.Clear();
        SiteIcons.ClearCache(Folder);
    }
}
