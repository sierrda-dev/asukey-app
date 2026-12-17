using Android.Content;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.Fragment.App;
using Asukey.Core.Sync;
using Asukey.Core.Vault;
using Asukey.Droid.Security;
using Google.Android.Material.Button;
using Google.Android.Material.LoadingIndicator;
using Google.Android.Material.TextField;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>Ouverture du coffre : mot de passe maître (+ clé secrète), biométrie, code de récupération.</summary>
static class VaultUnlock
{
    public enum Outcome { Ok, WrongPassword, NeedSecretKey, WrongSecretKey, Rollback, Error }

    public static async Task<(Outcome Result, string? Message)> WithPasswordAsync(string password, string? secretKey, bool allowOlder = false)
    {
        await App.Cloud.PullBeforeUnlockAsync();
        try
        {
            var s = await VaultSession.OpenAsync(App.VaultPath, password, secretKey: string.IsNullOrWhiteSpace(secretKey) ? null : secretKey, allowOlder: allowOlder);
            App.Open(s);
            return (Outcome.Ok, null);
        }
        catch (VaultException e) when (e.Code == "PASSWORD") { return (Outcome.WrongPassword, null); }
        catch (VaultException e) when (e.Code == "SECRET_KEY") { return (Outcome.NeedSecretKey, null); }
        catch (VaultException e) when (e.Code == "SECRET_KEY_WRONG") { return (Outcome.WrongSecretKey, e.Message); }
        catch (VaultRollbackException) { return (Outcome.Rollback, null); }
        catch (Exception e) when (e is VaultException or IOException or FormatException) { return (Outcome.Error, e.Message); }
    }

    public static async Task<bool> WithKeyAsync(byte[] key)
    {
        await App.Cloud.PullBeforeUnlockAsync();
        try
        {
            var s = await Task.Run(() => VaultSession.OpenWithKey(App.VaultPath, key, audit: "unlock_biometric"));
            App.Open(s);
            return true;
        }
        catch (Exception e) when (e is VaultException or VaultRollbackException or IOException or FormatException) { return false; }
    }
}

/// <summary>
/// Panneau de déverrouillage, partagé par l'écran de verrouillage et par les fenêtres du remplissage automatique
/// et des clés d'accès : photo ou initiales, nom, mot de passe maître, biométrie.
/// </summary>
sealed class UnlockPanel
{
    readonly FragmentActivity activity;
    readonly Action unlocked;
    public LinearLayout View { get; }
    readonly TextInputLayout passwordLayout, secretLayout;
    readonly TextInputEditText password, secret;
    readonly MaterialButton unlockButton, biometricPrimary, usePasswordLink;
    readonly LinearLayout passwordBlock;
    readonly LoadingIndicator loading;
    readonly TextView status;
    readonly bool bioPrimary;
    bool busy, passwordShown;
    readonly TextView avatar;
    Android.Animation.ObjectAnimator? spin;

    public UnlockPanel(FragmentActivity activity, Action unlocked, bool compact = false)
    {
        this.activity = activity;
        this.unlocked = unlocked;
        var c = activity;
        var account = App.Settings.Accounts.FirstOrDefault();
        var name = account?.Name is { Length: > 0 } n ? n : "asukey";
        bioPrimary = App.Biometric.IsEnrolled && BiometricUnlock.IsAvailable(c);

        var avatar = Ui.Initials(c, name, compact ? 56 : 88);
        avatar.TextSize = compact ? 22 : 34;
        // Forme « cookie » de Material 3 Expressive (comme l'écran de verrouillage d'Android 16) ; elle tourne
        // doucement pendant le déchiffrement.
        avatar.Background = Ui.Cookie(c, Ui.Attr(c, Resource.Attribute.colorPrimaryContainer));
        this.avatar = avatar;
        var title = Ui.Headline(c, T("Bonjour {0}", name.Split(' ')[0]));
        if (name == "asukey") title.Text = T("Déverrouille ton coffre");
        title.Gravity = GravityFlags.CenterHorizontal;
        var email = Ui.Small(c, account?.Email ?? "");
        email.Gravity = GravityFlags.CenterHorizontal;
        if (string.IsNullOrEmpty(account?.Email)) email.Visibility = ViewStates.Gone;

        passwordLayout = Ui.Field(c, T("Mot de passe maître"), out password, secret: true);
        password.ImeOptions = ImeAction.Done;
        password.SetAutofillHints(""); // pas de suggestion du remplissage automatique sur son propre mot de passe
        password.ImportantForAutofill = ImportantForAutofill.NoExcludeDescendants;
        passwordLayout.SetBoxCornerRadii(Ui.Dp(c, 28), Ui.Dp(c, 28), Ui.Dp(c, 28), Ui.Dp(c, 28));
        secretLayout = Ui.Field(c, T("Clé secrète (C7-…)"), out secret, input: InputTypes.ClassText | InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions,
            helper: T("Elle est dans ton kit d'urgence. Elle ne sera demandée qu'une fois sur ce téléphone."));
        secretLayout.Visibility = ViewStates.Gone;

        unlockButton = Ui.Large(Ui.Button(c, T("Déverrouiller"), ButtonKind.Filled, 0, () => _ = UnlockWithPasswordAsync()));
        unlockButton.LayoutParameters = Ui.Lp();
        biometricPrimary = Ui.Large(Ui.Button(c, T("Déverrouiller avec l'empreinte ou le visage"), ButtonKind.Filled, Resource.Drawable.ms_fingerprint_fill, StartBiometric));
        biometricPrimary.LayoutParameters = Ui.Lp();
        usePasswordLink = Ui.Button(c, T("Utiliser le mot de passe maître"), ButtonKind.Text, 0, ShowPasswordForm);
        usePasswordLink.LayoutParameters = Ui.Lp();

        passwordBlock = Ui.V(c, 12, passwordLayout, secretLayout, unlockButton);
        if (bioPrimary)
        {
            passwordBlock.Visibility = ViewStates.Gone;
            biometricPrimary.Visibility = ViewStates.Visible;
            usePasswordLink.Visibility = ViewStates.Visible;
        }
        else
        {
            biometricPrimary.Visibility = ViewStates.Gone;
            usePasswordLink.Visibility = ViewStates.Gone;
        }

        loading = new LoadingIndicator(c) { Visibility = ViewStates.Gone };
        var loadingRow = new FrameLayout(c);
        loadingRow.AddView(loading, new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.Center));

        status = Ui.Small(c, "");
        status.Gravity = GravityFlags.CenterHorizontal;
        UpdateStatus();

        var forgot = Ui.Button(c, T("Mot de passe oublié ?"), ButtonKind.Text, 0, () => _ = RecoverAsync());

        View = Ui.V(c, 16, Center(avatar), title, email, Ui.Space(c, compact ? 0 : 8),
            biometricPrimary, usePasswordLink, passwordBlock, loadingRow, status, compact ? null : forgot);
        View.SetGravity(GravityFlags.CenterHorizontal);

        password.EditorAction += (_, e) => { if (e.ActionId == ImeAction.Done) { _ = UnlockWithPasswordAsync(); e.Handled = true; } };
        password.TextChanged += (_, _) => passwordLayout.Error = null;
        secret.TextChanged += (_, _) => secretLayout.Error = null;
    }

    void ShowPasswordForm()
    {
        passwordShown = true;
        passwordBlock.Visibility = ViewStates.Visible;
        usePasswordLink.Visibility = ViewStates.Gone;
        // Biométrie reste disponible en second plan (bouton rempli au-dessus).
        password.RequestFocus();
    }

    static View Center(View v)
    {
        var f = new FrameLayout(v.Context!);
        f.AddView(v, new FrameLayout.LayoutParams(v.LayoutParameters?.Width ?? Ui.Wrap, v.LayoutParameters?.Height ?? Ui.Wrap, GravityFlags.Center));
        return f;
    }

    void UpdateStatus()
    {
        if (App.Settings.Cloud is { } link)
            status.Text = link.LastError is { Length: > 0 } err ? err : T("Synchronisé avec {0} · {1}", CloudApps.Name(link.Provider), Ago(link.LastSync));
        else status.Text = T("Coffre enregistré sur ce téléphone");
    }

    void Busy(bool on)
    {
        busy = on;
        loading.Visibility = on ? ViewStates.Visible : ViewStates.Gone;
        spin?.Cancel();
        if (on)
        {
            // Seule la forme tourne : les initiales restent droites (rotation du fond, pas de la vue).
            spin = Android.Animation.ObjectAnimator.OfInt(avatar.Background, "level", 0, 10000)!;
            spin.SetDuration(6000);
            spin.RepeatCount = Android.Animation.ValueAnimator.Infinite;
            spin.SetInterpolator(new Android.Views.Animations.LinearInterpolator());
            spin.Start();
        }
        unlockButton.Enabled = biometricPrimary.Enabled = usePasswordLink.Enabled = password.Enabled = !on;
    }

    /// <summary>Propose la biométrie dès l'affichage, si elle est activée.</summary>
    public void AutoPrompt()
    {
        if (!busy && bioPrimary && biometricPrimary.Visibility == ViewStates.Visible) StartBiometric();
        else if (!bioPrimary || passwordShown) password.RequestFocus();
    }

    void StartBiometric()
    {
        if (busy) return;
        App.Biometric.Unlock(activity,
            done: key => _ = UnlockWithKeyAsync(key),
            cancelled: () =>
            {
                if (!passwordShown) ShowPasswordForm();
                else password.RequestFocus();
            },
            invalidated: () =>
            {
                biometricPrimary.Visibility = ViewStates.Gone;
                usePasswordLink.Visibility = ViewStates.Gone;
                ShowPasswordForm();
                passwordLayout.Error = T("La biométrie de ce téléphone a changé : saisis ton mot de passe, puis réactive-la dans Réglages.");
            },
            error: msg =>
            {
                if (!passwordShown) ShowPasswordForm();
                passwordLayout.Error = msg;
            });
    }

    async Task UnlockWithKeyAsync(byte[] key)
    {
        Busy(true);
        var ok = await VaultUnlock.WithKeyAsync(key);
        Busy(false);
        if (ok) { unlocked(); return; }
        // Mot de passe changé sur un autre appareil : la clé enregistrée ne sert plus.
        App.Biometric.Disable();
        biometricPrimary.Visibility = ViewStates.Gone;
        usePasswordLink.Visibility = ViewStates.Gone;
        ShowPasswordForm();
        passwordLayout.Error = T("Ton mot de passe a changé sur un autre appareil : saisis-le pour réactiver la biométrie.");
    }

    async Task UnlockWithPasswordAsync(bool allowOlder = false)
    {
        if (busy) return;
        var pw = password.Text ?? "";
        if (pw.Length == 0) { passwordLayout.Error = T("Saisis ton mot de passe maître"); return; }
        Busy(true);
        var (result, message) = await VaultUnlock.WithPasswordAsync(pw, secretLayout.Visibility == ViewStates.Visible ? secret.Text : null, allowOlder);
        Busy(false);
        switch (result)
        {
            case VaultUnlock.Outcome.Ok:
                password.Text = "";
                await OfferBiometricAsync();
                unlocked();
                break;
            case VaultUnlock.Outcome.WrongPassword:
                passwordLayout.Error = T("Mot de passe incorrect");
                Shake(passwordLayout);
                break;
            case VaultUnlock.Outcome.NeedSecretKey:
                secretLayout.Visibility = ViewStates.Visible;
                secret.RequestFocus();
                break;
            case VaultUnlock.Outcome.WrongSecretKey:
                secretLayout.Error = message ?? T("Cette clé secrète ne correspond pas à ce coffre");
                break;
            case VaultUnlock.Outcome.Rollback:
                if (await Ui.ConfirmAsync(activity, T("Version plus ancienne"),
                        T("Ce coffre est plus ancien que la dernière version vue sur ce téléphone. Quelqu'un a peut-être remis une ancienne copie. L'ouvrir quand même ?"),
                        T("Ouvrir quand même"), destructive: true))
                    await UnlockWithPasswordAsync(allowOlder: true);
                break;
            default:
                passwordLayout.Error = message ?? T("Impossible d'ouvrir le coffre");
                break;
        }
    }

    static void Shake(View v)
    {
        v.PerformHapticFeedback(FeedbackConstants.Reject);
        var a = Android.Animation.ObjectAnimator.OfFloat(v, "translationX", 0, 24, -24, 16, -16, 8, -8, 0)!;
        a.SetDuration(400);
        a.Start();
    }

    /// <summary>Premier déverrouillage par mot de passe : propose la biométrie une fois.</summary>
    async Task OfferBiometricAsync()
    {
        if (App.Biometric.IsEnrolled || App.Prefs.BiometricAsked || !BiometricUnlock.IsAvailable(activity) || App.Session is not { } s) return;
        App.Prefs.BiometricAsked = true;
        App.SavePrefs();
        if (!await Ui.ConfirmAsync(activity, T("Déverrouiller avec la biométrie ?"),
                T("Ton empreinte ou ton visage ouvriront asukey sans ressaisir ton mot de passe. La clé reste dans la puce de sécurité du téléphone et s'efface si la biométrie change."),
                T("Activer"), cancel: T("Plus tard"))) return;
        var tcs = new TaskCompletionSource();
        App.Biometric.Enroll(activity, s.ExportKeyForWrapping(), ok => { if (ok) App.Biometric.Tag(s.SeenKey); tcs.TrySetResult(); });
        await tcs.Task;
    }

    /// <summary>Code de récupération du kit d'urgence : ouvre le coffre puis oblige à choisir un nouveau mot de passe.</summary>
    async Task RecoverAsync()
    {
        var code = await Ui.PromptAsync(activity, T("Code de récupération"), T("Code du kit d'urgence"),
            message: T("Saisis le code de récupération imprimé dans ton kit d'urgence. Tu choisiras ensuite un nouveau mot de passe maître."));
        if (string.IsNullOrWhiteSpace(code)) return;
        Busy(true);
        try
        {
            await App.Cloud.PullBeforeUnlockAsync();
            var s = await Task.Run(() => VaultSession.OpenWithRecovery(App.VaultPath, code));
            App.Open(s);
            Busy(false);
            if (activity is BaseActivity ba) await Flows.ChangeMasterPasswordAsync(ba, afterRecovery: true);
            unlocked();
        }
        catch (Exception e) when (e is VaultException or VaultRollbackException or IOException or FormatException)
        {
            Busy(false);
            await Ui.InfoAsync(activity, T("Code refusé"), e is VaultException ve && ve.Code != "NO_RECOVERY" ? T("Ce code ne correspond pas à ce coffre.") : e.Message);
        }
    }
}
