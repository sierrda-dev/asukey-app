using Android.Content;
using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Asukey.Core.Tools;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Card;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// « Nouvel élément » : recherche catalogue, puis catégories principales ; le reste derrière « Autres catégories »
/// (SSH, environnement, clés d'API… hors du parcours quotidien).
/// </summary>
static class NewItemSheet
{
    static readonly string[] Main = [Categories.Login, Categories.Card, Categories.Note, Categories.Identity, Categories.Wifi, Categories.Bank];
    static readonly string[] More = [Categories.Password, Categories.Document, Categories.ApiKey, Categories.SshKey, Categories.Environment];

    public static void Show(BaseActivity a)
    {
        var sheet = new BottomSheetDialog(a);
        var field = Ui.Field(a, T("Quel site ou service ?"), out var query, input: Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextVariationUri);
        field.StartIconDrawable = a.GetDrawable(Resource.Drawable.ms_search);
        field.SetBoxCornerRadii(Ui.Dp(a, 28), Ui.Dp(a, 28), Ui.Dp(a, 28), Ui.Dp(a, 28));
        var suggestions = new Ui.Group(a, Ui.ContainerHigh(a));
        suggestions.LayoutParameters = Ui.Lp();

        void Open(string category, string? title = null, string? url = null)
        {
            sheet.Dismiss();
            var i = new Intent(a, typeof(EditActivity)).PutExtra("category", category);
            if (title != null) i.PutExtra("title", title);
            if (url != null) i.PutExtra("url", url);
            a.StartActivity(i);
        }

        query.TextChanged += (_, _) =>
        {
            suggestions.RemoveAllViews();
            var q = query.Text?.Trim() ?? "";
            if (q.Length == 0) return;
            foreach (var e in ServiceCatalog.Search(q, 5))
            {
                var entry = e;
                var badges = string.Join(" · ", new[] { e.TwoFactor ? "2FA" : null, e.Passkey ? T("Clé d'accès") : null }.Where(x => x != null));
                suggestions.Add(Ui.Row(a, e.Name, badges.Length > 0 ? badges : Asukey.Core.Security.Watchtower.HostOf(e.Url), Ui.CategoryIcon(e.Category), null,
                    () => Open(entry.Category, entry.Name, entry.Url), Ui.CategoryColor(e.Category)));
            }
            if (ServiceCatalog.FromAddress(q) is null && q.Contains('.', StringComparison.Ordinal))
                suggestions.Add(Ui.Row(a, T("Identifiant pour {0}", q), null, Resource.Drawable.ms_language, null, () => Open(Categories.Login, ServiceCatalog.TitleFor(q), q)));
        };

        GridLayout GridFor(IEnumerable<string> cats)
        {
            var grid = new GridLayout(a) { ColumnCount = 3 };
            foreach (var cat in cats)
            {
                var k = cat;
                var color = Ui.CategoryColor(cat);
                var icon = Ui.TintedCircle(a, Ui.CategoryIcon(cat), color, 48, 26);
                var label = Ui.Small(a, Ui.CategoryLabel(cat), muted: false);
                label.Gravity = GravityFlags.CenterHorizontal;
                label.SetMaxLines(2);
                var tile = Ui.V(a, 10, icon, label);
                tile.SetGravity(GravityFlags.Center);
                Ui.Pad(tile, 8, 16, 8, 12);
                var card = new MaterialCardView(a, null, Resource.Attribute.materialCardViewFilledStyle) { Radius = Ui.Dp(a, 24), Clickable = true, Focusable = true, CardElevation = 0, StrokeWidth = 0 };
                card.SetCardBackgroundColor(Ui.C(Ui.ContainerHigh(a)));
                card.AddView(tile);
                card.Click += (_, _) => Open(k);
                var lp = new GridLayout.LayoutParams(GridLayout.InvokeSpec(GridLayout.Undefined, 1f), GridLayout.InvokeSpec(GridLayout.Undefined, 1f)) { Width = 0 };
                lp.SetMargins(Ui.Dp(a, 4), Ui.Dp(a, 4), Ui.Dp(a, 4), Ui.Dp(a, 4));
                grid.AddView(card, lp);
            }
            return grid;
        }

        var moreBox = Ui.V(a, 8);
        moreBox.Visibility = ViewStates.Gone;
        moreBox.AddView(GridFor(More));
        var moreBtn = Ui.Button(a, T("Autres catégories"), ButtonKind.Text, Resource.Drawable.ms_keyboard_arrow_down, () =>
        {
            var open = moreBox.Visibility != ViewStates.Visible;
            moreBox.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
        });

        var content = Ui.V(a, 12,
            Ui.Headline(a, T("Nouvel élément")),
            field, suggestions,
            Ui.Label(a, T("Catégories")),
            GridFor(Main),
            moreBtn, moreBox);
        Ui.Pad(content, 20, 8, 20, 24);
        var scroll = new ScrollView(a);
        scroll.AddView(content);
        sheet.SetContentView(scroll);
        sheet.Behavior.State = BottomSheetBehavior.StateExpanded;
        sheet.Show();
    }
}
