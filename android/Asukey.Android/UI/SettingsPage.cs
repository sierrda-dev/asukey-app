using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using AndroidX.Transitions;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Sync;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Asukey.Droid.Security;
using Google.Android.Material.Button;
using Google.Android.Material.MaterialSwitch;
using Google.Android.Material.Transition;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Réglages en hub Material : une ligne par famille existante, sous-écran pleine page pour les toggles/rows.
/// Pas de nouvelles familles produit — mêmes sections qu'avant (Remplissage / Sécurité en tête).
/// </summary>
sealed class SettingsPage
{
    readonly MainActivity a;
    public View View { get; }
    /// <summary>Contient la page affichée ; une nouvelle page remplace l'ancienne d'un seul bloc (axe partagé X).</summary>
    readonly FrameLayout host;
    ScrollView scroll;
    LinearLayout col;
    /// <summary>null = hub ; sinon clé de section (fill, security, …).</summary>
    string? section;
    /// <summary>Position dans le hub, retrouvée en revenant d'une section.</summary>
    int hubScrollY;

    public SettingsPage(MainActivity a)
    {
        this.a = a;
        host = new FrameLayout(a);
        (scroll, col) = NewPage();
        host.AddView(scroll);
        View = Ui.WideContent(a, host);
    }

    (ScrollView, LinearLayout) NewPage()
    {
        var c = Ui.V(a, 0);
        Ui.Pad(c, 0, 16, 0, 40);
        var sv = new ScrollView(a) { LayoutParameters = new FrameLayout.LayoutParams(Ui.Match, Ui.Match) };
        sv.AddView(c);
        return (sv, c);
    }

    public bool InSection => section != null;

    /// <summary>
    /// Garde la section ouverte et la position de défilement quand l'activité est recréée
    /// (clair/sombre, couleurs, langue) : on reste sur la même page au lieu de revenir au menu.
    /// </summary>
    public void Save(Bundle outState)
    {
        if (section != null) outState.PutString("settings.section", section);
        outState.PutInt("settings.scroll", scroll.ScrollY);
        outState.PutInt("settings.hub", section == null ? scroll.ScrollY : hubScrollY);
    }

    public void Restore(Bundle? state)
    {
        if (state?.GetString("settings.section") is not { Length: > 0 } key) return;
        section = key;
        hubScrollY = state.GetInt("settings.hub", 0);
        var y = state.GetInt("settings.scroll", 0);
        Refresh();
        if (y > 0) scroll.Post(() => scroll.ScrollTo(0, y));
    }

    /// <summary>Retour depuis un sous-écran ; false = laisser MainActivity gérer.</summary>
    public bool HandleBack()
    {
        if (section == null) return false;
        OpenSection(null);
        return true;
    }

    MaterialSwitch Switch(bool on, Action<bool> changed)
    {
        var s = new MaterialSwitch(a) { Checked = on };
        s.CheckedChange += (_, e) => changed(e.IsChecked);
        return s;
    }

    View Toggle(Ui.Group g, string title, string? sub, int icon, bool on, Action<bool> changed, int? tint = null)
    {
        var s = Switch(on, changed);
        var color = tint ?? Ui.Primary(a);
        var row = Ui.Row(a, title, sub, icon, s, () => s.Toggle(), color, tintedIcon: true);
        return g.Add(row);
    }

    /// <summary>Couleurs de pastilles par famille de réglages (inspiration Material, pas de features cloud inventées).</summary>
    static class Tint
    {
        public const int Security = unchecked((int)0xFFE67E22);
        public const int Fill = unchecked((int)0xFF5B6B8C);
        public const int Sync = unchecked((int)0xFF0E7490);
        public const int Vaults = unchecked((int)0xFF7C3AED);
        public const int Watch = unchecked((int)0xFF0F8A6A);
        public const int Gen = unchecked((int)0xFF5B5BD6);
        public const int Look = unchecked((int)0xFFC2410C);
        public const int Data = unchecked((int)0xFF2563EB);
        public const int Account = unchecked((int)0xFF52525B);
        public const int About = unchecked((int)0xFF0570EB);
    }

    void Section(string title, Ui.Group g)
    {
        col.AddView(Ui.SectionTitle(a, title));
        col.AddView(g);
    }

    static string LockLabel(int s) => s switch
    {
        0 => T("Dès que tu quittes asukey"), 30 => T("Après 30 secondes"), 60 => T("Après 1 minute"), 300 => T("Après 5 minutes"),
        600 => T("Après 10 minutes"), 3600 => T("Après 1 heure"), -1 => T("Jamais (déconseillé)"), _ => T("Après {0} s", s),
    };

    /// <summary>
    /// Ouvre une section ou revient au hub comme les Réglages d'Android : la page entière glisse et se fond
    /// (axe partagé horizontal de Material 3), d'un seul bloc, au lieu d'être reconstruite ligne par ligne sur place.
    /// </summary>
    void OpenSection(string? key)
    {
        var forward = key != null;
        if (forward && section == null) hubScrollY = scroll.ScrollY;
        var old = scroll;
        (scroll, col) = NewPage();
        section = key;
        Refresh();
        var y = forward ? 0 : hubScrollY;
        if (y > 0) scroll.Post(() => scroll.ScrollTo(0, y));
        if (!Ui.ReduceMotion(a))
        {
            var t = new MaterialSharedAxis(MaterialSharedAxis.X, forward);
            TransitionManager.BeginDelayedTransition(host, t);
        }
        host.RemoveView(old);
        host.AddView(scroll);
    }

    /* ---------- Retour prédictif (Android 14+) : la section suit le geste avant de céder la place au hub ---------- */

    public void BackProgress(float progress, bool fromLeft)
    {
        if (section == null || Ui.ReduceMotion(a)) return;
        // Repère Material : la page rétrécit jusqu'à 90 % et glisse un peu vers le bord opposé au geste.
        var p = Math.Clamp(progress, 0f, 1f);
        var shift = Ui.Dp(a, 24) * p;
        scroll.PivotX = scroll.Width / 2f; scroll.PivotY = scroll.Height / 2f;
        scroll.ScaleX = scroll.ScaleY = 1f - 0.1f * p;
        scroll.TranslationX = fromLeft ? shift : -shift;
        scroll.Alpha = 1f - 0.3f * p;
    }

    public void BackCancelled()
    {
        if (section == null) return;
        scroll.Animate()!.ScaleX(1f).ScaleY(1f).TranslationX(0f).Alpha(1f).SetDuration(200).Start();
    }

    public void Refresh()
    {
        col.RemoveAllViews();
        if (App.Session is not { } s) return;
        var c = a;
        if (section == null) BuildHub(c, s);
        else BuildSub(c, s, section);
    }

    void BuildHub(Context c, VaultSession s)
    {
        col.AddView(Ui.LargeTitle(c, T("Réglages")));
        col.AddView(SearchBox(c, s));
        var full = col;
        // Pendant une recherche, le hub laisse la place aux résultats (même page, pas de nouvel écran).
        hubBody = col = Ui.V(c, 0);
        full.AddView(hubBody);
        results = Ui.V(c, 0);
        results.Visibility = ViewStates.Gone;
        full.AddView(results);

        // Profil à part, en tête : photo, nom et adresse ; le détail est sur la page « Ton profil ».
        var p = s.Data.Profile ?? new Profile();
        var name = p.FullName.Length > 0 ? p.FullName : T("Ton profil");
        col.AddView(Ui.SectionTitle(c, T("Ton profil")));
        var profile = new Ui.Group(c);
        profile.Add(Ui.Row(c, name, p.Email.Length > 0 ? p.Email : T("Photo, nom, adresse e-mail"), leading: ProfilePhoto.Avatar(c, p, name, 56),
            trailing: Ui.Icon(c, Resource.Drawable.ms_chevron_right, 22), click: () => OpenSection("account")));
        col.AddView(profile);
        col.AddView(Ui.SectionTitle(c, T("Réglages de l'app")));

        // Remplissage + Sécurité en tête, puis le reste — mêmes familles qu'avant.
        var hub = new Ui.Group(c);
        foreach (var (key, title, sub, icon, tint) in HubSections())
            hub.Add(Ui.Row(c, title, sub, icon, Ui.Icon(c, Resource.Drawable.ms_chevron_right, 22), () => OpenSection(key), tint, tintedIcon: true));
        col.AddView(hub);
        col = full;
        if (query.Length > 0) ShowResults(c, s);
    }

    /// <summary>Familles du hub : clé, titre, résumé, icône, couleur (le compte est à part, en tête).</summary>
    static (string Key, string Title, string Sub, int Icon, int Tint)[] HubSections() =>
    [
        ("fill", T("Remplissage"), T("Service, clavier, enregistrement"), Resource.Drawable.ms_keyboard_fill, Tint.Fill),
        ("security", T("Sécurité"), T("Biométrie, verrouillage, kit d'urgence"), Resource.Drawable.ms_fingerprint_fill, Tint.Security),
        ("sync", T("Synchronisation"), T("Cloud perso — pas de compte asukey"), Resource.Drawable.ms_cloud_sync_fill, Tint.Sync),
        ("vaults", T("Coffres"), T("Organiser et créer des coffres"), Resource.Drawable.ms_folder, Tint.Vaults),
        ("watch", T("Sentinelle"), T("Fuites, clés d'accès, échéances"), Resource.Drawable.ms_shield_fill, Tint.Watch),
        ("gen", T("Générateur"), T("Mots de passe, alias e-mail"), Resource.Drawable.ms_password_fill, Tint.Gen),
        ("look", T("Apparence"), T("Thème, couleurs, langue"), Resource.Drawable.ms_palette_fill, Tint.Look),
        ("data", T("Importer et exporter"), T("Autres gestionnaires, KeePass, CXF, CSV"), Resource.Drawable.ms_inventory_2_fill, Tint.Data),
        ("about", T("À propos"), T("Version {0}", App.Version), Resource.Drawable.ms_info_fill, Tint.About),
    ];

    /* ---------- Recherche dans les réglages (comme le bouton « Données » de Google Health) ---------- */
    string query = "";
    LinearLayout? hubBody, results;

    /// <summary>Champ « Rechercher dans les réglages » en pilule, sous le titre du hub.</summary>
    View SearchBox(Context c, VaultSession s)
    {
        var edit = new EditText(c)
        {
            Hint = T("Rechercher dans les réglages"),
            Background = null,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            ImeOptions = Android.Views.InputMethods.ImeAction.Search,
        };
        edit.SetSingleLine(true);
        Ui.SetAppearance(edit, Ui.ResId(c, Resource.Attribute.textAppearanceBodyLarge));
        edit.SetTextColor(Ui.C(Ui.OnSurface(c)));
        edit.SetHintTextColor(Ui.C(Ui.Muted(c)));
        edit.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        edit.Text = query;
        var clear = Ui.IconButton(c, Resource.Drawable.ms_close, T("Effacer la recherche"), () => edit.Text = "");
        clear.Visibility = query.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        var row = Ui.H(c, 12, Ui.Icon(c, Resource.Drawable.ms_search, 24, Ui.Muted(c)), edit, clear);
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Ui.Dp(c, 56));
        Ui.Pad(row, 16, 0, 4, 0);
        row.Background = Ui.Round(c, Ui.Raised(c), 28);
        row.Click += (_, _) => { edit.RequestFocus(); Keyboard(edit, true); };
        edit.TextChanged += (_, _) =>
        {
            var q = edit.Text ?? "";
            if (q == query) return;
            query = q;
            clear.Visibility = q.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
            ShowResults(c, s);
        };
        edit.EditorAction += (_, e) => { Keyboard(edit, false); e.Handled = true; };
        return Ui.Margins(row, c, 16, 8, 16, 8);
    }

    /// <summary>Résultats : chaque réglage qui contient tous les mots tapés (sans accents), avec sa famille.</summary>
    void ShowResults(Context c, VaultSession s)
    {
        if (hubBody == null || results == null) return;
        var searching = query.Trim().Length > 0;
        if (!Ui.ReduceMotion(a)) TransitionManager.BeginDelayedTransition((ViewGroup)hubBody.Parent!, new MaterialFadeThrough().SetDuration(150));
        hubBody.Visibility = searching ? ViewStates.Gone : ViewStates.Visible;
        results.Visibility = searching ? ViewStates.Visible : ViewStates.Gone;
        results.RemoveAllViews();
        if (!searching) return;
        var terms = ItemSearch.Terms(query);
        var hits = Index(c, s).Where(e => ItemSearch.Contains(ItemSearch.Fold($"{e.Title} {e.Sub} {e.SectionTitle}"), terms)).Take(30).ToList();
        if (hits.Count == 0)
        {
            results.AddView(Ui.Pad(Ui.Small(c, T("Aucun réglage pour « {0} ».", query.Trim())), 32, 16, 32, 0));
            return;
        }
        var g = new Ui.Group(c);
        foreach (var h in hits)
            g.Add(Ui.Row(c, h.Title, h.Title == h.SectionTitle ? h.Sub : $"{h.SectionTitle} › {h.Sub ?? h.Title}", h.Icon,
                Ui.Icon(c, Resource.Drawable.ms_chevron_right, 22), () => OpenFromSearch(h.Key, h.Title == h.SectionTitle ? null : h.Title), h.Tint, tintedIcon: true));
        results.AddView(g);
    }

    /// <summary>
    /// Pour la recherche du coffre (0.4.15) : un index des réglages à interroger pendant que le panneau de recherche
    /// est ouvert (construit une fois, pas à chaque lettre).
    /// </summary>
    public List<(string Key, string SectionTitle, string Title, string? Sub, int Icon, int Tint)> BuildIndex()
        => App.Session is { } s ? Index(a, s) : [];

    /// <summary>Ouvre un réglage trouvé depuis la recherche du coffre (la page Réglages est déjà affichée).</summary>
    public void OpenFound(string key, string? title) => OpenFromSearch(key, title);

    /// <summary>
    /// Tous les réglages : les familles du hub et, pour chacune, les lignes de sa page (construite à blanc, sans
    /// l'afficher). Rien à tenir à jour à la main quand on ajoute un réglage.
    /// </summary>
    List<(string Key, string SectionTitle, string Title, string? Sub, int Icon, int Tint)> Index(Context c, VaultSession s)
    {
        var list = new List<(string, string, string, string?, int, int)>();
        var sections = HubSections().ToList();
        sections.Insert(0, ("account", T("Ton profil"), T("Photo, nom, adresse e-mail"), Resource.Drawable.ms_person, Tint.Account));
        var keep = col;
        try
        {
            foreach (var (key, title, sub, icon, tint) in sections)
            {
                list.Add((key, title, title, sub, icon, tint));
                col = new LinearLayout(c);
                BuildSection(c, s, key);
                foreach (var g in Groups(col))
                    for (var i = 0; i < g.ChildCount; i++)
                    {
                        var texts = Texts(g.GetChildAt(i)!).ToList();
                        if (texts.Count > 0) list.Add((key, title, texts[0], texts.Count > 1 ? texts[1] : null, icon, tint));
                    }
            }
        }
        finally { col = keep; }
        return list;

        static IEnumerable<Ui.Group> Groups(View v)
        {
            if (v is Ui.Group g) { yield return g; yield break; }
            if (v is ViewGroup vg)
                for (var i = 0; i < vg.ChildCount; i++)
                    foreach (var x in Groups(vg.GetChildAt(i)!)) yield return x;
        }
        // Titre et sous-titre d'une ligne : les textes que la ligne annonce elle-même à TalkBack (pas les initiales d'un avatar).
        static IEnumerable<string> Texts(View v)
        {
            if (v is TextView tv and not CompoundButton && tv.ImportantForAccessibility == ImportantForAccessibility.No && tv.Text is { Length: > 0 } t) yield return t;
            if (v is ViewGroup vg)
                for (var i = 0; i < vg.ChildCount; i++)
                    foreach (var x in Texts(vg.GetChildAt(i)!)) yield return x;
        }
    }

    static void Keyboard(View v, bool show)
    {
        var im = (Android.Views.InputMethods.InputMethodManager)v.Context!.GetSystemService(Context.InputMethodService)!;
        if (show) im.ShowSoftInput(v, Android.Views.InputMethods.ShowFlags.Implicit);
        else im.HideSoftInputFromWindow(v.WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
    }

    /// <summary>Ouvre la page du réglage trouvé, le fait défiler à l'écran et le signale d'un bref surlignage.</summary>
    void OpenFromSearch(string key, string? title)
    {
        if (a.CurrentFocus is { } f) Keyboard(f, false);
        query = "";
        OpenSection(key);
        if (title == null) return;
        var target = FindRow(col, title);
        if (target == null) return;
        scroll.PostDelayed(() =>
        {
            var y = 0;
            for (View? v = target; v != null && v != col; v = v.Parent as View) y += v.Top;
            scroll.SmoothScrollTo(0, Math.Max(0, y - Ui.Dp(a, 96)));
            target.Pressed = true;
            target.PostDelayed(() => target.Pressed = false, 650);
        }, 350);

        static View? FindRow(View v, string title)
        {
            if (v.Parent is Ui.Group && v.Clickable && (v.ContentDescription ?? "").StartsWith(title, StringComparison.Ordinal)) return v;
            if (v is ViewGroup vg)
                for (var i = 0; i < vg.ChildCount; i++)
                    if (FindRow(vg.GetChildAt(i)!, title) is { } hit) return hit;
            return null;
        }
    }

    void BuildSub(Context c, VaultSession s, string key)
    {
        var title = key switch
        {
            "fill" => T("Remplissage"),
            "security" => T("Sécurité"),
            "sync" => T("Synchronisation"),
            "vaults" => T("Coffres"),
            "watch" => T("Sentinelle"),
            "gen" => T("Générateur"),
            "look" => T("Apparence"),
            "data" => T("Importer et exporter"),
            "account" => T("Ton profil"),
            "about" => T("À propos"),
            _ => T("Réglages"),
        };
        var back = Ui.IconButton(c, Resource.Drawable.ms_arrow_back, T("Retour"), () => OpenSection(null));
        var head = Ui.H(c, 4, back, Ui.LargeTitle(c, title));
        head.SetGravity(GravityFlags.CenterVertical);
        Ui.Pad(head, 4, 0, 8, 0);
        col.AddView(head);

        BuildSection(c, s, key);
    }

    void BuildSection(Context c, VaultSession s, string key)
    {
        switch (key)
        {
            case "fill": BuildFill(c); break;
            case "security": BuildSecurity(c, s); break;
            case "sync": BuildSync(c); break;
            case "vaults": BuildVaults(c, s); break;
            case "watch": BuildWatch(c); break;
            case "gen": BuildGen(c); break;
            case "look": BuildLook(c); break;
            case "data": BuildData(c); break;
            case "account": BuildAccount(c, s); break;
            case "about": BuildAbout(c); break;
            default: OpenSection(null); break;
        }
    }

    void BuildSecurity(Context c, VaultSession s)
    {
        var sec = new Ui.Group(c);
        if (BiometricUnlock.IsAvailable(c))
            Toggle(sec, T("Déverrouillage biométrique"), T("Empreinte ou visage, clé gardée dans la puce de sécurité"), Resource.Drawable.ms_fingerprint_fill, App.Biometric.IsEnrolled, on =>
            {
                if (on) App.Biometric.Enroll(a, s.ExportKeyForWrapping(), ok => { if (ok) App.Biometric.Tag(s.SeenKey); Refresh(); });
                else { App.Biometric.Disable(); Refresh(); }
            }, Tint.Security);
        var lockOptions = new[] { 0, 30, 60, 300, 600, 3600, -1 };
        sec.Add(Ui.Row(c, T("Verrouillage automatique"), LockLabel(App.Prefs.LockAfterSeconds), Resource.Drawable.ms_timer_fill, null, async () =>
        {
            var i = await Ui.ChoiceAsync(c, T("Verrouiller le coffre"), lockOptions.Select(LockLabel).ToList(), Array.IndexOf(lockOptions, App.Prefs.LockAfterSeconds));
            if (i >= 0) { App.Prefs.LockAfterSeconds = lockOptions[i]; App.SavePrefs(); Refresh(); }
        }, Tint.Security, tintedIcon: true));
        var clipOptions = new[] { 15, 30, 60, 120, 0 };
        string ClipLabel(int x) => x == 0 ? T("Jamais") : T("Après {0} secondes", x);
        sec.Add(Ui.Row(c, T("Effacer le presse-papiers"), ClipLabel(App.Settings.ClipboardSeconds), Resource.Drawable.ms_content_paste_off_fill, null, async () =>
        {
            var i = await Ui.ChoiceAsync(c, T("Effacer le presse-papiers"), clipOptions.Select(ClipLabel).ToList(), Array.IndexOf(clipOptions, App.Settings.ClipboardSeconds));
            if (i >= 0) { App.Settings.ClipboardSeconds = clipOptions[i]; App.SaveSettings(); Refresh(); }
        }, Tint.Security, tintedIcon: true));
        Toggle(sec, T("Autoriser les captures d'écran"), T("Bloquées par défaut, aperçu masqué dans les apps récentes"), Resource.Drawable.ms_visibility_fill, App.Prefs.AllowScreenshots, on =>
        {
            App.Prefs.AllowScreenshots = on; App.SavePrefs();
            a.ApplyScreenshotPolicy();
        }, Tint.Security);
        sec.Add(Ui.Row(c, T("Changer le mot de passe maître"), null, Resource.Drawable.ms_lock_reset_fill, null, () => _ = Flows.ChangeMasterPasswordAsync(a), Tint.Security, tintedIcon: true));
        sec.Add(Ui.Row(c, T("Clé secrète"), s.HasSecretKey ? T("Activée : chaque nouvel appareil la demande une fois") : T("Désactivée"), Resource.Drawable.ms_encrypted_fill, null, () => _ = Flows.ToggleSecretKeyAsync(a), Tint.Security, tintedIcon: true));
        sec.Add(Ui.Row(c, T("Kit d'urgence"), s.HasRecovery ? T("Nouvelle clé de récupération et PDF à imprimer") : T("Aucune clé de récupération : crée-la maintenant"), Resource.Drawable.ms_emergency_fill, null, () => _ = Flows.NewRecoveryCodeAsync(a), Tint.Security, tintedIcon: true));
        col.AddView(sec);
    }

    void BuildFill(Context c)
    {
        var fill = new Ui.Group(c);
        var active = Flows.IsAutofillService(c);
        fill.Add(Ui.Row(c, T("Remplissage automatique"), active ? T("asukey remplit les identifiants dans les apps et Chrome") : T("Choisis asukey comme service de remplissage"),
            Resource.Drawable.ms_keyboard_fill, Ui.Icon(c, active ? Resource.Drawable.ms_check_circle : Resource.Drawable.ms_open_in_new, 22, active ? Ui.Good(c) : null), () => Flows.OpenAutofillSettings(a), Tint.Fill, tintedIcon: true));
        if (Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake)
            fill.Add(Ui.Row(c, T("Clés d'accès et mots de passe"), T("asukey comme fournisseur dans « Mots de passe, clés d'accès et comptes »"), Resource.Drawable.ms_passkey_fill,
                Ui.Icon(c, Resource.Drawable.ms_open_in_new, 22), () => Flows.OpenCredentialSettings(a), Tint.Fill, tintedIcon: true));
        Toggle(fill, T("Suggestions dans le clavier"), T("Les identifiants s'affichent au-dessus du clavier"), Resource.Drawable.ms_keyboard_fill, App.Prefs.InlineSuggestions, on => { App.Prefs.InlineSuggestions = on; App.SavePrefs(); }, Tint.Fill);
        Toggle(fill, T("Proposer d'enregistrer"), T("Après une connexion avec un nouvel identifiant"), Resource.Drawable.ms_add_circle_fill, App.Settings.AutofillSavePrompt, on => { App.Settings.AutofillSavePrompt = on; App.SaveSettings(); }, Tint.Fill);
        if (App.Settings.AutofillNeverSave.Count > 0)
            fill.Add(Ui.Row(c, T("Sites jamais enregistrés"), string.Join(", ", App.Settings.AutofillNeverSave.Take(3)) + (App.Settings.AutofillNeverSave.Count > 3 ? "…" : ""), Resource.Drawable.ms_block_fill, null, async () =>
            {
                var i = await Ui.ChoiceAsync(c, T("Retirer de la liste"), App.Settings.AutofillNeverSave.ToList());
                if (i >= 0) { App.Settings.AutofillNeverSave.RemoveAt(i); App.SaveSettings(); Refresh(); }
            }, Tint.Fill, tintedIcon: true));
        col.AddView(fill);
    }

    void BuildSync(Context c)
    {
        var sync = new Ui.Group(c);
        if (App.Settings.Cloud is { } link)
        {
            sync.Add(Ui.Row(c, $"{CloudApps.Name(link.Provider)} · {link.Account}",
                link.LastError is { Length: > 0 } err ? err : T("Dernière synchro {0} · {1}", Ago(link.LastSync), link.FolderPath + "/" + link.FileName),
                Resource.Drawable.ms_cloud_sync_fill, Ui.Icon(c, Resource.Drawable.ms_sync, 22), async () =>
                {
                    var msg = await App.Cloud.SyncNowAsync();
                    if (App.Session?.TravelConflict == true)
                    {
                        if (!await Flows.ResolveTravelConflictAsync(c)) { Refresh(); return; }
                        msg = await App.Cloud.SyncNowAsync();
                    }
                    Ui.Snack(View, msg ?? T("Coffre synchronisé"));
                    Refresh();
                }, Tint.Sync, tintedIcon: true));
            sync.Add(Ui.Row(c, T("Se déconnecter"), T("Le coffre reste sur ce téléphone"), Resource.Drawable.ms_link_off_fill, null, async () =>
            {
                if (await Ui.ConfirmAsync(c, T("Arrêter la synchronisation ?"), T("Ce téléphone ne recevra plus les modifications de tes autres appareils."), T("Arrêter"), destructive: true))
                { App.Cloud.Disconnect(); Refresh(); }
            }, Tint.Sync, tintedIcon: true));
        }
        else
            foreach (var pr in CloudApps.Direct)
            {
                var provider = pr;
                sync.Add(Ui.Row(c, T("Synchroniser avec {0}", CloudApps.Name(pr)), OnboardingActivity.ProviderHint(pr),
                    provider == "webdav" ? Resource.Drawable.ms_dns_fill : Resource.Drawable.ms_cloud_fill, null,
                    () => _ = Flows.ConnectCloudAsync(a, provider, linkCurrent: true, done: Refresh), Tint.Sync, tintedIcon: true));
            }
        col.AddView(sync);
    }

    void BuildVaults(Context c, VaultSession s)
    {
        var vaults = new Ui.Group(c);
        foreach (var v in s.Vaults)
        {
            var vv = v;
            var count = s.Items.Count(i => i.IsActive && i.VaultId == v.Id);
            var tint = Ui.ParseColor(v.Color, Tint.Vaults);
            vaults.Add(Ui.Row(c, v.Name, v.Shared ? (count == 1 ? T("Partagé · 1 élément") : T("Partagé · {0} éléments", count)) : count == 1 ? T("1 élément") : T("{0} éléments", count), Ui.VaultIcon(v.IconKey), null, async () =>
            {
                if (v.Shared) { await Ui.InfoAsync(c, v.Name, T("Les coffres partagés se gèrent depuis asukey pour Windows.")); return; }
                var i = await Ui.ChoiceAsync(c, vv.Name, [T("Afficher ses éléments"), T("Renommer et couleur"), T("Supprimer")]);
                if (i == 0) a.ShowList("vault:" + vv.Id, vv.Name);
                else if (i == 1) await Flows.EditVaultAsync(a, vv.Id);
                else if (i == 2) await Flows.DeleteVaultAsync(a, vv.Id);
            }, tint, tintedIcon: true));
        }
        vaults.Add(Ui.Row(c, T("Nouveau coffre"), null, Resource.Drawable.ms_add_circle_fill, null, () => _ = Flows.EditVaultAsync(a, null), Tint.Vaults, tintedIcon: true));
        col.AddView(vaults);
    }

    void BuildWatch(Context c)
    {
        var watch = new Ui.Group(c);
        Toggle(watch, T("Vérifier les fuites de données"), T("Have I Been Pwned, par k-anonymat : ton mot de passe ne quitte jamais le téléphone"), Resource.Drawable.ms_shield_lock_fill, App.Settings.BreachCheck,
            on => { App.Settings.BreachCheck = on; App.SaveSettings(); if (!on) { App.Breaches = null; App.InvalidateReport(); } }, Tint.Watch);
        Toggle(watch, T("Sites qui acceptent les clés d'accès"), T("Liste publique passkeys.2fa.directory, téléchargée chaque semaine"), Resource.Drawable.ms_passkey_fill, App.Settings.PasskeyDirectory,
            on => { App.Settings.PasskeyDirectory = on; App.SaveSettings(); if (!on) PasskeyDirectory.Load("{}"); App.InvalidateReport(); }, Tint.Watch);
        Toggle(watch, T("Échéances en notification"), T("Cartes et documents qui expirent dans les 30 jours"), Resource.Drawable.ms_notifications_fill, App.Settings.ExpiryNotifications,
            on => { App.Settings.ExpiryNotifications = on; App.SaveSettings(); }, Tint.Watch);
        col.AddView(watch);
    }

    void BuildGen(Context c)
    {
        var gen = new Ui.Group(c);
        gen.Add(Ui.Row(c, T("Ouvrir le générateur"), T("Mot de passe, phrase, nom d'utilisateur, alias"), Resource.Drawable.ms_password_fill, Ui.Icon(c, Resource.Drawable.ms_chevron_right),
            () => GeneratorSheet.Show(a), Tint.Gen, tintedIcon: true));
        gen.Add(Ui.Row(c, T("Service d'alias e-mail"), App.Settings.AliasService.Length > 0 ? EmailAliases.Label(App.Settings.AliasService) : T("Aucun"), Resource.Drawable.ms_alternate_email, null, () => _ = AliasServiceAsync(), Tint.Gen, tintedIcon: true));
        gen.Add(Ui.Row(c, T("Adresse de base des alias « +site »"), App.Settings.AliasEmail.Length > 0 ? App.Settings.AliasEmail : T("Non définie"), Resource.Drawable.ms_mail, null, async () =>
        {
            var v = await Ui.PromptAsync(c, T("Adresse de base"), T("prenom@exemple.fr"), App.Settings.AliasEmail, input: InputTypes.ClassText | InputTypes.TextVariationEmailAddress,
                message: T("Les alias « prenom+site@exemple.fr » arrivent dans ta boîte habituelle."));
            if (v != null) { App.Settings.AliasEmail = v.Trim(); App.SaveSettings(); Refresh(); }
        }, Tint.Gen, tintedIcon: true));
        col.AddView(gen);
    }

    void BuildLook(Context c)
    {
        var themeCard = Ui.V(c, 12);
        themeCard.AddView(Ui.H(c, 12, Ui.TintedCircle(c, Resource.Drawable.ms_dark_mode_fill, Tint.Look), Ui.Title(c, T("Thème"))));
        var themeGroup = new MaterialButtonToggleGroup(c, null, Resource.Attribute.materialButtonToggleGroupStyle)
        {
            SingleSelection = true, SelectionRequired = true,
        };
        var themeOpts = new (int Id, string Key, string Label)[]
        {
            (1, "system", T("Système")), (2, "light", T("Clair")), (3, "dark", T("Sombre")),
        };
        foreach (var (id, _, label) in themeOpts)
        {
            var b = new MaterialButton(c, null, Resource.Attribute.materialButtonOutlinedStyle) { Id = id, Text = label };
            themeGroup.AddView(b, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        }
        themeGroup.LayoutParameters = Ui.Lp();
        var currentThemeId = App.Settings.Theme switch { "light" => 2, "dark" => 3, _ => 1 };
        themeGroup.Check(currentThemeId);
        themeGroup.ButtonChecked += (_, e) =>
        {
            if (!e.P2) return;
            var key = e.P1 switch { 2 => "light", 3 => "dark", _ => "system" };
            if (App.Settings.Theme == key) return;
            App.Settings.Theme = key; App.SaveSettings();
            a.TakeSnapshot(); // AppCompat reconstruit l'écran : fondu clair ↔ sombre au lieu d'un flash
            ((MainApplication)a.Application!).ApplyTheme();
        };
        themeCard.AddView(themeGroup);
        var preview = Ui.H(c, 8,
            ColorSwatch(c, Ui.Surface(c), T("Surface")),
            ColorSwatch(c, Ui.Container(c), T("Conteneur")),
            ColorSwatch(c, Ui.Primary(c), T("Primaire")));
        themeCard.AddView(preview);
        col.AddView(Ui.Margins(Ui.Card(c, Ui.Pad(themeCard, 16, 16, 16, 16), radiusDp: 20), c, 16, 0, 16, 0));

        var look = new Ui.Group(c);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
        {
            var colorPreview = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 28), Ui.Dp(c, 28)) };
            colorPreview.Background = Ui.Round(c, Ui.Primary(c), 14);
            colorPreview.ContentDescription = T("Aperçu des couleurs");
            look.Add(Ui.Row(c, T("Couleurs"), App.Prefs.Colors == "wallpaper" ? T("Couleurs du fond d'écran (Material You)") : T("Bleu asukey"),
                Resource.Drawable.ms_palette_fill, colorPreview, async () =>
            {
                var i = await Ui.ChoiceAsync(c, T("Couleurs"), [T("Bleu asukey"), T("Couleurs du fond d'écran (Material You)")], App.Prefs.Colors == "wallpaper" ? 1 : 0);
                if (i < 0) return;
                App.Prefs.Colors = i == 1 ? "wallpaper" : "asukey"; App.SavePrefs();
                ((MainApplication)a.Application!).ApplyTheme();
                a.RecreateSmoothly();
            }, Tint.Look, tintedIcon: true));
        }
        Toggle(look, T("Logos des sites"), T("Téléchargés depuis chaque site, sans service tiers"), Resource.Drawable.ms_language_fill, App.Settings.SiteLogos,
            on => { App.Settings.SiteLogos = on; App.SaveSettings(); if (!on) SiteLogos.Clear(); App.RaiseChanged(); }, Tint.Look);
        look.Add(Ui.Row(c, T("Langue"), App.Settings.Language switch { "fr" => "Français", "en" => "English", "es" => "Español", _ => T("Selon le système") }, Resource.Drawable.ms_translate_fill, null, async () =>
        {
            var opts = new[] { "", "fr", "en", "es" };
            var i = await Ui.ChoiceAsync(c, T("Langue"), [T("Selon le système"), "Français", "English", "Español"], Array.IndexOf(opts, App.Settings.Language));
            if (i < 0) return;
            App.Settings.Language = opts[i]; App.SaveSettings();
            L10n.Apply(App.Settings.Language);
            a.RecreateSmoothly();
        }, Tint.Look, tintedIcon: true));
        col.AddView(look);
    }

    void BuildData(Context c)
    {
        var data = new Ui.Group(c);
        data.Add(Ui.Row(c, T("Importer"), T("Fichiers d'autres gestionnaires, KeePass, navigateurs…"), Resource.Drawable.ms_upload_file_fill, null, () => _ = Flows.ImportAsync(a), Tint.Data, tintedIcon: true));
        data.Add(Ui.Row(c, T("Exporter"), T("asukey chiffré, KeePass, CXF, CSV"), Resource.Drawable.ms_download_fill, null, () => _ = Flows.ExportAsync(a), Tint.Data, tintedIcon: true));
        col.AddView(data);
    }

    void BuildAccount(Context c, VaultSession s)
    {
        var p = s.Data.Profile ?? new Profile();
        var name = p.FullName.Length > 0 ? p.FullName : T("Ton profil");

        // Photo en grand, au centre : le glyphe appareil photo sur l'avatar vide remplace le bouton « Ajouter une photo ».
        var avatar = ProfilePhoto.Avatar(c, p, name, 104, editable: true);
        if (FindInitials(avatar) is { } initials) initials.SetTextSize(Android.Util.ComplexUnitType.Sp, 36);
        Ui.AsButton(avatar, p.Photo == null ? T("Ajouter une photo") : T("Changer la photo du profil"));
        avatar.Click += (_, _) => _ = ChangePhotoAsync();
        var who = Ui.V(c, 12, avatar, Ui.Text(c, name, Resource.Attribute.textAppearanceHeadlineSmall));
        who.SetGravity(GravityFlags.CenterHorizontal);
        col.AddView(Ui.Pad(who, 16, 8, 16, 8));

        // Un seul terme : « Ton profil » (page + dialogue d'édition) — plus de « Tes informations » en parallèle.
        var info = new Ui.Group(c);
        info.Add(Ui.Row(c, T("Nom"), p.FullName.Length > 0 ? p.FullName : T("Ajouter"), Resource.Drawable.ms_person, null, () => _ = EditProfileAsync(), Tint.Account, tintedIcon: true));
        info.Add(Ui.Row(c, T("Adresse e-mail"), p.Email.Length > 0 ? p.Email : T("Ajouter"), Resource.Drawable.ms_mail, null, () => _ = EditProfileAsync(), Tint.Account, tintedIcon: true));
        info.Add(Ui.Row(c, T("Téléphone"), p.Phone.Length > 0 ? p.Phone : T("Ajouter"), Resource.Drawable.ms_call, null, () => _ = EditProfileAsync(), Tint.Account, tintedIcon: true));
        col.AddView(info);
        col.AddView(Ui.Pad(Ui.Small(c, T("Gardés chiffrés dans ton coffre et synchronisés avec tes autres appareils. Pas de compte asukey.")), 32, 8, 32, 0));

        // Identité et carte proposées en premier dans les formulaires (même réglage que le profil sur Windows).
        col.AddView(Ui.SectionTitle(c, T("Remplissage des formulaires")));
        var fill = new Ui.Group(c);
        fill.Add(DefaultFillRow(c, s, Categories.Identity, T("Identité par défaut"), T("Aucune identité"), Resource.Drawable.ms_badge));
        fill.Add(DefaultFillRow(c, s, Categories.Card, T("Carte de paiement par défaut"), T("Aucune carte"), Resource.Drawable.ms_credit_card));
        col.AddView(fill);
        col.AddView(Ui.Pad(Ui.Small(c, T("Proposées en premier dans les formulaires d'adresse et de paiement, dans les apps et les navigateurs.")), 32, 8, 32, 0));

        col.AddView(Ui.SectionTitle(c, T("Ce téléphone")));
        var acc = new Ui.Group(c);
        acc.Add(Ui.Row(c, T("Verrouiller maintenant"), null, Resource.Drawable.ms_lock_fill, null, App.Lock, Tint.Account, tintedIcon: true));
        acc.Add(Ui.Row(c, T("Oublier ce coffre sur ce téléphone"), T("Efface la copie locale ; ton coffre reste sur tes autres appareils et dans ton cloud"),
            Resource.Drawable.ms_logout_fill, null, () => _ = ForgetAsync(), Ui.Error(c), tintedIcon: true));
        col.AddView(acc);
    }

    /// <summary>Ligne « Identité / Carte par défaut » : choisir parmi celles du coffre, ou en créer une s'il n'y en a aucune.</summary>
    LinearLayout DefaultFillRow(Context c, VaultSession s, string category, string title, string none, int icon)
    {
        var current = s.DefaultFill(category);
        return Ui.Row(c, title, current?.Title ?? none, icon, null, async () =>
        {
            var items = s.Items.Where(i => i.IsActive && i.Category == category)
                .OrderByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (items.Count == 0)
            {
                a.StartActivity(new Android.Content.Intent(a, typeof(EditActivity)).PutExtra("category", category));
                return;
            }
            var labels = items.Select(i => FormFill.Summary(i) is { Length: > 0 } sub ? $"{i.Title} · {sub}" : i.Title).ToList();
            var pick = await Ui.ChoiceAsync(c, title, labels, items.FindIndex(i => i.Id == current?.Id));
            if (pick < 0) return;
            s.SetDefaultFill(category, items[pick].Id);
            Refresh();
        }, Tint.Account, tintedIcon: true);
    }

    async Task ChangePhotoAsync()
    {
        if (await ProfilePhoto.ChooseAsync(a)) Refresh();
    }

    /// <summary>Retrouve le TextView d'initiales sous un éventuel cadre badge photo.</summary>
    static TextView? FindInitials(View v)
    {
        if (v is TextView tv) return tv;
        if (v is ViewGroup vg)
            for (var i = 0; i < vg.ChildCount; i++)
                if (FindInitials(vg.GetChildAt(i)!) is { } hit) return hit;
        return null;
    }

    void BuildAbout(Context c)
    {
        var about = new Ui.Group(c);
        about.Add(Ui.Row(c, T("asukey pour Android"), T("Version {0}", App.Version), Resource.Drawable.ms_info_fill, null, () => Flows.OpenUrl(c, "https://asukey.com"), Tint.About, tintedIcon: true));
        about.Add(Ui.Row(c, T("Licences"), T("Material Symbols, listes publiques et bibliothèques utilisées"), Resource.Drawable.ms_description_fill, null, () => _ = Ui.InfoAsync(c, T("Licences"), Licenses), Tint.About, tintedIcon: true));
        col.AddView(about);
    }

    static View ColorSwatch(Context c, int color, string label)
    {
        var swatch = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 36), Ui.Dp(c, 36)), ContentDescription = label };
        swatch.Background = Ui.Round(c, color, 12);
        return swatch;
    }

    const string Licenses =
        "Material Symbols — Google, Apache 2.0\n" +
        "Material Components for Android — Google, Apache 2.0\n" +
        "AndroidX — Google, Apache 2.0\n" +
        "Règles de mots de passe — apple/password-manager-resources, MIT\n" +
        "Sites à clés d'accès — 2factorauth/passkeys (passkeys.2fa.directory), CC BY 4.0\n" +
        "Liste des suffixes publics — Mozilla, MPL 2.0\n" +
        ".NET pour Android — Microsoft, MIT";

    async Task EditProfileAsync()
    {
        if (App.Session is not { } s) return;
        var p = s.Data.Profile ?? new Profile();
        var first = Ui.Field(a, T("Prénom"), out var f, p.FirstName, input: InputTypes.ClassText | InputTypes.TextFlagCapWords);
        var last = Ui.Field(a, T("Nom"), out var l, p.LastName, input: InputTypes.ClassText | InputTypes.TextFlagCapWords);
        var mail = Ui.Field(a, T("Adresse e-mail"), out var m, p.Email, input: InputTypes.ClassText | InputTypes.TextVariationEmailAddress);
        var phone = Ui.Field(a, T("Téléphone"), out var ph, p.Phone, input: InputTypes.ClassPhone);
        var box = Ui.V(a, 12, first, last, mail, phone);
        Ui.Pad(box, 24, 8, 24, 0);
        var tcs = new TaskCompletionSource<bool>();
        new Google.Android.Material.Dialog.MaterialAlertDialogBuilder(a).SetTitle(T("Ton profil"))!.SetView(box)!
            .SetPositiveButton(T("Enregistrer"), (_, _) => tcs.TrySetResult(true))!
            .SetNegativeButton(T("Annuler"), (_, _) => tcs.TrySetResult(false))!.Show();
        if (!await tcs.Task) return;
        var np = new Profile
        {
            FirstName = f.Text?.Trim() ?? "", LastName = l.Text?.Trim() ?? "", Email = m.Text?.Trim() ?? "", Phone = ph.Text?.Trim() ?? "",
            Photo = p.Photo, DefaultIdentity = p.DefaultIdentity, DefaultCard = p.DefaultCard, Created = p.Created, Extra = p.Extra,
        };
        s.UpdateProfile(np);
        App.Settings.RememberAccount(App.VaultPath, np.FullName, np.Email);
        App.SaveSettings();
        Refresh();
    }

    async Task AliasServiceAsync()
    {
        var services = new List<string> { "" };
        services.AddRange(EmailAliases.Services);
        var i = await Ui.ChoiceAsync(a, T("Service d'alias e-mail"), services.Select(x => x.Length == 0 ? T("Aucun") : EmailAliases.Label(x)).ToList(), services.IndexOf(App.Settings.AliasService));
        if (i < 0) return;
        var service = services[i];
        if (service.Length == 0) { App.Settings.AliasService = ""; App.Settings.AliasToken = ""; App.SaveSettings(); Refresh(); return; }
        var token = await Ui.PromptAsync(a, EmailAliases.Label(service), T("Jeton d'API"), secret: true,
            message: T("Crée un jeton sur {0}. Il reste chiffré sur ce téléphone.", EmailAliases.TokenPage(service)));
        if (string.IsNullOrWhiteSpace(token)) return;
        App.Settings.AliasService = service;
        App.Settings.AliasToken = DeviceProtector.Protect(token.Trim());
        if (service == EmailAliases.Addy)
            App.Settings.AliasDomain = (await Ui.PromptAsync(a, "addy.io", T("Domaine des alias (facultatif)"), App.Settings.AliasDomain, input: InputTypes.ClassText | InputTypes.TextVariationUri))?.Trim() ?? App.Settings.AliasDomain;
        App.SaveSettings();
        Refresh();
    }

    async Task ForgetAsync()
    {
        var synced = App.Settings.Cloud != null;
        if (!await Ui.ConfirmAsync(a, T("Oublier ce coffre ?"),
                synced ? T("La copie de ce téléphone est effacée. Ton coffre reste dans ton cloud et sur tes autres appareils.")
                       : T("Ce coffre n'est pas synchronisé : sans export ni autre appareil, ses données seront perdues."),
                T("Oublier"), destructive: true)) return;
        if (!synced && await Flows.ConfirmMasterPasswordAsync(a, T("Pour effacer le coffre de ce téléphone.")) == null) return;
        App.Lock();
        App.Biometric.Disable();
        WipeLocalVaultFiles();
        App.Prefs.AppSites.Clear();
        App.Prefs.TrustedLookalikes.Clear();
        App.Prefs.BiometricAsked = false;
        App.Prefs.AutofillBannerDismissed = false;
        App.Prefs.RecentSearches.Clear();
        (App.Prefs.ScoreHistory ??= []).Clear();
        App.SavePrefs();
        App.Settings.Cloud = null;
        App.Settings.Accounts.Clear();
        App.SaveSettings();
        a.SwitchTo(new Intent(a, typeof(OnboardingActivity)).AddFlags(ActivityFlags.ClearTask | ActivityFlags.NewTask));
    }

    /// <summary>Efface coffre, copies temporaires, clés secrètes et compteurs anti-rollback locaux.</summary>
    static void WipeLocalVaultFiles()
    {
        var dir = App.DataDir;
        foreach (var f in new[]
                 {
                     App.VaultPath, App.VaultPath + ".bak",
                     Path.Combine(dir, "secret-keys.json"), Path.Combine(dir, "seen.json"),
                 })
            try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { }
        try { if (Directory.Exists(App.VaultPath + ".pj")) Directory.Delete(App.VaultPath + ".pj", true); } catch (IOException) { }
        try
        {
            foreach (var f in Directory.EnumerateFiles(Path.Combine(dir, "vault"), "*", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(f);
                if (name.StartsWith(".ancien", StringComparison.Ordinal) || name.StartsWith(".avant", StringComparison.Ordinal)
                    || name.Contains("telechargement", StringComparison.Ordinal) || name.EndsWith(".vault", StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f); } catch (IOException) { }
            }
        }
        catch (IOException) { }
    }
}
