using Android.Content;
using Android.Security.Keystore;
using AndroidX.Biometric;
using AndroidX.Core.Content;
using AndroidX.Fragment.App;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Asukey.Droid.Security;

/// <summary>
/// Déverrouillage par biométrie, équivalent Android de Windows Hello :
/// la clé de déverrouillage du coffre est chiffrée (AES-256-GCM) par une clé du Keystore
/// Android, matérielle (StrongBox si présent), utilisable seulement juste après une
/// authentification biométrique forte et détruite si les empreintes ou visages changent.
/// </summary>
sealed class BiometricUnlock
{
    const string KeyAlias = "asukey.biometric.v1";
    const string Transformation = "AES/GCM/NoPadding";
    readonly string blobPath;

    public BiometricUnlock(Context context) =>
        blobPath = Path.Combine(context.NoBackupFilesDir!.AbsolutePath, "biometric.bin");

    /// <summary>Clé enregistrée pour un autre coffre (coffre remplacé) : à refaire.</summary>
    public void ForgetIfOtherVault(string? vaultKey)
    {
        var tag = blobPath + ".coffre";
        try
        {
            if (!File.Exists(blobPath)) return;
            // Tag manquant (enroll partiel) ou autre coffre : invalider la biométrie.
            if (File.Exists(tag) && File.ReadAllText(tag) == (vaultKey ?? "")) return;
            Disable();
        }
        catch (IOException) { }
    }

    public void Tag(string? vaultKey)
    {
        try { File.WriteAllText(blobPath + ".coffre", vaultKey ?? ""); } catch (IOException) { }
    }

    public static bool IsAvailable(Context context) =>
        BiometricManager.From(context).CanAuthenticate(BiometricManager.Authenticators.BiometricStrong)
            == BiometricManager.BiometricSuccess;

    public bool IsEnrolled => File.Exists(blobPath);

    /// <summary>Demande la biométrie puis enregistre <paramref name="secret"/> chiffré.</summary>
    public void Enroll(FragmentActivity activity, byte[] secret, Action<bool> done)
    {
        Cipher cipher;
        try
        {
            cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.EncryptMode, CreateKey());
        }
        catch (Java.Lang.Exception) { done(false); return; }

        Prompt(activity, cipher, result =>
        {
            try
            {
                var c = result.CryptoObject!.Cipher!;
                var iv = c.GetIV()!;
                var sealedSecret = c.DoFinal(secret)!;
                using var file = File.Create(blobPath);
                file.WriteByte((byte)iv.Length);
                file.Write(iv);
                file.Write(sealedSecret);
                done(true);
            }
            catch (Java.Lang.Exception) { Disable(); done(false); }
        }, cancelled: () => done(false), error: _ => done(false));
    }

    /// <summary>
    /// Demande la biométrie et rend la clé de déverrouillage. <paramref name="invalidated"/> est
    /// appelé si la biométrie de l'appareil a changé (la clé du Keystore n'existe plus).
    /// </summary>
    public void Unlock(FragmentActivity activity, Action<byte[]> done, Action cancelled,
                       Action invalidated, Action<string> error)
    {
        byte[] iv, sealedSecret;
        Cipher cipher;
        try
        {
            var blob = File.ReadAllBytes(blobPath);
            iv = blob.AsSpan(1, blob[0]).ToArray();
            sealedSecret = blob.AsSpan(1 + blob[0]).ToArray();
            var key = LoadKey() ?? throw new KeyPermanentlyInvalidatedException();
            cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.DecryptMode, key, new GCMParameterSpec(128, iv));
        }
        catch (KeyPermanentlyInvalidatedException) { Disable(); invalidated(); return; }
        catch (Exception) { Disable(); invalidated(); return; }

        Prompt(activity, cipher, result =>
        {
            try { done(result.CryptoObject!.Cipher!.DoFinal(sealedSecret)!); }
            catch (Java.Lang.Exception ex) { error(ex.Message ?? ""); }
        }, cancelled, error);
    }

    public void Disable()
    {
        try { File.Delete(blobPath); File.Delete(blobPath + ".coffre"); } catch (IOException) { }
        try
        {
            var ks = KeyStore.GetInstance("AndroidKeyStore")!;
            ks.Load(null);
            if (ks.ContainsAlias(KeyAlias)) ks.DeleteEntry(KeyAlias);
        }
        catch (Java.Lang.Exception) { }
    }

    static void Prompt(FragmentActivity activity, Cipher cipher,
                       Action<BiometricPrompt.AuthenticationResult> succeeded,
                       Action cancelled, Action<string> error)
    {
        var info = new BiometricPrompt.PromptInfo.Builder()
            .SetTitle(L10n.T("Déverrouiller asukey"))
            .SetSubtitle(L10n.T("Confirme ton identité pour ouvrir ton coffre"))
            .SetNegativeButtonText(L10n.T("Utiliser le mot de passe"))
            .SetAllowedAuthenticators(BiometricManager.Authenticators.BiometricStrong)
            .SetConfirmationRequired(false)
            .Build();

        var prompt = new BiometricPrompt(activity, ContextCompat.GetMainExecutor(activity)!,
            new Callback(succeeded, cancelled, error));
        prompt.Authenticate(info, new BiometricPrompt.CryptoObject(cipher));
    }

    static IKey CreateKey()
    {
        ISecretKey Generate(bool strongBox)
        {
            var builder = new KeyGenParameterSpec.Builder(KeyAlias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                .SetBlockModes(KeyProperties.BlockModeGcm)
                .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
                .SetKeySize(256)
                .SetUserAuthenticationRequired(true)
                .SetUserAuthenticationParameters(0, (int)KeyPropertiesAuthType.BiometricStrong)
                .SetInvalidatedByBiometricEnrollment(true)
                .SetIsStrongBoxBacked(strongBox);
            var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, "AndroidKeyStore")!;
            generator.Init(builder.Build());
            return generator.GenerateKey()!;
        }

        try { return Generate(strongBox: true); }
        catch (StrongBoxUnavailableException) { return Generate(strongBox: false); }
    }

    static IKey? LoadKey()
    {
        var ks = KeyStore.GetInstance("AndroidKeyStore")!;
        ks.Load(null);
        return ks.GetKey(KeyAlias, null);
    }

    sealed class Callback : BiometricPrompt.AuthenticationCallback
    {
        readonly Action<BiometricPrompt.AuthenticationResult> succeeded;
        readonly Action cancelled;
        readonly Action<string> error;

        public Callback(Action<BiometricPrompt.AuthenticationResult> succeeded, Action cancelled, Action<string> error)
        {
            this.succeeded = succeeded;
            this.cancelled = cancelled;
            this.error = error;
        }

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result) => succeeded(result);

        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString)
        {
            if (errorCode is BiometricPrompt.ErrorNegativeButton or BiometricPrompt.ErrorUserCanceled
                or BiometricPrompt.ErrorCanceled)
                cancelled();
            else
                error(errString?.ToString() ?? "");
        }
    }
}
