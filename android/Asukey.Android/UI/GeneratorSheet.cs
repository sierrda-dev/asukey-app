using Android.Graphics;
using Android.Views;
using Android.Widget;
using Asukey.Core.Tools;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Button;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Feuille Material du générateur (remplace l'ancien onglet) : mot de passe, puis nom d'utilisateur / alias.
/// </summary>
static class GeneratorSheet
{
    public static void Show(BaseActivity a)
    {
        var sheet = new BottomSheetDialog(a);
        var gen = new GeneratorView(a);
        var userOut = Ui.Text(a, "", Resource.Attribute.textAppearanceTitleLarge);
        userOut.Typeface = Typeface.Monospace;
        userOut.SetTextIsSelectable(true);
        var modes = new MaterialButtonToggleGroup(a, null, Resource.Attribute.materialButtonToggleGroupStyle) { SingleSelection = true, SelectionRequired = true };
        foreach (var (id, label) in new[] { (1, T("Mots")), (2, T("Aléatoire")), (3, T("Alias e-mail")) })
            modes.AddView(new MaterialButton(a, null, Resource.Attribute.materialButtonOutlinedStyle) { Id = id, Text = label }, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        modes.Check(App.Settings.UsernameMode switch { "random" => 2, "alias" => 3, _ => 1 });
        async Task Make()
        {
            var mode = modes.CheckedButtonId switch { 2 => UsernameGenerator.RandomChars, 3 => UsernameGenerator.EmailAlias, _ => UsernameGenerator.Words };
            if (mode == UsernameGenerator.EmailAlias)
            {
                if (await Flows.CreateAliasAsync(a, null) is { } alias) userOut.Text = alias;
                return;
            }
            userOut.Text = UsernameGenerator.Generate(mode);
        }
        modes.ButtonChecked += (_, e) =>
        {
            if (!e.P2) return;
            App.Settings.UsernameMode = e.P1 switch { 2 => "random", 3 => "alias", _ => "words" };
            App.SaveSettings();
            if (e.P1 != 3) _ = Make(); else userOut.Text = "";
        };
        var regen = Ui.IconButton(a, Resource.Drawable.ms_refresh, T("Générer un autre"), () => _ = Make(), ButtonKind.Tonal);
        var copy = Ui.Button(a, T("Copier"), ButtonKind.Tonal, Resource.Drawable.ms_content_copy, () => Security.SecureClipboard.Copy(userOut, T("Nom d'utilisateur"), userOut.Text ?? "", false));
        var userCard = Ui.Card(a, Ui.Pad(Ui.V(a, 12, userOut, Ui.H(a, 8, regen, Ui.Fill(a), copy)), 20, 20, 16, 12));
        if (App.Settings.UsernameMode != "alias") _ = Make();

        var col = Ui.V(a, 16, Ui.Headline(a, T("Générateur")), gen.View, Ui.Space(a, 8), Ui.Title(a, T("Nom d'utilisateur")), userCard, modes,
            Ui.Button(a, T("Fermer"), ButtonKind.Text, click: () => sheet.Dismiss()));
        Ui.Pad(col, 20, 8, 20, 24);
        var scroll = new ScrollView(a);
        scroll.AddView(col);
        sheet.SetContentView(scroll);
        sheet.Behavior.State = BottomSheetBehavior.StateExpanded;
        sheet.Show();
    }
}
