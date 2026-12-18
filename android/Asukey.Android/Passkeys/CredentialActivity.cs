using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using AndroidX.Credentials;
using AndroidX.Credentials.Exceptions;
using AndroidX.Credentials.Provider;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;
using Asukey.Droid.Autofill;
using Asukey.Droid.UI;

namespace Asukey.Droid.Passkeys;

/// <summary>
/// Feuille ouverte par le gestionnaire d'identifiants d'Android : déverrouiller, se connecter avec une clé d'accès
/// ou un mot de passe, créer une clé d'accès, enregistrer un mot de passe.
/// </summary>
[Activity(Theme = "@style/Theme.Asukey.Overlay", Exported = false, ExcludeFromRecents = true, TaskAffinity = "",
    WindowSoftInputMode = SoftInput.AdjustResize)]
[SupportedOSPlatform("android34.0")]
public sealed class CredentialActivity : OverlayActivity
{
    internal const string ModeUnlock = "unlock", ModeGetPasskey = "get-passkey", ModeGetPassword = "get-password",
        ModeCreatePasskey = "create-passkey", ModeCreatePassword = "create-password";

    string mode = "";
    bool creating;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        mode = Intent?.GetStringExtra("mode") ?? "";
        RequireUnlock(mode switch
        {
            ModeUnlock => ReturnEntries,
            ModeGetPasskey => GetPasskey,
            ModeGetPassword => GetPassword,
            ModeCreatePasskey => CreatePasskey,
            ModeCreatePassword => CreatePassword,
            _ => Cancel,
        });
    }

    protected override void Cancel()
    {
        var i = new Intent();
        if (mode is ModeCreatePasskey or ModeCreatePassword) PendingIntentHandler.SetCreateCredentialException(i, new CreateCredentialCancellationException());
        else if (mode is ModeGetPasskey or ModeGetPassword) PendingIntentHandler.SetGetCredentialException(i, new GetCredentialCancellationException());
        SetResult(Result.Canceled, i);
        Finish();
    }

    /* ---------- Après « Déverrouiller asukey » ---------- */

    void ReturnEntries()
    {
        var req = PendingIntentHandler.RetrieveBeginGetCredentialRequest(Intent!);
        if (req == null) { Cancel(); return; }
        var r = new BeginGetCredentialResponse.Builder();
        AsukeyCredentialService.AddEntries(this, req, r);
        var data = new Intent();
        PendingIntentHandler.SetBeginGetCredentialResponse(data, r.Build());
        Done(data);
    }

    /* ---------- Connexion ---------- */

    async void GetPasskey()
    {
        try
        {
            var req = PendingIntentHandler.RetrieveProviderGetCredentialRequest(Intent!) ?? throw new PasskeyException("REQUEST");
            var option = req.CredentialOptions?.OfType<GetPublicKeyCredentialOption>().FirstOrDefault() ?? throw new PasskeyException("REQUEST");
            var json = JsonNode.Parse(option.RequestJson ?? "{}")!;
            var caller = CallerCheck.Identify(req.CallingAppInfo!);
            var rpId = await CallerCheck.CheckAsync(caller, (string?)json["rpId"]);
            var m = PasskeyStore.ById(App.Session!, Intent!.GetStringExtra("id") ?? "") ?? throw new PasskeyException("NOT_FOUND");
            var challenge = (string?)json["challenge"] ?? throw new PasskeyException("REQUEST");

            // Navigateur privilégié : Android fournit clientDataHash — on signe dessus et on met un placeholder
            // pour clientDataJSON (doc Credential Manager). App native : on assemble clientDataJSON soi-même.
            byte[] hash;
            string clientDataB64;
            if (option.GetClientDataHash() is { Length: 32 } given)
            {
                hash = given;
                clientDataB64 = Enc.B64Url(Encoding.UTF8.GetBytes("placeholder"));
            }
            else
            {
                var clientJson = Authenticator.ClientDataJson("webauthn.get", challenge, caller.Origin, caller.IsBrowser ? null : caller.Package);
                hash = SHA256.HashData(Encoding.UTF8.GetBytes(clientJson));
                clientDataB64 = Enc.B64Url(Encoding.UTF8.GetBytes(clientJson));
            }
            var (authData, sig) = Authenticator.AssertRaw(m.Passkey, rpId, hash);
            var response = new JsonObject
            {
                ["id"] = m.Passkey.Id, ["rawId"] = m.Passkey.Id, ["type"] = "public-key", ["authenticatorAttachment"] = "platform",
                ["response"] = new JsonObject
                {
                    ["clientDataJSON"] = clientDataB64,
                    ["authenticatorData"] = Enc.B64Url(authData),
                    ["signature"] = Enc.B64Url(sig),
                    ["userHandle"] = m.Passkey.UserId,
                },
                ["clientExtensionResults"] = new JsonObject(),
            };
            App.Session?.LogAccess("passkey", m.Item, rpId);
            var data = new Intent();
            PendingIntentHandler.SetGetCredentialResponse(data, new GetCredentialResponse(new PublicKeyCredential(response.ToJsonString())));
            Done(data);
        }
        catch (Exception ex) { Fail(ex, create: false); }
    }

    void GetPassword()
    {
        var it = App.Session!.Get(Intent?.GetStringExtra("id") ?? "");
        if (it == null || !AutofillMatch.Usable(it)) { Fail(new PasskeyException("NOT_FOUND"), create: false); return; }
        var pkg = PendingIntentHandler.RetrieveProviderGetCredentialRequest(Intent!)?.CallingAppInfo?.PackageName ?? "";
        // Ne servir un mot de passe que si l'app a été associée explicitement (ou match web déjà vérifié en amont).
        if (pkg.Length > 0)
        {
            var form = new ParsedForm { Package = pkg };
            if (!AutofillMatch.Find(form).Any(i => i.Id == it.Id))
            { Fail(new PasskeyException("APP_NOT_LINKED"), create: false); return; }
        }
        App.Session.LogAccess("autofill", it, pkg);
        var data = new Intent();
        PendingIntentHandler.SetGetCredentialResponse(data, new GetCredentialResponse(new PasswordCredential(AutofillMatch.UserOf(it), it.Field("password"))));
        Done(data);
    }

    /* ---------- Création ---------- */

    async void CreatePasskey()
    {
        try
        {
            var req = PendingIntentHandler.RetrieveProviderCreateCredentialRequest(Intent!) ?? throw new PasskeyException("REQUEST");
            var call = req.CallingRequest as CreatePublicKeyCredentialRequest ?? throw new PasskeyException("REQUEST");
            var json = JsonNode.Parse(call.RequestJson ?? "{}")!;
            var caller = CallerCheck.Identify(req.CallingAppInfo!);
            var rpId = await CallerCheck.CheckAsync(caller, (string?)json["rp"]?["id"]);
            if (json["pubKeyCredParams"] is JsonArray algs && algs.Count > 0 && !algs.Any(a => (int?)a?["alg"] == -7)) throw new PasskeyException("ALG");
            var exclude = (json["excludeCredentials"] as JsonArray)?.Select(a => (string?)a?["id"] ?? "").Where(x => x.Length > 0) ?? [];
            if (PasskeyStore.AnyExists(App.Session!, exclude)) throw new PasskeyException("EXISTS");
            var user = json["user"];
            var userId = (string?)user?["id"] ?? throw new PasskeyException("USER");
            var userName = (string?)user?["name"] ?? "";
            var display = (string?)user?["displayName"] ?? "";
            var rpName = (string?)json["rp"]?["name"] ?? rpId;
            var challenge = (string?)json["challenge"] ?? throw new PasskeyException("REQUEST");

            var col = Ui.V(this, 16);
            col.AddView(Header(Resource.Drawable.ms_passkey, L10n.T("Créer une clé d'accès ?"),
                string.Format(L10n.T("Pour {0} sur {1}. Elle sera enregistrée dans ton coffre et synchronisée avec tes autres appareils."),
                    userName.Length > 0 ? userName : display.Length > 0 ? display : L10n.T("ton compte"), rpId)));
            col.AddView(Ui.Button(this, L10n.T("Créer la clé d'accès"), ButtonKind.Filled, Resource.Drawable.ms_passkey, () =>
            {
                if (creating) return;
                creating = true;
                try
                {
                    var made = Authenticator.CreateRaw(rpId, rpName, userId, userName, display);
                    // Même règle que Get : hash navigateur → placeholder ; sinon clientDataJSON local.
                    string clientDataB64;
                    if (call.GetClientDataHash() is { Length: 32 })
                        clientDataB64 = Enc.B64Url(Encoding.UTF8.GetBytes("placeholder"));
                    else
                    {
                        var clientJson = Authenticator.ClientDataJson("webauthn.create", challenge, caller.Origin, caller.IsBrowser ? null : caller.Package);
                        clientDataB64 = Enc.B64Url(Encoding.UTF8.GetBytes(clientJson));
                    }
                    var item = PasskeyStore.Save(App.Session!, made.Record);
                    var response = new JsonObject
                    {
                        ["id"] = made.Record.Id, ["rawId"] = made.Record.Id, ["type"] = "public-key", ["authenticatorAttachment"] = "platform",
                        ["response"] = new JsonObject
                        {
                            ["clientDataJSON"] = clientDataB64,
                            ["attestationObject"] = Enc.B64Url(made.AttestationObject),
                            ["authenticatorData"] = Enc.B64Url(made.AuthenticatorData),
                            ["publicKey"] = Enc.B64Url(made.PublicKey),
                            ["publicKeyAlgorithm"] = -7,
                            ["transports"] = new JsonArray("internal", "hybrid"),
                        },
                        ["clientExtensionResults"] = new JsonObject { ["credProps"] = new JsonObject { ["rk"] = true } },
                    };
                    App.Session?.LogAccess("passkey-create", item, rpId);
                    var data = new Intent();
                    PendingIntentHandler.SetCreateCredentialResponse(data, new CreatePublicKeyCredentialResponse(response.ToJsonString()));
                    Android.Widget.Toast.MakeText(this, string.Format(L10n.T("Clé d'accès enregistrée : {0}"), item.Title), Android.Widget.ToastLength.Short)!.Show();
                    Done(data);
                }
                catch (Exception ex) { Fail(ex, create: true); }
            }));
            col.AddView(Ui.Button(this, L10n.T("Annuler"), ButtonKind.Text, click: Cancel));
            Show(col);
        }
        catch (Exception ex) { Fail(ex, create: true); }
    }

    void CreatePassword()
    {
        var req = PendingIntentHandler.RetrieveProviderCreateCredentialRequest(Intent!);
        if (req?.CallingRequest is not CreatePasswordRequest call || string.IsNullOrEmpty(call.Password)) { Fail(new PasskeyException("REQUEST"), create: true); return; }
        var form = new ParsedForm { Package = req.CallingAppInfo?.PackageName ?? "" };
        var name = form.DisplayName(this);
        var col = Ui.V(this, 16);
        col.AddView(Header(Resource.Drawable.ms_key, L10n.T("Enregistrer dans asukey ?"), $"{call.Id} · {name}"));
        col.AddView(Ui.Button(this, L10n.T("Enregistrer"), ButtonKind.Filled, click: () =>
        {
            var s = App.Session!;
            var existing = AutofillMatch.Find(form).FirstOrDefault(i => AutofillMatch.UserOf(i) == call.Id && s.CanEdit(i.VaultId));
            VaultItem it;
            if (existing != null) { it = existing.Clone(); it.Fields["password"] = call.Password; }
            else
            {
                it = s.NewItem(Categories.Login);
                it.Title = name;
                it.Fields["username"] = call.Id ?? "";
                it.Fields["password"] = call.Password;
            }
            s.Upsert(it);
            AutofillMatch.Learn(form, it);
            var data = new Intent();
            PendingIntentHandler.SetCreateCredentialResponse(data, new CreatePasswordResponse());
            Done(data);
        }));
        col.AddView(Ui.Button(this, L10n.T("Annuler"), ButtonKind.Text, click: Cancel));
        Show(col);
    }

    /* ---------- Erreurs ---------- */

    void Fail(Exception ex, bool create)
    {
        var code = ex is PasskeyException pe ? pe.Code : ex.GetType().Name;
        var message = code switch
        {
            "APP_NOT_LINKED" => L10n.T("Ce site n'a pas autorisé cette app à utiliser ses clés d'accès."),
            "RPID" or "ORIGIN" or "INSECURE" => L10n.T("Cette demande ne vient pas du site concerné. Par sécurité, asukey refuse."),
            "EXISTS" => L10n.T("Une clé d'accès pour ce compte est déjà dans ton coffre."),
            "ALG" => L10n.T("Ce site demande un type de clé qu'asukey ne gère pas."),
            "NOT_FOUND" => L10n.T("Cette clé d'accès n'est plus dans ton coffre."),
            _ => L10n.T("La clé d'accès n'a pas pu être utilisée."),
        };
        var data = new Intent();
        if (create) PendingIntentHandler.SetCreateCredentialException(data, new CreateCredentialUnknownException(code));
        else PendingIntentHandler.SetGetCredentialException(data, new GetCredentialUnknownException(code));
        var col = Ui.V(this, 16);
        col.AddView(Header(Resource.Drawable.ms_warning, L10n.T("Impossible de continuer"), message, Ui.Error(this)));
        col.AddView(Ui.Button(this, L10n.T("Fermer"), ButtonKind.Tonal, click: () => { SetResult(Result.Ok, data); Finish(); }));
        Show(col);
    }
}
