using Android.Graphics;
using Android.Views;
using Android.Widget;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Droid.Security;
using Google.Android.Material.Button;
using Google.Android.Material.ProgressIndicator;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Sentinelle : score, alertes, parcours « Réparer » (compromis → réutilisés → faibles), comme Windows 0.4.2.
/// </summary>
sealed class WatchtowerPage
{
    readonly MainActivity a;
    public View View { get; }
    readonly LinearLayout col;
    List<RepairStep>? repairQueue;
    /// <summary>Dernier score montré par le cadran ; null = repartir de 0 (arrivée sur l'onglet).</summary>
    int? shownScore;
    /// <summary>Catégories d'alertes dépliées dans « À regarder ».</summary>
    readonly HashSet<string> expanded = [];
    int repairIndex, repairFixed;
    string proposed = "";

    public WatchtowerPage(MainActivity a)
    {
        this.a = a;
        col = Ui.V(a, 12);
        Ui.Pad(col, 0, 16, 0, 32);
        var scroll = new ScrollView(a);
        scroll.AddView(col);
        View = Ui.WideContent(a, scroll);
    }

    /// <summary>À l'arrivée sur l'onglet : le cadran repart de 0.</summary>
    public void OnShown() => shownScore = null;

    public static IReadOnlyCollection<string> ListFor(WatchtowerReport r, string kind) => kind switch
    {
        "breached" => r.Breached, "weak" => r.Weak, "reused" => r.Reused, "old" => r.Old, "twofa" => r.TwoFactor,
        "passkey" => r.PasskeyAvailable, "insecure" => r.Insecure, "expiring" => r.Expiring, "duplicate" => r.Duplicates,
        "ignored" => r.Ignored.Select(x => x.Id).Distinct().ToList(), _ => [],
    };

    public void Refresh()
    {
        if (repairQueue != null) { BuildRepair(); return; }
        col.RemoveAllViews();
        if (App.Report() is not { } r) return;
        var c = a;
        col.AddView(Ui.LargeTitle(c, T("Sentinelle")));
        col.AddView(Ui.Pad(Ui.Small(c, T("Santé du coffre local — analyse sur cet appareil, rien ne quitte ton téléphone.")), 16, 0, 16, 8));

        // Premier passage : aucun mot de passe analysé → carte pédagogique + CTA coffre / import.
        if (r.Total == 0)
        {
            var zero = Ui.Card(c, Ui.Pad(Ui.V(c, 12,
                Ui.H(c, 12, Ui.TintedCircle(c, Resource.Drawable.ms_shield_fill, Ui.Primary(c), 48, 26),
                    Ui.V(c, 4,
                        Ui.Title(c, T("Ajoute des identifiants pour obtenir un score")),
                        Ui.Small(c, T("La Sentinelle analyse les mots de passe de ton coffre local. Rien ne quitte ton téléphone.")))),
                Ui.H(c, 8,
                    Ui.Button(c, T("Ouvrir le coffre"), ButtonKind.Filled, Resource.Drawable.ms_lock_fill, () => a.ShowPage(0)),
                    Ui.Button(c, T("Importer"), ButtonKind.Tonal, Resource.Drawable.ms_upload_file, () => _ = Flows.ImportAsync(a)))), 20, 20, 20, 20),
                Ui.Pastel(c, Ui.Primary(c)), 28);
            col.AddView(Ui.Margins(zero, c, 16, 8, 16, 0));
            return;
        }

        // Cadran repris de Windows : l'aiguille part de 0 (ou du dernier score affiché) et monte jusqu'au score.
        var dial = new ScoreDial(c, r.Score, T(r.Verdict).ToUpper(Culture), shownScore ?? 0);
        shownScore = r.Score;
        dial.LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 200), Ui.Dp(c, 200));
        var share = Ui.Button(c, T("Partager mon score"), ButtonKind.Outlined, Resource.Drawable.ms_share, () =>
        {
            var text = T("Mon score de sécurité asukey : {0}/100 ({1}). {2} mots de passe analysés, {3} alerte(s).",
                r.Score, T(r.Verdict), r.Total, r.Alerts);
            var intent = new Android.Content.Intent(Android.Content.Intent.ActionSend);
            intent.SetType("text/plain");
            intent.PutExtra(Android.Content.Intent.ExtraText, text);
            a.StartActivity(Android.Content.Intent.CreateChooser(intent, T("Partager mon score")));
        });
        var scoreDesc = T("Score de sécurité : {0} sur 100, {1}", r.Score, T(r.Verdict));
        var analyzed = Ui.Small(c, T("{0} mots de passe analysés sur ce téléphone. Rien ne quitte ton coffre.", r.Total));
        var headerInner = Ui.V(c, 8, dial, analyzed, share);
        headerInner.SetGravity(GravityFlags.CenterHorizontal);
        var header = Ui.Card(c, Ui.Pad(headerInner, 20, 24, 20, 20), radiusDp: 28);
        header.ContentDescription = $"{scoreDesc}. {T("{0} mots de passe analysés sur ce téléphone. Rien ne quitte ton coffre.", r.Total)}";
        col.AddView(Ui.Margins(header, c, 16, 8, 16, 0));

        // Kit d'urgence : simple rappel discret (ligne de réglage), pas une alerte rouge.
        if (App.Session is { } ks && !ks.HasRecovery)
        {
            var kit = new Ui.Group(c);
            kit.Add(Ui.Row(c, T("Kit d'urgence pas encore créé"), T("Pour retrouver ton coffre si tu oublies ton mot de passe maître"),
                Resource.Drawable.ms_emergency, Ui.Icon(c, Resource.Drawable.ms_chevron_right, 22), () => _ = Flows.NewRecoveryCodeAsync(a), Ui.Muted(c)));
            col.AddView(Ui.Margins(kit, c, 0, 12, 0, 0));
        }

        var bar = Ui.H(c, 3);
        var palette = new[] { Ui.Good(c), Ui.Lighten(Ui.Good(c)), Ui.StepTwoFactor(c), Ui.Warn(c), Ui.Error(c) };
        for (var i = 0; i < 5; i++)
        {
            if (r.StrengthBuckets[i] == 0) continue;
            var seg = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(0, Ui.Dp(c, 14), r.StrengthBuckets[i]) };
            seg.Background = Ui.Round(c, palette[i], 8);
            bar.AddView(seg);
        }
        var legend = Ui.Small(c, string.Join("  ·  ", Enumerable.Range(0, 5).Where(i => r.StrengthBuckets[i] > 0).Select(i => $"{T(WatchtowerReport.BucketLabels[i])} {r.StrengthBuckets[i]}")));
        var strength = Ui.Card(c, Ui.Pad(Ui.V(c, 12,
            Ui.Title(c, T("Robustesse globale des mots de passe")),
            bar, legend), 18, 16, 18, 16), Ui.Pastel(c, Ui.Primary(c)), 24);
        col.AddView(Ui.Margins(strength, c, 16, 12, 16, 0));

        if (App.Session is { } session)
        {
            var queue = Watchtower.RepairQueue(r, session.Get, session.CanEdit);
            if (queue.Count > 0)
                col.AddView(Ui.Margins(Ui.Button(c, T("Réparer {0} alerte(s)", queue.Count), ButtonKind.Filled, Resource.Drawable.ms_restart_alt, StartRepair), c, 16, 12, 16, 0));
        }

        if (App.Settings.BreachCheck)
            col.AddView(Ui.Margins(Ui.Button(c, App.Breaches == null ? T("Vérifier les fuites de données") : T("Vérifier à nouveau les fuites"), ButtonKind.Tonal, Resource.Drawable.ms_shield_lock, () => _ = CheckBreachesAsync()), c, 16, 8, 16, 0));

        var issueHost = Ui.V(c, 10);
        void AddIssue(string kind, string title, string sub, int icon, int tint)
        {
            var ids = ListFor(r, kind);
            var n = ids.Count;
            if (n == 0) return;
            var open = expanded.Contains(kind);
            var count = Ui.Text(c, n.ToString(Culture), Resource.Attribute.textAppearanceHeadlineSmallEmphasized, tint);
            count.SetMinWidth(Ui.Dp(c, 36));
            count.Gravity = GravityFlags.Center;
            var body = Ui.V(c, 2, Ui.Title(c, title), Ui.Small(c, sub));
            body.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
            var chevron = Ui.Icon(c, Resource.Drawable.ms_keyboard_arrow_down, 24, Ui.Muted(c));
            chevron.Rotation = open ? 180 : 0;
            var head = Ui.H(c, 14, count, body, chevron);
            head.SetGravity(GravityFlags.CenterVertical);
            Ui.Pad(head, 18, 14, 14, 14);
            var inner = Ui.V(c, 0, head);
            // Dépliée : les éléments concernés, chacun ouvre une feuille avec le mot de passe sans quitter la Sentinelle.
            var list = Ui.V(c, 0);
            list.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
            if (open && App.Session is { } ss)
                foreach (var id in ids)
                {
                    if (ss.Get(id) is not { } it) continue;
                    var row = Ui.Row(c, it.Title.Length > 0 ? it.Title : T("Sans titre"), Search.Subtitle(it), leading: Ui.Avatar(c, it, 36),
                        trailing: Ui.Icon(c, Resource.Drawable.ms_chevron_right, 20, Ui.Muted(c)), click: () => WatchSheet.Show(a, it, kind));
                    list.AddView(row);
                }
            if (open && n > 0) list.AddView(Ui.Pad(Ui.Button(c, T("Voir dans le coffre"), ButtonKind.Text, Resource.Drawable.ms_open_in_new,
                () => a.ShowList("watch:" + kind, title)), 8, 0, 8, 8));
            inner.AddView(list);
            var card = Ui.Card(c, inner, Ui.Pastel(c, tint), 24);
            Ui.AsButton(head, $"{n}, {title}, {sub}");
            head.Click += (_, _) =>
            {
                if (!expanded.Add(kind)) expanded.Remove(kind);
                if (!Ui.ReduceMotion(a))
                {
                    var t = new AndroidX.Transitions.AutoTransition();
                    t.SetDuration(250);
                    t.SetInterpolator(new Android.Views.Animations.PathInterpolator(0.2f, 0f, 0f, 1f));
                    AndroidX.Transitions.TransitionManager.BeginDelayedTransition((ViewGroup)View, t);
                }
                Refresh();
            };
            head.StateDescription = open ? T("Déplié") : T("Replié");
            count.ImportantForAccessibility = ImportantForAccessibility.No;
            body.ImportantForAccessibility = ImportantForAccessibility.No;
            issueHost.AddView(card);
        }
        AddIssue("breached", T("Mots de passe compromis"), T("Apparus dans une fuite de données connue"), Resource.Drawable.ms_error_fill, Ui.Error(c));
        AddIssue("weak", T("Mots de passe faibles"), T("Faciles à deviner"), Resource.Drawable.ms_warning_fill, Ui.Error(c));
        AddIssue("reused", T("Mots de passe réutilisés"), T("Un même mot de passe sur plusieurs sites"), Resource.Drawable.ms_file_copy_fill, Ui.Warn(c));
        AddIssue("twofa", T("2FA disponible"), T("Ces sites proposent un code à usage unique"), Resource.Drawable.ms_schedule_fill, Ui.StepTwoFactor(c));
        AddIssue("passkey", T("Clés d'accès possibles"), T("Connexion sans mot de passe sur ces sites"), Resource.Drawable.ms_passkey_fill, Ui.Good(c));
        AddIssue("insecure", T("Sites non sécurisés"), T("Adresse en http:// sans chiffrement"), Resource.Drawable.ms_link_off_fill, Ui.Warn(c));
        AddIssue("old", T("Mots de passe anciens"), T("Pas changés depuis plus d'un an"), Resource.Drawable.ms_history_fill, Ui.Muted(c));
        AddIssue("expiring", T("Expirent bientôt"), T("Cartes, documents et clés"), Resource.Drawable.ms_calendar_month_fill, Ui.Warn(c));
        AddIssue("duplicate", T("Doublons"), T("Même site et même identifiant"), Resource.Drawable.ms_content_copy_fill, Ui.Muted(c));
        AddIssue("ignored", T("Alertes ignorées"), T("Tu les as écartées"), Resource.Drawable.ms_visibility_off_fill, Ui.Muted(c));
        if (issueHost.ChildCount == 0)
        {
            var okInner = Ui.V(c, 8,
                Ui.H(c, 16, Ui.TintedCircle(c, Resource.Drawable.ms_verified_user_fill, Ui.Good(c), 48, 26),
                    Ui.V(c, 4, Ui.Title(c, T("Tout va bien")), Ui.Small(c, T("Aucune alerte pour le moment.")))),
                Ui.Button(c, T("Voir le coffre"), ButtonKind.Text, Resource.Drawable.ms_lock_fill, () => a.ShowPage(0)));
            var ok = Ui.Card(c, Ui.Pad(okInner, 20, 20, 20, 12), Ui.Pastel(c, Ui.Good(c)), 24);
            col.AddView(Ui.Margins(ok, c, 16, 12, 16, 0));
        }
        else
        {
            col.AddView(Ui.SectionHeader(c, T("À regarder"), Resource.Drawable.ms_shield_fill, Ui.Primary(c)));
            col.AddView(Ui.Margins(issueHost, c, 16, 0, 16, 0));
        }
    }

    void StartRepair()
    {
        if (App.Session is not { } s || App.Report() is not { } r) return;
        var queue = Watchtower.RepairQueue(r, s.Get, s.CanEdit);
        if (queue.Count == 0)
        {
            Ui.Snack(View, T("Rien à réparer pour le moment."));
            return;
        }
        repairQueue = queue;
        repairIndex = 0;
        repairFixed = 0;
        proposed = "";
        AdvanceRepair();
        BuildRepair();
    }

    void StopRepair(bool notify)
    {
        var fixedCount = repairFixed;
        repairQueue = null;
        repairIndex = 0;
        proposed = "";
        Refresh();
        if (notify)
            Ui.Snack(View, fixedCount > 0 ? T("{0} mot(s) de passe réparé(s).", fixedCount) : T("Réparation terminée."));
    }

    void AdvanceRepair()
    {
        if (repairQueue == null || App.Session is not { } s) return;
        while (repairIndex < repairQueue.Count)
        {
            var step = repairQueue[repairIndex];
            if (s.Get(step.Id) == null) { repairIndex++; continue; }
            var live = Watchtower.Analyse(s.Items.Where(x => x.IsActive), App.Breaches);
            if (!Watchtower.StillNeedsRepair(live, step.Id)) { repairIndex++; continue; }
            Propose(s.Get(step.Id)!);
            return;
        }
    }

    void Propose(VaultItem it)
    {
        var host = Watchtower.HostOf(it.Field("url"));
        var rules = PasswordRules.For(host.Length > 0 ? host : null, null);
        proposed = rules != null ? PasswordRules.Generate(rules, App.Settings.Generator) : Generator.Generate(App.Settings.Generator);
    }

    void BuildRepair()
    {
        col.RemoveAllViews();
        if (repairQueue == null || App.Session is not { } s) { StopRepair(false); return; }
        AdvanceRepair();
        if (repairIndex >= repairQueue.Count)
        {
            var done = Ui.Card(a, Ui.Pad(Ui.V(a, 12,
                Ui.Title(a, T("Réparation terminée")),
                Ui.Body(a, repairFixed == 0
                    ? T("Aucun mot de passe n'a été modifié. Tu peux reprendre quand tu veux.")
                    : T("{0} mot(s) de passe réparé(s). Score actuel : {1}/100.", repairFixed, App.Report()?.Score ?? 0), muted: true),
                Ui.Button(a, T("Retour à la Sentinelle"), ButtonKind.Filled, click: () => StopRepair(false))), 20, 20, 20, 20));
            col.AddView(Ui.Margins(done, a, 16, 16, 16, 0));
            return;
        }

        var step = repairQueue[repairIndex];
        var it = s.Get(step.Id);
        if (it == null) { AdvanceRepair(); BuildRepair(); return; }
        var c = a;
        col.AddView(Ui.Pad(Ui.H(c, 8,
            Ui.Button(c, T("Arrêter"), ButtonKind.Text, click: () => StopRepair(true)),
            Ui.Fill(c),
            Ui.Small(c, T("{0} sur {1}", repairIndex + 1, repairQueue.Count))), 16, 0, 16, 0));

        var (kindTitle, kindDesc, tint) = step.Kind switch
        {
            "breached" => (T("Mot de passe compromis"), T("Apparu dans une fuite. Change-le en priorité, puis mets à jour le site."), Ui.Error(c)),
            "reused" => (T("Mot de passe réutilisé"), T("Le même mot de passe sert ailleurs. Remplace-le par un mot de passe unique."), Ui.Error(c)),
            _ => (T("Mot de passe faible"), T("Facile à deviner. Remplace-le par un mot de passe robuste."), Ui.Warn(c)),
        };

        var preview = Ui.Text(c, proposed, Resource.Attribute.textAppearanceTitleMedium);
        Ui.UseMono(preview);
        preview.SetTextIsSelectable(true);
        var st = Strength.Evaluate(proposed);
        var strength = Ui.Small(c, $"{T(st.Label)} · {st.Bits} bits");

        var card = Ui.Card(c, Ui.Pad(Ui.V(c, 12,
            Ui.Text(c, kindTitle, Resource.Attribute.textAppearanceTitleSmallEmphasized, tint),
            Ui.Small(c, kindDesc),
            Ui.Row(c, it.Title, Search.Subtitle(it), leading: Ui.Avatar(c, it, 40)),
            Ui.Label(c, T("Nouveau mot de passe")),
            preview, strength,
            Ui.H(c, 8,
                Ui.Button(c, T("Nouveau"), ButtonKind.Tonal, Resource.Drawable.ms_refresh, () => { Propose(it); BuildRepair(); }),
                Ui.Button(c, T("Copier"), ButtonKind.Tonal, Resource.Drawable.ms_content_copy, () => SecureClipboard.Copy(View, T("Mot de passe"), proposed))),
            Ui.Button(c, T("Enregistrer et suivant"), ButtonKind.Filled, Resource.Drawable.ms_check, () => SaveAndNext(it)),
            Ui.H(c, 16,
                Ui.Button(c, T("Passer"), ButtonKind.Text, click: () => { repairIndex++; AdvanceRepair(); BuildRepair(); }),
                Ui.Button(c, T("Ignorer"), ButtonKind.Text, click: () => Ignore(it, step.Kind)))), 20, 20, 20, 20));
        col.AddView(Ui.Margins(card, c, 16, 8, 16, 0));
    }

    void SaveAndNext(VaultItem it)
    {
        if (App.Session is not { } s || proposed.Length == 0) return;
        var clone = it.Clone();
        clone.Fields["password"] = proposed;
        s.Upsert(clone);
        repairFixed++;
        repairIndex++;
        App.InvalidateReport();
        AdvanceRepair();
        BuildRepair();
    }

    void Ignore(VaultItem it, string kind)
    {
        if (App.Session is not { } s) return;
        s.SetAlertIgnored(it.Id, kind, true);
        App.InvalidateReport();
        repairIndex++;
        AdvanceRepair();
        BuildRepair();
    }

    async Task CheckBreachesAsync()
    {
        if (App.Session is not { } s) return;
        try
        {
            using (Flows.Wait(a, T("Vérification (k-anonymat : seuls 5 caractères d'empreinte partent)…")))
            {
                var pws = s.Items.Where(i => i.IsActive).Select(i => i.Field("password")).Where(p => p.Length > 0).Distinct().ToList();
                App.Breaches = await new Hibp(App.Http).CheckAsync(pws);
            }
            App.InvalidateReport();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Ui.Snack(View, T("Have I Been Pwned est injoignable."));
        }
    }
}
