using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Google.Android.Material.BottomSheet;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Sentinelle › À regarder : feuille d'un élément signalé, pour agir sur place sans quitter la Sentinelle.
/// Identifiant et mot de passe (masqué, à afficher), copier, ouvrir le site, remplacer par un mot de passe généré
/// (adapté aux règles du site), ignorer l'alerte ; la fiche complète reste à un geste.
/// </summary>
static class WatchSheet
{
    public static void Show(MainActivity a, VaultItem it, string kind)
    {
        if (App.Session is not { } s) return;
        var sheet = new BottomSheetDialog(a);
        var col = Ui.V(a, 12);
        Ui.Pad(col, 20, 4, 20, 24);

        var head = Ui.H(a, 14, Ui.Avatar(a, it, 44), Ui.V(a, 2, Ui.Text(a, it.Title.Length > 0 ? it.Title : T("Sans titre"), Resource.Attribute.textAppearanceTitleLargeEmphasized),
            Ui.Small(a, Reason(kind))));
        head.SetGravity(GravityFlags.CenterVertical);
        col.AddView(head);

        Ui.Group? fields = new(a, Ui.ContainerHigh(a)) { LayoutParameters = Ui.Lp() };
        var user = it.Field("username");
        if (user.Length > 0)
            fields.Add(Ui.Row(a, user, T("Identifiant"), Resource.Drawable.ms_person,
                Ui.IconButton(a, Resource.Drawable.ms_content_copy, T("Copier l'identifiant"), () => ItemActions.Copy(col, it, T("Identifiant"), user, false))));

        var password = it.Field("password");
        if (password.Length > 0)
        {
            var shown = false;
            var value = Ui.Text(a, Mask(password), Resource.Attribute.textAppearanceTitleMedium);
            Ui.UseMono(value);
            var strength = Ui.Small(a, StrengthLine(password));
            var text = Ui.V(a, 2, value, strength);
            text.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
            var eye = Ui.IconButton(a, Resource.Drawable.ms_visibility, T("Afficher le mot de passe"));
            eye.Click += (_, _) =>
            {
                shown = !shown;
                value.Text = shown ? it.Field("password") : Mask(it.Field("password"));
                eye.SetIconResource(shown ? Resource.Drawable.ms_visibility_off : Resource.Drawable.ms_visibility);
                eye.ContentDescription = shown ? T("Masquer le mot de passe") : T("Afficher le mot de passe");
                if (shown) s.LogAccess("reveal", it, T("Mot de passe"));
            };
            var copy = Ui.IconButton(a, Resource.Drawable.ms_content_copy, T("Copier le mot de passe"),
                () => ItemActions.Copy(col, it, T("Mot de passe"), it.Field("password"), true));
            var row = Ui.H(a, 4, Ui.Icon(a, Resource.Drawable.ms_password, 24, Ui.Muted(a)), text, eye, copy);
            row.SetGravity(GravityFlags.CenterVertical);
            Ui.Pad(row, 16, 12, 8, 12);
            fields.Add(row);

            // Remplacer : on propose un mot de passe robuste, on l'enregistre seulement sur « Enregistrer ».
            if (s.CanEdit(it.VaultId) && kind is "breached" or "weak" or "reused" or "old")
            {
                var proposal = Ui.Text(a, "", Resource.Attribute.textAppearanceTitleMedium);
                Ui.UseMono(proposal);
                proposal.SetTextIsSelectable(true);
                var proposalStrength = Ui.Small(a, "");
                void Propose()
                {
                    var host = Watchtower.HostOf(it.Field("url"));
                    var rules = PasswordRules.For(host.Length > 0 ? host : null, null);
                    proposal.Text = rules != null ? PasswordRules.Generate(rules, App.Settings.Generator) : Generator.Generate(App.Settings.Generator);
                    proposalStrength.Text = StrengthLine(proposal.Text!);
                }
                var replace = Ui.V(a, 8,
                    Ui.Label(a, T("Nouveau mot de passe")), proposal, proposalStrength,
                    Ui.H(a, 8,
                        Ui.Button(a, T("Nouveau"), ButtonKind.Tonal, Resource.Drawable.ms_refresh, Propose),
                        Ui.Button(a, T("Copier"), ButtonKind.Tonal, Resource.Drawable.ms_content_copy, () => Security.SecureClipboard.Copy(col, T("Mot de passe"), proposal.Text ?? ""))),
                    Ui.Small(a, T("Change-le d'abord sur le site, puis enregistre-le ici.")),
                    Ui.Button(a, T("Enregistrer"), ButtonKind.Filled, Resource.Drawable.ms_check, () =>
                    {
                        if (App.Session is not { } now || now.Get(it.Id) is not { } live || string.IsNullOrEmpty(proposal.Text)) return;
                        var clone = live.Clone();
                        clone.Fields["password"] = proposal.Text!;
                        now.Upsert(clone);
                        App.InvalidateReport();
                        sheet.Dismiss();
                        Ui.Snack(a.Window!.DecorView.FindViewById(Android.Resource.Id.Content)!, T("Mot de passe remplacé."));
                    }));
                var replaceCard = Ui.Card(a, Ui.Pad(replace, 16, 16, 16, 16), Ui.ContainerHigh(a), 20);
                replaceCard.Visibility = ViewStates.Gone;
                var start = Ui.Button(a, T("Remplacer par un mot de passe robuste"), ButtonKind.Tonal, Resource.Drawable.ms_lock_reset);
                start.Click += (_, _) =>
                {
                    Propose();
                    start.Visibility = ViewStates.Gone;
                    if (!Ui.ReduceMotion(a)) AndroidX.Transitions.TransitionManager.BeginDelayedTransition(col);
                    replaceCard.Visibility = ViewStates.Visible;
                };
                col.AddView(fields);
                col.AddView(start);
                col.AddView(replaceCard);
                fields = null;
            }
        }
        if (fields != null) col.AddView(fields);

        var actions = Ui.H(a, 8);
        if (it.Field("url") is { Length: > 0 } url)
            actions.AddView(Ui.Button(a, T("Ouvrir le site"), ButtonKind.Text, Resource.Drawable.ms_open_in_new, () => Flows.OpenUrl(a, url)));
        actions.AddView(Ui.Fill(a));
        actions.AddView(Ui.Button(a, T("Fiche complète"), ButtonKind.Text, click: () => { sheet.Dismiss(); ItemActions.OpenItem(a, it.Id); }));
        col.AddView(actions);
        if (kind != "ignored")
            col.AddView(Ui.Button(a, T("Ignorer cette alerte"), ButtonKind.Text, Resource.Drawable.ms_visibility_off, () =>
            {
                if (App.Session is not { } now) return;
                now.SetAlertIgnored(it.Id, kind, true);
                App.InvalidateReport();
                sheet.Dismiss();
            }));

        var scroll = new AndroidX.Core.Widget.NestedScrollView(a);
        scroll.AddView(col);
        sheet.SetContentView(scroll);
        sheet.Behavior.State = BottomSheetBehavior.StateExpanded;
        sheet.Show();
    }

    static string Mask(string p) => new('•', Math.Min(Math.Max(p.Length, 8), 16));

    static string StrengthLine(string p)
    {
        var st = Strength.Evaluate(p);
        return $"{T(st.Label)} · {st.Bits} bits";
    }

    static string Reason(string kind) => kind switch
    {
        "breached" => T("Apparu dans une fuite de données connue"),
        "weak" => T("Facile à deviner"),
        "reused" => T("Un même mot de passe sur plusieurs sites"),
        "twofa" => T("Ces sites proposent un code à usage unique"),
        "passkey" => T("Connexion sans mot de passe sur ces sites"),
        "insecure" => T("Adresse en http:// sans chiffrement"),
        "old" => T("Pas changés depuis plus d'un an"),
        "expiring" => T("Cartes, documents et clés"),
        "duplicate" => T("Même site et même identifiant"),
        "ignored" => T("Tu les as écartées"),
        _ => "",
    };
}
