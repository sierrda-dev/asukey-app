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
    int repairIndex, repairFixed;
    string proposed = "";

    public WatchtowerPage(MainActivity a)
    {
        this.a = a;
        col = Ui.V(a, 12);
        Ui.Pad(col, 0, 16, 0, 32);
        var scroll = new ScrollView(a);
        scroll.AddView(col);
        View = scroll;
    }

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
        col.AddView(Ui.Pad(Ui.Headline(c, T("Sentinelle")), 16, 0, 16, 0));

        var ring = new CircularProgressIndicator(c, null, Resource.Attribute.circularProgressIndicatorStyle) { Max = 100, IndicatorSize = Ui.Dp(c, 112), TrackThickness = Ui.Dp(c, 10) };
        ring.WaveAmplitude = Ui.Dp(c, 3);
        ring.SetWavelength(Ui.Dp(c, 22));
        ring.SetProgressCompat(r.Score, true);
        var color = r.Score >= 75 ? Ui.Good(c) : r.Score >= 55 ? Ui.StepTwoFactor(c) : r.Score >= 35 ? Ui.Warn(c) : Ui.Error(c);
        ring.SetIndicatorColor(color);
        var score = Ui.Text(c, r.Total == 0 ? "—" : r.Score.ToString(Culture), Resource.Attribute.textAppearanceDisplaySmallEmphasized);
        score.Gravity = GravityFlags.Center;
        var ringBox = new FrameLayout(c);
        ringBox.AddView(ring, new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.Center));
        ringBox.AddView(score, new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.Center));
        var verdict = Ui.V(c, 4, Ui.Title(c, r.Total == 0 ? T("Aucun mot de passe à analyser") : T(r.Verdict)),
            Ui.Small(c, T("{0} mots de passe analysés sur ce téléphone. Rien ne quitte ton coffre.", r.Total)));
        verdict.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var header = Ui.Card(c, Ui.Pad(Ui.H(c, 20, ringBox, verdict), 20, 20, 20, 20));
        col.AddView(Ui.Margins(header, c, 16, 8, 16, 0));

        if (r.Total > 0)
        {
            var bar = Ui.H(c, 2);
            var palette = new[] { Ui.Good(c), Ui.Lighten(Ui.Good(c)), Ui.StepTwoFactor(c), Ui.Warn(c), Ui.Error(c) };
            for (var i = 0; i < 5; i++)
            {
                if (r.StrengthBuckets[i] == 0) continue;
                var seg = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(0, Ui.Dp(c, 12), r.StrengthBuckets[i]) };
                seg.Background = Ui.Round(c, palette[i], 6);
                bar.AddView(seg);
            }
            var legend = Ui.Small(c, string.Join("  ·  ", Enumerable.Range(0, 5).Where(i => r.StrengthBuckets[i] > 0).Select(i => $"{T(WatchtowerReport.BucketLabels[i])} {r.StrengthBuckets[i]}")));
            col.AddView(Ui.Pad(Ui.V(c, 8, bar, legend), 20, 8, 20, 0));
        }

        if (App.Session is { } s)
        {
            var queue = Watchtower.RepairQueue(r, s.Get, s.CanEdit);
            if (queue.Count > 0)
                col.AddView(Ui.Margins(Ui.Button(c, T("Réparer {0} alerte(s)", queue.Count), ButtonKind.Filled, Resource.Drawable.ms_restart_alt, StartRepair), c, 16, 12, 16, 0));
        }

        if (App.Settings.BreachCheck)
            col.AddView(Ui.Margins(Ui.Button(c, App.Breaches == null ? T("Vérifier les fuites de données") : T("Vérifier à nouveau les fuites"), ButtonKind.Tonal, Resource.Drawable.ms_shield_lock, () => _ = CheckBreachesAsync()), c, 16, 8, 16, 0));

        var issues = new Ui.Group(c);
        void Add(string kind, string title, string sub, int icon, int tint)
        {
            var n = ListFor(r, kind).Count;
            if (n == 0) return;
            var count = Ui.Text(c, n.ToString(Culture), Resource.Attribute.textAppearanceTitleMediumEmphasized, tint);
            issues.Add(Ui.Row(c, title, sub, icon, count, () => a.ShowList("watch:" + kind, title), tint));
        }
        Add("breached", T("Mots de passe compromis"), T("Apparus dans une fuite de données connue"), Resource.Drawable.ms_error, Ui.Error(c));
        Add("weak", T("Mots de passe faibles"), T("Faciles à deviner"), Resource.Drawable.ms_warning, Ui.Error(c));
        Add("reused", T("Mots de passe réutilisés"), T("Un même mot de passe sur plusieurs sites"), Resource.Drawable.ms_file_copy, Ui.Warn(c));
        Add("twofa", T("2FA disponible"), T("Ces sites proposent un code à usage unique"), Resource.Drawable.ms_schedule, Ui.StepTwoFactor(c));
        Add("passkey", T("Clés d'accès possibles"), T("Connexion sans mot de passe sur ces sites"), Resource.Drawable.ms_passkey, Ui.Good(c));
        Add("insecure", T("Sites non sécurisés"), T("Adresse en http:// sans chiffrement"), Resource.Drawable.ms_link_off, Ui.Warn(c));
        Add("old", T("Mots de passe anciens"), T("Pas changés depuis plus d'un an"), Resource.Drawable.ms_history, Ui.Muted(c));
        Add("expiring", T("Expirent bientôt"), T("Cartes, documents et clés"), Resource.Drawable.ms_calendar_month, Ui.Warn(c));
        Add("duplicate", T("Doublons"), T("Même site et même identifiant"), Resource.Drawable.ms_content_copy, Ui.Muted(c));
        Add("ignored", T("Alertes ignorées"), T("Tu les as écartées"), Resource.Drawable.ms_visibility_off, Ui.Muted(c));
        if (issues.ChildCount == 0)
        {
            var ok = Ui.Card(c, Ui.Pad(Ui.H(c, 16, Ui.Icon(c, Resource.Drawable.ms_verified_user, 32, Ui.Good(c)),
                Ui.V(c, 2, Ui.Title(c, T("Tout va bien")), Ui.Small(c, T("Aucune alerte pour le moment.")))), 20, 20, 20, 20));
            col.AddView(Ui.Margins(ok, c, 16, 8, 16, 0));
        }
        else
        {
            col.AddView(Ui.SectionTitle(c, T("À regarder")));
            col.AddView(issues);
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
        preview.Typeface = Typeface.Monospace;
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
