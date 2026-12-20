using Android.Views;
using Android.Widget;
using Google.Android.Material.CheckBox;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Démarrage personnalisé (0.4.15, Google Health 5.14) : à la création du coffre, une question « Qu'est-ce qui compte
/// pour toi ? » ; les trois premiers choix forment la carte « Pour bien commencer » en tête du coffre. Chaque étape
/// se coche toute seule quand elle est faite (pas de case à cocher à la main) ; la carte se masque.
/// </summary>
static class StartGuide
{
    public sealed record Goal(string Key, string Title, string Sub, int Icon, string Action, Func<Android.Content.Context, bool> Done, Action<MainActivity> Run);

    public static Goal[] All =>
    [
        new("import", T("Importer mes mots de passe"), T("Depuis un autre gestionnaire ou Chrome"), Resource.Drawable.ms_upload_file, T("Importer"),
            _ => (App.Session?.Items.Count(i => i.DeletedAt == null) ?? 0) >= 3, a => _ = Flows.ImportAsync(a)),
        new("fill", T("Remplir automatiquement"), T("Dans les apps et le navigateur"), Resource.Drawable.ms_keyboard, T("Activer"),
            c => Flows.IsAutofillService(c), a => Flows.OpenAutofillSettings(a)),
        new("totp", T("Ranger mes codes 2FA"), T("Les sites de ton coffre qui proposent un code"), Resource.Drawable.ms_schedule_fill, T("Voir"),
            _ => App.Session?.Items.Any(i => i.DeletedAt == null && (i.Field("totp").Length > 0 || i.Custom.Any(f => f.Type == "totp" && f.Value.Length > 0))) == true,
            a => a.ShowList("watch:twofa", T("2FA disponible"))),
        new("passkey", T("Passer aux clés d'accès"), T("Se connecter sans mot de passe"), Resource.Drawable.ms_passkey_fill, T("Voir"),
            _ => App.Session?.Items.Any(App.IsPasskeyItem) == true, a => a.ShowList("watch:passkey", T("Clés d'accès possibles"))),
        new("sync", T("Synchroniser mes appareils"), T("Avec mon propre cloud"), Resource.Drawable.ms_cloud_sync_fill, T("Connecter"),
            _ => App.Settings.Cloud != null, a => a.OpenSetting("sync", null)),
    ];

    /// <summary>Les étapes de la carte : les trois premiers choix, dans l'ordre de la liste.</summary>
    public static List<Goal> Chosen()
    {
        var keys = App.Prefs.StartGoals;
        if (keys == null || App.Prefs.StartDismissed) return [];
        return All.Where(g => keys.Contains(g.Key)).Take(3).ToList();
    }

    /// <summary>Résumé de l'état (pour savoir si la carte doit être redessinée).</summary>
    public static string? Signature(Android.Content.Context c)
    {
        var goals = Chosen();
        return goals.Count == 0 ? null : string.Join(",", goals.Select(g => g.Key + (g.Done(c) ? "+" : "-")));
    }

    /// <summary>Étape du démarrage : la question et ses cinq réponses (trois cochées d'office).</summary>
    public static View Question(BaseActivity a, HashSet<string> picked, Action changed)
    {
        var group = new Ui.Group(a);
        foreach (var g in All)
        {
            var key = g.Key;
            var box = new MaterialCheckBox(a) { Checked = picked.Contains(key), Clickable = false, Focusable = false, ImportantForAccessibility = ImportantForAccessibility.No };
            LinearLayout? row = null;
            row = Ui.Row(a, g.Title, g.Sub, g.Icon, box, () =>
            {
                if (!picked.Remove(key)) picked.Add(key);
                box.Checked = picked.Contains(key);
                row!.StateDescription = box.Checked ? T("Coché") : T("Non coché");
                changed();
            }, Ui.Primary(a), tintedIcon: true);
            row.StateDescription = box.Checked ? T("Coché") : T("Non coché");
            group.Add(row);
        }
        group.LayoutParameters = Ui.Lp();
        return group;
    }

    /// <summary>Carte « Pour bien commencer » du coffre.</summary>
    public static View Card(MainActivity a, Action dismissed)
    {
        var c = a;
        var goals = Chosen();
        var done = goals.Count(g => g.Done(c));
        var title = Ui.Title(c, done == goals.Count ? T("Tout est prêt") : T("Pour bien commencer"));
        title.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var count = Ui.Small(c, T("{0} sur {1}", done, goals.Count));
        var head = Ui.H(c, 8, title, count);
        head.SetGravity(GravityFlags.CenterVertical);

        var bar = new Google.Android.Material.ProgressIndicator.LinearProgressIndicator(c) { Max = goals.Count };
        bar.TrackCornerRadius = Ui.Dp(c, 3);
        bar.TrackThickness = Ui.Dp(c, 6);
        bar.SetProgressCompat(done, !Ui.ReduceMotion(c));

        var col = Ui.V(c, 10, head, bar);
        foreach (var g in goals)
        {
            var ok = g.Done(c);
            var label = Ui.Body(c, g.Title, muted: ok);
            if (ok) label.PaintFlags |= Android.Graphics.PaintFlags.StrikeThruText;
            label.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
            var mark = Ui.Icon(c, ok ? Resource.Drawable.ms_check : g.Icon, 22, ok ? Ui.Good(c) : Ui.Muted(c));
            View? action = null;
            if (!ok)
            {
                var goal = g;
                action = Ui.Button(c, g.Action, ButtonKind.Text, 0, () => goal.Run(a));
            }
            var row = Ui.H(c, 12, mark, label, action);
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetMinimumHeight(Ui.Dp(c, 48));
            row.ContentDescription = ok ? T("{0} : fait", g.Title) : g.Title;
            col.AddView(row);
        }
        var hide = Ui.Button(c, done == goals.Count ? T("Fermer") : T("Masquer"), ButtonKind.Text, 0, () =>
        {
            App.Prefs.StartDismissed = true;
            App.SavePrefs();
            dismissed();
        });
        hide.LayoutParameters = new LinearLayout.LayoutParams(Ui.Wrap, Ui.Wrap) { Gravity = GravityFlags.End };
        col.AddView(hide);
        var card = Ui.Card(c, Ui.Pad(col, 18, 14, 10, 6), Ui.Raised(c), 24);
        return Ui.Margins(card, c, 16, 0, 16, 8);
    }
}
