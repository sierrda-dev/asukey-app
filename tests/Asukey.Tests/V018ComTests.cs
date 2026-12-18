using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Cryptography;
using Asukey.Core.Passkeys;
using Asukey.Core.Passkeys.WindowsPlugin;

namespace Asukey.Tests;

/// <summary>
/// 0.1.8 : interface COM et structures natives du gestionnaire de passkeys de Windows. Les dispositions mémoire sont
/// comparées à celles des en-têtes C de Microsoft (64 bits) ; l'objet COM est appelé par sa table de fonctions, comme
/// le fait Windows.
/// </summary>
public static unsafe class V018ComTests
{
    private static void Off<T>(string field, int expected) where T : struct
        => Assert.Equal(expected, (int)Marshal.OffsetOf<T>(field), $"{typeof(T).Name}.{field}");

    [Test("Passkeys Windows : structures natives identiques aux en-têtes de Microsoft (64 bits)")]
    public static void Layouts()
    {
        Assert.Equal(56, sizeof(WEBAUTHN_PLUGIN_OPERATION_REQUEST), "taille OPERATION_REQUEST");
        Off<WEBAUTHN_PLUGIN_OPERATION_REQUEST>("transactionId", 8); Off<WEBAUTHN_PLUGIN_OPERATION_REQUEST>("cbRequestSignature", 24);
        Off<WEBAUTHN_PLUGIN_OPERATION_REQUEST>("pbRequestSignature", 32); Off<WEBAUTHN_PLUGIN_OPERATION_REQUEST>("requestType", 40);
        Off<WEBAUTHN_PLUGIN_OPERATION_REQUEST>("cbEncodedRequest", 44); Off<WEBAUTHN_PLUGIN_OPERATION_REQUEST>("pbEncodedRequest", 48);
        Assert.Equal(16, sizeof(WEBAUTHN_PLUGIN_OPERATION_RESPONSE), "taille OPERATION_RESPONSE");
        Assert.Equal(32, sizeof(WEBAUTHN_PLUGIN_CANCEL_OPERATION_REQUEST), "taille CANCEL_OPERATION_REQUEST");
        Assert.Equal(72, sizeof(WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_OPTIONS), "taille ADD_AUTHENTICATOR_OPTIONS");
        Off<WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_OPTIONS>("cbAuthenticatorInfo", 40); Off<WEBAUTHN_PLUGIN_ADD_AUTHENTICATOR_OPTIONS>("ppwszSupportedRpIds", 64);
        Assert.Equal(64, sizeof(WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS), "taille CREDENTIAL_DETAILS");
        Off<WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS>("cbUserId", 32); Off<WEBAUTHN_PLUGIN_CREDENTIAL_DETAILS>("pwszUserDisplayName", 56);
        Assert.Equal(32, sizeof(WEBAUTHN_PLUGIN_USER_VERIFICATION_REQUEST), "taille USER_VERIFICATION_REQUEST");
        Assert.Equal(24, sizeof(WEBAUTHN_CREDENTIAL), "taille WEBAUTHN_CREDENTIAL");
        Assert.Equal(40, sizeof(WEBAUTHN_USER_ENTITY_INFORMATION), "taille USER_ENTITY_INFORMATION");
        Assert.Equal(192, sizeof(WEBAUTHN_CREDENTIAL_ATTESTATION), "taille CREDENTIAL_ATTESTATION v8");
        Off<WEBAUTHN_CREDENTIAL_ATTESTATION>("Extensions", 96); Off<WEBAUTHN_CREDENTIAL_ATTESTATION>("dwUsedTransport", 112);
        Off<WEBAUTHN_CREDENTIAL_ATTESTATION>("pHmacSecret", 144); Off<WEBAUTHN_CREDENTIAL_ATTESTATION>("pbRegistrationResponseJSON", 184);
        Assert.Equal(168, sizeof(WEBAUTHN_ASSERTION), "taille ASSERTION v6");
        Off<WEBAUTHN_ASSERTION>("Credential", 32); Off<WEBAUTHN_ASSERTION>("cbUserId", 56); Off<WEBAUTHN_ASSERTION>("Extensions", 72);
        Off<WEBAUTHN_ASSERTION>("pHmacSecret", 112); Off<WEBAUTHN_ASSERTION>("pbAuthenticationResponseJSON", 160);
        Assert.Equal(216, sizeof(WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE), "taille GET_ASSERTION_RESPONSE");
        Off<WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE>("pUserInformation", 168); Off<WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE>("cbUnsignedExtensionOutputs", 200);
    }

    private sealed class FakeHandler(ECDsa? signer) : IPluginHandler
    {
        public PlatformCredential? Created;
        public bool IsUnlocked { get; set; } = true;
        public Guid Cancelled;
        public byte[]? RequestSigningKey() => signer == null ? null : PluginRequestSignature.EcBlob(signer);
        public PlatformCredential MakeCredential(PluginRequest request, MakeCredentialRequest ctap)
        {
            if (ctap.Exclude.Any(e => Created != null && e.Id.SequenceEqual(Created.CredentialId))) throw new PluginOperationException(HResults.NTE_EXISTS, "exclue");
            return Created = Ctap.MakeCredential(ctap, true);
        }
        public PlatformAssertion GetAssertion(PluginRequest request, GetAssertionRequest ctap)
            => Created != null && Created.Record.RpId == ctap.RpId ? Ctap.GetAssertion(Created.Record, ctap, true) : throw new PluginOperationException(HResults.NTE_NOT_FOUND, "aucune");
        public void Cancel(Guid transactionId) => Cancelled = transactionId;
        public void Log(string message) { }
    }

    private static int Call(nint itf, int slot, byte[] encoded, byte[] signature, out byte[] response)
    {
        var vtbl = *(nint**)itf;
        fixed (byte* req = encoded)
        fixed (byte* sig = signature)
        {
            var r = new WEBAUTHN_PLUGIN_OPERATION_REQUEST
            {
                transactionId = Guid.NewGuid(), requestType = 1, cbEncodedRequest = (uint)encoded.Length, pbEncodedRequest = req,
                cbRequestSignature = (uint)signature.Length, pbRequestSignature = signature.Length > 0 ? sig : null,
            };
            var resp = new WEBAUTHN_PLUGIN_OPERATION_RESPONSE();
            var fn = (delegate* unmanaged<nint, WEBAUTHN_PLUGIN_OPERATION_REQUEST*, WEBAUTHN_PLUGIN_OPERATION_RESPONSE*, int>)vtbl[slot];
            var hr = fn(itf, &r, &resp);
            response = resp.pbEncodedResponse == null ? [] : new ReadOnlySpan<byte>(resp.pbEncodedResponse, (int)resp.cbEncodedResponse).ToArray();
            if (resp.pbEncodedResponse != null) Marshal.FreeCoTaskMem((nint)resp.pbEncodedResponse);
            return hr;
        }
    }

    [Test("Passkeys Windows : objet COM appelé comme par Windows (fabrique, création, assertion, verrou, annulation)")]
    public static void ComCalls()
    {
        PluginAuthenticator.UseWindowsEncoder = false;
        using var windowsKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var handler = new FakeHandler(windowsKey);
        var factory = new PluginFactory(handler);
        var unkFactory = factory.ComPointer();
        var iidFactory = typeof(IClassFactory).GUID;
        Assert.Equal(0, Marshal.QueryInterface(unkFactory, in iidFactory, out var pFactory), "IClassFactory");
        var iid = typeof(IPluginAuthenticator).GUID;
        Assert.Equal(new Guid("d26bcf6f-b54c-43ff-9f06-d5bf148625f7"), iid, "IID de Microsoft");
        nint itf = 0;
        var create = (delegate* unmanaged<nint, nint, Guid*, nint*, int>)(*(nint**)pFactory)[3];
        Assert.Equal(0, create(pFactory, 0, &iid, &itf), "CreateInstance");
        nint dummy = 0;
        Assert.Equal(HResults.CLASS_E_NOAGGREGATION, create(pFactory, 1, &iid, &dummy), "agrégation refusée");
        Assert.True(itf != 0, "interface obtenue");
        try
        {
            var mc = V018PasskeyTests.MakeRequest("nebula.example", new byte[32], [1, 2]);
            byte[] Sign(byte[] r) => windowsKey.SignHash(SHA256.HashData(r), DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            Assert.Equal(HResults.NTE_BAD_SIGNATURE, Call(itf, 3, mc, Sign([.. mc, 0]), out _), "requête mal signée refusée");
            Assert.Equal(HResults.NTE_BAD_SIGNATURE, Call(itf, 3, mc, [], out _), "requête non signée refusée");
            Assert.Equal(0, Call(itf, 3, mc, Sign(mc), out var att), "MakeCredential");
            Assert.Equal((byte)0, att[0], "CTAP2_OK");
            var credId = handler.Created!.CredentialId;
            var excl = V018PasskeyTests.MakeRequest("nebula.example", new byte[32], [1, 2], exclude: new List<object> { new List<KeyValuePair<object, object>> { new("id", credId), new("type", "public-key") } });
            Assert.Equal(HResults.NTE_EXISTS, Call(itf, 3, excl, Sign(excl), out _), "passkey déjà présente");
            var ga = V018PasskeyTests.AssertRequest("nebula.example", SHA256.HashData("x"u8), credId);
            Assert.Equal(0, Call(itf, 4, ga, Sign(ga), out var assertion), "GetAssertion");
            var map = (Dictionary<object, object?>)CborReader.Decode(assertion.AsSpan(1))!;
            Assert.Bytes(credId, map.Map(1)!.Bytes("id")!, "passkey utilisée");
            var other = V018PasskeyTests.AssertRequest("autre.example", new byte[32]);
            Assert.Equal(HResults.NTE_NOT_FOUND, Call(itf, 4, other, Sign(other), out _), "aucune passkey pour ce site");
            Assert.Equal(HResults.E_INVALIDARG, Call(itf, 4, [0xFF], Sign([0xFF]), out _), "requête illisible");

            int status;
            var lockFn = (delegate* unmanaged<nint, int*, int>)(*(nint**)itf)[6];
            Assert.Equal(0, lockFn(itf, &status), "GetLockStatus"); Assert.Equal(1, status, "déverrouillé");
            handler.IsUnlocked = false; lockFn(itf, &status); Assert.Equal(0, status, "verrouillé");
            var tx = Guid.NewGuid();
            var c = new WEBAUTHN_PLUGIN_CANCEL_OPERATION_REQUEST { transactionId = tx };
            var cancel = (delegate* unmanaged<nint, WEBAUTHN_PLUGIN_CANCEL_OPERATION_REQUEST*, int>)(*(nint**)itf)[5];
            Assert.Equal(0, cancel(itf, &c), "CancelOperation"); Assert.Equal(tx, handler.Cancelled, "annulation transmise");

            // Sans clé de signature fournie par Windows : refus (fail-closed), comme une requête non signée.
            var open = new FakeHandler(null);
            var unk2 = new PluginFactory(open).ComPointer();
            Marshal.QueryInterface(unk2, in iidFactory, out var pf2);
            nint itf2 = 0; ((delegate* unmanaged<nint, nint, Guid*, nint*, int>)(*(nint**)pf2)[3])(pf2, 0, &iid, &itf2);
            Assert.Equal(HResults.NTE_BAD_SIGNATURE, Call(itf2, 3, mc, [], out _), "sans clé de signature");
            Marshal.Release(itf2); Marshal.Release(pf2); Marshal.Release(unk2);
        }
        finally
        {
            Marshal.Release(itf); Marshal.Release(pFactory); Marshal.Release(unkFactory);
            PluginAuthenticator.UseWindowsEncoder = OperatingSystem.IsWindows();
        }
    }

    [Test("Passkeys Windows : identité COM cohérente avec le manifeste et l'enregistrement")]
    public static void Identity()
    {
        Assert.Equal(new Guid("98d8d8ff-f246-494c-a440-e6f29af46b4f"), PluginRegistration.Clsid, "CLSID");
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        if (dir == null) return;
        var manifest = File.ReadAllText(Path.Combine(dir.FullName, "src/Asukey.App/Package.appxmanifest"));
        Assert.True(manifest.Contains("98d8d8ff-f246-494c-a440-e6f29af46b4f", StringComparison.OrdinalIgnoreCase), "CLSID déclaré dans le manifeste");
        Assert.True(manifest.Contains("-PluginActivated", StringComparison.Ordinal), "lancement par Windows déclaré");
        foreach (var dark in new[] { false, true })
            Assert.True(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(PluginRegistration.LogoSvg(dark))).StartsWith("<svg", StringComparison.Ordinal), "logo SVG");
        Assert.False(WebAuthn.Supported() && !OperatingSystem.IsWindows(), "pas de gestionnaire de passkeys hors de Windows");
    }
}
