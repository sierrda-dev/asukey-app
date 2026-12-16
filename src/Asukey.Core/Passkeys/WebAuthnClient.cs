using System.Runtime.InteropServices;
using Asukey.Core.Vault;
using static Asukey.Core.L10n.Strings;

namespace Asukey.Core.Passkeys.Client
{

// Client WebAuthn de Windows (webauthn.dll) pour le déverrouillage par clé de sécurité FIDO2 (0.4.1).
// Les structures reprennent exactement webauthn.h (github.com/microsoft/webauthn), aux versions indiquées :
// seuls les champs de ces versions sont déclarés, Windows ne lit pas au-delà de dwVersion. Un test vérifie leur
// taille sur x64 (même agencement sur ARM64).
#pragma warning disable CA1707, CA1815, CA1051 // noms et champs publics identiques à l'en-tête C

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_RP_ENTITY_INFORMATION { public uint dwVersion; public nint pwszId, pwszName, pwszIcon; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_USER_ENTITY_INFORMATION { public uint dwVersion; public uint cbId; public nint pbId, pwszName, pwszIcon, pwszDisplayName; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_COSE_CREDENTIAL_PARAMETER { public uint dwVersion; public nint pwszCredentialType; public int lAlg; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_COSE_CREDENTIAL_PARAMETERS { public uint cCredentialParameters; public nint pCredentialParameters; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_CLIENT_DATA { public uint dwVersion; public uint cbClientDataJSON; public nint pbClientDataJSON; public nint pwszHashAlgId; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_CREDENTIAL { public uint dwVersion; public uint cbId; public nint pbId; public nint pwszCredentialType; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_CREDENTIALS { public uint cCredentials; public nint pCredentials; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_EXTENSION { public nint pwszExtensionIdentifier; public uint cbExtension; public nint pvExtension; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_EXTENSIONS { public uint cExtensions; public nint pExtensions; }

/// <summary>Options de création, version 4 (API 3).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS_V4
{
    public uint dwVersion, dwTimeoutMilliseconds;
    public WEBAUTHN_CREDENTIALS CredentialList;
    public WEBAUTHN_EXTENSIONS Extensions;
    public uint dwAuthenticatorAttachment;
    public int bRequireResidentKey;
    public uint dwUserVerificationRequirement, dwAttestationConveyancePreference, dwFlags;
    public nint pCancellationId;            // v2
    public nint pExcludeCredentialList;     // v3
    public uint dwEnterpriseAttestation;    // v4
    public uint dwLargeBlobSupport;
    public int bPreferResidentKey;
}

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_HMAC_SECRET_SALT { public uint cbFirst; public nint pbFirst; public uint cbSecond; public nint pbSecond; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_CRED_WITH_HMAC_SECRET_SALT { public uint cbCredID; public nint pbCredID; public nint pHmacSecretSalt; }

[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_HMAC_SECRET_SALT_VALUES { public nint pGlobalHmacSalt; public uint cCredWithHmacSecretSaltList; public nint pCredWithHmacSecretSaltList; }

/// <summary>Options d'assertion, version 6 (API 4) : sels PRF par identifiant.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS_V6
{
    public uint dwVersion, dwTimeoutMilliseconds;
    public WEBAUTHN_CREDENTIALS CredentialList;
    public WEBAUTHN_EXTENSIONS Extensions;
    public uint dwAuthenticatorAttachment, dwUserVerificationRequirement, dwFlags;
    public nint pwszU2fAppId, pbU2fAppId;   // v2
    public nint pCancellationId;            // v3
    public nint pAllowCredentialList;       // v4
    public uint dwCredLargeBlobOperation;   // v5
    public uint cbCredLargeBlob;
    public nint pbCredLargeBlob;
    public nint pHmacSecretSaltValues;      // v6
    public int bBrowserInPrivateMode;
}

/// <summary>Début de WEBAUTHN_CREDENTIAL_ATTESTATION (champs jusqu'à la version 2).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_CREDENTIAL_ATTESTATION_V2
{
    public uint dwVersion;
    public nint pwszFormatType;
    public uint cbAuthenticatorData; public nint pbAuthenticatorData;
    public uint cbAttestation; public nint pbAttestation;
    public uint dwAttestationDecodeType; public nint pvAttestationDecode;
    public uint cbAttestationObject; public nint pbAttestationObject;
    public uint cbCredentialId; public nint pbCredentialId;
    public WEBAUTHN_EXTENSIONS Extensions; // v2
}

/// <summary>Début de WEBAUTHN_ASSERTION (champs jusqu'à la version 3).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct WEBAUTHN_ASSERTION_V3
{
    public uint dwVersion;
    public uint cbAuthenticatorData; public nint pbAuthenticatorData;
    public uint cbSignature; public nint pbSignature;
    public WEBAUTHN_CREDENTIAL Credential;
    public uint cbUserId; public nint pbUserId;
    public WEBAUTHN_EXTENSIONS Extensions;  // v2
    public uint cbCredLargeBlob; public nint pbCredLargeBlob;
    public uint dwCredLargeBlobStatus;
    public nint pHmacSecret;                // v3
}
#pragma warning restore CA1707, CA1815, CA1051

internal static unsafe partial class WebAuthnNative
{
    [LibraryImport("webauthn.dll")]
    internal static partial uint WebAuthNGetApiVersionNumber();

    [LibraryImport("webauthn.dll")]
    internal static partial int WebAuthNAuthenticatorMakeCredential(nint hWnd, WEBAUTHN_RP_ENTITY_INFORMATION* rp, WEBAUTHN_USER_ENTITY_INFORMATION* user,
        WEBAUTHN_COSE_CREDENTIAL_PARAMETERS* pubKeyCredParams, WEBAUTHN_CLIENT_DATA* clientData, WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS_V4* options, WEBAUTHN_CREDENTIAL_ATTESTATION_V2** attestation);

    [LibraryImport("webauthn.dll", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int WebAuthNAuthenticatorGetAssertion(nint hWnd, string rpId, WEBAUTHN_CLIENT_DATA* clientData, WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS_V6* options, WEBAUTHN_ASSERTION_V3** assertion);

    [LibraryImport("webauthn.dll")]
    internal static partial void WebAuthNFreeCredentialAttestation(WEBAUTHN_CREDENTIAL_ATTESTATION_V2* attestation);

    [LibraryImport("webauthn.dll")]
    internal static partial void WebAuthNFreeAssertion(WEBAUTHN_ASSERTION_V3* assertion);

    [LibraryImport("webauthn.dll")]
    internal static partial nint WebAuthNGetErrorName(int hr);
}

}

namespace Asukey.Core.Passkeys
{
using Asukey.Core.Passkeys.Client;

/// <summary>
/// Clé de sécurité FIDO2 par l'API WebAuthn de Windows : Windows affiche lui-même « Insère ta clé de sécurité »,
/// demande le code PIN de la clé et le toucher. Seules les clés externes (USB, NFC, Bluetooth) sont proposées
/// (rattachement « cross-platform ») : ni Windows Hello, ni les gestionnaires de passkeys installés.
/// Appels bloquants : à lancer hors du thread de l'interface, avec la fenêtre à laquelle rattacher la demande.
/// </summary>
public static unsafe class SecurityKeyClient
{
    private const uint AttachmentCrossPlatform = 2, UvRequired = 1, AttestationNone = 1;
    private const int CoseEs256 = -7, CoseEdDsa = -8, CoseRs256 = -257;
    private const int NteUserCancelled = unchecked((int)0x80090036), NteNotFound = unchecked((int)0x80090011), NteInvalidParameter = unchecked((int)0x80090027);
    private const int ErrorCancelled = unchecked((int)0x800704C7), ErrorTimeout = unchecked((int)0x800705B4), NteNotSupported = unchecked((int)0x80090029);
    private const int NteExists = unchecked((int)0x8009000F);
    public static TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Version de l'API WebAuthn de Windows ; 0 si absente.</summary>
    public static uint ApiVersion
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return 0;
            try { return WebAuthnNative.WebAuthNGetApiVersionNumber(); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return 0; }
        }
    }

    /// <summary>Sels PRF par identifiant : API 4 au moins (Windows 10 21H2, Windows 11).</summary>
    public static bool IsAvailable => ApiVersion >= 4;

    /// <summary>
    /// Enregistre une nouvelle clé : crée un identifiant avec hmac-secret, puis fait une première assertion pour
    /// obtenir la sortie PRF de <paramref name="salt"/>. Deux touchers (création, puis vérification).
    /// </summary>
    public static (byte[] CredentialId, byte[] Prf) Register(nint hwnd, string userName, byte[] salt, IEnumerable<byte[]> exclude)
    {
        var credentialId = MakeCredential(hwnd, userName, exclude.ToList());
        var (_, prf) = Assert(hwnd, [(credentialId, salt)]);
        return (credentialId, prf);
    }

    private sealed class Arena : IDisposable
    {
        private readonly List<nint> _blocks = [];
        public nint Bytes(byte[] b) { var p = Marshal.AllocHGlobal(Math.Max(1, b.Length)); Marshal.Copy(b, 0, p, b.Length); _blocks.Add(p); return p; }
        public nint Str(string s) { var p = Marshal.StringToHGlobalUni(s); _blocks.Add(p); return p; }
        public T* Of<T>(T value) where T : unmanaged { var p = (T*)Marshal.AllocHGlobal(sizeof(T)); *p = value; _blocks.Add((nint)p); return p; }
        public T* Array<T>(IReadOnlyList<T> items) where T : unmanaged
        {
            var p = (T*)Marshal.AllocHGlobal(sizeof(T) * Math.Max(1, items.Count));
            for (var i = 0; i < items.Count; i++) p[i] = items[i];
            _blocks.Add((nint)p);
            return p;
        }
        public void Dispose() { foreach (var p in _blocks) Marshal.FreeHGlobal(p); _blocks.Clear(); }
    }

    private static byte[] Copy(nint p, uint n)
    {
        if (p == 0 || n == 0) return [];
        var r = new byte[n];
        Marshal.Copy(p, r, 0, (int)n);
        return r;
    }

    private static WEBAUTHN_CLIENT_DATA ClientData(Arena a, string type)
    {
        var json = SecurityKeyUnlock.ClientData(type);
        return new WEBAUTHN_CLIENT_DATA { dwVersion = 1, cbClientDataJSON = (uint)json.Length, pbClientDataJSON = a.Bytes(json), pwszHashAlgId = a.Str("SHA-256") };
    }

    private static byte[] MakeCredential(nint hwnd, string userName, List<byte[]> exclude)
    {
        using var a = new Arena();
        var publicKey = a.Str("public-key");
        var rp = new WEBAUTHN_RP_ENTITY_INFORMATION { dwVersion = 1, pwszId = a.Str(SecurityKeyUnlock.RpId), pwszName = a.Str(SecurityKeyUnlock.RpName) };
        var uid = Crypto.Enc.Random(16);
        var name = string.IsNullOrWhiteSpace(userName) ? "asukey" : userName.Trim();
        var user = new WEBAUTHN_USER_ENTITY_INFORMATION { dwVersion = 1, cbId = (uint)uid.Length, pbId = a.Bytes(uid), pwszName = a.Str(name), pwszDisplayName = a.Str(name) };
        var algs = new[] { CoseEs256, CoseEdDsa, CoseRs256 }.Select(alg => new WEBAUTHN_COSE_CREDENTIAL_PARAMETER { dwVersion = 1, pwszCredentialType = publicKey, lAlg = alg }).ToList();
        var pkParams = new WEBAUTHN_COSE_CREDENTIAL_PARAMETERS { cCredentialParameters = (uint)algs.Count, pCredentialParameters = (nint)a.Array(algs) };
        var cd = ClientData(a, "webauthn.create");
        // hmac-secret demandé à la création (BOOL TRUE), c'est ce qui permet la sortie PRF ensuite.
        var hmacOn = a.Of(1);
        var ext = new WEBAUTHN_EXTENSION { pwszExtensionIdentifier = a.Str("hmac-secret"), cbExtension = sizeof(int), pvExtension = (nint)hmacOn };
        var excl = exclude.Select(id => new WEBAUTHN_CREDENTIAL { dwVersion = 1, cbId = (uint)id.Length, pbId = a.Bytes(id), pwszCredentialType = publicKey }).ToList();
        var options = new WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS_V4
        {
            dwVersion = 4, dwTimeoutMilliseconds = (uint)Timeout.TotalMilliseconds,
            CredentialList = new WEBAUTHN_CREDENTIALS { cCredentials = (uint)excl.Count, pCredentials = excl.Count == 0 ? 0 : (nint)a.Array(excl) },
            Extensions = new WEBAUTHN_EXTENSIONS { cExtensions = 1, pExtensions = (nint)a.Of(ext) },
            dwAuthenticatorAttachment = AttachmentCrossPlatform, bRequireResidentKey = 0, bPreferResidentKey = 0,
            dwUserVerificationRequirement = UvRequired, dwAttestationConveyancePreference = AttestationNone,
        };
        WEBAUTHN_CREDENTIAL_ATTESTATION_V2* att = null;
        var hr = WebAuthnNative.WebAuthNAuthenticatorMakeCredential(hwnd, &rp, &user, &pkParams, &cd, &options, &att);
        try
        {
            Check(hr);
            if (att == null || att->cbCredentialId == 0) throw new SecurityKeyException("FAILED", T("La clé de sécurité n'a pas répondu."));
            var hmac = false;
            if (att->dwVersion >= 2 && att->Extensions.pExtensions != 0)
                for (var i = 0; i < att->Extensions.cExtensions; i++)
                {
                    var e = ((WEBAUTHN_EXTENSION*)att->Extensions.pExtensions)[i];
                    if (e.pwszExtensionIdentifier == 0 || e.pvExtension == 0 || e.cbExtension < sizeof(int)) continue;
                    if (Marshal.PtrToStringUni(e.pwszExtensionIdentifier) == "hmac-secret" && *(int*)e.pvExtension != 0) hmac = true;
                }
            if (!hmac) throw new SecurityKeyException("NO_PRF", T("Cette clé de sécurité ne gère pas l'extension hmac-secret (FIDO2) : elle ne peut pas déverrouiller asukey."));
            return Copy(att->pbCredentialId, att->cbCredentialId);
        }
        finally { if (att != null) WebAuthnNative.WebAuthNFreeCredentialAttestation(att); }
    }

    /// <summary>
    /// Demande la clé : une seule fenêtre de Windows pour toutes les clés enregistrées. Renvoie l'identifiant de la clé
    /// présentée et sa sortie PRF (32 octets) pour le sel de cet identifiant.
    /// </summary>
    public static (byte[] CredentialId, byte[] Prf) Assert(nint hwnd, IReadOnlyList<(byte[] Id, byte[] Salt)> credentials)
    {
        if (credentials.Count == 0) throw new SecurityKeyException("NONE", T("Aucune clé de sécurité n'est enregistrée pour ce coffre."));
        using var a = new Arena();
        var publicKey = a.Str("public-key");
        var allow = new List<WEBAUTHN_CREDENTIAL>();
        var salts = new List<WEBAUTHN_CRED_WITH_HMAC_SECRET_SALT>();
        foreach (var (id, salt) in credentials)
        {
            var pid = a.Bytes(id);
            allow.Add(new WEBAUTHN_CREDENTIAL { dwVersion = 1, cbId = (uint)id.Length, pbId = pid, pwszCredentialType = publicKey });
            var s = a.Of(new WEBAUTHN_HMAC_SECRET_SALT { cbFirst = (uint)salt.Length, pbFirst = a.Bytes(salt) });
            salts.Add(new WEBAUTHN_CRED_WITH_HMAC_SECRET_SALT { cbCredID = (uint)id.Length, pbCredID = pid, pHmacSecretSalt = (nint)s });
        }
        var values = a.Of(new WEBAUTHN_HMAC_SECRET_SALT_VALUES { cCredWithHmacSecretSaltList = (uint)salts.Count, pCredWithHmacSecretSaltList = (nint)a.Array(salts) });
        var cd = ClientData(a, "webauthn.get");
        var options = new WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS_V6
        {
            dwVersion = 6, dwTimeoutMilliseconds = (uint)Timeout.TotalMilliseconds,
            CredentialList = new WEBAUTHN_CREDENTIALS { cCredentials = (uint)allow.Count, pCredentials = (nint)a.Array(allow) },
            dwAuthenticatorAttachment = AttachmentCrossPlatform, dwUserVerificationRequirement = UvRequired,
            pHmacSecretSaltValues = (nint)values,
        };
        WEBAUTHN_ASSERTION_V3* res = null;
        var hr = WebAuthnNative.WebAuthNAuthenticatorGetAssertion(hwnd, SecurityKeyUnlock.RpId, &cd, &options, &res);
        try
        {
            Check(hr);
            if (res == null) throw new SecurityKeyException("FAILED", T("La clé de sécurité n'a pas répondu."));
            if (res->dwVersion < 3 || res->pHmacSecret == 0) throw new SecurityKeyException("NO_PRF", T("Cette clé de sécurité n'a pas renvoyé de secret (hmac-secret) : elle ne peut pas déverrouiller asukey."));
            var secret = *(WEBAUTHN_HMAC_SECRET_SALT*)res->pHmacSecret;
            if (secret.cbFirst != SecurityKeyUnlock.PrfLength) throw new SecurityKeyException("NO_PRF", T("Réponse de la clé de sécurité invalide."));
            return (Copy(res->Credential.pbId, res->Credential.cbId), Copy(secret.pbFirst, secret.cbFirst));
        }
        finally { if (res != null) WebAuthnNative.WebAuthNFreeAssertion(res); }
    }

    private static void Check(int hr)
    {
        if (hr >= 0) return;
        if (hr is NteUserCancelled or ErrorCancelled or ErrorTimeout) throw new OperationCanceledException();
        if (hr == NteNotFound) throw new SecurityKeyException("UNKNOWN_KEY", T("Cette clé de sécurité n'est pas enregistrée pour ce coffre."));
        if (hr == NteExists) throw new SecurityKeyException("EXISTS", T("Cette clé de sécurité est déjà enregistrée pour ce coffre."));
        if (hr is NteNotSupported or NteInvalidParameter) throw new SecurityKeyException("NOT_SUPPORTED", T("Cette clé de sécurité ou cette version de Windows ne gère pas le déverrouillage par clé FIDO2."));
        string? name = null;
        try { name = Marshal.PtrToStringUni(WebAuthnNative.WebAuthNGetErrorName(hr)); } catch (EntryPointNotFoundException) { }
        throw new SecurityKeyException("FAILED", T("Échec de la clé de sécurité ({0}).", name ?? "0x" + hr.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)));
    }
}

public sealed class SecurityKeyException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
}
