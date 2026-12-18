using Android.Content;
using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Google.Android.Material.BottomSheet;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// « Afficher en grand », comme sur Windows : un champ (mot de passe, code Wi-Fi, IBAN…) en très gros caractères,
/// numérotés, chiffres en bleu et symboles en rouge, pour le recopier sur un autre appareil (télé, console…).
/// Feuille plein écran, masquée des captures comme le reste de l'app sauf si elles sont autorisées.
/// </summary>
static class LargeType
{
    /// <summary>Champs qu'on peut afficher en grand : secrets ou courts, sans le code 2FA ni la clé privée.</summary>
    public static List<(string Key, string Label, string Value)> Fields(VaultItem it)
    {
        var list = new List<(string, string, string)>();
        foreach (var d in FieldDefs.For(it.Category))
            if (it.Field(d.Key) is { Length: > 0 and <= 64 } v && d.Key is not ("totp" or "privateKey" or "signin")) list.Add((d.Key, d.Label, v));
        foreach (var c in it.Custom.Where(c => c.Value.Length is > 0 and <= 64 && c.Label.Length > 0 && c.Type != "totp"))
            list.Add((c.Label, c.Label, c.Value));
        return list;
    }

    /// <summary>Choisit le champ (s'il y en a plusieurs) puis l'affiche.</summary>
    public static async Task OfferAsync(BaseActivity a, VaultItem it)
    {
        var fields = Fields(it);
        if (fields.Count == 0) return;
        // Le mot de passe d'abord : c'est presque toujours lui qu'on recopie.
        fields = [.. fields.OrderByDescending(f => f.Key == "password")];
        var i = fields.Count == 1 ? 0 : await Ui.ChoiceAsync(a, T("Afficher en grand"), fields.Select(f => f.Label).ToList());
        if (i < 0) return;
        App.Session?.LogAccess("large_type", it, fields[i].Key);
        Show(a, $"{it.Title} · {fields[i].Label}", fields[i].Value);
    }

    public static void Show(BaseActivity a, string title, string value)
    {
        var chars = value.EnumerateRunes().Select(r => r.ToString()).ToList();
        var width = a.Resources!.DisplayMetrics!.WidthPixels;
        var cell = Ui.Dp(a, 56);
        var gap = Ui.Dp(a, 6);
        var perRow = Math.Clamp((width - Ui.Dp(a, 32)) / (cell + gap), 4, 12);

        var grid = new GridLayout(a) { ColumnCount = Math.Min(perRow, Math.Max(chars.Count, 1)) };
        grid.ContentDescription = T("{0} caractères", chars.Count);
        for (var i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            var color = c.Length == 1 && char.IsDigit(c[0]) ? Ui.Primary(a) : c.Length == 1 && !char.IsLetter(c[0]) ? Ui.Error(a) : Ui.OnSurface(a);
            var glyph = new TextView(a) { Text = c == " " ? "␣" : c, Gravity = GravityFlags.Center };
            glyph.SetTextSize(Android.Util.ComplexUnitType.Sp, 34);
            glyph.SetTextColor(Ui.C(color));
            Ui.UseMono(glyph);
            glyph.Background = Ui.Round(a, i % 2 == 0 ? Ui.ContainerHigh(a) : Ui.Raised(a), 12);
            glyph.LayoutParameters = new LinearLayout.LayoutParams(cell, cell);
            var index = new TextView(a) { Text = (i + 1).ToString(Culture), Gravity = GravityFlags.Center };
            index.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
            index.SetTextColor(Ui.C(Ui.Muted(a)));
            var box = Ui.V(a, 2, glyph, index);
            box.SetGravity(GravityFlags.CenterHorizontal);
            var lp = new GridLayout.LayoutParams { Width = cell + gap, Height = ViewGroup.LayoutParams.WrapContent };
            lp.SetMargins(0, 0, 0, gap);
            box.LayoutParameters = lp;
            grid.AddView(box);
        }
        var center = new FrameLayout(a);
        center.AddView(grid, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.CenterHorizontal));

        var sheet = new BottomSheetDialog(a);
        var close = Ui.Button(a, T("Fermer"), ButtonKind.Tonal, 0, sheet.Dismiss);
        var head = Ui.V(a, 4, Ui.OneLine(Ui.Title(a, title)), Ui.Small(a, T("{0} caractères", chars.Count)));
        var col = Ui.V(a, 16, head, center, close);
        Ui.Pad(col, 16, 8, 16, 24);
        var scroll = new ScrollView(a);
        scroll.AddView(col);
        sheet.SetContentView(scroll);
        if (!App.Prefs.AllowScreenshots) sheet.Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
        sheet.Behavior.State = BottomSheetBehavior.StateExpanded;
        sheet.Behavior.SkipCollapsed = true;
        // Se ferme au verrouillage, comme la fenêtre de Windows.
        void Locked() => sheet.Dismiss();
        App.Locked += Locked;
        sheet.DismissEvent += (_, _) => App.Locked -= Locked;
        sheet.Show();
    }
}
