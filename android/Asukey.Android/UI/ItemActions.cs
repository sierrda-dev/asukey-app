using System.Globalization;
using System.Text;
using Android.Content;
using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Droid.Security;
using Google.Android.Material.BottomSheet;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>Recherche commune à toutes les apps (Asukey.Core.Model.ItemSearch, 0.4.2) et sous-titres des lignes.</summary>
static class Search
{
    static readonly ItemSearch Index = new(Ui.CategoryLabel);

    public static string Fold(string? s) => ItemSearch.Fold(s);

    public static bool Matches(VaultItem it, string query) => Index.Matches(it, query);

    /// <summary>Sous-titre d'une ligne : identifiant, adresse, site ou catégorie.</summary>
    public static string Subtitle(VaultItem it) => it.Category switch
    {
        "card" => it.Field("number") is { Length: >= 4 } n ? "•••• " + n[^4..].Replace(" ", "", StringComparison.Ordinal) : Ui.CategoryLabel(it.Category),
        "wifi" => it.Field("ssid") is { Length: > 0 } ssid ? ssid : Ui.CategoryLabel(it.Category),
        "identity" => string.Join(' ', it.Field("firstName"), it.Field("lastName")).Trim() is { Length: > 0 } nm ? nm : Ui.CategoryLabel(it.Category),
        "bank" => it.Field("bank") is { Length: > 0 } b ? b : Ui.CategoryLabel(it.Category),
        _ => it.Field("username") is { Length: > 0 } u ? u : it.Field("email") is { Length: > 0 } m ? m
            : Watchtower.HostOf(it.Field("url")) is { Length: > 0 } h ? h : it.Field("signin") is { Length: > 0 } si ? T("Avec {0}", si) : Ui.CategoryLabel(it.Category),
    };

    /// <summary>Code 2FA d'un élément (champ principal, sinon premier champ personnalisé TOTP).</summary>
    public static string TotpSource(VaultItem it) =>
        it.Field("totp") is { Length: > 0 } t ? t : it.Custom.FirstOrDefault(c => c.Type == "totp" && c.Value.Length > 0)?.Value ?? "";

    public static (string Code, int Left, int Period)? Totp(string raw)
    {
        if (raw.Length == 0) return null;
        try
        {
            var (code, left) = Asukey.Core.Security.Totp.Generate(raw);
            return (code, left, Asukey.Core.Security.Totp.Parse(raw).Period);
        }
        catch (Exception e) when (e is FormatException or ArgumentException) { return null; }
    }

    public static string Spaced(string code) => code.Length is 6 or 8 ? code[..(code.Length / 2)] + " " + code[(code.Length / 2)..] : code;
}

/// <summary>Actions rapides sur un élément (appui long dans la liste) et copies journalisées.</summary>
static class ItemActions
{
    public static void Copy(View anchor, VaultItem it, string label, string value, bool secret, string action = "copy")
    {
        SecureClipboard.Copy(anchor, label, value, secret);
        if (secret) App.Session?.LogAccess(action, it, label);
    }

    /// <summary>
    /// Ouvre la fiche dans le shell de <see cref="MainActivity"/> (volet tablette ou overlay téléphone,
    /// barre de navigation visible). Hors MainActivity : activité plein écran (autofill, etc.).
    /// </summary>
    public static void OpenItem(Context c, string id)
    {
        if (c is MainActivity main && main.OpenItemDetail(id)) return;
        c.StartActivity(new Intent(c, typeof(ItemActivity)).PutExtra("id", id));
    }

    /// <summary>Changement de mot de passe pas à pas (Sentinelle), depuis n'importe quel écran.</summary>
    public static void ChangePassword(Context c, string id)
    {
        if (c is MainActivity main) { main.ChangePassword(id); return; }
        c.StartActivity(new Intent(c, typeof(MainActivity)).PutExtra("change", id).AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop));
    }

    public static void Edit(Context c, string id) => c.StartActivity(new Intent(c, typeof(EditActivity)).PutExtra("id", id));

    public static void QuickSheet(BaseActivity a, VaultItem it)
    {
        var s = App.Session;
        if (s == null) return;
        var sheet = new BottomSheetDialog(a);
        var group = new Ui.Group(a, Ui.ContainerHigh(a));
        void Add(string title, int icon, Action act, string? sub = null) =>
            group.Add(Ui.Row(a, title, sub, icon, null, () => { sheet.Dismiss(); act(); }));

        var anchor = a.Window!.DecorView.FindViewById(Android.Resource.Id.Content)!;
        if (it.Field("username") is { Length: > 0 } user) Add(T("Copier l'identifiant"), Resource.Drawable.ms_person, () => Copy(anchor, it, T("Identifiant"), user, false), user);
        else if (it.Field("email") is { Length: > 0 } mail) Add(T("Copier l'adresse e-mail"), Resource.Drawable.ms_mail, () => Copy(anchor, it, T("Adresse e-mail"), mail, false), mail);
        if (it.Field("password") is { Length: > 0 } pw) Add(T("Copier le mot de passe"), Resource.Drawable.ms_password, () => Copy(anchor, it, T("Mot de passe"), pw, true));
        if (Search.Totp(Search.TotpSource(it)) is { } otp) Add(T("Copier le code 2FA"), Resource.Drawable.ms_schedule, () =>
        {
            if (Search.Totp(Search.TotpSource(it)) is { } now) Copy(anchor, it, T("Code 2FA"), now.Code, true);
        }, Search.Spaced(otp.Code));
        if (it.Category == "card" && it.Field("number") is { Length: > 0 } num) Add(T("Copier le numéro"), Resource.Drawable.ms_credit_card, () => Copy(anchor, it, T("Numéro"), num.Replace(" ", "", StringComparison.Ordinal), true));
        if (it.DeletedAt == null && LargeType.Fields(it).Count > 0) Add(T("Afficher en grand"), Resource.Drawable.ms_text_fields, () => _ = LargeType.OfferAsync(a, it));
        if (it.Field("url") is { Length: > 0 } url) Add(T("Ouvrir le site"), Resource.Drawable.ms_open_in_new, () => Flows.OpenUrl(a, url), Watchtower.HostOf(url));
        if (s.CanEdit(it.VaultId) && it.DeletedAt == null)
        {
            Add(it.Fav ? T("Retirer des favoris") : T("Ajouter aux favoris"), it.Fav ? Resource.Drawable.ms_star_fill : Resource.Drawable.ms_star, () => s.SetFavorite(it.Id, !it.Fav));
            Add(T("Modifier"), Resource.Drawable.ms_edit, () => Edit(a, it.Id));
            Add(T("Mettre à la corbeille"), Resource.Drawable.ms_delete, () =>
            {
                s.Trash(it.Id);
                Ui.Snack(anchor, T("« {0} » mis à la corbeille", it.Title), Asukey.Core.L10n.Strings.Undo, () => App.Session?.Restore(it.Id));
            });
        }

        var header = Ui.H(a, 16, Ui.Avatar(a, it, 48), Ui.V(a, 2, Ui.OneLine(Ui.Title(a, it.Title)), Ui.OneLine(Ui.Small(a, Search.Subtitle(it)))));
        Ui.Pad(header, 24, 8, 24, 16);
        group.LayoutParameters = Ui.Lp();
        Ui.Margins(group, a, 16, 0, 16, 24);
        var content = Ui.V(a, 0, header, group);
        sheet.SetContentView(content);
        sheet.Show();
    }
}
