using Android.Graphics;
using Android.OS;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;

namespace Asukey.Droid.UI;

/// <summary>
/// Logos des sites (Réglages › Apparence, comme sur Windows) : téléchargés depuis chaque site par Asukey.Core
/// (SiteIcons, aucun service tiers), gardés en cache dans le stockage privé de l'app.
/// </summary>
static class SiteLogos
{
    static readonly Dictionary<string, Bitmap?> memory = new(StringComparer.Ordinal);
    static readonly HashSet<string> loading = new(StringComparer.Ordinal);
    static readonly Handler main = new(Looper.MainLooper!);
    static Java.Lang.Runnable? refresh;
    static string Folder => System.IO.Path.Combine(App.Context.CacheDir!.AbsolutePath, "logos");

    public static string HostOf(VaultItem it) => it.Category is Categories.Login or Categories.Password ? Watchtower.HostOf(it.Field("url")) : "";

    /// <summary>Logo déjà connu, sinon null (et téléchargement lancé en arrière-plan).</summary>
    public static Bitmap? Get(VaultItem it)
    {
        if (!App.Settings.SiteLogos) return null;
        var host = HostOf(it);
        if (host.Length == 0 || !SiteIcons.IsPublicHost(host)) return null;
        lock (memory) if (memory.TryGetValue(host, out var known)) return known;

        var (bytes, missing, fresh) = SiteIcons.ReadCache(Folder, host);
        Bitmap? bmp = bytes is { Length: > 0 } ? BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length) : null;
        if (bmp != null || missing) lock (memory) memory[host] = bmp;
        if (!fresh) Fetch(host);
        return bmp;
    }

    static void Fetch(string host)
    {
        lock (loading) if (!loading.Add(host)) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var bytes = await SiteIcons.FetchAsync(host, App.Http);
                Directory.CreateDirectory(Folder);
                SiteIcons.WriteCache(Folder, host, bytes);
                var bmp = bytes is { Length: > 0 } ? BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length) : null;
                lock (memory) memory[host] = bmp;
                if (bmp != null) ScheduleRefresh();
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { }
            finally { lock (loading) loading.Remove(host); }
        });
    }

    /// <summary>Plusieurs logos arrivent d'un coup : un seul rafraîchissement de la liste.</summary>
    static void ScheduleRefresh() => main.Post(() =>
    {
        if (refresh != null) return;
        refresh = new Java.Lang.Runnable(() => { refresh = null; App.RaiseChanged(); });
        main.PostDelayed(refresh, 400);
    });

    public static void Clear()
    {
        lock (memory) memory.Clear();
        SiteIcons.ClearCache(Folder);
    }
}
