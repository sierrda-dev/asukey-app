using Android.App;
using Android.Content;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Service.Autofill;
using Android.Views.Autofill;
using Android.Widget;
using Android.Views.InputMethods;
using AndroidX.AutoFill.Inline;
using AndroidX.AutoFill.Inline.V1;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Droid.Autofill;

/// <summary>
/// Service de remplissage automatique d'Android (réglage Système › Mots de passe et comptes). Coffre ouvert : les
/// identifiants du site ou de l'app sont proposés directement, sous le champ et dans la barre du clavier. Coffre
/// verrouillé : une seule ligne « Déverrouiller asukey » qui ouvre le déverrouillage par-dessus l'app (empreinte ou
/// visage), puis la liste. Après l'envoi d'un formulaire, Android propose d'enregistrer le nouveau mot de passe.
/// Rien ne quitte le téléphone.
/// </summary>
[Service(Name = "dev.sierrda.asukey.AutofillService", Label = "asukey", Exported = true, Permission = "android.permission.BIND_AUTOFILL_SERVICE")]
[IntentFilter(["android.service.autofill.AutofillService"])]
[MetaData("android.autofill", Resource = "@xml/autofill_service")]
public sealed class AsukeyAutofillService : AutofillService
{
    public override void OnFillRequest(FillRequest request, CancellationSignal cancellationSignal, FillCallback callback)
    {
        try { callback.OnSuccess(Respond(this, request)); }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("asukey", "Remplissage : " + ex.GetType().Name);
            callback.OnSuccess(null);
        }
    }

    public override void OnSaveRequest(SaveRequest request, SaveCallback callback)
    {
        var contexts = request.FillContexts;
        if (contexts is not { Count: > 0 }) { callback.OnSuccess(); return; }
        var form = ParsedForm.Parse(contexts[^1].Structure);
        if (form.Password.Length == 0 || form.Package == PackageName) { callback.OnSuccess(); return; }
        // Jeton opaque : le mot de passe reste en mémoire process, pas dans les extras du PendingIntent.
        var i = AutofillActivity.SaveIntent(this, form);
        var pi = PendingIntent.GetActivity(this, NextCode(), i, PendingIntentFlags.CancelCurrent | PendingIntentFlags.Immutable)!;
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) callback.OnSuccess(pi.IntentSender!);
        else callback.OnSuccess();
    }

    static int code;
    internal static int NextCode() => Interlocked.Increment(ref code) & 0x7FFFFFFF;

    /// <summary>Réponse au formulaire : null quand il n'y a rien à proposer.</summary>
    static FillResponse? Respond(Context c, FillRequest request)
    {
        var contexts = request.FillContexts;
        if (contexts is not { Count: > 0 }) return null;
        var form = ParsedForm.Parse(contexts[^1].Structure);
        if (form.IsEmpty || form.Package == c.PackageName || form.Fields.All(f => f.Kind == FieldKind.Otp && App.Session == null)) return null;

        var specs = App.Prefs.InlineSuggestions ? request.InlineSuggestionsRequest : null;
        var inline = new InlineSlots(c, specs);
        var response = new FillResponse.Builder();
        var name = form.DisplayName(c);

        if (App.Session == null)
        {
            if (!App.HasVault) return null;
            var auth = Sender(c, AutofillActivity.FillIntent(c, AutofillActivity.ModeUnlock));
            var rv = Row(c, L10n.T("Déverrouiller asukey"), name, Resource.Drawable.ms_lock);
            SetAuthentication(response, form.Ids, auth, rv, inline.Next(c, L10n.T("Déverrouiller"), null, Resource.Drawable.ms_lock));
        }
        else
        {
            var datasets = Datasets(c, form, inline);
            if (datasets.Count == 0) return null; // carte ou identité demandée, aucune dans le coffre
            foreach (var ds in datasets) response.AddDataset(ds);
        }

        if (SaveInfoFor(form) is { } save) response.SetSaveInfo(save);
        return response.Build();
    }

    /// <summary>Lignes proposées, coffre ouvert : identifiants du site, puis « Rechercher dans asukey ».</summary>
    internal static List<Dataset> Datasets(Context c, ParsedForm form, InlineSlots inline)
    {
        if (form.Kind != FormKind.Login) return FillDatasets(c, form, inline);
        var list = new List<Dataset>();
        var items = AutofillMatch.Find(form);
        foreach (var it in items)
        {
            var user = AutofillMatch.UserOf(it);
            var rv = Row(c, it.Title, user.Length > 0 ? user : L10n.T("Identifiant"), Resource.Drawable.ms_key);
            var values = Values(form, it);
            if (values.Count == 0) continue;
            list.Add(Build(rv, inline.Next(c, user.Length > 0 ? user : it.Title, user.Length > 0 ? it.Title : null, Resource.Drawable.ms_key), values, null, it.Id));
        }

        // Aucun identifiant pour une page qui imite un site du coffre : alerte à la place des suggestions.
        if (items.Count == 0 && form.HasPassword && AutofillMatch.Lookalike(form) is { } hit)
        {
            var warn = Sender(c, AutofillActivity.FillIntent(c, AutofillActivity.ModeWarn, hit.Site));
            var rv = Row(c, L10n.T("Site trompeur ?"), string.Format(L10n.T("Cette page ressemble à {0}"), hit.Site), Resource.Drawable.ms_warning);
            list.Add(Build(rv, inline.Next(c, L10n.T("Site trompeur ?"), hit.Site, Resource.Drawable.ms_warning), Empty(form), warn, "warn"));
            return list;
        }

        // Toujours : chercher dans tout le coffre (et associer l'app au site choisi).
        var pick = Sender(c, AutofillActivity.FillIntent(c, AutofillActivity.ModePick));
        var search = Row(c, L10n.T("Rechercher dans asukey"), items.Count == 0 ? form.DisplayName(c) : null, Resource.Drawable.ms_search);
        list.Add(Build(search, inline.Next(c, L10n.T("asukey"), null, Resource.Drawable.ms_search, pinned: true), Empty(form), pick, "pick"));
        return list;
    }

    /// <summary>Valeurs à écrire dans les champs du formulaire pour cet identifiant.</summary>
    internal static List<(AutofillId Id, AutofillValue? Value)> Values(ParsedForm form, VaultItem it)
    {
        var r = new List<(AutofillId, AutofillValue?)>();
        var user = AutofillMatch.UserOf(it);
        var pw = it.Field("password");
        foreach (var f in form.Fields)
        {
            string? v = f.Kind switch
            {
                FieldKind.Username => user,
                FieldKind.Password => pw,
                FieldKind.NewPassword => null, // jamais l'ancien mot de passe dans « nouveau mot de passe »
                FieldKind.Otp => UI.Search.Totp(UI.Search.TotpSource(it))?.Code,
                _ => null,
            };
            if (!string.IsNullOrEmpty(v)) r.Add((f.Id, AutofillValue.ForText(v)));
        }
        return r;
    }

    /// <summary>
    /// Formulaire de paiement ou d'adresse : cartes ou identités du coffre, celle choisie par défaut dans le profil en
    /// tête, comme l'extension sur Windows. Pages web en https seulement (jamais une carte vers une page en clair).
    /// </summary>
    static List<Dataset> FillDatasets(Context c, ParsedForm form, InlineSlots inline)
    {
        var list = new List<Dataset>();
        if (App.Session is not { } s || (form.WebDomain != null && form.WebScheme != "https")) return list;
        var category = form.Kind == FormKind.Card ? Categories.Card : Categories.Identity;
        var icon = form.Kind == FormKind.Card ? Resource.Drawable.ms_credit_card : Resource.Drawable.ms_badge;
        var preferred = s.DefaultFill(category)?.Id;
        var items = s.Items.Where(i => i.IsActive && i.Category == category)
            .OrderByDescending(i => i.Id == preferred).ThenByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(10);
        foreach (var it in items)
        {
            var values = FillValues(form, it);
            if (values.Count == 0) continue;
            var sub = FormFill.Summary(it);
            list.Add(Build(Row(c, it.Title, sub, icon), inline.Next(c, it.Title, sub.Length > 0 ? sub : null, icon), values, null, it.Id));
        }
        return list;
    }

    /// <summary>Valeurs d'une carte ou d'une identité pour les champs reconnus du formulaire.</summary>
    internal static List<(AutofillId Id, AutofillValue? Value)> FillValues(ParsedForm form, VaultItem it)
    {
        var r = new List<(AutofillId, AutofillValue?)>();
        foreach (var f in form.Fields)
            if (f.Kind is FieldKind.Card or FieldKind.Identity && f.Slot != null && FormFill.Value(it, f.Slot, f.MaxLength) is { } v)
                r.Add((f.Id, AutofillValue.ForText(v)));
        return r;
    }

    static List<(AutofillId, AutofillValue?)> Empty(ParsedForm form) => [.. form.Fields.Select(f => (f.Id, (AutofillValue?)null))];

    /// <summary>Proposer l'enregistrement : formulaire avec mot de passe, sauf « Jamais pour ce site ».</summary>
    static SaveInfo? SaveInfoFor(ParsedForm form)
    {
        if (!form.HasPassword || App.Settings.AutofillNeverSave.Contains(form.NeverKey)) return null;
        var type = SaveDataType.Password | (form.Of(FieldKind.Username).Any() ? SaveDataType.Username : 0);
        var required = form.Fields.Where(f => f.Kind is FieldKind.Password or FieldKind.NewPassword).Select(f => f.Id).ToArray();
        var optional = form.Fields.Where(f => f.Kind == FieldKind.Username).Select(f => f.Id).ToArray();
        var b = new SaveInfo.Builder(type, required);
        if (optional.Length > 0) b.SetOptionalIds(optional);
        // Pages web : la page peut changer sans que l'app se ferme ; on enregistre quand les champs disparaissent.
        b.SetFlags(SaveFlags.SaveOnAllViewsInvisible);
        return b.Build();
    }

    internal static RemoteViews Row(Context c, string title, string? subtitle, int icon)
    {
        var rv = new RemoteViews(c.PackageName, Resource.Layout.autofill_item);
        rv.SetTextViewText(Resource.Id.autofill_title, title);
        rv.SetTextViewText(Resource.Id.autofill_subtitle, subtitle ?? "");
        rv.SetViewVisibility(Resource.Id.autofill_subtitle, string.IsNullOrEmpty(subtitle) ? Android.Views.ViewStates.Gone : Android.Views.ViewStates.Visible);
        rv.SetImageViewResource(Resource.Id.autofill_icon, icon);
        // Glyphe teinté sur pastille circulaire (Material 3, menu système / inline).
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            rv.SetColorStateList(Resource.Id.autofill_icon, "setImageTintList", Android.Content.Res.ColorStateList.ValueOf(new Android.Graphics.Color(unchecked((int)0xFF005AC1))));
        return rv;
    }

    internal static IntentSender Sender(Context c, Intent i)
        // Mutable : Android ajoute la structure du formulaire à l'intention avant de la lancer.
        => PendingIntent.GetActivity(c, NextCode(), i, OperatingSystem.IsAndroidVersionAtLeast(31)
            ? PendingIntentFlags.CancelCurrent | PendingIntentFlags.Mutable : PendingIntentFlags.CancelCurrent)!.IntentSender!;

    /// <summary>Ligne de suggestion, avec l'API de chaque version d'Android (Presentations depuis Android 13).</summary>
    internal static Dataset Build(RemoteViews rv, InlinePresentation? inline, List<(AutofillId Id, AutofillValue? Value)> values, IntentSender? auth, string? id)
    {
        Dataset.Builder b;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var p = new Presentations.Builder().SetMenuPresentation(rv);
            if (inline != null) p.SetInlinePresentation(inline);
            b = new Dataset.Builder(p.Build());
            foreach (var (fid, v) in values)
            {
                var f = new Field.Builder();
                if (v != null) f.SetValue(v);
                b.SetField(fid, f.Build());
            }
        }
        else
        {
            b = new Dataset.Builder();
            foreach (var (fid, v) in values)
                if (inline != null) b.SetValue(fid, v, rv, inline); else b.SetValue(fid, v, rv);
        }
        if (auth != null) b.SetAuthentication(auth);
        if (id != null) b.SetId(id);
        return b.Build();
    }

    static void SetAuthentication(FillResponse.Builder r, AutofillId[] ids, IntentSender auth, RemoteViews rv, InlinePresentation? inline)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var p = new Presentations.Builder().SetMenuPresentation(rv);
            if (inline != null) p.SetInlinePresentation(inline);
            r.SetAuthentication(ids, auth, p.Build());
        }
        else if (inline != null) r.SetAuthentication(ids, auth, rv, inline);
        else r.SetAuthentication(ids, auth, rv);
    }
}

/// <summary>Suggestions dans la barre du clavier (Android 11+), dans la limite et le style donnés par le clavier.</summary>
sealed class InlineSlots(Context c, InlineSuggestionsRequest? request)
{
    int used;
    readonly PendingIntent? attribution = request == null ? null
        : PendingIntent.GetActivity(c, 0x5A, new Intent(c, typeof(UI.UnlockActivity)), PendingIntentFlags.Immutable);

    public InlinePresentation? Next(Context ctx, string title, string? subtitle, int icon, bool pinned = false)
    {
        if (request == null || attribution == null) return null;
        var specs = request.InlinePresentationSpecs;
        if (specs is not { Count: > 0 } || used >= request.MaxSuggestionCount) return null;
        var spec = specs[Math.Min(used, specs.Count - 1)];
        if (!UiVersions.GetVersions(spec.Style)?.Contains("androidx.autofill.inline.ui.version:v1") == true) return null;
        used++;
        var b = InlineSuggestionUi.NewContentBuilder(attribution).SetTitle(title);
        if (!string.IsNullOrEmpty(subtitle)) b.SetSubtitle(subtitle);
        b.SetStartIcon(Icon.CreateWithResource(ctx, icon)!);
        b.SetContentDescription(subtitle is { Length: > 0 } ? $"{title}, {subtitle}" : title);
        var content = (InlineSuggestionUi.Content)b.Build();
        return new InlinePresentation(content.Slice!, spec, pinned);
    }
}
