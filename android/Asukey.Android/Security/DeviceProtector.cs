using System.Text;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Asukey.Droid.Security;

/// <summary>
/// Équivalent Android de DPAPI : chiffre des données propres à cet appareil (clé secrète du coffre,
/// jetons OneDrive / Google) avec une clé AES-256-GCM du Keystore, matérielle et non exportable.
/// Pas de biométrie exigée : ces données doivent rester lisibles pour la synchro avant le déverrouillage.
/// </summary>
static class DeviceProtector
{
    const string KeyAlias = "asukey.device.v1";
    const string Transformation = "AES/GCM/NoPadding";
    static readonly object gate = new();

    public static string Protect(string plain)
    {
        var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, Key());
        var iv = cipher.GetIV()!;
        var ct = cipher.DoFinal(Encoding.UTF8.GetBytes(plain))!;
        return "k1:" + Convert.ToBase64String(iv) + ":" + Convert.ToBase64String(ct);
    }

    public static string? Unprotect(string? blob)
    {
        if (blob is null || !blob.StartsWith("k1:", StringComparison.Ordinal)) return null;
        try
        {
            var parts = blob.Split(':');
            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(128, Convert.FromBase64String(parts[1])));
            return Encoding.UTF8.GetString(cipher.DoFinal(Convert.FromBase64String(parts[2]))!);
        }
        catch (Exception) { return null; } // clé effacée (réinstallation, données effacées) : à ressaisir
    }

    static IKey Key()
    {
        lock (gate)
        {
            var ks = KeyStore.GetInstance("AndroidKeyStore")!;
            ks.Load(null);
            if (ks.GetKey(KeyAlias, null) is { } existing) return existing;

            ISecretKey Generate(bool strongBox)
            {
                var spec = new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                    .SetBlockModes(KeyProperties.BlockModeGcm)
                    .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
                    .SetKeySize(256)
                    .SetIsStrongBoxBacked(strongBox)
                    .Build();
                var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
                generator.Init(spec);
                return generator.GenerateKey()!;
            }

            try { return Generate(strongBox: true); }
            catch (StrongBoxUnavailableException) { return Generate(strongBox: false); }
        }
    }
}
