using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Droid.Security;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Changer un mot de passe pas à pas (même parcours que Windows 0.4.4) : copier le nouveau, le changer sur le site,
/// confirmer. L'ancien reste dans la fiche jusqu'à la confirmation, et le nouveau est enregistré à côté dès qu'il est copié
/// (<see cref="VaultItem.Pending"/>) : on peut quitter l'app, la laisser se verrouiller, et reprendre plus tard.
/// </summary>
sealed partial class WatchtowerPage
{
    List<RepairStep>? repairQueue;
    int repairIndex, repairFixed;
    string proposed = "";
    /// <summary>Site ouvert pendant ce passage : l'étape en cours devient « Confirme ici ».</summary>
    bool siteOpened;
    /// <summary>Élément demandé par la personne (fiche, feuille d'alerte) : proposé même s'il n'est plus en alerte.</summary>
    string? forcedRepair;

    void StartRepair()
    {
        if (App.Session is not { } s || App.Report() is not { } r) return;
        var queue = Watchtower.RepairQueue(r, s.Get, s.CanEdit);
        if (queue.Count == 0)
        {
            Ui.Snack(View, T("Aucun mot de passe compromis, réutilisé ou faible."));
            return;
        }
        Begin(queue, null);
    }

    /// <summary>Commence par un élément précis, puis propose les autres.</summary>
    public void StartRepairFor(string id)
    {
        if (App.Session is not { } s || App.Report() is not { } r || s.Get(id) is not { } it || !s.CanEdit(it.VaultId)) return;
        var queue = Watchtower.RepairQueue(r, s.Get, s.CanEdit);
        var at = queue.FindIndex(q => q.Id == id);
        var step = at >= 0 ? queue[at] : new RepairStep(id, r.Old.Contains(id) ? "old" : "");
        if (at >= 0) queue.RemoveAt(at);
        queue.Insert(0, step);
        Begin(queue, id);
    }

    void Begin(List<RepairStep> queue, string? forced)
    {
        repairQueue = queue;
        repairIndex = 0;
        repairFixed = 0;
        forcedRepair = forced;
        proposed = "";
        BuildRepair();
        scroll.ScrollTo(0, 0);
    }

    /// <summary>Retour système : quitte le parcours (un changement commencé reste enregistré).</summary>
    public bool HandleBack()
    {
        if (repairQueue == null) return false;
        StopRepair();
        return true;
    }

    void StopRepair()
    {
        var changed = repairFixed;
        repairQueue = null;
        repairIndex = repairFixed = 0;
        forcedRepair = null;
        proposed = "";
        Refresh();
        scroll.ScrollTo(0, 0);
        if (changed > 0) Ui.Snack(View, ChangedText(changed));
    }

    static string ChangedText(int n) => n switch
    {
        0 => T("Aucun mot de passe n'a été changé."),
        1 => T("1 mot de passe changé."),
        _ => T("{0} mots de passe changés.", n),
    };

    void NextStep()
    {
        repairIndex++;
        forcedRepair = null;
        proposed = "";
    }

    /// <summary>Saute les éléments déjà réglés (ex. un jumeau réutilisé changé juste avant) et prépare le suivant.</summary>
    void AdvanceRepair()
    {
        if (repairQueue == null || App.Session is not { } s) return;
        WatchtowerReport? live = null;
        while (repairIndex < repairQueue.Count)
        {
            var id = repairQueue[repairIndex].Id;
            if (s.Get(id) is { DeletedAt: null } it
                && (id == forcedRepair || it.Pending != null
                    || Watchtower.StillNeedsRepair(live ??= Watchtower.Analyse(s.Items.Where(x => x.IsActive), App.Breaches), id)))
            {
                if (proposed.Length > 0) return;
                siteOpened = it.Pending != null; // repris : on ne sait pas si le site a été changé, on demande de confirmer
                if (it.Pending != null) proposed = it.Pending.V;
                else Propose(it);
                return;
            }
            NextStep();
        }
    }

    void Propose(VaultItem it)
    {
        var host = Watchtower.HostOf(it.Field("url"));
        var rules = PasswordRules.For(host.Length > 0 ? host : null, null);
        proposed = rules != null ? PasswordRules.Generate(rules, App.Settings.Generator) : Generator.Generate(App.Settings.Generator);
    }

    static string Why(VaultItem it, string kind, IEnumerable<VaultItem> items)
    {
        switch (kind)
        {
            case "breached": return T("Ce mot de passe est apparu dans une fuite de données. Change-le avant les autres.");
            case "reused":
                var same = Watchtower.SamePassword(items, it);
                return same.Count switch
                {
                    0 => T("Ce mot de passe a servi sur plusieurs sites. Donne à celui-ci le sien."),
                    1 => T("{0} utilise le même mot de passe. Si l'un des deux fuit, l'autre tombe aussi.", same[0].Title),
                    _ => T("{0} et {1} autre(s) utilisent le même mot de passe. Si l'un fuit, tous tombent.", same[0].Title, same.Count - 1),
                };
            case "weak": return T("Ce mot de passe est facile à deviner.");
            case "old": return T("Ce mot de passe n'a pas changé depuis plus d'un an.");
            default: return T("Donne un nouveau mot de passe à ce compte.");
        }
    }

    void BuildRepair()
    {
        if (repairQueue == null || App.Session is not { } s) { repairQueue = null; return; }
        AdvanceRepair();
        col.RemoveAllViews();
        if (repairIndex >= repairQueue.Count) { BuildRepairDone(); return; }

        var c = a;
        var step = repairQueue[repairIndex];
        var it = s.Get(step.Id)!;
        var hasSite = ChangePasswordPage.CanOpen(it.Field("url"));
        var copied = it.Pending?.V == proposed;
        var stage = !copied ? 1 : hasSite && !siteOpened ? 2 : 3;

        /* ---------- Retour · reste ---------- */
        var left = repairQueue.Count - repairIndex;
        var head = Ui.H(c, 8,
            Ui.Button(c, T("Sentinelle"), ButtonKind.Text, Resource.Drawable.ms_arrow_back, StopRepair),
            Ui.Fill(c),
            Ui.Small(c, left == 1 ? T("Le dernier") : T("Encore {0}", left)));
        head.SetGravity(GravityFlags.CenterVertical);
        col.AddView(Ui.Pad(head, 8, 0, 24, 0));

        /* ---------- Compte et raison ---------- */
        var sub = Search.Subtitle(it);
        var names = Ui.V(c, 2, Ui.Text(c, it.Title.Length > 0 ? it.Title : T("Sans titre"), Resource.Attribute.textAppearanceHeadlineSmallEmphasized),
            sub.Length > 0 ? Ui.Small(c, sub) : null);
        names.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var account = Ui.H(c, 14, Ui.Avatar(c, it, 48), names);
        account.SetGravity(GravityFlags.CenterVertical);
        col.AddView(Ui.Pad(Ui.V(c, 12, account, Ui.Body(c, Why(it, step.Kind, s.Items))), 24, 8, 24, 0));

        /* ---------- 1. Copier ---------- */
        var preview = Ui.Text(c, "", Resource.Attribute.textAppearanceTitleMedium);
        preview.TextFormatted = Colored(proposed);
        Ui.UseMono(preview);
        preview.SetTextIsSelectable(true);
        preview.ContentDescription = $"{T("Nouveau mot de passe")} : {proposed}";
        var box = new FrameLayout(c) { Background = Ui.Round(c, Ui.ContainerHigh(c), 16), LayoutParameters = Ui.Lp() };
        box.AddView(preview);
        Ui.Pad(box, 16, 14, 16, 14);
        var actions1 = Ui.V(c, 0, Full(Ui.Button(c, copied ? T("Copier à nouveau") : T("Copier"), stage == 1 ? ButtonKind.Filled : ButtonKind.Tonal,
            Resource.Drawable.ms_content_copy, () => { if (KeepProposed(it)) BuildRepair(); })));
        if (stage < 3) actions1.AddView(Full(Ui.Button(c, T("En proposer un autre"), ButtonKind.Text, Resource.Drawable.ms_refresh, () => { Propose(it); BuildRepair(); })));

        /* ---------- 2. Changer sur le site ---------- */
        var actions2 = Ui.V(c, 0);
        if (hasSite)
            actions2.AddView(Full(Ui.Button(c, T("Ouvrir le site"), stage == 2 ? ButtonKind.Filled : ButtonKind.Tonal, Resource.Drawable.ms_open_in_new, () => _ = OpenSiteAsync(it))));
        actions2.AddView(Full(Ui.Button(c, T("Copier l'ancien"), ButtonKind.Text, Resource.Drawable.ms_content_copy,
            () => ItemActions.Copy(View, it, T("Ancien mot de passe"), it.Field("password"), true))));

        /* ---------- 3. Confirmer ---------- */
        var confirm = Full(Ui.Button(c, hasSite ? T("C'est changé sur le site") : T("C'est changé"), stage == 3 ? ButtonKind.Filled : ButtonKind.Tonal, Resource.Drawable.ms_check, () => Confirm(it)));
        confirm.Enabled = copied; // on n'enregistre que ce qui a été copié
        var actions3 = Ui.V(c, 0, confirm);
        if (it.Pending != null) actions3.AddView(Full(Ui.Button(c, T("Je ne l'ai pas changé"), ButtonKind.Text, 0, () => Abandon(it))));

        // Seule l'étape en cours (et l'étape 1, pour recopier) montre ses explications : sur un téléphone, tout tient sans défiler.
        AddStep(1, stage, T("Copie le nouveau mot de passe"), box, actions1);
        AddStep(2, stage, hasSite ? T("Change-le sur le site") : T("Change-le là où il sert"),
            Ui.Small(c, hasSite ? T("asukey ouvre la page de changement. Le site te demandera sans doute l'ancien.")
                : T("Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site.")), actions2);
        AddStep(3, stage, T("Confirme ici"),
            Ui.Small(c, T("Jusque-là, ta fiche garde l'ancien mot de passe : tu ne peux pas te retrouver bloqué dehors.")), actions3);

        var links = Ui.H(c, 0, Ui.Button(c, T("Plus tard"), ButtonKind.Text, 0, () => { NextStep(); BuildRepair(); scroll.ScrollTo(0, 0); }), Ui.Fill(c));
        if (step.Kind.Length > 0) links.AddView(Ui.Button(c, T("Ignorer cette alerte"), ButtonKind.Text, 0, () => Ignore(it, step.Kind)));
        col.AddView(Ui.Pad(links, 12, 4, 12, 0));
    }

    static T2 Full<T2>(T2 v) where T2 : View { v.LayoutParameters = Ui.Lp(); return v; }

    /// <summary>Chiffres en bleu, symboles en rouge : plus facile à relire et à recopier à la main.</summary>
    SpannableString Colored(string password)
    {
        var text = new SpannableString(password);
        for (var i = 0; i < password.Length; i++)
        {
            if (char.IsLetter(password[i])) continue;
            text.SetSpan(new ForegroundColorSpan(new Android.Graphics.Color(char.IsAsciiDigit(password[i]) ? Ui.Primary(a) : Ui.Error(a))), i, i + 1, SpanTypes.ExclusiveExclusive);
        }
        return text;
    }

    /// <summary>Une étape : pastille numérotée (pleine en cours, coche verte une fois faite), titre, contenu.</summary>
    void AddStep(int n, int stage, string title, View body, View actions)
    {
        var c = a;
        var done = n < stage; var now = n == stage;
        View mark;
        if (done) mark = Ui.TintedCircle(c, Resource.Drawable.ms_check, Ui.Good(c), 32, 18);
        else
        {
            var number = Ui.Text(c, n.ToString(Culture), Resource.Attribute.textAppearanceTitleSmallEmphasized,
                now ? Ui.Attr(c, Resource.Attribute.colorOnPrimary) : Ui.Muted(c));
            number.Gravity = GravityFlags.Center;
            number.Background = Ui.Round(c, now ? Ui.Primary(c) : Ui.ContainerHigh(c), 16);
            number.LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 32), Ui.Dp(c, 32));
            mark = number;
        }
        mark.ImportantForAccessibility = ImportantForAccessibility.No;
        var heading = Ui.Title(c, title);
        heading.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        heading.ContentDescription = done ? T("Étape {0} sur 3, faite : {1}", n, title) : now ? T("Étape {0} sur 3, en cours : {1}", n, title) : T("Étape {0} sur 3 : {1}", n, title);
        var head = Ui.H(c, 12, mark, heading);
        head.SetGravity(GravityFlags.CenterVertical);
        var card = Ui.Card(c, Ui.Pad(Ui.V(c, 12, head, body, actions), 18, 16, 18, 12), now ? Ui.Pastel(c, Ui.Primary(c)) : null, 24);
        col.AddView(Ui.Margins(card, c, 16, n == 1 ? 16 : 8, 16, 0));
    }

    void BuildRepairDone()
    {
        if (App.Report() is not { } r) return;
        var clear = r.Alerts == 0;
        var inner = Ui.V(a, 14,
            Ui.TintedCircle(a, Resource.Drawable.ms_check, Ui.Good(a), 56, 30),
            Ui.Text(a, clear ? T("Tout est en ordre") : T("C'est tout pour cette fois"), Resource.Attribute.textAppearanceHeadlineSmallEmphasized),
            Ui.Body(a, ChangedText(repairFixed) + " " + T("Comptes en ordre : {0} sur {1}.", r.Total - r.Alerts, r.Total), muted: true),
            Full(Ui.Button(a, T("Retour à la Sentinelle"), ButtonKind.Filled, click: () => { repairFixed = 0; StopRepair(); })));
        col.AddView(Ui.Margins(Ui.Card(a, Ui.Pad(inner, 20, 24, 20, 20), radiusDp: 28), a, 16, 16, 16, 0));
    }

    /// <summary>Garde le nouveau mot de passe à côté de l'ancien, puis le copie : jamais un mot de passe copié et perdu.</summary>
    bool KeepProposed(VaultItem it)
    {
        if (App.Session is not { } s) return false;
        s.SetPendingPassword(it.Id, proposed);
        SecureClipboard.Copy(View, T("Nouveau mot de passe"), proposed);
        return true;
    }

    async Task OpenSiteAsync(VaultItem it)
    {
        if (App.Session?.Get(it.Id) is not { } live) return;
        if (live.Pending?.V != proposed && !KeepProposed(it)) return;
        siteOpened = true;
        BuildRepair();
        await ItemDetailPage.OpenChangePageAsync(a, live);
    }

    void Confirm(VaultItem it)
    {
        if (App.Session is not { } s) return;
        s.ConfirmPendingPassword(it.Id);
        App.InvalidateReport();
        repairFixed++;
        NextStep();
        BuildRepair();
        scroll.ScrollTo(0, 0);
        Ui.Snack(View, T("{0} est à jour. L'ancien mot de passe reste dans l'historique de la fiche.", it.Title));
    }

    void Abandon(VaultItem it)
    {
        if (App.Session is not { } s) return;
        proposed = "";
        siteOpened = false;
        forcedRepair = it.Id; // on reste sur cet élément, avec un nouveau mot de passe
        s.SetPendingPassword(it.Id, null);
        BuildRepair();
    }

    void Ignore(VaultItem it, string kind)
    {
        if (App.Session is not { } s) return;
        NextStep();
        s.SetAlertIgnored(it.Id, kind, true);
        App.InvalidateReport();
        BuildRepair();
        scroll.ScrollTo(0, 0);
    }
}
