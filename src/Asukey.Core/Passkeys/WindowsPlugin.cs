// Noms repris tels quels des en-têtes de Microsoft (lisibilité face à la documentation) ; appels natifs publics pour
// l'application et les tests.
#pragma warning disable CA1707, CA1401
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

namespace Asukey.Core.Passkeys.WindowsPlugin;

// asukey, gestionnaire de passkeys de Windows 11 (0.1.8).
//
// Windows (mise à jour de sécurité de novembre 2025 et plus récente) appelle un « authentificateur externe » par COM :
// interface IPluginAuthenticator, déclarée par l'application dans son manifeste (com:ExeServer) puis enregistrée
// auprès de Windows avec WebAuthNPluginAddAuthenticator. Les structures et fonctions ci-dessous reprennent
// exactement les en-têtes publics de Microsoft (github.com/microsoft/webauthn : pluginauthenticator.h,
// webauthnplugin.h, webauthn.h). Tout ce qui dépend de Windows (fenêtres, Windows Hello, coffre ouvert) est fourni
// par l'application à travers IPluginHandler ; le reste est ici, et testé.

/// <summary>Codes d'erreur renvoyés à Windows.</summary>
public static class HResults
{
    public const int S_OK = 0;
    public const int E_INVALIDARG = unchecked((int)0x80070057);
    public const int E_FAIL = unchecked((int)0x80004005);
    public const int E_POINTER = unchecked((int)0x80004003);
    public const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);
    public const int ERROR_BUSY = unchecked((int)0x800700AA);
    public const int NTE_EXISTS = unchecked((int)0x8009000F);
    public const int NTE_NOT_FOUND = unchecked((int)0x80090011);
    public const int NTE_USER_CANCELLED = unchecked((int)0x80090036);
    public const int NTE_BAD_SIGNATURE = unchecked((int)0x80090006);
    public const int NTE_NOT_SUPPORTED = unchecked((int)0x80090029);
}

/* ----------------------- pluginauthenticator.h ----------------------- */

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_OPERATION_REQUEST
{
    public nint hWnd;
    public Guid transactionId;
    public uint cbRequestSignature;
    public byte* pbRequestSignature;
    public int requestType; // WEBAUTHN_PLUGIN_REQUEST_TYPE_CTAP2_CBOR = 1
    public uint cbEncodedRequest;
    public byte* pbEncodedRequest;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_OPERATION_RESPONSE
{
    public uint cbEncodedResponse;
    public byte* pbEncodedResponse; // alloué avec CoTaskMemAlloc, libéré par Windows
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_CANCEL_OPERATION_REQUEST
{
    public Guid transactionId;
    public uint cbRequestSignature;
    public byte* pbRequestSignature;
}

/* ----------------------- webauthnplugin.h ----------------------- */

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_OPTIONS
{
    public char* pwszAuthenticatorName;
    public Guid* rclsid;
    public char* pwszPluginRpId;
    public char* pwszLightThemeLogoSvg;
    public char* pwszDarkThemeLogoSvg;
    public uint cbAuthenticatorInfo;
    public byte* pbAuthenticatorInfo;
    public uint cSupportedRpIds;
    public char** ppwszSupportedRpIds;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_RESPONSE
{
    public uint cbOpSignPubKey;
    public byte* pbOpSignPubKey;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS
{
    public uint cbCredentialId;
    public byte* pbCredentialId;
    public char* pwszRpId;
    public char* pwszRpName;
    public uint cbUserId;
    public byte* pbUserId;
    public char* pwszUserName;
    public char* pwszUserDisplayName;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_PLUGIN_USER_VERIFICATION_REQUEST
{
    public nint hwnd;
    public Guid* rguidTransactionId;
    public char* pwszUsername;
    public char* pwszDisplayHint;
}

/* ----------------------- webauthn.h (encodage des réponses) ----------------------- */

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_EXTENSIONS
{
    public uint cExtensions;
    public void* pExtensions;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_CREDENTIAL
{
    public uint dwVersion;
    public uint cbId;
    public byte* pbId;
    public char* pwszCredentialType;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_USER_ENTITY_INFORMATION
{
    public uint dwVersion;
    public uint cbId;
    public byte* pbId;
    public char* pwszName;
    public char* pwszIcon;
    public char* pwszDisplayName;
}

/// <summary>WEBAUTHN_CREDENTIAL_ATTESTATION, version 8 (en-tête webauthn.h actuel).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_CREDENTIAL_ATTESTATION
{
    public const uint Version = 8;
    public uint dwVersion;
    public char* pwszFormatType;
    public uint cbAuthenticatorData;
    public byte* pbAuthenticatorData;
    public uint cbAttestation;
    public byte* pbAttestation;
    public uint dwAttestationDecodeType;
    public void* pvAttestationDecode;
    public uint cbAttestationObject;
    public byte* pbAttestationObject;
    public uint cbCredentialId;
    public byte* pbCredentialId;
    public WEBAUTHN_EXTENSIONS Extensions;                 // v2
    public uint dwUsedTransport;                           // v3
    public int bEpAtt, bLargeBlobSupported, bResidentKey;  // v4
    public int bPrfEnabled;                                // v5
    public uint cbUnsignedExtensionOutputs;                // v6
    public byte* pbUnsignedExtensionOutputs;
    public void* pHmacSecret;                              // v7
    public int bThirdPartyPayment;
    public uint dwTransports;                              // v8
    public uint cbClientDataJSON;
    public byte* pbClientDataJSON;
    public uint cbRegistrationResponseJSON;
    public byte* pbRegistrationResponseJSON;
}

/// <summary>WEBAUTHN_ASSERTION, version 6 (en-tête webauthn.h actuel).</summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_ASSERTION
{
    public const uint Version = 6;
    public uint dwVersion;
    public uint cbAuthenticatorData;
    public byte* pbAuthenticatorData;
    public uint cbSignature;
    public byte* pbSignature;
    public WEBAUTHN_CREDENTIAL Credential;
    public uint cbUserId;
    public byte* pbUserId;
    public WEBAUTHN_EXTENSIONS Extensions;                 // v2
    public uint cbCredLargeBlob;
    public byte* pbCredLargeBlob;
    public uint dwCredLargeBlobStatus;
    public void* pHmacSecret;                              // v3
    public uint dwUsedTransport;                           // v4
    public uint cbUnsignedExtensionOutputs;                // v5
    public byte* pbUnsignedExtensionOutputs;
    public uint cbClientDataJSON;                          // v6
    public byte* pbClientDataJSON;
    public uint cbAuthenticationResponseJSON;
    public byte* pbAuthenticationResponseJSON;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE
{
    public WEBAUTHN_ASSERTION WebAuthNAssertion;
    public WEBAUTHN_USER_ENTITY_INFORMATION* pUserInformation;
    public uint dwNumberOfCredentials;
    public int lUserSelected;
    public uint cbLargeBlobKey;
    public byte* pbLargeBlobKey;
    public uint cbUnsignedExtensionOutputs;
    public byte* pbUnsignedExtensionOutputs;
}

/// <summary>Fonctions de webauthn.dll (Windows 11, mise à jour de novembre 2025 et plus récente).</summary>
public static unsafe partial class WebAuthn
{
    private const string Dll = "webauthn.dll";

    [LibraryImport(Dll)] public static partial int WebAuthNPluginAddAuthenticator(WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_OPTIONS* options, WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_RESPONSE** response);
    [LibraryImport(Dll)] public static partial void WebAuthNPluginFreeAddAuthenticatorResponse(WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_RESPONSE* response);
    [LibraryImport(Dll)] public static partial int WebAuthNPluginRemoveAuthenticator(Guid* rclsid);
    [LibraryImport(Dll)] public static partial int WebAuthNPluginGetAuthenticatorState(Guid* rclsid, int* state);
    [LibraryImport(Dll)] public static partial int WebAuthNPluginAuthenticatorAddCredentials(Guid* rclsid, uint count, WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS* details);
    [LibraryImport(Dll)] public static partial int WebAuthNPluginAuthenticatorRemoveAllCredentials(Guid* rclsid);
    [LibraryImport(Dll)] public static partial int WebAuthNPluginPerformUserVerification(WEBAUTHN_PLUGIN_USER_VERIFICATION_REQUEST* request, uint* cbResponse, byte** pbResponse);
    [LibraryImport(Dll)] public static partial void WebAuthNPluginFreeUserVerificationResponse(byte* response);
    [LibraryImport(Dll)] public static partial int WebAuthNPluginGetOperationSigningPublicKey(Guid* rclsid, uint* cbKey, byte** pbKey);
    [LibraryImport(Dll)] public static partial void WebAuthNPluginFreePublicKeyResponse(byte* key);
    [LibraryImport(Dll)] public static partial int WebAuthNEncodeMakeCredentialResponse(WEBAUTHN_CREDENTIAL_ATTESTATION* attestation, uint* cbResp, byte** pbResp);
    [LibraryImport(Dll)] public static partial int WebAuthNEncodeGetAssertionResponse(WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE* response, uint* cbResp, byte** pbResp);

    /// <summary>Vrai si ce Windows propose les gestionnaires de passkeys tiers (fonction présente dans webauthn.dll).</summary>
    public static bool Supported()
    {
        if (!OperatingSystem.IsWindows()) return false;
        nint h = 0;
        try
        {
            if (!NativeLibrary.TryLoad(Dll, out h)) return false;
            return NativeLibrary.TryGetExport(h, "WebAuthNPluginAddAuthenticator", out _)
                && NativeLibrary.TryGetExport(h, "WebAuthNPluginPerformUserVerification", out _);
        }
        catch (Exception e) when (e is DllNotFoundException or BadImageFormatException) { return false; }
        finally { if (h != 0) NativeLibrary.Free(h); }
    }
}

/* ----------------------- Interfaces COM ----------------------- */

[GeneratedComInterface]
[Guid("d26bcf6f-b54c-43ff-9f06-d5bf148625f7")]
public unsafe partial interface IPluginAuthenticator
{
    [PreserveSig] int MakeCredential(WEBAUTHN_PLUGIN_OPERATION_REQUEST* request, WEBAUTHN_PLUGIN_OPERATION_RESPONSE* response);
    [PreserveSig] int GetAssertion(WEBAUTHN_PLUGIN_OPERATION_REQUEST* request, WEBAUTHN_PLUGIN_OPERATION_RESPONSE* response);
    [PreserveSig] int CancelOperation(WEBAUTHN_PLUGIN_CANCEL_OPERATION_REQUEST* request);
    [PreserveSig] int GetLockStatus(int* lockStatus); // 0 = verrouillé, 1 = déverrouillé
}

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
public unsafe partial interface IClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, Guid* riid, nint* instance);
    [PreserveSig] int LockServer(int fLock);
}

/// <summary>Demande de Windows, déjà lue et vérifiée.</summary>
public sealed record PluginRequest(nint Window, Guid TransactionId, byte[] Encoded, bool SignatureChecked);

/// <summary>Erreur à rendre telle quelle à Windows (passkey exclue, introuvable, annulation…).</summary>
public sealed class PluginOperationException(int hresult, string message) : Exception(message)
{
    public int Code { get; } = hresult;
}

/// <summary>Ce que l'application fournit : fenêtres, Windows Hello, coffre ouvert. Appelé hors du fil de l'interface.</summary>
public interface IPluginHandler
{
    bool IsUnlocked { get; }
    /// <summary>Clé publique de signature des requêtes (BCRYPT_*_BLOB), ou null si Windows ne la donne pas.</summary>
    byte[]? RequestSigningKey();
    PlatformCredential MakeCredential(PluginRequest request, MakeCredentialRequest ctap);
    PlatformAssertion GetAssertion(PluginRequest request, GetAssertionRequest ctap);
    void Cancel(Guid transactionId);
    void Log(string message);
}

/// <summary>
/// Objet COM appelé par Windows. Il lit la requête, vérifie qu'elle est signée par Windows, la confie à
/// l'application, puis encode la réponse (encodeur de Windows s'il existe, sinon celui d'asukey).
/// </summary>
[GeneratedComClass]
public sealed unsafe partial class PluginAuthenticator(IPluginHandler handler) : IPluginAuthenticator
{
    /// <summary>Encodeur de webauthn.dll utilisé si disponible (désactivable pour les tests).</summary>
    public static bool UseWindowsEncoder { get; set; } = OperatingSystem.IsWindows();

    private static readonly Lock Busy = new();
    private static bool _inProgress;

    private PluginRequest? Read(WEBAUTHN_PLUGIN_OPERATION_REQUEST* r)
    {
        if (r == null || r->pbEncodedRequest == null || r->cbEncodedRequest == 0 || r->cbEncodedRequest > 1_000_000 || r->requestType != 1) return null;
        var encoded = new ReadOnlySpan<byte>(r->pbEncodedRequest, (int)r->cbEncodedRequest).ToArray();
        var key = handler.RequestSigningKey();
        if (key == null)
        {
            // Sans clé : refuser (fail-closed). Accepter sans vérification permettrait à tout processus local de spoofe un rpId.
            handler.Log("Passkeys Windows : clé de signature des requêtes indisponible, requête refusée.");
            throw new PluginOperationException(HResults.NTE_BAD_SIGNATURE, "Clé de signature des requêtes indisponible : refusée.");
        }
        var sig = r->pbRequestSignature == null ? [] : new ReadOnlySpan<byte>(r->pbRequestSignature, (int)Math.Min(r->cbRequestSignature, 4096u)).ToArray();
        if (!PluginRequestSignature.Verify(key, encoded, sig)) throw new PluginOperationException(HResults.NTE_BAD_SIGNATURE, "Requête non signée par Windows : refusée.");
        return new PluginRequest(r->hWnd, r->transactionId, encoded, SignatureChecked: true);
    }

    private int Run(WEBAUTHN_PLUGIN_OPERATION_REQUEST* request, WEBAUTHN_PLUGIN_OPERATION_RESPONSE* response, Func<PluginRequest, byte[]> work)
    {
        if (response == null) return HResults.E_POINTER;
        *response = default;
        lock (Busy) { if (_inProgress) return HResults.ERROR_BUSY; _inProgress = true; }
        try
        {
            if (Read(request) is not { } req) return HResults.E_INVALIDARG;
            var bytes = work(req);
            var mem = (byte*)Marshal.AllocCoTaskMem(bytes.Length);
            bytes.CopyTo(new Span<byte>(mem, bytes.Length));
            response->cbEncodedResponse = (uint)bytes.Length;
            response->pbEncodedResponse = mem;
            return HResults.S_OK;
        }
        catch (PluginOperationException e) { handler.Log("Passkeys Windows : " + e.Message); return e.Code; }
        catch (PasskeyException e) { handler.Log("Passkeys Windows : requête refusée (" + e.Code + ")"); return e.Code == "RPID" || e.Code == "ALGORITHM" ? HResults.NTE_NOT_SUPPORTED : HResults.E_INVALIDARG; }
        catch (Exception e) { handler.Log("Passkeys Windows : " + e); return HResults.E_FAIL; }
        finally { lock (Busy) _inProgress = false; }
    }

    public int MakeCredential(WEBAUTHN_PLUGIN_OPERATION_REQUEST* request, WEBAUTHN_PLUGIN_OPERATION_RESPONSE* response)
        => Run(request, response, req => EncodeMakeCredential(handler.MakeCredential(req, Ctap.ParseMakeCredential(req.Encoded))));

    public int GetAssertion(WEBAUTHN_PLUGIN_OPERATION_REQUEST* request, WEBAUTHN_PLUGIN_OPERATION_RESPONSE* response)
        => Run(request, response, req => EncodeGetAssertion(handler.GetAssertion(req, Ctap.ParseGetAssertion(req.Encoded))));

    public int CancelOperation(WEBAUTHN_PLUGIN_CANCEL_OPERATION_REQUEST* request)
    {
        if (request == null) return HResults.E_INVALIDARG;
        try { handler.Cancel(request->transactionId); return HResults.S_OK; }
        catch (Exception e) { handler.Log("Passkeys Windows (annulation) : " + e.Message); return HResults.E_FAIL; }
    }

    public int GetLockStatus(int* lockStatus)
    {
        if (lockStatus == null) return HResults.E_POINTER;
        *lockStatus = handler.IsUnlocked ? 1 : 0;
        return HResults.S_OK;
    }

    /// <summary>Réponse authenticatorMakeCredential : encodeur de Windows, sinon celui d'asukey.</summary>
    public static byte[] EncodeMakeCredential(PlatformCredential c)
    {
        if (UseWindowsEncoder)
        {
            try
            {
                fixed (byte* ad = c.AuthenticatorData)
                fixed (char* fmt = "none")
                {
                    var att = new WEBAUTHN_CREDENTIAL_ATTESTATION
                    {
                        dwVersion = WEBAUTHN_CREDENTIAL_ATTESTATION.Version, pwszFormatType = fmt,
                        cbAuthenticatorData = (uint)c.AuthenticatorData.Length, pbAuthenticatorData = ad,
                    };
                    uint cb = 0; byte* pb = null;
                    if (WebAuthn.WebAuthNEncodeMakeCredentialResponse(&att, &cb, &pb) == HResults.S_OK && pb != null)
                    {
                        try { return new ReadOnlySpan<byte>(pb, (int)cb).ToArray(); }
                        finally { Marshal.FreeCoTaskMem((nint)pb); }
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
        return Ctap.EncodeMakeCredentialResponse(c);
    }

    /// <summary>Réponse authenticatorGetAssertion : encodeur de Windows, sinon celui d'asukey.</summary>
    public static byte[] EncodeGetAssertion(PlatformAssertion a)
    {
        if (UseWindowsEncoder)
        {
            try
            {
                fixed (byte* ad = a.AuthenticatorData)
                fixed (byte* sig = a.Signature)
                fixed (byte* cred = a.CredentialId)
                fixed (byte* uid = a.UserId)
                fixed (char* type = "public-key")
                fixed (char* name = a.UserName)
                fixed (char* display = a.UserDisplayName)
                {
                    var user = new WEBAUTHN_USER_ENTITY_INFORMATION
                    {
                        dwVersion = 1, cbId = (uint)a.UserId.Length, pbId = uid,
                        pwszName = a.UserName.Length > 0 ? name : null, pwszDisplayName = a.UserDisplayName.Length > 0 ? display : null,
                    };
                    var r = new WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE
                    {
                        WebAuthNAssertion = new WEBAUTHN_ASSERTION
                        {
                            dwVersion = WEBAUTHN_ASSERTION.Version,
                            cbAuthenticatorData = (uint)a.AuthenticatorData.Length, pbAuthenticatorData = ad,
                            cbSignature = (uint)a.Signature.Length, pbSignature = sig,
                            Credential = new WEBAUTHN_CREDENTIAL { dwVersion = 1, cbId = (uint)a.CredentialId.Length, pbId = cred, pwszCredentialType = type },
                            cbUserId = (uint)a.UserId.Length, pbUserId = uid,
                        },
                        pUserInformation = &user,
                        dwNumberOfCredentials = 1,
                    };
                    uint cb = 0; byte* pb = null;
                    if (WebAuthn.WebAuthNEncodeGetAssertionResponse(&r, &cb, &pb) == HResults.S_OK && pb != null)
                    {
                        try { return new ReadOnlySpan<byte>(pb, (int)cb).ToArray(); }
                        finally { Marshal.FreeCoTaskMem((nint)pb); }
                    }
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
        return Ctap.EncodeGetAssertionResponse(a);
    }
}

/// <summary>Fabrique COM : Windows demande ici l'objet IPluginAuthenticator.</summary>
[GeneratedComClass]
public sealed unsafe partial class PluginFactory(IPluginHandler handler) : IClassFactory
{
    private static readonly StrategyBasedComWrappers Wrappers = new();
    private static readonly Guid IUnknown = new("00000000-0000-0000-C000-000000000046");

    public int CreateInstance(nint outer, Guid* riid, nint* instance)
    {
        if (instance == null || riid == null) return HResults.E_POINTER;
        *instance = 0;
        if (outer != 0) return HResults.CLASS_E_NOAGGREGATION;
        var unk = Wrappers.GetOrCreateComInterfaceForObject(new PluginAuthenticator(handler), CreateComInterfaceFlags.None);
        try { return Marshal.QueryInterface(unk, in *riid, out *instance); }
        finally { Marshal.Release(unk); }
    }

    public int LockServer(int fLock) => HResults.S_OK;

    /// <summary>Pointeur IUnknown de la fabrique, pour CoRegisterClassObject.</summary>
    public nint ComPointer() => Wrappers.GetOrCreateComInterfaceForObject(this, CreateComInterfaceFlags.None);

    internal static Guid IUnknownId => IUnknown;
}

/// <summary>Données d'une passkey pour le cache de remplissage de Windows (sans aucune clé privée).</summary>
public sealed record CachedCredential(byte[] CredentialId, string RpId, string RpName, byte[] UserId, string UserName, string UserDisplayName);

/// <summary>Enregistrement auprès de Windows et cache des passkeys (fonctions de webauthn.dll).</summary>
public static unsafe class PluginRegistration
{
    /// <summary>Identifiant de la classe COM d'asukey (le même dans Package.appxmanifest).</summary>
    public static readonly Guid Clsid = new("98d8d8ff-f246-494c-a440-e6f29af46b4f");
    public const string Name = "asukey";
    /// <summary>Site d'asukey, requis par Windows pour les appels WebAuthn imbriqués venant du gestionnaire.</summary>
    public const string RpId = "sierrda-dev.github.io";

    private static int Check(int hr, string what) => hr >= 0 ? hr : throw new COMException(what, hr);

    /// <summary>Logo pour les fenêtres de Windows (SVG 1.1 en base64), clair et sombre.</summary>
    public static string LogoSvg(bool dark)
    {
        var fg = dark ? "#FFFFFF" : "#0B6CF2";
        var svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\" viewBox=\"0 0 64 64\"><rect x=\"6\" y=\"6\" width=\"52\" height=\"52\" rx=\"14\" fill=\"{fg}\"/><circle cx=\"32\" cy=\"28\" r=\"9\" fill=\"{(dark ? "#0B6CF2" : "#FFFFFF")}\"/><rect x=\"29\" y=\"34\" width=\"6\" height=\"16\" rx=\"3\" fill=\"{(dark ? "#0B6CF2" : "#FFFFFF")}\"/></svg>";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
    }

    /// <summary>Enregistre asukey auprès de Windows ; renvoie la clé publique de signature des requêtes.</summary>
    public static byte[] Register()
    {
        var info = Ctap.AuthenticatorInfo();
        var clsid = Clsid;
        fixed (char* name = Name)
        fixed (char* rp = RpId)
        fixed (char* light = LogoSvg(false))
        fixed (char* dark = LogoSvg(true))
        fixed (byte* pInfo = info)
        {
            var o = new WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_OPTIONS
            {
                pwszAuthenticatorName = name, rclsid = &clsid, pwszPluginRpId = rp,
                pwszLightThemeLogoSvg = light, pwszDarkThemeLogoSvg = dark,
                cbAuthenticatorInfo = (uint)info.Length, pbAuthenticatorInfo = pInfo,
            };
            WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_RESPONSE* resp = null;
            var hr = WebAuthn.WebAuthNPluginAddAuthenticator(&o, &resp);
            // Déjà enregistré (relance, mise à jour d'asukey) : la clé se lit à part.
            if (hr == HResults.NTE_EXISTS || hr == unchecked((int)0x800700B7)) return SigningKey() ?? [];
            Check(hr, "WebAuthNPluginAddAuthenticator");
            try { return resp == null ? [] : new ReadOnlySpan<byte>(resp->pbOpSignPubKey, (int)resp->cbOpSignPubKey).ToArray(); }
            finally { if (resp != null) WebAuthn.WebAuthNPluginFreeAddAuthenticatorResponse(resp); }
        }
    }

    /// <summary>Retire asukey des gestionnaires de passkeys de Windows (et son cache) ; faux si Windows refuse.</summary>
    public static bool Unregister()
    {
        var clsid = Clsid;
        _ = WebAuthn.WebAuthNPluginAuthenticatorRemoveAllCredentials(&clsid); // cache vide ou déjà retiré : sans importance
        return WebAuthn.WebAuthNPluginRemoveAuthenticator(&clsid) >= 0;
    }

    /// <summary>Vrai si l'utilisateur a activé asukey dans Paramètres › Comptes › Passkeys › Options avancées.</summary>
    public static bool EnabledInWindows()
    {
        var clsid = Clsid; var state = 0;
        return WebAuthn.WebAuthNPluginGetAuthenticatorState(&clsid, &state) >= 0 && state == 1;
    }

    public static byte[]? SigningKey()
    {
        var clsid = Clsid; uint cb = 0; byte* pb = null;
        if (WebAuthn.WebAuthNPluginGetOperationSigningPublicKey(&clsid, &cb, &pb) < 0 || pb == null) return null;
        try { return new ReadOnlySpan<byte>(pb, (int)cb).ToArray(); }
        finally { WebAuthn.WebAuthNPluginFreePublicKeyResponse(pb); }
    }

    /// <summary>
    /// Remplace le cache des passkeys de Windows (proposition automatique dans les navigateurs). Ne contient que
    /// l'identifiant de chaque passkey, le site et le nom du compte, jamais de clé.
    /// </summary>
    public static void ReplaceCache(IReadOnlyList<CachedCredential> creds)
    {
        var clsid = Clsid;
        Check(WebAuthn.WebAuthNPluginAuthenticatorRemoveAllCredentials(&clsid), "WebAuthNPluginAuthenticatorRemoveAllCredentials");
        if (creds.Count == 0) return;
        var handles = new List<GCHandle>();
        try
        {
            nint Pin(object o) { var h = GCHandle.Alloc(o, GCHandleType.Pinned); handles.Add(h); return h.AddrOfPinnedObject(); }
            var details = new WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS[creds.Count];
            for (var i = 0; i < creds.Count; i++)
            {
                var c = creds[i];
                details[i] = new WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS
                {
                    cbCredentialId = (uint)c.CredentialId.Length, pbCredentialId = (byte*)Pin(c.CredentialId),
                    pwszRpId = (char*)Pin((c.RpId + "\0").ToCharArray()), pwszRpName = (char*)Pin(((c.RpName.Length > 0 ? c.RpName : c.RpId) + "\0").ToCharArray()),
                    cbUserId = (uint)c.UserId.Length, pbUserId = (byte*)Pin(c.UserId),
                    pwszUserName = (char*)Pin(((c.UserName.Length > 0 ? c.UserName : c.UserDisplayName) + "\0").ToCharArray()),
                    pwszUserDisplayName = (char*)Pin(((c.UserDisplayName.Length > 0 ? c.UserDisplayName : c.UserName) + "\0").ToCharArray()),
                };
            }
            fixed (WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS* p = details)
                Check(WebAuthn.WebAuthNPluginAuthenticatorAddCredentials(&clsid, (uint)details.Length, p), "WebAuthNPluginAuthenticatorAddCredentials");
        }
        finally { foreach (var h in handles) h.Free(); }
    }

    /// <summary>
    /// Vérification par Windows Hello, dans la fenêtre de Windows au premier plan pour cette opération. Renvoie faux si
    /// l'utilisateur annule.
    /// </summary>
    public static bool VerifyUser(nint window, Guid transactionId, string userName, string hint)
    {
        var tx = transactionId; uint cb = 0; byte* pb = null;
        fixed (char* user = userName)
        fixed (char* h = hint)
        {
            var r = new WEBAUTHN_PLUGIN_USER_VERIFICATION_REQUEST { hwnd = window, rguidTransactionId = &tx, pwszUsername = user, pwszDisplayHint = h };
            var hr = WebAuthn.WebAuthNPluginPerformUserVerification(&r, &cb, &pb);
            if (pb != null) WebAuthn.WebAuthNPluginFreeUserVerificationResponse(pb);
            if (hr == HResults.NTE_USER_CANCELLED || hr == unchecked((int)0x800704C7)) return false; // annulé
            Check(hr, "WebAuthNPluginPerformUserVerification");
            return true;
        }
    }
}

/// <summary>Serveur COM : met la fabrique à disposition de Windows tant qu'asukey tourne (fil MTA dédié).</summary>
public static partial class PluginComServer
{
    private const uint COINIT_MULTITHREADED = 0x0, CLSCTX_LOCAL_SERVER = 0x4, REGCLS_MULTIPLEUSE = 1;

    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(nint reserved, uint coInit);
    [LibraryImport("ole32.dll")] private static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] private static partial int CoRegisterClassObject(in Guid rclsid, nint pUnk, uint clsContext, uint flags, out uint register);
    [LibraryImport("ole32.dll")] private static partial int CoRevokeClassObject(uint register);

    private static Thread? _thread;
    private static ManualResetEventSlim? _stop;

    /// <summary>Démarre le serveur ; <paramref name="log"/> reçoit les erreurs.</summary>
    public static void Start(IPluginHandler handler, Action<string> log)
    {
        if (_thread != null || !OperatingSystem.IsWindows()) return;
        var ready = new ManualResetEventSlim();
        _stop = new ManualResetEventSlim();
        var stop = _stop;
        _thread = new Thread(() =>
        {
            var init = CoInitializeEx(0, COINIT_MULTITHREADED);
            uint cookie = 0;
            try
            {
                var factory = new PluginFactory(handler);
                var unk = factory.ComPointer();
                var hr = CoRegisterClassObject(PluginRegistration.Clsid, unk, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE, out cookie);
                System.Runtime.InteropServices.Marshal.Release(unk);
                if (hr < 0) log($"Passkeys Windows : enregistrement COM impossible (0x{hr:X8})");
                ready.Set();
                stop.Wait();
            }
            catch (Exception e) { log("Passkeys Windows : " + e.Message); ready.Set(); }
            finally
            {
                if (cookie != 0) _ = CoRevokeClassObject(cookie);
                if (init >= 0) CoUninitialize();
            }
        }) { IsBackground = true, Name = "asukey-passkeys-com" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    public static void Stop()
    {
        _stop?.Set();
        _thread?.Join(TimeSpan.FromSeconds(2));
        _thread = null; _stop = null;
    }
}
