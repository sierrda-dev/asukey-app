using Android.Graphics;
using Android.Views;
using Android.Widget;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Google.Android.Material.Button;
using Google.Android.Material.ProgressIndicator;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>Onglet Générateur : mot de passe, puis nom d'utilisateur et alias e-mail.</summary>
sealed class GeneratorPage
{
    public View View { get; }

    public GeneratorPage(BaseActivity a)
    {
        var c = a;
        var gen = new GeneratorView(a);

        var userOut = Ui.Text(c, "", Resource.Attribute.textAppearanceTitleLarge);
        userOut.Typeface = Typeface.Monospace;
        userOut.SetTextIsSelectable(true);
        var modes = new MaterialButtonToggleGroup(c, null, Resource.Attribute.materialButtonToggleGroupStyle) { SingleSelection = true, SelectionRequired = true };
        foreach (var (id, label) in new[] { (1, T("Mots")), (2, T("Aléatoire")), (3, T("Alias e-mail")) })
            modes.AddView(new MaterialButton(c, null, Resource.Attribute.materialButtonOutlinedStyle) { Id = id, Text = label }, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        modes.Check(App.Settings.UsernameMode switch { "random" => 2, "alias" => 3, _ => 1 });
        async Task Make()
        {
            var mode = modes.CheckedButtonId switch { 2 => UsernameGenerator.RandomChars, 3 => UsernameGenerator.EmailAlias, _ => UsernameGenerator.Words };
            if (mode == UsernameGenerator.EmailAlias)
            {
                if (await Flows.CreateAliasAsync(c, null) is { } alias) userOut.Text = alias;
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
        var regen = Ui.IconButton(c, Resource.Drawable.ms_refresh, T("Générer un autre"), () => _ = Make(), ButtonKind.Tonal);
        var copy = Ui.Button(c, T("Copier"), ButtonKind.Tonal, Resource.Drawable.ms_content_copy, () => Security.SecureClipboard.Copy(userOut, T("Nom d'utilisateur"), userOut.Text ?? "", false));
        var userCard = Ui.Card(c, Ui.Pad(Ui.V(c, 12, userOut, Ui.H(c, 8, regen, Ui.Fill(c), copy)), 20, 20, 16, 12));
        if (App.Settings.UsernameMode != "alias") _ = Make();

        var col = Ui.V(c, 16, Ui.Headline(c, T("Générateur")), gen.View, Ui.Space(c, 8), Ui.Title(c, T("Nom d'utilisateur")), userCard, modes);
        Ui.Pad(col, 16, 16, 16, 32);
        var scroll = new ScrollView(c);
        scroll.AddView(col);
        View = scroll;
    }
}

/// <summary>
/// Sentinelle : score de sécurité, alertes (fuites, faibles, réutilisés, anciens, 2FA et clés d'accès possibles,
/// sites non chiffrés, échéances, doublons). Chaque ligne ouvre la liste filtrée.
/// </summary>
sealed class WatchtowerPage
{
    readonly MainActivity a;
    public View View { get; }
    readonly LinearLayout col;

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
        col.RemoveAllViews();
        if (App.Report() is not { } r) return;
        var c = a;
        col.AddView(Ui.Pad(Ui.Headline(c, T("Sentinelle")), 16, 0, 16, 0));

        // Score : anneau Expressive (ondulé) et verdict.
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

        // Répartition de la robustesse (5 niveaux, comme Windows).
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
