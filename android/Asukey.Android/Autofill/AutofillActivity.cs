using Android.App;
using Android.App.Assist;
using Android.Content;
using Android.OS;
using Android.Service.Autofill;
using Android.Views;
using Android.Views.Autofill;
using Android.Widget;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Droid.Security;
using Asukey.Droid.UI;
using Google.Android.Material.TextField;

namespace Asukey.Droid.Autofill;

/// <summary>
/// Feuille du remplissage automatique : déverrouiller puis proposer les identifiants du site, chercher dans tout le
/// coffre, prévenir d'un site trompeur, ou enregistrer le mot de passe qu'on vient de saisir.
/// </summary>
[Activity(Theme = "@style/Theme.Asukey.Overlay", Exported = false, ExcludeFromRecents = true, NoHistory = false,
    TaskAffinity = "", WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class AutofillActivity : OverlayActivity
{
    internal const string ModeUnlock = "unlock", ModePick = "pick", ModeWarn = "warn", ModeSave = "save";

    ParsedForm form = new();
    string mode = ModePick;

    internal static Intent FillIntent(Context c, string mode, string? site = null)
        => new Intent(c, typeof(AutofillActivity)).PutExtra("mode", mode).PutExtra("site", site ?? "");

    /// <summary>Enregistrement : seul un jeton opaque voyage dans l'Intent (pas le mot de passe).</summary>
    internal static Intent SaveIntent(Context c, ParsedForm f)
    {
        var token = AutofillSaveStore.Put(new AutofillSaveStore.Entry(
            f.Username, f.Password, f.WebDomain, f.WebScheme, f.Package, f.IsSignUp));
        return new Intent(c, typeof(AutofillActivity)).PutExtra("mode", ModeSave).PutExtra("saveToken", token);
    }

    AutofillSaveStore.Entry? save;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        mode = Intent?.GetStringExtra("mode") ?? ModePick;
        if (mode == ModeSave)
        {
            save = AutofillSaveStore.Take(Intent!.GetIntExtra("saveToken", 0));
            if (save == null) { Cancel(); return; }
            form = new ParsedForm
            {
                WebDomain = save.Domain is { Length: > 0 } d ? d : null,
                WebScheme = save.Scheme.Length > 0 ? save.Scheme : "https",
                Package = save.Package,
            };
            RequireUnlock(ShowSave);
            return;
        }
        if (Structure() is not { } structure) { Cancel(); return; }
        form = ParsedForm.Parse(structure);
        RequireUnlock(mode switch
        {
            ModeUnlock => ReturnResponse,
            ModeWarn => ShowWarning,
            _ => () => ShowPicker(""),
        });
    }

    AssistStructure? Structure()
    {
        if (Intent is not { } i) return null;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            return i.GetParcelableExtra(AutofillManager.ExtraAssistStructure, Java.Lang.Class.FromType(typeof(AssistStructure))) as AssistStructure;
        return i.GetParcelableExtra(AutofillManager.ExtraAssistStructure) as AssistStructure;
    }

    /* ---------- Coffre déverrouillé depuis la ligne « Déverrouiller asukey » ---------- */

    void ReturnResponse()
    {
        var datasets = AsukeyAutofillService.Datasets(this, form, new InlineSlots(this, null));
        if (datasets.Count == 0) { Cancel(); return; } // carte ou identité demandée, aucune dans le coffre
        // Un seul identifiant pour ce site : rempli tout de suite, sans repasser par la liste.
        var matches = form.Kind == FormKind.Login ? AutofillMatch.Find(form) : [];
        if (matches.Count == 1 && AsukeyAutofillService.Values(form, matches[0]) is { Count: > 0 })
        {
            ReturnDataset(matches[0], askIfOther: false);
            return;
        }
        var r = new FillResponse.Builder();
        foreach (var ds in datasets) r.AddDataset(ds);
        Done(new Intent().PutExtra(AutofillManager.ExtraAuthenticationResult, r.Build()));
    }

    /* ---------- Rechercher dans asukey ---------- */

    void ShowPicker(string query)
    {
        var name = form.DisplayName(this);
        var col = Ui.V(this, 12);
        col.AddView(Header(Resource.Drawable.ms_key, L10n.T("Choisir un identifiant"), string.Format(L10n.T("Pour {0}"), name)));
        var field = Ui.Field(this, L10n.T("Rechercher"), out var edit, query);
        field.StartIconDrawable = GetDrawable(Resource.Drawable.ms_search);
        col.AddView(field);
        var list = Ui.V(this, 2);
        col.AddView(list);
        void Fill(string q)
        {
            list.RemoveAllViews();
            var s = App.Session!;
            var all = s.Items.Where(AutofillMatch.Usable);
            var shown = (q.Trim().Length == 0 ? AutofillMatch.Find(form).Concat(all.OrderByDescending(i => i.Fav).ThenByDescending(i => i.Updated)) : all.Where(i => Search.Matches(i, q)))
                .DistinctBy(i => i.Id).Take(40).ToList();
            if (shown.Count == 0)
            {
                var empty = Ui.V(this, 12);
                empty.SetGravity(GravityFlags.CenterHorizontal);
                empty.AddView(Ui.TintedCircle(this, Resource.Drawable.ms_search_fill, Ui.Primary(this), 56, 28));
                var title = Ui.Title(this, q.Trim().Length == 0 ? L10n.T("Aucune correspondance") : L10n.T("Aucun identifiant trouvé."));
                title.Gravity = GravityFlags.CenterHorizontal;
                empty.AddView(title);
                var sub = Ui.Small(this, q.Trim().Length == 0
                    ? L10n.T("Aucun identifiant pour ce site. Recherche dans tout le coffre.")
                    : L10n.T("Essaie un autre mot, ou efface la recherche."));
                sub.Gravity = GravityFlags.CenterHorizontal;
                empty.AddView(sub);
                if (q.Trim().Length > 0)
                    empty.AddView(Ui.Button(this, L10n.T("Effacer la recherche"), ButtonKind.Filled, Resource.Drawable.ms_close, () => { edit.Text = ""; }));
                else
                    empty.AddView(Ui.Button(this, L10n.T("Rechercher"), ButtonKind.Filled, Resource.Drawable.ms_search, () => edit.RequestFocus()));
                list.AddView(Ui.Pad(empty, 16, 16, 16, 8));
                return;
            }
            foreach (var it in shown)
            {
                var user = AutofillMatch.UserOf(it);
                var row = Ui.Row(this, it.Title, user.Length > 0 ? user : Watchtower.HostOf(it.Field("url")), leading: Ui.Avatar(this, it, 40),
                    click: () => ReturnDataset(it, askIfOther: true));
                row.Background = Ui.Pressable(this, Ui.Round(this, Ui.Attr(this, Resource.Attribute.colorSurfaceContainerHighest), 16));
                list.AddView(row);
            }
        }
        edit.TextChanged += (_, _) => Fill(edit.Text ?? "");
        Fill(query);
        col.AddView(Ui.Button(this, L10n.T("Annuler"), ButtonKind.Text, click: Cancel));
        Show(col);
    }

    async void ReturnDataset(VaultItem it, bool askIfOther)
    {
        // Identifiant d'un autre site choisi pour une page web : on demande confirmation (risque d'hameçonnage).
        if (askIfOther && form.Origin is { } origin && !BridgeServer.Matches(it, origin))
        {
            var ok = await Ui.ConfirmAsync(this, L10n.T("Remplir sur un autre site ?"),
                string.Format(L10n.T("« {0} » est enregistré pour {1}, pas pour {2}. Ne continue que si tu es sûr de la page."),
                    it.Title, Watchtower.HostOf(it.Field("url")) is { Length: > 0 } h ? h : L10n.T("aucun site"), form.DisplayName(this)),
                L10n.T("Remplir quand même"), destructive: true);
            if (!ok) return;
        }
        var values = AsukeyAutofillService.Values(form, it);
        if (values.Count == 0) { Ui.Snack(Window!.DecorView, L10n.T("Cet identifiant n'a ni nom d'utilisateur ni mot de passe.")); return; }
        AutofillMatch.Learn(form, it);
        // Code à usage unique sans champ prévu dans le formulaire : copié pour l'étape suivante.
        if (!form.Of(FieldKind.Otp).Any() && Search.Totp(Search.TotpSource(it)) is { } code)
        {
            SecureClipboard.Copy(Window!.DecorView, L10n.T("Code à usage unique"), code.Code);
            Toast.MakeText(this, L10n.T("Code à usage unique copié"), ToastLength.Short)!.Show();
        }
        App.Session?.LogAccess("autofill", it, form.DisplayName(this));
        var user = AutofillMatch.UserOf(it);
        var rv = AsukeyAutofillService.Row(this, it.Title, user, Resource.Drawable.ms_key);
        var ds = AsukeyAutofillService.Build(rv, null, values, null, it.Id);
        Done(new Intent().PutExtra(AutofillManager.ExtraAuthenticationResult, ds));
    }

    /* ---------- Site trompeur ---------- */

    void ShowWarning()
    {
        var site = Intent?.GetStringExtra("site") ?? "";
        var page = form.DisplayName(this);
        var col = Ui.V(this, 16);
        col.AddView(Header(Resource.Drawable.ms_warning, L10n.T("Site trompeur ?"),
            string.Format(L10n.T("Cette page ({0}) ressemble à {1}, enregistré dans ton coffre, mais ce n'est pas la même adresse. Les faux sites imitent les vrais pour voler les mots de passe."), page, site),
            Ui.Error(this)));
        col.AddView(Ui.Button(this, L10n.T("Ne rien remplir"), ButtonKind.Filled, click: Cancel));
        col.AddView(Ui.Button(this, L10n.T("C'est bien le bon site"), ButtonKind.Text, click: () =>
        {
            if (form.WebDomain is { } d)
            {
                var trusted = AutofillRules.SiteOf(d);
                if (!App.Prefs.TrustedLookalikes.Contains(trusted)) { App.Prefs.TrustedLookalikes.Add(trusted); App.SavePrefs(); }
            }
            ShowPicker("");
        }));
        Show(col);
    }

    /* ---------- Enregistrer après l'envoi d'un formulaire ---------- */

    void ShowSave()
    {
        var s = App.Session!;
        var user = save?.User ?? "";
        var pw = save?.Password ?? "";
        if (pw.Length == 0) { Cancel(); return; }
        var name = form.DisplayName(this);
        var cands = AutofillMatch.Find(form);
        if (cands.Any(i => i.Field("password") == pw)) { Cancel(); return; } // déjà enregistré
        var same = cands.FirstOrDefault(i => user.Length > 0 && (i.Field("username") == user || i.Field("email") == user))
            ?? (user.Length == 0 && cands.Count == 1 ? cands[0] : null);
        if (same != null && !s.CanEdit(same.VaultId)) same = null;

        var col = Ui.V(this, 16);
        if (same != null)
        {
            col.AddView(Header(Resource.Drawable.ms_key, L10n.T("Mettre à jour le mot de passe ?"), string.Format(L10n.T("{0} · {1}"), same.Title, user.Length > 0 ? user : name)));
            col.AddView(Ui.Button(this, L10n.T("Mettre à jour"), ButtonKind.Filled, click: () =>
            {
                var it = same.Clone();
                it.Fields["password"] = pw;
                s.Upsert(it);
                Saved(string.Format(L10n.T("Mot de passe mis à jour : {0}"), it.Title));
            }));
            col.AddView(Ui.Button(this, L10n.T("Enregistrer comme nouvel identifiant"), ButtonKind.Text, click: () => { same = null; ShowNew(col, name, user, pw); }));
        }
        else ShowNew(col, name, user, pw);
        col.AddView(Ui.H(this, 8,
            Ui.Button(this, L10n.T("Jamais pour ce site"), ButtonKind.Text, click: () =>
            {
                var list = App.Settings.AutofillNeverSave;
                if (!list.Contains(form.NeverKey)) { list.Add(form.NeverKey); if (list.Count > 500) list.RemoveRange(0, list.Count - 500); App.SaveSettings(); }
                Cancel();
            }),
            Ui.Fill(this),
            Ui.Button(this, L10n.T("Pas maintenant"), ButtonKind.Text, click: Cancel)));
        Show(col);
    }

    void ShowNew(LinearLayout col, string name, string user, string pw)
    {
        col.RemoveAllViews();
        col.AddView(Header(Resource.Drawable.ms_key, L10n.T("Enregistrer dans asukey ?"), user.Length > 0 ? $"{user} · {name}" : name));
        col.AddView(Ui.Field(this, L10n.T("Titre"), out var title, SuggestTitle(name)));
        col.AddView(Ui.Button(this, L10n.T("Enregistrer"), ButtonKind.Filled, click: () =>
        {
            var s = App.Session!;
            var it = s.NewItem(Categories.Login);
            it.Title = (title.Text ?? "").Trim() is { Length: > 0 } t ? t : name;
            if (user.Length > 0) it.Fields[user.Contains('@', StringComparison.Ordinal) && !user.Contains(' ', StringComparison.Ordinal) ? "email" : "username"] = user;
            it.Fields["password"] = pw;
            if (form.Origin is { } o) it.Fields["url"] = new Uri(o).GetLeftPart(UriPartial.Authority);
            s.Upsert(it);
            AutofillMatch.Learn(form, it);
            Saved(string.Format(L10n.T("Identifiant enregistré : {0}"), it.Title));
        }));
    }

    static string SuggestTitle(string name)
    {
        // « compte.exemple.fr » → « Exemple » ; le nom d'une app reste tel quel.
        if (!name.Contains('.', StringComparison.Ordinal) || name.Contains(' ', StringComparison.Ordinal)) return name;
        var label = AutofillRules.SiteOf(name).Split('.')[0];
        return label.Length > 0 ? char.ToUpperInvariant(label[0]) + label[1..] : name;
    }

    void Saved(string message)
    {
        Toast.MakeText(this, message, ToastLength.Short)!.Show();
        Done(null);
    }
}
