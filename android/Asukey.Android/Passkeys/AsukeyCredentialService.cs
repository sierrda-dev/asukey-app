using Android.Runtime;
using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using AndroidX.Credentials.Exceptions;
using AndroidX.Credentials.Provider;
using Asukey.Core.Crypto;
using Asukey.Core.Passkeys;
using Asukey.Droid.Autofill;

namespace Asukey.Droid.Passkeys;

/// <summary>
/// Fournisseur du gestionnaire d'identifiants d'Android 14+ (Réglages › Mots de passe, clés d'accès et comptes) :
/// clés d'accès et mots de passe du coffre proposés aux apps et aux navigateurs, et nouvelles clés d'accès enregistrées
/// dans le coffre. Le format est celui de Windows : une clé créée sur le téléphone sert telle quelle sur le PC.
/// </summary>
[Service(Name = "dev.sierrda.asukey.CredentialService", Label = "asukey", Exported = true, Permission = "android.permission.BIND_CREDENTIAL_PROVIDER_SERVICE")]
[IntentFilter(["android.service.credentials.CredentialProviderService"])]
[MetaData("android.credentials.provider", Resource = "@xml/credential_provider")]
[SupportedOSPlatform("android34.0")]
public sealed class AsukeyCredentialService : CredentialProviderService
{
    public override void OnBeginGetCredentialRequest(BeginGetCredentialRequest request, CancellationSignal cancellationSignal, IOutcomeReceiver callback)
    {
        try
        {
            var r = new BeginGetCredentialResponse.Builder();
            if (App.Session == null)
            {
                if (!App.HasVault) { callback.OnResult(r.Build()); return; }
                // Coffre verrouillé : une seule entrée « Déverrouiller asukey » ; les clés apparaissent ensuite.
                var pi = Pending(this, new Intent(this, typeof(CredentialActivity)).PutExtra("mode", CredentialActivity.ModeUnlock));
                r.AddAuthenticationAction(new AuthenticationAction.Builder(L10n.T("Déverrouiller asukey"), pi).Build());
                callback.OnResult(r.Build());
                return;
            }
            AddEntries(this, request, r);
            callback.OnResult(r.Build());
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("asukey", "Clés d'accès : " + ex.GetType().Name);
            callback.OnError(new GetCredentialUnknownException(ex.GetType().Name).JavaCast<Java.Lang.Object>());
        }
    }

    /// <summary>Entrées proposées pour une demande : clés d'accès du site, mots de passe de l'app.</summary>
    internal static void AddEntries(Context c, BeginGetCredentialRequest request, BeginGetCredentialResponse.Builder r)
    {
        var s = App.Session!;
        var icon = Icon.CreateWithResource(c, Resource.Drawable.ic_launcher_monochrome)!;
        foreach (var option in request.BeginGetCredentialOptions ?? [])
        {
            if (option is BeginGetPublicKeyCredentialOption pk)
            {
                var json = JsonNode.Parse(pk.RequestJson ?? "{}");
                var rpId = (string?)json?["rpId"] ?? "";
                var allow = (json?["allowCredentials"] as JsonArray)?.Select(a => (string?)a?["id"] ?? "").Where(x => x.Length > 0).ToList();
                foreach (var m in PasskeyStore.Find(s, rpId, allow))
                {
                    var user = m.Passkey.UserName.Length > 0 ? m.Passkey.UserName : m.Passkey.UserDisplayName;
                    var pi = Pending(c, new Intent(c, typeof(CredentialActivity)).PutExtra("mode", CredentialActivity.ModeGetPasskey).PutExtra("id", m.Passkey.Id));
                    r.AddCredentialEntry(new PublicKeyCredentialEntry.Builder(c, user.Length > 0 ? user : m.Item.Title, pi, pk)
                        .SetDisplayName(m.Item.Title).SetIcon(icon).Build());
                }
            }
            else if (option is BeginGetPasswordOption pw && request.CallingAppInfo is { } caller)
            {
                // Mots de passe pour une app : même correspondance que le remplissage automatique (site appris, nom du paquet).
                var form = new ParsedForm { Package = caller.PackageName ?? "" };
                foreach (var it in AutofillMatch.Find(form).Where(i => i.Field("password").Length > 0))
                {
                    var user = AutofillMatch.UserOf(it);
                    if (user.Length == 0) continue;
                    var pi = Pending(c, new Intent(c, typeof(CredentialActivity)).PutExtra("mode", CredentialActivity.ModeGetPassword).PutExtra("id", it.Id));
                    r.AddCredentialEntry(new PasswordCredentialEntry.Builder(c, user, pi, pw).SetDisplayName(it.Title).SetIcon(icon).Build());
                }
            }
        }
    }

    public override void OnBeginCreateCredentialRequest(BeginCreateCredentialRequest request, CancellationSignal cancellationSignal, IOutcomeReceiver callback)
    {
        string? mode = request switch
        {
            BeginCreatePublicKeyCredentialRequest => CredentialActivity.ModeCreatePasskey,
            BeginCreatePasswordCredentialRequest => CredentialActivity.ModeCreatePassword,
            _ => null,
        };
        if (mode == null || !App.HasVault) { callback.OnError(new CreateCredentialNoCreateOptionException().JavaCast<Java.Lang.Object>()); return; }
        var account = App.Settings.Accounts.FirstOrDefault()?.Name is { Length: > 0 } n ? n : "asukey";
        var pi = Pending(this, new Intent(this, typeof(CredentialActivity)).PutExtra("mode", mode));
        var entry = new CreateEntry.Builder(account, pi)
            .SetDescription(mode == CredentialActivity.ModeCreatePasskey ? L10n.T("Clé d'accès enregistrée dans ton coffre asukey, sur tous tes appareils.") : L10n.T("Mot de passe enregistré dans ton coffre asukey."))
            .SetIcon(Icon.CreateWithResource(this, Resource.Drawable.ic_launcher_monochrome)!);
        if (App.Session is { } s)
        {
            var all = PasskeyStore.All(s).Count;
            entry.SetPublicKeyCredentialCount(all);
        }
        callback.OnResult(new BeginCreateCredentialResponse.Builder().AddCreateEntry(entry.Build()).Build());
    }

    public override void OnClearCredentialStateRequest(ProviderClearCredentialStateRequest request, CancellationSignal cancellationSignal, IOutcomeReceiver callback)
        => callback.OnResult(null); // rien n'est gardé en mémoire pour une app entre deux connexions

    static int code;
    internal static PendingIntent Pending(Context c, Intent i)
        // Mutable : Android y ajoute la demande complète avant d'ouvrir l'activité.
        => PendingIntent.GetActivity(c, Interlocked.Increment(ref code) & 0x7FFFFFFF, i, PendingIntentFlags.Mutable | PendingIntentFlags.UpdateCurrent)!;

    internal static string B64Url(byte[] b) => Enc.B64Url(b);
}
