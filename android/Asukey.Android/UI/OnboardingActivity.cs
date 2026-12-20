using Android.App;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using AndroidX.Transitions;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Sync;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Asukey.Droid.Security;
using Asukey.Droid.Vault;
using Google.Android.Material.LoadingIndicator;
using Google.Android.Material.ProgressIndicator;
using Google.Android.Material.TextField;
using Google.Android.Material.Transition;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Premier lancement, en quatre étapes comme sur Windows : toi, ton mot de passe maître, ton kit d'urgence, la
/// synchronisation. Ou : retrouver un coffre existant (OneDrive, Google Drive, Dropbox, WebDAV, fichier).
/// </summary>
[Activity(Label = "@string/app_name", Theme = "@style/Theme.Asukey", WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class OnboardingActivity : BaseActivity
{
    protected override bool RequiresUnlock => false;
    FrameLayout stage = null!;
    LinearProgressIndicator progress = null!;
    readonly Stack<Action> history = new();
    Action? current;
    Profile profile = new();
    string recoveryCode = "";
    AndroidX.Activity.OnBackPressedCallback back = null!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        progress = new LinearProgressIndicator(this) { Max = 4, Visibility = ViewStates.Invisible };
        progress.TrackCornerRadius = Ui.Dp(this, 4);
        // Barre ondulée de Material 3 Expressive : la vague avance avec les étapes.
        progress.TrackThickness = Ui.Dp(this, 4);
        progress.WaveAmplitude = Ui.Dp(this, 3);
        progress.SetWavelength(Ui.Dp(this, 24));
        progress.WaveSpeed = Ui.Dp(this, 12);
        stage = new FrameLayout(this);
        var scroll = new ScrollView(this) { FillViewport = true };
        scroll.AddView(stage, new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap));
        var root = Ui.V(this, 0, Ui.Pad(progress, 24, 8, 24, 0), scroll);
        scroll.LayoutParameters = Ui.Lp(Ui.Match, 0, 1);
        Ui.Insets(root, top: true, bottom: true, ime: true);
        SetContentView(root);
        back = OnBack(() => { if (history.Count > 0) Show(history.Pop(), forward: false); }, enabled: false);
        Show(Welcome);
    }

    void Show(Action page, bool forward = true)
    {
        if (forward && current != null) history.Push(current);
        current = page;
        back.Enabled = history.Count > 0;
        var t = new MaterialSharedAxis(MaterialSharedAxis.X, forward);
        AndroidX.Transitions.TransitionManager.BeginDelayedTransition(stage, t);
        stage.RemoveAllViews();
        page();
    }

    void Set(int step, params View?[] content)
    {
        progress.Visibility = step > 0 ? ViewStates.Visible : ViewStates.Invisible;
        progress.SetProgressCompat(step, true);
        var column = Ui.V(this, 16, content);
        Ui.Pad(column, 24, 32, 24, 24);
        stage.AddView(column, new FrameLayout.LayoutParams(Math.Min(Ui.Dp(this, 520), Resources!.DisplayMetrics!.WidthPixels), Ui.Wrap, GravityFlags.CenterHorizontal));
    }

    static View Logo(Context c, int size)
    {
        var iv = new ImageView(c) { LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, size), Ui.Dp(c, size)) };
        iv.SetImageResource(Resource.Drawable.ic_launcher_foreground);
        iv.Background = Ui.Round(c, unchecked((int)0xFFFFFFFF), size * 0.28f);
        iv.ClipToOutline = true;
        iv.Elevation = Ui.Dp(c, 2);
        return iv;
    }

    /* ---------- Accueil ---------- */
    void Welcome()
    {
        var title = Ui.Display(this, T("Bienvenue dans asukey"));
        var sub = Ui.Body(this, T("Tes mots de passe, tes clés d'accès et tes codes 2FA, chiffrés sur ton téléphone et synchronisés avec tes autres appareils."), muted: true);
        var create = Ui.Large(Ui.Button(this, T("Créer mon coffre"), ButtonKind.Filled, 0, () => Show(StepProfile)));
        create.LayoutParameters = Ui.Lp(Ui.Match, Ui.Dp(this, 56));
        var existing = Ui.Button(this, T("J'ai déjà un coffre asukey"), ButtonKind.Tonal, Resource.Drawable.ms_cloud, () => Show(FindExisting));
        existing.LayoutParameters = Ui.Lp(Ui.Match, Ui.Dp(this, 56));
        var demo = Ui.Button(this, T("Essayer avec un coffre d'exemple"), ButtonKind.Text, 0, () => _ = DemoAsync());
        Set(0, Ui.Space(this, 24), Logo(this, 96), Ui.Space(this, 8), title, sub, Ui.Space(this, 24), create, existing, demo);
    }

    /* ---------- 1. Toi ---------- */
    void StepProfile()
    {
        var first = Ui.Field(this, T("Prénom"), out var firstEdit, profile.FirstName, input: InputTypes.ClassText | InputTypes.TextVariationPersonName | InputTypes.TextFlagCapWords);
        var last = Ui.Field(this, T("Nom"), out var lastEdit, profile.LastName, input: InputTypes.ClassText | InputTypes.TextVariationPersonName | InputTypes.TextFlagCapWords);
        var mail = Ui.Field(this, T("Adresse e-mail (facultatif)"), out var mailEdit, profile.Email, input: InputTypes.ClassText | InputTypes.TextVariationEmailAddress);
        var next = Ui.Large(Ui.Button(this, T("Continuer"), ButtonKind.Filled, 0, () =>
        {
            if (string.IsNullOrWhiteSpace(firstEdit.Text)) { first.Error = T("Ton prénom s'affiche sur l'écran de verrouillage."); return; }
            profile.FirstName = firstEdit.Text!.Trim(); profile.LastName = lastEdit.Text?.Trim() ?? ""; profile.Email = mailEdit.Text?.Trim() ?? "";
            Show(StepPassword);
        }));
        Set(1, Ui.Label(this, T("Étape 1 sur 4")), Ui.Headline(this, T("Faisons connaissance")),
            Ui.Body(this, T("Ton nom reste dans ton coffre chiffré. Il sert à te reconnaître sur l'écran de verrouillage et dans les partages."), muted: true),
            first, last, mail, Ui.Space(this, 8), End(next));
    }

    static View End(View v)
    {
        var row = Ui.H(v.Context!, 0, Ui.Fill(v.Context!), v);
        return row;
    }

    /* ---------- 2. Mot de passe maître ---------- */
    void StepPassword()
    {
        var pw = Ui.Field(this, T("Mot de passe maître"), out var pwEdit, secret: true);
        var confirm = Ui.Field(this, T("Confirme-le"), out var confirmEdit, secret: true);
        var meter = new StrengthMeter(this);
        pwEdit.TextChanged += (_, _) => { meter.Update(pwEdit.Text ?? ""); pw.Error = null; };
        confirmEdit.TextChanged += (_, _) => confirm.Error = null;
        var suggest = Ui.Button(this, T("Me proposer une phrase de passe"), ButtonKind.Text, Resource.Drawable.ms_casino, () =>
        {
            var phrase = Generator.Memorable(5, "-", true, true);
            pwEdit.Text = phrase; confirmEdit.Text = phrase;
            pw.EndIconMode = TextInputLayout.EndIconPasswordToggle;
            pwEdit.InputType = InputTypes.ClassText | InputTypes.TextVariationVisiblePassword;
        });
        var loading = new LoadingIndicator(this) { Visibility = ViewStates.Gone };
        Google.Android.Material.Button.MaterialButton next = null!;
        next = Ui.Large(Ui.Button(this, T("Créer mon coffre"), ButtonKind.Filled, 0, async () =>
        {
            var p = pwEdit.Text ?? "";
            try { Policy.Default.CheckMasterPassword(p); }
            catch (VaultException e) { pw.Error = e.Message; return; }
            if (p != confirmEdit.Text) { confirm.Error = T("Les deux mots de passe ne sont pas identiques"); return; }
            next.Enabled = false; loading.Visibility = ViewStates.Visible;
            try
            {
                if (File.Exists(App.VaultPath)) File.Move(App.VaultPath, App.VaultPath + ".ancien-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
                var s = await Task.Run(() => VaultSession.Create(App.VaultPath, p, profile));
                recoveryCode = s.SetupRecovery();
                App.Open(s);
                history.Clear();
                Show(StepKit, forward: true);
                history.Clear(); back.Enabled = false;
            }
            catch (Exception e) when (e is VaultException or IOException)
            {
                pw.Error = e.Message;
                next.Enabled = true; loading.Visibility = ViewStates.Gone;
            }
        }));
        Set(2, Ui.Label(this, T("Étape 2 sur 4")), Ui.Headline(this, T("Ton mot de passe maître")),
            Ui.Body(this, T("C'est le seul mot de passe à retenir. Personne ne peut le retrouver à ta place, pas même asukey : choisis une phrase longue que tu n'utilises nulle part ailleurs."), muted: true),
            pw, meter.View, confirm, suggest, loading, End(next));
    }

    /* ---------- 3. Kit d'urgence ---------- */
    void StepKit()
    {
        var code = Ui.Text(this, recoveryCode, Resource.Attribute.textAppearanceTitleLargeEmphasized);
        Ui.UseMono(code);
        code.SetTextIsSelectable(true);
        var card = Ui.Card(this, Ui.Pad(Ui.V(this, 8, Ui.Label(this, T("Clé de récupération")), code,
            Ui.Small(this, T("Avec cette clé, tu peux rouvrir ton coffre si tu oublies ton mot de passe maître."))), 20, 20, 20, 20));
        var save = Ui.Button(this, T("Enregistrer le kit d'urgence (PDF)"), ButtonKind.Tonal, Resource.Drawable.ms_download, () => _ = Flows.SaveEmergencyKitAsync(this, recoveryCode));
        var next = Ui.Large(Ui.Button(this, T("C'est noté"), ButtonKind.Filled, 0, () => Show(StepSync)));
        Set(3, Ui.Label(this, T("Étape 3 sur 4")), Ui.Headline(this, T("Ton kit d'urgence")),
            Ui.Body(this, T("Imprime-le ou range-le en lieu sûr, hors de ce téléphone. Sans ton mot de passe ni cette clé, ton coffre est perdu pour de bon."), muted: true),
            card, save, Ui.Space(this, 8), End(next));
    }

    /* ---------- 4. Synchronisation et biométrie ---------- */
    void StepSync()
    {
        var group = new Ui.Group(this);
        foreach (var p in CloudApps.Direct)
        {
            var provider = p;
            group.Add(Ui.Row(this, CloudApps.Name(p), ProviderHint(p), ProviderIcon(p), Ui.Icon(this, Resource.Drawable.ms_chevron_right),
                () => _ = Flows.ConnectCloudAsync(this, provider, linkCurrent: true, done: () => Show(StepGoals))));
        }
        var later = Ui.Button(this, T("Plus tard, garder le coffre sur ce téléphone"), ButtonKind.Text, 0, () => Show(StepGoals));
        Set(4, Ui.Label(this, T("Étape 4 sur 4")), Ui.Headline(this, T("Synchroniser tes appareils")),
            Ui.Body(this, T("asukey envoie ton coffre chiffré dans ton propre espace cloud. Il ne reçoit jamais ton mot de passe."), muted: true),
            NoMargins(group), later);
    }

    static View NoMargins(Ui.Group g) { g.LayoutParameters = Ui.Lp(); return g; }

    internal static string ProviderHint(string p) => p switch
    {
        "webdav" => T("Nextcloud, NAS, serveur personnel"),
        _ when !CloudApps.Configured(p) => T("Pas encore activé dans cette version"),
        _ => T("Connexion dans le navigateur"),
    };

    internal static int ProviderIcon(string p) => p == "webdav" ? Resource.Drawable.ms_dns : Resource.Drawable.ms_cloud;

    /* ---------- 5. Ce qui compte (0.4.15) ---------- */
    readonly HashSet<string> goals = ["import", "fill", "totp"];

    /// <summary>
    /// « Qu'est-ce qui compte pour toi ? » : les trois premiers choix deviennent la carte « Pour bien commencer »
    /// en tête du coffre (StartGuide). « Passer » : pas de carte.
    /// </summary>
    void StepGoals()
    {
        var summary = Ui.Small(this, "");
        void Update()
        {
            summary.Text = goals.Count == 0 ? T("Rien de choisi : pas de liste dans le coffre.")
                : T("{0} choix · les 3 premiers formeront « Pour bien commencer »", goals.Count);
        }
        Update();
        void Save(List<string> keys)
        {
            App.Prefs.StartGoals = keys;
            App.Prefs.StartDismissed = false;
            App.SavePrefs();
            Show(StepDone);
        }
        var next = Ui.Large(Ui.Button(this, T("Continuer"), ButtonKind.Filled, 0,
            () => Save(StartGuide.All.Select(g => g.Key).Where(goals.Contains).ToList())));
        next.LayoutParameters = Ui.Lp(Ui.Match, Ui.Dp(this, 56));
        var skip = Ui.Button(this, T("Passer"), ButtonKind.Text, 0, () => Save([]));
        Set(4, Ui.Headline(this, T("Qu'est-ce qui compte pour toi ?")),
            Ui.Body(this, T("Choisis ce que tu veux faire en premier. On en tire une petite liste en haut de ton coffre. Tu pourras la masquer."), muted: true),
            StartGuide.Question(this, goals, Update), summary, next, skip);
    }

    void StepDone()
    {
        var bio = BiometricUnlock.IsAvailable(this) && !App.Biometric.IsEnrolled
            ? Ui.Button(this, T("Activer le déverrouillage biométrique"), ButtonKind.Tonal, Resource.Drawable.ms_fingerprint, () =>
            {
                if (App.Session is { } s) App.Biometric.Enroll(this, s.ExportKeyForWrapping(), ok => { if (ok) { App.Biometric.Tag(s.SeenKey); Ui.Snack(stage, T("Biométrie activée")); } });
            })
            : null;
        var autofill = Ui.Button(this, T("Utiliser asukey pour remplir les mots de passe"), ButtonKind.Tonal, Resource.Drawable.ms_keyboard, () => Flows.OpenAutofillSettings(this));
        var go = Ui.Large(Ui.Button(this, T("Ouvrir mon coffre"), ButtonKind.Filled, 0, () =>
        {
            App.Prefs.BiometricAsked = true; App.SavePrefs();
            SwitchTo(new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.ClearTask | ActivityFlags.NewTask));
        }));
        go.LayoutParameters = Ui.Lp(Ui.Match, Ui.Dp(this, 56));
        progress.Visibility = ViewStates.Invisible;
        Set(4, Ui.Space(this, 24), Logo(this, 72), Ui.Headline(this, T("Ton coffre est prêt")),
            Ui.Body(this, T("Encore deux réglages utiles, que tu retrouveras dans Réglages."), muted: true), bio, autofill, Ui.Space(this, 16), go);
    }

    /* ---------- Coffre existant ---------- */
    void FindExisting()
    {
        var group = new Ui.Group(this);
        foreach (var p in CloudApps.Direct)
        {
            var provider = p;
            group.Add(Ui.Row(this, CloudApps.Name(p), ProviderHint(p), ProviderIcon(p), Ui.Icon(this, Resource.Drawable.ms_chevron_right),
                () => _ = Flows.ConnectCloudAsync(this, provider, linkCurrent: false, done: GoUnlock)));
        }
        group.Add(Ui.Row(this, T("Fichier sur ce téléphone"), T("Un fichier .vault copié depuis ton ordinateur"), Resource.Drawable.ms_folder_open,
            Ui.Icon(this, Resource.Drawable.ms_chevron_right), () => _ = ImportFileAsync()));
        Set(0, Ui.Headline(this, T("Retrouver ton coffre")),
            Ui.Body(this, T("Connecte le service où ton coffre est synchronisé depuis Windows ou ton Mac. Tu l'ouvriras ensuite avec ton mot de passe maître."), muted: true),
            NoMargins(group));
    }

    async Task ImportFileAsync()
    {
        var uri = await PickFileAsync("*/*");
        if (uri == null) return;
        try
        {
            var bytes = ReadAll(uri);
            VaultFile.Parse(System.Text.Encoding.UTF8.GetString(bytes)); // contrôle : c'est bien un coffre asukey
            if (File.Exists(App.VaultPath)) File.Copy(App.VaultPath, App.VaultPath + ".avant-import", overwrite: true);
            VaultFile.WriteAtomic(App.VaultPath, System.Text.Encoding.UTF8.GetString(bytes));
            App.Settings.Cloud = null; App.SaveSettings();
            GoUnlock();
        }
        catch (Exception e) when (e is VaultException or IOException or FormatException or System.Text.Json.JsonException)
        {
            await Ui.InfoAsync(this, T("Fichier refusé"), T("Ce fichier n'est pas un coffre asukey."));
        }
    }

    async Task DemoAsync()
    {
        if (!await Ui.ConfirmAsync(this, T("Coffre d'exemple"),
                T("asukey crée un coffre fictif (Camille Martin) pour découvrir l'app. Son mot de passe est « {0} ». Tu pourras l'effacer dans Réglages › Compte.", DemoVault.DefaultPassword),
                T("Créer l'exemple"))) return;
        try
        {
            if (File.Exists(App.VaultPath)) File.Move(App.VaultPath, App.VaultPath + ".ancien-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
            var s = await Task.Run(() => DemoVault.Create(App.VaultPath));
            App.Open(s);
            App.Prefs.BiometricAsked = true; App.SavePrefs();
            SwitchTo(new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.ClearTask | ActivityFlags.NewTask));
        }
        catch (Exception e) when (e is VaultException or IOException) { await Ui.InfoAsync(this, T("Erreur"), e.Message); }
    }

    void GoUnlock()
    {
        SwitchTo(new Intent(this, typeof(UnlockActivity)).AddFlags(ActivityFlags.ClearTask | ActivityFlags.NewTask));
    }
}

/// <summary>Jauge de robustesse : 4 traits et le libellé du cœur (« Fort »…), comme sur Windows.</summary>
sealed class StrengthMeter
{
    public LinearLayout View { get; }
    readonly View[] bars = new View[4];
    readonly TextView label;
    readonly Context c;

    public StrengthMeter(Context c)
    {
        this.c = c;
        var row = Ui.H(c, 4);
        for (var i = 0; i < 4; i++)
        {
            bars[i] = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(0, Ui.Dp(c, 6), 1) };
            row.AddView(bars[i]);
        }
        label = Ui.Small(c, "");
        View = Ui.V(c, 6, row, label);
        Update("");
    }

    public void Update(string pw)
    {
        var r = Strength.Evaluate(pw);
        var color = r.Score >= 3 ? Ui.Good(c) : r.Score == 2 ? Ui.StepTwoFactor(c) : r.Score == 1 ? Ui.Warn(c) : Ui.Error(c);
        var on = pw.Length == 0 ? 0 : Math.Max(1, r.Score);
        for (var i = 0; i < 4; i++) bars[i].Background = Ui.Round(c, i < on ? color : Ui.ContainerHigh(c), 3);
        label.Text = pw.Length == 0 ? " " : $"{T(r.Label)} · {T(Strength.CrackTime(r.Bits))}";
    }
}
