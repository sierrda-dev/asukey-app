using Android.App;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using AndroidX.Core.Widget;
using Asukey.Core.Bridge;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Google.Android.Material.AppBar;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Chip;
using Google.Android.Material.TextField;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Création et modification d'un élément : champs de la catégorie, générateur (règles du site), alias e-mail,
/// champs personnalisés, tags, coffre. Confirmation avant d'abandonner une saisie, comme sur Windows (0.4.1).
/// </summary>
[Activity(Name = "dev.sierrda.asukey.EditActivity", Label = "", Theme = "@style/Theme.Asukey", WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class EditActivity : BaseActivity
{
    protected override bool SharedAxis => true;
    VaultItem item = null!;
    bool isNew;
    string snapshot = "";
    readonly Dictionary<string, TextInputEditText> inputs = [];
    readonly List<(CustomField Field, TextInputEditText Label, TextInputEditText Value, View Row)> customs = [];
    TextInputEditText titleEdit = null!, notesEdit = null!;
    LinearLayout body = null!, customBox = null!;
    ChipGroup tagGroup = null!;
    TextView vaultLabel = null!;
    string signIn = "";
    string? urlMatch;
    MaterialToolbar toolbar = null!;

    VaultSession S => App.Session!;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (!App.IsUnlocked) return;
        var s = S;
        if (Intent?.GetStringExtra("id") is { } id && s.Get(id) is { } existing) item = existing.Clone();
        else
        {
            isNew = true;
            var cat = Intent?.GetStringExtra("category") ?? Categories.Login;
            item = s.NewItem(cat);
            if (Intent?.GetStringExtra("title") is { } t) item.Title = t;
            if (Intent?.GetStringExtra("url") is { } u) item.Fields["url"] = u.Contains("://", StringComparison.Ordinal) ? u : "https://" + u;
            if (Intent?.GetStringExtra("username") is { } un) item.Fields["username"] = un;
            // Mot de passe : jamais via Intent extras (fuite ActivityManager) — handoff mémoire si besoin.
            if (EditHandoff.TakePassword() is { Length: > 0 } pw) item.Fields["password"] = pw;
        }
        signIn = item.Field("signin");
        urlMatch = item.UrlMatch;

        // Titre court + catégorie en sous-titre : « Nouvel élément · Identifiant » était coupé à côté d'Enregistrer.
        toolbar = new MaterialToolbar(this) { Title = isNew ? T("Nouvel élément") : T("Modifier"), Subtitle = Ui.CategoryLabel(item.Category) };
        toolbar.SetNavigationIcon(Resource.Drawable.ms_close);
        toolbar.NavigationContentDescription = T("Fermer");
        toolbar.NavigationClick += (_, _) => _ = CloseAsync();
        var save = Ui.Button(this, T("Enregistrer"), ButtonKind.Filled, 0, Save);
        var saveLp = new AndroidX.AppCompat.Widget.Toolbar.LayoutParams(Ui.Wrap, Ui.Wrap, (int)GravityFlags.End);
        saveLp.RightMargin = Ui.Dp(this, 12);
        toolbar.AddView(save, saveLp);

        body = Ui.V(this, 12);
        Ui.Pad(body, 16, 8, 16, 48);
        var scroll = new NestedScrollView(this);
        scroll.AddView(body);
        var root = Ui.V(this, 0, toolbar, scroll);
        scroll.LayoutParameters = Ui.Lp(Ui.Match, 0, 1);
        root.SetBackgroundColor(Ui.C(Ui.Page(this)));
        Ui.Insets(root, top: true, bottom: true, ime: true);
        SetContentView(root);

        BuildForm();
        snapshot = Snapshot();
        OnBack(() => _ = CloseAsync());
    }

    /* ---------- Formulaire ---------- */
    void BuildForm()
    {
        var c = this;
        var title = Ui.Field(c, T("Titre"), out titleEdit, item.Title);
        Ui.SetAppearance(titleEdit, Ui.ResId(c, Resource.Attribute.textAppearanceTitleLarge));
        body.AddView(title);

        // Coffre où l'élément est rangé.
        vaultLabel = Ui.Body(c, App.VaultName(item.VaultId));
        var vaultRow = Ui.Row(c, T("Coffre"), App.VaultName(item.VaultId), Resource.Drawable.ms_folder, Ui.Icon(c, Resource.Drawable.ms_arrow_drop_down), async () =>
        {
            if (await Flows.PickVaultAsync(c, item.VaultId) is { } v) { item.VaultId = v; RebuildVault(); }
        });
        var vg = new Ui.Group(c);
        vg.LayoutParameters = Ui.Lp();
        vg.Add(vaultRow);
        // Nouvel élément : on peut encore changer de catégorie (titre, site, remarques et tags sont repris), comme sur Windows.
        if (isNew)
            vg.Add(Ui.Row(c, T("Catégorie"), Ui.CategoryLabel(item.Category), Ui.CategoryIcon(item.Category), Ui.Icon(c, Resource.Drawable.ms_arrow_drop_down), () => _ = ChangeCategoryAsync()));
        body.AddView(vg);

        foreach (var d in FieldDefs.For(item.Category)) body.AddView(FieldFor(d));

        body.AddView(Ui.Label(c, T("Autres champs")));
        customBox = Ui.V(c, 12);
        body.AddView(customBox);
        foreach (var cf in item.Custom) AddCustom(cf);
        var addField = Ui.Button(c, T("Ajouter un champ"), ButtonKind.Tonal, Resource.Drawable.ms_add, () => _ = NewCustomAsync());
        addField.LayoutParameters = Ui.Lp(Ui.Wrap, Ui.Wrap);
        body.AddView(addField);

        body.AddView(Ui.Field(c, T("Notes"), out notesEdit, item.Notes, multiline: true));

        body.AddView(Ui.Label(c, T("Tags")));
        tagGroup = new ChipGroup(c);
        foreach (var t in item.Tags) AddTag(t);
        var tagField = Ui.Field(c, T("Ajouter un tag"), out var tagEdit, input: InputTypes.ClassText);
        tagEdit.ImeOptions = Android.Views.InputMethods.ImeAction.Done;
        tagEdit.EditorAction += (_, e) =>
        {
            var t = tagEdit.Text?.Trim() ?? "";
            if (t.Length > 0 && !CurrentTags().Contains(t, StringComparer.OrdinalIgnoreCase)) AddTag(t);
            tagEdit.Text = "";
            e.Handled = true;
        };
        body.AddView(tagGroup);
        body.AddView(tagField);
    }

    void RebuildVault()
    {
        if (body.GetChildAt(1) is Ui.Group g && g.GetChildAt(0) is LinearLayout row && row.GetChildAt(1) is LinearLayout text && text.ChildCount > 1 && text.GetChildAt(1) is TextView sub)
            sub.Text = App.VaultName(item.VaultId);
    }

    View FieldFor(FieldDef d)
    {
        var c = this;
        var value = item.Field(d.Key);
        TextInputLayout layout;
        TextInputEditText edit;
        switch (d.Kind)
        {
            case FieldKind.SignIn:
                {
                    // « Se connecte avec » : Google, Apple, Microsoft… (le compte n'a alors souvent pas de mot de passe).
                    var options = new List<string> { T("Mot de passe (aucun service)") };
                    options.AddRange(FieldDefs.SignInProviders);
                    var row = Ui.Row(c, d.Label, signIn.Length > 0 ? signIn : options[0], Resource.Drawable.ms_account_circle, Ui.Icon(c, Resource.Drawable.ms_arrow_drop_down), null);
                    row.Clickable = true;
                    row.Click += async (_, _) =>
                    {
                        var i = await Ui.ChoiceAsync(c, d.Label, options, Math.Max(0, options.IndexOf(signIn)));
                        if (i < 0) return;
                        signIn = i == 0 ? "" : options[i];
                        ((TextView)((LinearLayout)row.GetChildAt(1)!).GetChildAt(1)!).Text = signIn.Length > 0 ? signIn : options[0];
                    };
                    var g = new Ui.Group(c);
                    g.LayoutParameters = Ui.Lp();
                    g.Add(row);
                    return g;
                }
            case FieldKind.Generated:
                {
                    layout = Ui.Field(c, d.Label, out edit, value, secret: true);
                    var meter = new StrengthMeter(c);
                    meter.Update(value);
                    var e = edit;
                    e.TextChanged += (_, _) => meter.Update(e.Text ?? "");
                    layout.EndIconMode = TextInputLayout.EndIconCustom;
                    layout.EndIconDrawable = GetDrawable(Resource.Drawable.ms_casino);
                    layout.EndIconContentDescription = T("Générer un mot de passe");
                    layout.SetEndIconOnClickListener(new Click(() => GeneratorSheet(e)));
                    layout.StartIconDrawable = GetDrawable(Resource.Drawable.ms_visibility);
                    layout.StartIconContentDescription = T("Afficher");
                    var visible = false;
                    layout.SetStartIconOnClickListener(new Click(() =>
                    {
                        visible = !visible;
                        e.InputType = InputTypes.ClassText | (visible ? InputTypes.TextVariationVisiblePassword : InputTypes.TextVariationPassword);
                        Ui.UseMono(e);
                        layout.StartIconDrawable = GetDrawable(visible ? Resource.Drawable.ms_visibility_off : Resource.Drawable.ms_visibility);
                        e.SetSelection(e.Text?.Length ?? 0);
                    }));
                    inputs[d.Key] = edit;
                    return Ui.V(c, 6, layout, meter.View);
                }
            case FieldKind.Secret:
                layout = Ui.Field(c, d.Label, out edit, value, secret: true);
                if (d.Key == "number") edit.InputType = InputTypes.ClassNumber | InputTypes.NumberVariationPassword;
                break;
            case FieldKind.Url:
                layout = Ui.Field(c, d.Label, out edit, value, input: InputTypes.ClassText | InputTypes.TextVariationUri);
                if (d.Key == "url") MatchButton(layout, edit, () => urlMatch, m => urlMatch = m);
                break;
            case FieldKind.Email:
                {
                    layout = Ui.Field(c, d.Label, out edit, value, input: InputTypes.ClassText | InputTypes.TextVariationEmailAddress);
                    var e = edit;
                    layout.EndIconMode = TextInputLayout.EndIconCustom;
                    layout.EndIconDrawable = GetDrawable(Resource.Drawable.ms_alternate_email);
                    layout.EndIconContentDescription = T("Créer un alias e-mail");
                    layout.SetEndIconOnClickListener(new Click(async () =>
                    {
                        if (await Flows.CreateAliasAsync(c, Site()) is { } alias) e.Text = alias;
                    }));
                    break;
                }
            case FieldKind.Totp:
                {
                    layout = Ui.Field(c, d.Label, out edit, value, input: InputTypes.ClassText | InputTypes.TextFlagNoSuggestions | InputTypes.TextVariationVisiblePassword,
                        helper: T("Clé de configuration du site, ou lien otpauth://"));
                    Ui.UseMono(edit);
                    var totpEdit = edit;
                    layout.EndIconMode = TextInputLayout.EndIconCustom;
                    layout.EndIconDrawable = GetDrawable(Resource.Drawable.ms_qr_code_scanner);
                    layout.EndIconContentDescription = T("Scanner un QR 2FA");
                    layout.SetEndIconOnClickListener(new Click(() => TotpScan.Offer(c, text =>
                    {
                        totpEdit.Text = text;
                        layout.Error = null;
                    })));
                    break;
                }
            case FieldKind.Multiline:
                layout = Ui.Field(c, d.Label, out edit, value, multiline: true);
                break;
            default:
                layout = Ui.Field(c, d.Label, out edit, value, input: d.Key switch
                {
                    "phone" => InputTypes.ClassPhone,
                    "expiry" or "birthDate" or "idExpires" or "expires" => InputTypes.ClassDatetime | InputTypes.DatetimeVariationDate,
                    "username" or "ssid" or "bic" or "fingerprint" or "keyType" => InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
                    _ => InputTypes.ClassText | InputTypes.TextFlagCapSentences,
                });
                if (d.Key == "username")
                {
                    var e = edit;
                    layout.EndIconMode = TextInputLayout.EndIconCustom;
                    layout.EndIconDrawable = GetDrawable(Resource.Drawable.ms_casino);
                    layout.EndIconContentDescription = T("Générer un nom d'utilisateur");
                    layout.SetEndIconOnClickListener(new Click(async () =>
                    {
                        if (App.Settings.UsernameMode == "alias") { if (await Flows.CreateAliasAsync(c, Site()) is { } a) e.Text = a; }
                        else e.Text = UsernameGenerator.Generate(App.Settings.UsernameMode == "random" ? UsernameGenerator.RandomChars : UsernameGenerator.Words);
                    }));
                }
                break;
        }
        inputs[d.Key] = edit;
        return layout;
    }

    /* ---------- Reconnaissance du site (remplissage automatique) ---------- */

    /// <summary>
    /// Bouton « Comportement du remplissage automatique » au bout d'un champ d'adresse web : tout le site (par défaut),
    /// cet hôte précis seulement, ou jamais. Même réglage que sur Windows ; le remplissage Android le respectait déjà.
    /// </summary>
    void MatchButton(TextInputLayout layout, TextInputEditText edit, Func<string?> get, Action<string?> set)
    {
        layout.EndIconMode = TextInputLayout.EndIconCustom;
        layout.EndIconDrawable = GetDrawable(Resource.Drawable.ms_tune);
        layout.EndIconContentDescription = T("Comportement du remplissage automatique");
        void Explain() => layout.HelperText = MatchHelp(get(), edit.Text);
        Explain();
        edit.TextChanged += (_, _) => { if (get() != null) Explain(); };
        layout.SetEndIconOnClickListener(new Click(async () =>
        {
            string?[] modes = [null, AutofillRules.Host, AutofillRules.Never];
            var labels = new[] { T("Remplir n'importe où sur ce site web"), T("Remplir uniquement sur cet hôte précis"), T("Ne jamais remplir sur ce site web") };
            var i = await Ui.ChoiceAsync(this, T("Comportement du remplissage automatique"), labels, Array.IndexOf(modes, get()));
            if (i < 0) return;
            set(modes[i]);
            Explain();
        }));
    }

    /// <summary>Explication sous le champ, seulement quand le réglage n'est pas celui par défaut.</summary>
    static string? MatchHelp(string? mode, string? url)
    {
        var host = AutofillRules.Normalize(Watchtower.HostOf(url?.Trim() ?? ""));
        if (host.Length == 0) host = T("ce site");
        return mode switch
        {
            AutofillRules.Never => T("Cet élément ne sera jamais proposé sur ") + host + ".",
            AutofillRules.Host => T("Cet élément se remplira uniquement sur ") + host + ".",
            _ => null,
        };
    }

    /* ---------- Catégorie (nouvel élément) ---------- */
    async Task ChangeCategoryAsync()
    {
        var cats = Categories.All.ToList();
        var i = await Ui.ChoiceAsync(this, T("Changer de catégorie"), cats.Select(Ui.CategoryLabel).ToList(), cats.IndexOf(item.Category));
        if (i < 0 || cats[i] == item.Category) return;
        var old = Collect();
        var next = S.NewItem(cats[i]);
        next.VaultId = old.VaultId;
        next.Title = old.Title;
        next.Notes = old.Notes;
        next.Tags = old.Tags;
        next.Custom = [.. old.Custom.Where(cf => cf.Label.Length > 0 || cf.Value.Length > 0)];
        if (old.Field("url") is { Length: > 0 } url && FieldDefs.For(next.Category).Any(d => d.Key == "url")) { next.Fields["url"] = url; next.UrlMatch = old.UrlMatch; }
        item = next;
        signIn = "";
        urlMatch = item.UrlMatch;
        inputs.Clear();
        customs.Clear();
        body.RemoveAllViews();
        BuildForm();
        toolbar.Subtitle = Ui.CategoryLabel(item.Category);
    }

    string? Site() => inputs.TryGetValue("url", out var u) && Watchtower.HostOf(u.Text) is { Length: > 0 } h ? h : titleEdit.Text;

    sealed class Click(Action a) : Java.Lang.Object, View.IOnClickListener
    {
        public void OnClick(View? v) => a();
    }

    void GeneratorSheet(TextInputEditText target)
    {
        var sheet = new BottomSheetDialog(this);
        var host = inputs.TryGetValue("url", out var u) ? Watchtower.HostOf(u.Text) : null;
        var gen = new GeneratorView(this, string.IsNullOrEmpty(host) ? null : host, use: pw => { target.Text = pw; sheet.Dismiss(); });
        var col = Ui.V(this, 16, Ui.Headline(this, T("Générer un mot de passe")), gen.View);
        Ui.Pad(col, 20, 8, 20, 24);
        var scroll = new NestedScrollView(this);
        scroll.AddView(col);
        sheet.SetContentView(scroll);
        sheet.Behavior.State = BottomSheetBehavior.StateExpanded;
        sheet.Show();
    }

    /* ---------- Champs personnalisés ---------- */
    static readonly (string Type, string Label)[] CustomTypes =
        [("text", "Texte"), ("secret", "Secret"), ("url", "Adresse web"), ("email", "Adresse e-mail"), ("phone", "Téléphone"), ("date", "Date"), ("totp", "Code 2FA (TOTP)"), ("question", "Question de sécurité")];

    async Task NewCustomAsync()
    {
        var i = await Ui.ChoiceAsync(this, T("Type de champ"), CustomTypes.Select(t => T(t.Label)).ToList());
        if (i < 0) return;
        var type = CustomTypes[i].Type;
        // Question de sécurité : le libellé est la question elle-même, à saisir.
        AddCustom(new CustomField { Id = Enc.Id(), Type = type, Label = type == "question" ? "" : T(CustomTypes[i].Label) }, focus: type != "question");
    }

    void AddCustom(CustomField cf, bool focus = false)
    {
        var question = cf.Type == "question";
        var label = Ui.Field(this, question ? T("Question (ex. nom de ton premier animal)") : T("Nom du champ"), out var labelEdit, cf.Label);
        var value = Ui.Field(this, question ? T("Réponse") : T(CustomTypes.FirstOrDefault(t => t.Type == cf.Type).Label ?? "Valeur"), out var valueEdit,
            // Réponse générée : une vraie réponse se devine ou se trouve sur les réseaux sociaux (comme sur Windows).
            question && cf.Value.Length == 0 ? UsernameGenerator.SecurityAnswer() : cf.Value, secret: cf.Type is "secret",
            input: cf.Type switch
            {
                "url" => InputTypes.ClassText | InputTypes.TextVariationUri, "email" => InputTypes.ClassText | InputTypes.TextVariationEmailAddress,
                "phone" => InputTypes.ClassPhone, "date" => InputTypes.ClassDatetime | InputTypes.DatetimeVariationDate,
                "totp" => InputTypes.ClassText | InputTypes.TextFlagNoSuggestions | InputTypes.TextVariationVisiblePassword, _ => InputTypes.ClassText | InputTypes.TextFlagCapSentences,
            });
        if (question)
        {
            value.EndIconMode = TextInputLayout.EndIconCustom;
            value.EndIconDrawable = GetDrawable(Resource.Drawable.ms_casino);
            value.EndIconContentDescription = T("Générer une réponse");
            value.SetEndIconOnClickListener(new Click(() => valueEdit.Text = UsernameGenerator.SecurityAnswer()));
        }
        else if (cf.Type == "url") MatchButton(value, valueEdit, () => cf.Match, m => cf.Match = m);
        View row = null!;
        var remove = Ui.IconButton(this, Resource.Drawable.ms_delete, T("Retirer ce champ"), () =>
        {
            customBox.RemoveView(row);
            customs.RemoveAll(x => x.Row == row);
        });
        var fields = Ui.V(this, 8, label, value);
        fields.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        row = Ui.H(this, 4, fields, remove);
        customBox.AddView(row);
        customs.Add((cf, labelEdit, valueEdit, row));
        if (focus) valueEdit.RequestFocus();
    }

    /* ---------- Tags ---------- */
    void AddTag(string t)
    {
        var chip = new Chip(this, null, Resource.Attribute.chipStyle) { Text = t, CloseIconVisible = true };
        chip.SetOnCloseIconClickListener(new Click(() => tagGroup.RemoveView(chip)));
        tagGroup.AddView(chip);
    }

    List<string> CurrentTags() => Enumerable.Range(0, tagGroup.ChildCount).Select(i => ((Chip)tagGroup.GetChildAt(i)!).Text ?? "").Where(t => t.Length > 0).ToList();

    /* ---------- Enregistrement ---------- */
    VaultItem Collect()
    {
        var it = item.Clone();
        it.Title = titleEdit.Text?.Trim() ?? "";
        foreach (var (k, e) in inputs) it.Fields[k] = e.Text?.Trim() is { } v && k is not ("password" or "notes") ? v : e.Text ?? "";
        if (FieldDefs.For(it.Category).Any(d => d.Kind == FieldKind.SignIn)) it.Fields["signin"] = signIn;
        it.UrlMatch = it.Field("url").Length > 0 ? urlMatch : null;
        // Question de sécurité : enregistrée comme un secret, comme sur Windows.
        it.Custom = customs.Select(x => new CustomField { Id = x.Field.Id, Type = x.Field.Type == "question" ? "secret" : x.Field.Type, Match = x.Field.Match, Label = x.Label.Text?.Trim() ?? "", Value = x.Value.Text ?? "" }).ToList();
        it.Notes = notesEdit.Text ?? "";
        it.Tags = CurrentTags();
        if (it.Title.Length == 0 && it.Field("url") is { Length: > 0 } url) it.Title = ServiceCatalog.TitleFor(url);
        if (it.Field("url") is { Length: > 0 } u2 && !u2.Contains("://", StringComparison.Ordinal) && u2.Contains('.', StringComparison.Ordinal)) it.Fields["url"] = "https://" + u2;
        return it;
    }

    string Snapshot()
    {
        var it = Collect();
        it.Fields = it.Fields.Where(kv => kv.Value.Length > 0).OrderBy(kv => kv.Key).ToDictionary();
        return System.Text.Json.JsonSerializer.Serialize(new { it.Title, it.VaultId, it.Fields, it.Notes, it.Tags, Custom = it.Custom.Select(c => c.Label + "\u0001" + c.Value) });
    }

    void Save()
    {
        var it = Collect();
        foreach (var totp in new[] { it.Field("totp") }.Concat(it.Custom.Where(c => c.Type == "totp").Select(c => c.Value)).Where(t => t.Length > 0))
            if (Search.Totp(totp) == null)
            {
                if (inputs.TryGetValue("totp", out var te) && te.Parent?.Parent is TextInputLayout tl) tl.Error = T("Code 2FA invalide : colle la clé de configuration ou le lien otpauth://");
                else Ui.Snack(body, T("Code 2FA invalide"));
                return;
            }
        try
        {
            S.Upsert(it);
            snapshot = Snapshot();
            if (isNew) ItemActions.OpenItem(this, it.Id);
            Finish();
        }
        catch (VaultException e) { Ui.Snack(body, e.Message); }
    }

    /// <summary>Fermer : si quelque chose a été saisi, on demande avant de l'abandonner.</summary>
    async Task CloseAsync()
    {
        if (Snapshot() == snapshot) { Finish(); return; }
        var d = new Google.Android.Material.Dialog.MaterialAlertDialogBuilder(this)
            .SetTitle(isNew ? T("Abandonner ce nouvel élément ?") : T("Abandonner les modifications ?"))!
            .SetMessage(T("Ce que tu as saisi sera perdu."))!;
        var tcs = new TaskCompletionSource<int>();
        d.SetPositiveButton(T("Enregistrer"), (_, _) => tcs.TrySetResult(1));
        d.SetNegativeButton(T("Abandonner"), (_, _) => tcs.TrySetResult(2));
        d.SetNeutralButton(T("Continuer la saisie"), (_, _) => tcs.TrySetResult(0));
        d.Show();
        var r = await tcs.Task;
        if (r == 1) Save();
        else if (r == 2) Finish();
    }
}
