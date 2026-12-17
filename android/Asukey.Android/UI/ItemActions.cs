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

/// <summary>Recherche sans tenir compte des accents ni de la casse (comme Windows, Ui.Matches).</summary>
static class Search
{
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(ch));
        return b.ToString();
    }

    public static bool Matches(VaultItem it, string query)
    {
        if (query.Length == 0) return true;
        var q = Fold(query);
        return Fold(it.Title).Contains(q, StringComparison.Ordinal) || Fold(it.Field("username")).Contains(q, StringComparison.Ordinal)
            || Fold(it.Field("email")).Contains(q, StringComparison.Ordinal) || Fold(it.Field("url")).Contains(q, StringComparison.Ordinal)
            || it.Tags.Any(t => Fold(t).Contains(q, StringComparison.Ordinal)) || Fold(Ui.CategoryLabel(it.Category)).Contains(q, StringComparison.Ordinal)
            || it.Custom.Any(c => c.Type is "url" or "email" or "text" && Fold(c.Value).Contains(q, StringComparison.Ordinal));
    }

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

    /// <summary>Sur tablette (MainActivity large), ouvre la fiche dans le volet ; sinon activité plein écran.</summary>
    public static void OpenItem(Context c, string id)
    {
        if (c is MainActivity main && main.OpenItemDetail(id)) return;
        c.StartActivity(new Intent(c, typeof(ItemActivity)).PutExtra("id", id));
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
        if (it.Field("url") is { Length: > 0 } url) Add(T("Ouvrir le site"), Resource.Drawable.ms_open_in_new, () => Flows.OpenUrl(a, url), Watchtower.HostOf(url));
        if (s.CanEdit(it.VaultId) && it.DeletedAt == null)
        {
            Add(it.Fav ? T("Retirer des favoris") : T("Ajouter aux favoris"), it.Fav ? Resource.Drawable.ms_star_fill : Resource.Drawable.ms_star, () => s.SetFavorite(it.Id, !it.Fav));
            Add(T("Modifier"), Resource.Drawable.ms_edit, () => Edit(a, it.Id));
            Add(T("Mettre à la corbeille"), Resource.Drawable.ms_delete, () =>
            {
                s.Trash(it.Id);
                Ui.Snack(anchor, T("« {0} » mis à la corbeille", it.Title), T("Annuler"), () => App.Session?.Restore(it.Id));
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
