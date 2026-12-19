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
        // Arrivée sur l'onglet : chiffres qui comptent, courbe qui se trace, cartes en cascade (Google Health).
        var arriving = shownScore == null;
        col.AddView(Ui.LargeTitle(c, T("Sentinelle")));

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
            if (arriving) ScheduleStagger();
            return;
        }
        RecordScore(r.Score);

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
        var headerInner = Ui.V(c, 8, dial);
        if (DeltaChip(r.Score) is { } chip)
        {
            // L'écart depuis la veille apparaît quand l'aiguille s'est posée.
            headerInner.AddView(chip);
            if (!dial.HasLanded)
            {
                chip.Alpha = 0f;
                chip.TranslationY = Ui.Dp(c, 6);
                dial.Landed += () => chip.Animate()!.Alpha(1f).TranslationY(0f).SetDuration(300)
                    .SetInterpolator(new Android.Views.Animations.PathInterpolator(0.05f, 0.7f, 0.1f, 1f)).Start();
            }
        }
        headerInner.AddView(analyzed);
        headerInner.AddView(share);
        headerInner.SetGravity(GravityFlags.CenterHorizontal);
        var header = Ui.Card(c, Ui.Pad(headerInner, 20, 24, 20, 20), radiusDp: 28);
        header.ContentDescription = $"{scoreDesc}. {T("{0} mots de passe analysés sur ce téléphone. Rien ne quitte ton coffre.", r.Total)}";
        col.AddView(Ui.Margins(header, c, 16, 8, 16, 0));

        // Objectif de la semaine (Google Health) : 3 réparations d'ici dimanche, et l'élément à reprendre ensuite.
        if (App.Session is { } gs)
        {
            var next = Watchtower.RepairQueue(r, gs.Get, gs.CanEdit).Cast<RepairStep?>().FirstOrDefault();
            if (WeeklyGoal.Card(c, r, gs.Get, next, arriving, StartRepair) is { } goalCard)
                col.AddView(Ui.Margins(goalCard, c, 16, 12, 16, 0));
        }

        // Les chiffres d'abord, les explications ensuite (« À regarder ») : quatre tuiles qui se lisent d'un coup d'œil.
        col.AddView(Ui.Margins(Tiles(r, arriving), c, 16, 12, 16, 0));
        if (Trend(arriving) is { } trend) col.AddView(Ui.Margins(trend, c, 16, 12, 16, 0));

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
        if (arriving) ScheduleStagger();
    }

    /// <summary>
    /// Cascade après la frame en cours : lancé tout de suite, Stagger met Alpha=0 pendant le FadeThrough
    /// d'onglet et TransitionManager plante ou laisse l'écran vide.
    /// </summary>
    void ScheduleStagger() => col.Post(() => { if (col.IsAttachedToWindow) Motion.Stagger(col); });

    /// <summary>Grille 2 × 2 : compromis, faibles, réutilisés, 2FA possible. Une tuile ouvre la liste filtrée du coffre.</summary>
    View Tiles(WatchtowerReport r, bool arriving)
    {
        var c = a;
        View Tile(string kind, string title, int icon, int tint)
        {
            var n = ListFor(r, kind).Count;
            var ok = n == 0;
            var color = ok ? Ui.Good(c) : tint;
            var number = Ui.Text(c, n.ToString(Culture), Resource.Attribute.textAppearanceDisplaySmallEmphasized, ok ? Ui.OnSurface(c) : tint);
            if (arriving) Motion.CountUp(number, n);
            var head = Ui.H(c, 8, number, Ui.Fill(c), Ui.Icon(c, ok ? Resource.Drawable.ms_check : icon, 22, color));
            head.SetGravity(GravityFlags.CenterVertical);
            var inner = Ui.V(c, 4, head, Ui.Text(c, title, Resource.Attribute.textAppearanceTitleSmallEmphasized));
            var card = Ui.Card(c, Ui.Pad(inner, 16, 14, 16, 16), ok ? null : Ui.Pastel(c, tint), 24);
            card.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
            card.Clickable = true;
            card.Focusable = true;
            card.Click += (_, _) =>
            {
                if (ok) Ui.Snack(View, T("Rien à signaler de ce côté."));
                else a.ShowList("watch:" + kind, title);
            };
            Ui.AsButton(card, $"{n}, {title}");
            Ui.PressScale(card, 0.96f);
            return card;
        }
        var grid = Ui.V(c, 10,
            Ui.H(c, 10, Tile("breached", T("Compromis"), Resource.Drawable.ms_error_fill, Ui.Error(c)),
                Tile("weak", T("Faibles"), Resource.Drawable.ms_warning_fill, Ui.Error(c))),
            Ui.H(c, 10, Tile("reused", T("Réutilisés"), Resource.Drawable.ms_file_copy_fill, Ui.Warn(c)),
                Tile("twofa", T("2FA possible"), Resource.Drawable.ms_schedule_fill, Ui.StepTwoFactor(c))));
        return grid;
    }

    /// <summary>
    /// Pastille « +4 depuis hier » (ou depuis le dernier jour connu) sous le cadran ; null sans historique ou sans écart.
    /// </summary>
    /// <summary>Écart du score avec le dernier jour enregistré avant aujourd'hui (« +4 depuis hier ») ; null sans écart.</summary>
    public static (int Diff, string Text)? ScoreDelta(int score)
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var before = (App.Prefs.ScoreHistory ?? []).Where(kv => string.CompareOrdinal(kv.Key, today) < 0)
            .OrderByDescending(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).FirstOrDefault();
        if (before.Key == null) return null;
        var diff = score - before.Value;
        if (diff == 0) return null;
        var yesterday = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var sign = diff > 0 ? "+" : "";
        if (before.Key == yesterday) return (diff, T("{0}{1} depuis hier", sign, diff));
        var d = DateTime.ParseExact(before.Key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        return (diff, T("{0}{1} depuis le {2}", sign, diff, d.ToString(L10n.Culture.TwoLetterISOLanguageName == "en" ? "MMM d" : "d MMM", L10n.Culture)));
    }

    View? DeltaChip(int score)
    {
        var c = a;
        if (ScoreDelta(score) is not { } delta) return null;
        var (diff, text) = delta;
        var tint = diff > 0 ? Ui.Good(c) : Ui.Error(c);
        var chip = Ui.Text(c, text, Resource.Attribute.textAppearanceLabelLarge, tint);
        chip.Background = Ui.Round(c, Ui.Pastel(c, tint), 16);
        Ui.Pad(chip, 14, 6, 14, 6);
        chip.LayoutParameters = new LinearLayout.LayoutParams(Ui.Wrap, Ui.Wrap) { Gravity = GravityFlags.CenterHorizontal };
        return chip;
    }

    /// <summary>Garde le score du jour (90 jours au plus) pour la courbe. Enregistré seulement s'il change.</summary>
    static void RecordScore(int score)
    {
        var h = App.Prefs.ScoreHistory ??= [];
        var today = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (h.TryGetValue(today, out var known) && known == score) return;
        h[today] = score;
        foreach (var old in h.Keys.OrderByDescending(k => k, StringComparer.Ordinal).Skip(90).ToList()) h.Remove(old);
        App.SavePrefs();
    }

    /// <summary>
    /// Carte « Évolution » : courbe du score sur 7, 30 ou 90 jours (choix gardé), à parcourir du doigt. Pendant le
    /// glissement, la ligne du haut donne le jour, son score et l'écart avec le point précédent.
    /// </summary>
    View? Trend(bool arriving)
    {
        var c = a;
        var history = (App.Prefs.ScoreHistory ??= [])
            .Select(kv => (Ok: DateTime.TryParseExact(kv.Key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var d), Day: d, Score: kv.Value))
            .Where(p => p.Ok)
            .OrderBy(p => p.Day)
            .Select(p => (p.Day, p.Score))
            .ToList();
        if (history.Count == 0) return null;
        var host = new FrameLayout(c);
        void Fill(bool animate) { host.RemoveAllViews(); host.AddView(TrendCard(history, animate, () => Fill(true))); }
        Fill(arriving);
        return host;
    }

    View TrendCard(List<(DateTime Day, int Score)> history, bool animate, Action rebuild)
    {
        var c = a;
        var days = App.Prefs.TrendDays is 7 or 90 ? App.Prefs.TrendDays : 30;
        var since = DateTime.Today.AddDays(1 - days);
        var points = history.Where(p => p.Day >= since).ToList();
        string Day(DateTime d) => d.ToString(L10n.Culture.TwoLetterISOLanguageName == "en" ? "MMM d" : "d MMM", L10n.Culture);

        var title = Ui.Title(c, T("Évolution"));
        title.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var range = new MaterialButtonToggleGroup(c, null, Resource.Attribute.materialButtonToggleGroupStyle) { SingleSelection = true, SelectionRequired = true };
        foreach (var n in new[] { 7, 30, 90 })
        {
            var b = new MaterialButton(c, null, Resource.Attribute.materialButtonOutlinedStyle) { Id = n, Text = T("{0} j", n) };
            b.ContentDescription = T("{0} jours", n);
            range.AddView(b, new LinearLayout.LayoutParams(Ui.Wrap, Ui.Dp(c, 40)));
        }
        range.Check(days);
        range.ButtonChecked += (_, e) =>
        {
            if (!e.P2 || e.P1 == App.Prefs.TrendDays) return;
            App.Prefs.TrendDays = e.P1;
            App.SavePrefs();
            range.Post(rebuild);
        };
        var head = Ui.H(c, 8, title, range);
        head.SetGravity(GravityFlags.CenterVertical);

        string summary;
        int summaryTint = Ui.Muted(c);
        if (points.Count == 0) summary = T("Pas de score enregistré sur cette période.");
        else if (points.Count == 1) summary = T("La courbe se dessine au fil des jours : reviens demain.");
        else
        {
            var diff = points[^1].Score - points[0].Score;
            var day = Day(points[0].Day);
            summary = diff switch
            {
                > 0 => T("+{0} points depuis le {1}", diff, day),
                < 0 => T("{0} points depuis le {1}", diff, day),
                _ => T("Stable depuis le {0}", day),
            };
            summaryTint = diff > 0 ? Ui.Good(c) : diff < 0 ? Ui.Error(c) : Ui.Muted(c);
        }
        // Ligne de lecture : score du dernier jour et résumé de la période ; pendant le glissement, le jour touché.
        var value = Ui.Text(c, points.Count > 0 ? points[^1].Score.ToString(Culture) : "–", Resource.Attribute.textAppearanceHeadlineMedium, Ui.OnSurface(c), bold: true);
        var when = Ui.Small(c, points.Count > 0 && points[^1].Day == DateTime.Today ? T("Aujourd'hui") : points.Count > 0 ? Day(points[^1].Day) : "");
        var note = Ui.Text(c, summary, Resource.Attribute.textAppearanceBodyMedium, summaryTint);
        note.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var readout = Ui.H(c, 10, value, note);
        readout.SetGravity(GravityFlags.Bottom);

        var col = Ui.V(c, 6, head, when, readout);
        if (points.Count > 0)
        {
            var chart = new ScoreTrend(c, points, animate) { LayoutParameters = Ui.Lp() };
            chart.Scrubbed += i =>
            {
                if (i is not { } k)
                {
                    value.Text = points[^1].Score.ToString(Culture);
                    when.Text = points[^1].Day == DateTime.Today ? T("Aujourd'hui") : Day(points[^1].Day);
                    note.Text = summary;
                    note.SetTextColor(new Android.Graphics.Color(summaryTint));
                    return;
                }
                var p = points[k];
                value.Text = p.Score.ToString(Culture);
                when.Text = p.Day == DateTime.Today ? T("Aujourd'hui") : Day(p.Day);
                var d = k > 0 ? p.Score - points[k - 1].Score : 0;
                note.Text = k == 0 ? T("Premier jour de la période") : d > 0 ? T("+{0} depuis le point précédent", d)
                    : d < 0 ? T("{0} depuis le point précédent", d) : T("Pas de changement");
                note.SetTextColor(new Android.Graphics.Color(d > 0 ? Ui.Good(c) : d < 0 ? Ui.Error(c) : Ui.Muted(c)));
            };
            col.AddView(chart);
            if (points.Count > 1) col.AddView(Ui.Small(c, T("Fais glisser le doigt sur la courbe pour lire un jour.")));
        }
        var card = Ui.Card(c, Ui.Pad(col, 18, 16, 18, 14), radiusDp: 24);
        card.ContentDescription = $"{T("Évolution sur {0} jours", days)}. {summary}";
        return card;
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
