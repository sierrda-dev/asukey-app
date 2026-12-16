using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Android.Content.PM;
using AndroidX.Credentials.Provider;
using Asukey.Core.Bridge;
using Asukey.Core.Crypto;
using Asukey.Core.Passkeys;

namespace Asukey.Droid.Passkeys;

/// <summary>Qui demande une clé d'accès : une page dans un navigateur reconnu, ou une app Android.</summary>
sealed record Caller(string Origin, string Package, bool IsBrowser, string? Fingerprint);

/// <summary>
/// Vérifications avant de créer ou d'utiliser une clé d'accès, comme le ferait Android lui-même :
/// <list type="bullet">
/// <item>navigateur : il doit figurer dans la liste des navigateurs reconnus publiée par Google (signature comprise) ;
/// l'adresse de la page qu'il donne doit appartenir au site de la clé ;</item>
/// <item>app : le site doit déclarer l'app (nom du paquet et empreinte de signature) dans son fichier
/// /.well-known/assetlinks.json ; sinon, refus.</item>
/// </list>
/// La liste des navigateurs est livrée avec l'app (Resources/raw/privileged_browsers.json) et rafraîchie chaque
/// semaine depuis l'adresse officielle de Google.
/// </summary>
[SupportedOSPlatform("android28.0")]
static class CallerCheck
{
    const string ListUrl = "https://www.gstatic.com/gpm-passkeys-privileged-apps/apps.json";
    static string? list;
    static readonly Dictionary<string, bool> links = [];

    static string CachePath => Path.Combine(App.DataDir, "privileged_browsers.json");

    static string Allowlist()
    {
        if (list != null) return list;
        try { if (File.Exists(CachePath)) list = File.ReadAllText(CachePath); } catch (IOException) { }
        if (list == null)
        {
            using var s = App.Context.Resources!.OpenRawResource(Resource.Raw.privileged_browsers);
            using var r = new StreamReader(s);
            list = r.ReadToEnd();
        }
        _ = RefreshAsync();
        return list;
    }

    static async Task RefreshAsync()
    {
        try
        {
            if (File.Exists(CachePath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(CachePath) < TimeSpan.FromDays(7)) return;
            var json = await App.Http.GetStringAsync(ListUrl).ConfigureAwait(false);
            if (JsonNode.Parse(json)?["apps"] is JsonArray { Count: > 0 })
            {
                await File.WriteAllTextAsync(CachePath, json).ConfigureAwait(false);
                list = json;
            }
        }
        catch (Exception) { /* hors ligne : la liste livrée ou la précédente reste valable */ }
    }

    /// <summary>Appelant : origine web (navigateur reconnu) ou « android:apk-key-hash:… ».</summary>
    public static Caller Identify(CallingAppInfo info)
    {
        var fp = Fingerprint(info);
        string? web = null;
        try { web = info.GetOrigin(Allowlist()); } catch (Java.Lang.Exception) { } // navigateur avec une signature inattendue
        if (web is { Length: > 0 }) return new Caller(web.TrimEnd('/'), info.PackageName ?? "", true, fp);
        var hash = fp == null ? "" : Enc.B64Url(Convert.FromHexString(fp.Replace(":", "", StringComparison.Ordinal)));
        return new Caller("android:apk-key-hash:" + hash, info.PackageName ?? "", false, fp);
    }

    /// <summary>Empreinte SHA-256 du certificat de signature de l'app (« AB:CD:… »).</summary>
    static string? Fingerprint(CallingAppInfo info)
    {
        var si = info.SigningInfo;
        if (si == null) return null;
        var certs = si.HasMultipleSigners ? si.GetApkContentsSigners() : si.GetSigningCertificateHistory();
        if (certs is not { Length: > 0 } || certs[0].ToByteArray() is not { } raw) return null;
        return string.Join(':', SHA256.HashData(raw).Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Vérifie que l'appelant peut utiliser <paramref name="rpId"/> et renvoie l'identifiant de site normalisé.
    /// Lève <see cref="PasskeyException"/> sinon.
    /// </summary>
    public static async Task<string> CheckAsync(Caller caller, string? rpId)
    {
        if (caller.IsBrowser)
        {
            var rp = Authenticator.CheckRp(caller.Origin, rpId);
            if (rp != "localhost" && PublicSuffixList.RegistrableDomain(rp) == null) throw new PasskeyException("RPID");
            return rp;
        }
        var id = (rpId ?? "").Trim().ToLowerInvariant();
        if (id.Length == 0 || !id.Contains('.', StringComparison.Ordinal) || caller.Fingerprint == null) throw new PasskeyException("RPID");
        if (!await LinkedAsync(id, caller.Package, caller.Fingerprint).ConfigureAwait(false)) throw new PasskeyException("APP_NOT_LINKED");
        return id;
    }

    /// <summary>Le site déclare-t-il cette app dans son fichier Digital Asset Links ?</summary>
    static async Task<bool> LinkedAsync(string rpId, string package, string fingerprint)
    {
        var key = $"{rpId}|{package}|{fingerprint}";
        lock (links) if (links.TryGetValue(key, out var known)) return known;
        bool ok;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var json = await App.Http.GetStringAsync($"https://{rpId}/.well-known/assetlinks.json", cts.Token).ConfigureAwait(false);
            ok = false;
            if (JsonNode.Parse(json) is JsonArray statements)
                foreach (var st in statements)
                {
                    var rel = st?["relation"] as JsonArray;
                    var t = st?["target"];
                    if (rel == null || t == null || (string?)t["namespace"] != "android_app" || (string?)t["package_name"] != package) continue;
                    if (!rel.Any(r => (string?)r is "delegate_permission/common.get_login_creds" or "delegate_permission/common.handle_all_urls")) continue;
                    if (t["sha256_cert_fingerprints"] is JsonArray fps && fps.Any(f => string.Equals((string?)f, fingerprint, StringComparison.OrdinalIgnoreCase))) { ok = true; break; }
                }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or System.Text.Json.JsonException or FormatException)
        {
            // Timeout / hors ligne : ne pas cacher un refus (sinon passkeys app cassées jusqu'au kill process).
            return false;
        }
        lock (links) links[key] = ok;
        return ok;
    }
}
