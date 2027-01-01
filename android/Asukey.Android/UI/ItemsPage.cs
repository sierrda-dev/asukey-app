using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.RecyclerView.Widget;
using AndroidX.SlidingPaneLayout.Widget;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Google.Android.Material.AppBar;
using Google.Android.Material.Card;
using Google.Android.Material.Chip;
using Google.Android.Material.FloatingActionButton;
using Google.Android.Material.LoadingIndicator;
using Google.Android.Material.Search;
using AndroidX.SwipeRefreshLayout.Widget;
using MaterialSearchView = Google.Android.Material.Search.SearchView;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Liste du coffre : SearchBar / SearchView Material 3, rubriques (tout, favoris, coffres, tags, archive,
/// corbeille, alertes Sentinelle), filtres par catégorie, liste segmentée et bouton « Nouvel élément ». Glisser une
/// ligne vers la droite copie le mot de passe, vers la gauche l'identifiant ; tirer la liste vers le bas synchronise.
/// Sur largeur ≥ 600 dp : <see cref="SlidingPaneLayout"/> liste + fiche (<see cref="ItemDetailPage"/>).
/// </summary>
sealed class ItemsPage
{
    readonly MainActivity a;
    public FrameLayout View { get; }
    readonly SearchBar searchBar;
    readonly MaterialSearchView searchView;
    readonly LinearLayout searchContent;
    readonly Google.Android.Material.Button.MaterialButton syncButton;
    readonly LoadingIndicator syncing;
    readonly SwipeRefreshLayout pull;
    readonly TextView avatar;
    readonly ChipGroup chips;
    static bool hintShownThisRun; // une astuce par lancement au plus
    readonly Chip scopeChip, sortChip;
    readonly RecyclerView list;
    readonly Adapter adapter;
    readonly LinearLayout empty;
    readonly ExtendedFloatingActionButton fab;
    readonly FrameLayout autofillBannerHost;
    readonly bool wide;
    readonly SlidingPaneLayout? pane = null;
    readonly FrameLayout detailHost;
    ItemDetailPage? detail;
    string scope = "all";
    string? category;
    string query = "";
    /// <summary>Sélection multiple (0.4.2) : null hors sélection, sinon les éléments cochés.</summary>
    HashSet<string>? selection;
    List<VaultItem> shownItems = [];
    readonly MaterialCardView selectionBar;

    public ItemsPage(MainActivity a)
    {
        this.a = a;
        var c = a;

        // SearchBar Material 3 + SearchView plein écran (retour prédictif natif).
        searchBar = new SearchBar(c) { Hint = T("Rechercher dans asukey") };
        searchBar.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Ui.C(Ui.Raised(c)));
        searchBar.LayoutParameters = new AppBarLayout.LayoutParams(Ui.Match, Ui.Wrap);
        Ui.Margins(searchBar, c, 16, 8, 16, 8);
        // Léger « press » avant le morph SearchBar → SearchView.
        Ui.PressScale(searchBar, 0.985f);
        syncButton = Ui.IconButton(c, Resource.Drawable.ms_sync, T("Synchroniser"), () => _ = SyncAsync());
        var account = App.Settings.Accounts.FirstOrDefault()?.Name ?? "";
        // Disque 40 dp dans une cible tactile 48 dp (TalkBack / doigt).
        avatar = Ui.Initials(c, App.Session?.Data.Profile?.FullName is { Length: > 0 } n ? n : account, 40);
        avatar.TextSize = 14;
        avatar.SetMinimumWidth(Ui.Dp(c, 48));
        avatar.SetMinimumHeight(Ui.Dp(c, 48));
        avatar.Clickable = true;
        avatar.Focusable = true;
        avatar.Click += (_, _) => ShowAccountMenu(avatar);
        avatar.ContentDescription = T("Profil et verrouillage");
        // Pendant la synchro, l'indicateur Expressive (formes qui se transforment) remplace le bouton.
        syncing = new LoadingIndicator(c) { Visibility = ViewStates.Gone, ContentDescription = T("Synchronisation…") };
        syncing.LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 40), Ui.Dp(c, 40));
        var endActions = Ui.H(c, 4, syncButton, syncing, avatar);
        Ui.Pad(endActions, 0, 0, 8, 0);
        searchBar.AddView(endActions, new AndroidX.AppCompat.Widget.Toolbar.LayoutParams(Ui.Wrap, Ui.Wrap, (int)(GravityFlags.End | GravityFlags.CenterVertical)));

        var appBar = new AppBarLayout(c);
        appBar.SetBackgroundColor(Ui.C(Ui.Page(c)));
        appBar.AddView(searchBar);

        searchView = new MaterialSearchView(c) { Hint = T("Rechercher dans asukey"), AutoShowKeyboard = true };
        searchView.SetupWithSearchBar(searchBar);
        searchContent = Ui.V(c, 8);
        Ui.Pad(searchContent, 0, 8, 0, 24);
        searchView.AddView(searchContent, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        searchView.EditText!.ImportantForAutofill = ImportantForAutofill.No;
        searchView.EditText.ImeOptions = ImeAction.Search;
        searchView.EditText.TextChanged += (_, _) =>
        {
            query = searchView.EditText.Text?.Trim() ?? "";
            searchBar.Text = query;
            RefreshSearchPanel();
            Refresh();
        };
        searchView.EditText.EditorAction += (_, e) =>
        {
            if (e.ActionId != ImeAction.Search) return;
            RememberQuery(query);
            searchView.Hide();
            e.Handled = true;
        };
        searchView.AddTransitionListener(new SearchTransition((_, _, to) =>
        {
            if (to == MaterialSearchView.TransitionState.Hidden)
            {
                RememberQuery(query);
                searchBar.Text = query;
                Refresh();
                settingsIndex = null;
                if (pendingAction is { } act)
                {
                    pendingAction = null;
                    act();
                }
                if (pendingOpenId is { } openId)
                {
                    pendingOpenId = null;
                    ItemActions.OpenItem(a, openId);
                }
            }
            else if (to == MaterialSearchView.TransitionState.Showing)
            {
                RefreshSearchPanel();
                Motion.SearchReveal(searchContent);
            }
        }));

        // Rubrique (menu) et catégories.
        scopeChip = new Chip(c, null, Resource.Attribute.chipStyle) { Text = T("Tous les éléments") };
        scopeChip.SetCloseIconResource(Resource.Drawable.ms_arrow_drop_down);
        scopeChip.CloseIconVisible = true;
        scopeChip.Click += (_, _) => _ = PickScopeAsync();
        // Rubrique en puce (0.4.2) : la croix revient à tous les éléments en gardant la recherche et la catégorie.
        scopeChip.SetOnCloseIconClickListener(new ClickListener(() =>
        {
            if (scope == "all") _ = PickScopeAsync();
            else SetScope("all", T("Tous les éléments"));
        }));
        // Tri (0.4.2), comme le bouton « Trier » de Windows : titre, date de modification ou de création.
        sortChip = new Chip(c, null, Resource.Attribute.chipStyle);
        sortChip.SetChipIconResource(Resource.Drawable.ms_swap_vert);
        sortChip.ChipIconVisible = true;
        sortChip.Click += (_, _) => _ = PickSortAsync();
        chips = new ChipGroup(c) { SingleLine = true };
        chips.AddView(scopeChip);
        chips.AddView(sortChip);
        var chipScroll = new HorizontalScrollView(c) { HorizontalScrollBarEnabled = false };
        chipScroll.AddView(Ui.Pad(chips, 16, 0, 16, 0));

        adapter = new Adapter(this);
        list = new RecyclerView(c);
        // Deux colonnes : les catégories en tuiles côte à côte, tout le reste sur la largeur entière.
        var grid = new GridLayoutManager(c, 2);
        grid.SetSpanSizeLookup(new Spans(i => adapter!.At(i).browseCat != null ? 1 : 2));
        list.SetLayoutManager(grid);
        list.SetAdapter(adapter);
        new ItemTouchHelper(new SwipeToCopy(this)).AttachToRecyclerView(list);
        list.SetClipToPadding(false);
        Ui.Pad(list, 0, 4, 0, 96);

        empty = Ui.V(c, 12);
        empty.SetGravity(GravityFlags.CenterHorizontal);
        Ui.Pad(empty, 32, 48, 32, 32);
        empty.Visibility = ViewStates.Gone;

        autofillBannerHost = new FrameLayout(c);
        // Tirer pour synchroniser (seulement avec un coffre en ligne).
        pull = new SwipeRefreshLayout(c);
        pull.AddView(list, new ViewGroup.LayoutParams(Ui.Match, Ui.Match));
        pull.SetColorSchemeColors(Ui.Primary(c));
        pull.SetProgressBackgroundColorSchemeColor(Ui.ContainerHigh(c));
        pull.Refresh += async (_, _) => { await SyncAsync(); pull.Refreshing = false; };
        var column = Ui.V(c, 0, autofillBannerHost, chipScroll, empty, pull);
        pull.LayoutParameters = Ui.Lp(Ui.Match, 0, 1);
        var body = new FrameLayout(c);
        body.AddView(column, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));

        fab = new ExtendedFloatingActionButton(c, null, Resource.Attribute.extendedFloatingActionButtonSmallStyle) { Text = T("Nouvel élément") };
        fab.SetIconResource(Resource.Drawable.ms_add);
        fab.Click += (_, _) => NewItemSheet.Show(a);
        list.AddOnScrollListener(new ScrollShrink(fab));

        var coord = new CoordinatorLayout(c);
        coord.AddView(appBar, new CoordinatorLayout.LayoutParams(Ui.Match, Ui.Wrap));
        var bodyLp = new CoordinatorLayout.LayoutParams(Ui.Match, Ui.Match) { Behavior = new AppBarLayout.ScrollingViewBehavior() };
        coord.AddView(body, bodyLp);
        coord.AddView(searchView, new CoordinatorLayout.LayoutParams(Ui.Match, Ui.Match));

        var listRoot = new FrameLayout(c);
        listRoot.AddView(coord, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        var fabLp = new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.Bottom | GravityFlags.End);
        fabLp.SetMargins(0, 0, Ui.Dp(c, 16), Ui.Dp(c, 16));
        listRoot.AddView(fab, fabLp);

        // Barre de la sélection multiple, flottante en bas comme les actions groupées de Windows.
        selectionBar = new MaterialCardView(c) { Visibility = ViewStates.Gone, CardElevation = Ui.Dp(c, 6), Radius = Ui.Dp(c, 28) };
        selectionBar.SetCardBackgroundColor(Ui.C(Ui.ContainerHigh(c)));
        var barLp = new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap, GravityFlags.Bottom);
        barLp.SetMargins(Ui.Dp(c, 12), 0, Ui.Dp(c, 12), Ui.Dp(c, 16));
        listRoot.AddView(selectionBar, barLp);

        wide = (c.Resources?.Configuration?.ScreenWidthDp ?? 0) >= 600;
        detailHost = new FrameLayout(c);
        detailHost.SetBackgroundColor(Ui.C(Ui.Page(c)));
        if (wide)
        {
            ShowDetailPlaceholder();
            pane = new SlidingPaneLayout(c);
            // Liste ~360 dp, fiche flexible — côte à côte dès que la largeur le permet.
            pane.AddView(listRoot, new SlidingPaneLayout.LayoutParams(Ui.Dp(c, 360), Ui.Match) { Weight = 1 });
            pane.AddView(detailHost, new SlidingPaneLayout.LayoutParams(Ui.Dp(c, 480), Ui.Match) { Weight = 1 });
            View = new FrameLayout(c);
            View.AddView(pane, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        }
        else
        {
            // Téléphone : fiche en overlay dans le shell (la barre de navigation du bas reste visible).
            detailHost.Visibility = ViewStates.Gone;
            View = new FrameLayout(c);
            View.AddView(listRoot, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
            View.AddView(detailHost, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
        }

        App.Cloud.StatusChanged += UpdateSync;
        UpdateSync();
    }

    public void Detach()
    {
        App.Cloud.StatusChanged -= UpdateSync;
        detail?.Detach();
        detail = null;
    }

    /// <summary>Élément ouvert dans la fiche (volet tablette ou overlay téléphone), ou null.</summary>
    public string? OpenDetailId => detail?.ItemId;

    /// <summary>Id à ouvrir juste après la fermeture animée de la SearchView (évite le « saut »).</summary>
    string? pendingOpenId;
    /// <summary>Raccourci choisi dans la recherche, lancé une fois la SearchView refermée.</summary>
    Action? pendingAction;
    /// <summary>Index des réglages, construit à la première recherche et oublié à la fermeture du panneau.</summary>
    List<(string Key, string SectionTitle, string Title, string? Sub, int Icon, int Tint)>? settingsIndex;

    public void OnHostResume() => detail?.StartTicker();
    public void OnHostPause() => detail?.StopTicker();

    /// <summary>
    /// Affiche la fiche dans le shell (tablette : volet ; téléphone : overlay au-dessus de la liste).
    /// La barre de navigation reste visible. Toujours true si <see cref="detailHost"/> est prêt.
    /// </summary>
    public bool ShowDetail(string id)
    {
        if (wide)
        {
            if (pane == null) return false;
            if (detail?.ItemId == id) { if (pane.IsSlideable && pane.IsOpen) pane.ClosePane(); return true; }
            Ui.FadeThrough(detailHost, () => BindDetail(id));
            if (pane.IsSlideable && pane.IsOpen) pane.ClosePane();
            return true;
        }

        // Téléphone : overlay animé ; la BottomNavigation de MainActivity reste dessous.
        if (detail?.ItemId == id && detailHost.Visibility == ViewStates.Visible) return true;
        if (detailHost.Visibility != ViewStates.Visible)
        {
            BindDetail(id);
            Motion.OpenSheet(detailHost);
        }
        else
            Ui.FadeThrough(detailHost, () => BindDetail(id));
        return true;
    }

    void BindDetail(string id)
    {
        if (detail == null)
        {
            detail = new ItemDetailPage(a, id, CloseDetail);
            detailHost.RemoveAllViews();
            detailHost.AddView(detail.View, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
            detail.StartTicker();
        }
        else
            detail.Show(id);
        if (!wide) detailHost.Visibility = ViewStates.Visible;
    }

    void CloseDetail()
    {
        if (wide)
        {
            detail?.Detach();
            detail = null;
            Ui.FadeThrough(detailHost, ShowDetailPlaceholder);
            if (pane is { IsSlideable: true } p && !p.IsOpen) p.OpenPane();
            return;
        }

        if (detail == null && detailHost.Visibility != ViewStates.Visible) return;
        var closing = detail;
        detail = null;
        closing?.Detach();
        Motion.CloseSheet(detailHost, () =>
        {
            detailHost.RemoveAllViews();
            detailHost.Visibility = ViewStates.Gone;
            detailHost.Alpha = 1f;
            detailHost.TranslationX = 0f;
        });
    }

    void ShowDetailPlaceholder()
    {
        detailHost.RemoveAllViews();
        var hint = Ui.V(a, 8,
            Ui.TintedCircle(a, Resource.Drawable.ms_lock_fill, Ui.Primary(a), 56, 28),
            Ui.Title(a, T("Sélectionne un élément")),
            Ui.Small(a, T("La fiche s'affiche ici, à côté de la liste.")));
        hint.SetGravity(GravityFlags.CenterHorizontal);
        var card = Ui.Pad(hint, 24, 48, 24, 24);
        detailHost.AddView(card, new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.Center));
    }

    void UpdateSync()
    {
        var cloud = App.Settings.Cloud != null;
        pull.Enabled = cloud;
        syncing.Visibility = cloud && App.Cloud.Busy && !pull.Refreshing ? ViewStates.Visible : ViewStates.Gone;
        syncButton.Visibility = cloud && syncing.Visibility != ViewStates.Visible ? ViewStates.Visible : ViewStates.Gone;
        if (App.Settings.Cloud?.LastError is { Length: > 0 }) syncButton.SetIconResource(Resource.Drawable.ms_cloud_off);
        else syncButton.SetIconResource(Resource.Drawable.ms_sync);
    }

    void RememberQuery(string q)
    {
        q = q.Trim();
        if (q.Length < 2) return;
        var list = App.Prefs.RecentSearches;
        list.RemoveAll(x => string.Equals(x, q, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, q);
        while (list.Count > 8) list.RemoveAt(list.Count - 1);
        App.SavePrefs();
    }

    /// <summary>
    /// Raccourcis (Google Health 5.14, bouton « Données ») : avant les éléments, la recherche propose les listes de la
    /// Sentinelle, les catégories et les réglages dont le nom (ou un mot-clé) contient les mots tapés. « 2fa » donne
    /// ainsi les sites où activer la 2FA, la catégorie des codes et le réglage de copie du code.
    /// </summary>
    void AddShortcuts(Asukey.Core.Vault.VaultSession s)
    {
        var terms = ItemSearch.Terms(query);
        if (terms.Length == 0) return;
        bool Hit(string text) => ItemSearch.Contains(ItemSearch.Fold(text), terms);
        var g = new Ui.Group(a);
        var count = 0;
        void Add(string title, string sub, int icon, int tint, View? trailing, string description, Action act)
        {
            if (count >= 6) return;
            count++;
            var row = Ui.Row(a, title, sub, icon, trailing, () => RunShortcut(act), tint, tintedIcon: true);
            row.ContentDescription = description;
            g.Add(row);
        }
        View Badge(int n, int tint)
        {
            var t = Ui.Text(a, n.ToString(Culture), Resource.Attribute.textAppearanceLabelLarge, tint, bold: true);
            t.Background = Ui.Round(a, Ui.Pastel(a, tint), 12);
            Ui.Pad(t, 10, 4, 10, 4);
            return t;
        }

        // Listes de la Sentinelle : nom affiché + mots-clés usuels (seulement celles qui ont des éléments).
        if (App.Report() is { } r)
        {
            (string Kind, string Title, string Keys, int Icon, int Tint)[] watch =
            [
                ("breached", T("Mots de passe compromis"), "compromis fuite fuites pirate pwned breach breached leak", Resource.Drawable.ms_error_fill, Ui.Error(a)),
                ("weak", T("Mots de passe faibles"), "faible faibles robustesse weak", Resource.Drawable.ms_warning_fill, Ui.Error(a)),
                ("reused", T("Mots de passe réutilisés"), "reutilise reutilises identique doublon reused", Resource.Drawable.ms_file_copy_fill, Ui.Warn(a)),
                ("twofa", T("2FA disponible"), "2fa a2f totp otp double authentification code two factor", Resource.Drawable.ms_schedule_fill, Ui.StepTwoFactor(a)),
                ("passkey", T("Clés d'accès possibles"), "cle cles acces passkey passkeys", Resource.Drawable.ms_passkey_fill, Ui.Good(a)),
                ("insecure", T("Sites non sécurisés"), "http non securise insecure", Resource.Drawable.ms_link_off_fill, Ui.Warn(a)),
                ("old", T("Mots de passe anciens"), "ancien anciens vieux old", Resource.Drawable.ms_history_fill, Ui.Muted(a)),
                ("expiring", T("Expirent bientôt"), "expire expiration expirent carte expiring", Resource.Drawable.ms_calendar_month_fill, Ui.Warn(a)),
                ("duplicate", T("Doublons"), "doublon doublons duplicate", Resource.Drawable.ms_content_copy_fill, Ui.Muted(a)),
            ];
            foreach (var w in watch)
            {
                var n = WatchtowerPage.ListFor(r, w.Kind).Count;
                if (n == 0 || !Hit($"{w.Title} {w.Keys} {T("Sentinelle")}")) continue;
                var (kind, title) = (w.Kind, w.Title);
                Add(title, T("Sentinelle · liste filtrée"), w.Icon, w.Tint, Badge(n, w.Tint), $"{title}, {n}. {T("Sentinelle · liste filtrée")}",
                    () => a.ShowList("watch:" + kind, title));
            }
        }

        // Catégories du coffre.
        foreach (var cat in s.Items.Where(i => i.DeletedAt == null).Select(i => i.Category).Distinct())
        {
            var label = Ui.CategoryLabel(cat);
            if (!Hit(label)) continue;
            var n = Scoped(s.Items).Count(i => i.Category == cat);
            if (n == 0) continue;
            var c2 = cat;
            Add(label, T("Coffre · filtre"), Ui.CategoryIcon(cat), Ui.CategoryColor(cat), Badge(n, Ui.CategoryColor(cat)), $"{label}, {n}. {T("Coffre · filtre")}",
                () => Navigate(() => category = c2));
        }

        // Réglages (même index que la recherche des Réglages).
        settingsIndex ??= a.SettingsIndex();
        foreach (var h in settingsIndex.Where(e => Hit($"{e.Title} {e.Sub} {e.SectionTitle}")).Take(3))
        {
            var (key, title, section) = (h.Key, h.Title, h.SectionTitle);
            var sub = title == section ? T("Réglages") : $"{T("Réglages")} › {section}";
            Add(title, sub, h.Icon, h.Tint, Ui.Icon(a, Resource.Drawable.ms_chevron_right, 22), $"{title}. {sub}",
                () => a.OpenSetting(key, title == section ? null : title));
        }

        if (count == 0) return;
        searchContent.AddView(Ui.SectionHeader(a, T("Raccourcis"), Resource.Drawable.ms_tune, Ui.Primary(a)));
        searchContent.AddView(g);
    }

    /// <summary>Un raccourci vide la recherche puis agit, une fois le panneau refermé (pas de saut).</summary>
    void RunShortcut(Action act)
    {
        if (query.Length >= 2) RememberQuery(query);
        query = "";
        searchBar.Text = "";
        if (!searchView.IsShowing) { Refresh(); act(); return; }
        pendingAction = act;
        searchView.Hide();
        searchView.SetText("");
    }

    /// <summary>Ouvre la recherche (raccourci de l'icône), une fois l'écran posé.</summary>
    public void OpenSearch() => View.Post(() => { if (View.IsAttachedToWindow && !searchView.IsShowing) searchView.Show(); });

    void ClearQuery()
    {
        query = "";
        searchBar.Text = "";
        searchView.SetText("");
        RefreshSearchPanel();
        Refresh();
    }

    void ApplyRecent(string q)
    {
        query = q;
        searchView.SetText(q);
        searchBar.Text = q;
        RememberQuery(q);
        Refresh();
    }

    void RefreshSearchPanel()
    {
        searchContent.RemoveAllViews();
        if (query.Length == 0)
        {
            var recents = App.Prefs.RecentSearches;
            if (recents.Count == 0)
            {
                searchContent.AddView(Ui.Pad(Ui.Small(a, T("Tape un site, un identifiant ou un tag.")), 20, 16, 20, 8));
                return;
            }
            searchContent.AddView(Ui.SectionHeader(a, T("Récentes"), Resource.Drawable.ms_history_fill, Ui.Primary(a)));
            var group = new Ui.Group(a);
            foreach (var r in recents.ToList())
            {
                var term = r;
                group.Add(Ui.Row(a, term, null, Resource.Drawable.ms_history_fill, Ui.IconButton(a, Resource.Drawable.ms_close, T("Retirer"), () =>
                {
                    App.Prefs.RecentSearches.Remove(term);
                    App.SavePrefs();
                    RefreshSearchPanel();
                }), () => ApplyRecent(term), Ui.Primary(a), tintedIcon: true));
            }
            searchContent.AddView(group);
            searchContent.AddView(Ui.Margins(Ui.Button(a, T("Effacer l'historique"), ButtonKind.Text, click: () =>
            {
                App.Prefs.RecentSearches.Clear();
                App.SavePrefs();
                RefreshSearchPanel();
            }), a, 16, 8, 16, 0));
            return;
        }

        // Aperçu live des résultats dans le SearchView (le coffre filtre en parallèle).
        if (App.Session is not { } s) return;
        AddShortcuts(s);
        var matches = Scoped(s.Items).Where(i => category == null || i.Category == category).Where(i => Search.Matches(i, query)).Take(12).ToList();
        searchContent.AddView(Ui.SectionHeader(a, matches.Count == 0 ? T("Aucun résultat") : T("{0} résultats", matches.Count), Resource.Drawable.ms_search_fill, Ui.Primary(a)));
        if (matches.Count == 0)
        {
            searchContent.AddView(Ui.Margins(Ui.Button(a, T("Effacer la recherche"), ButtonKind.Filled, Resource.Drawable.ms_close, ClearQuery), a, 16, 8, 16, 0));
            return;
        }
        var g = new Ui.Group(a);
        foreach (var it in matches)
        {
            var id = it.Id;
            g.Add(Ui.Row(a, it.Title, Search.Subtitle(it), leading: Ui.Avatar(a, it, 40),
                click: () => OpenFromSearch(id)));
        }
        searchContent.AddView(g);
    }

    /// <summary>
    /// Ferme la SearchView puis ouvre la fiche : la transition de recherche se termine avant le glissement
    /// de la fiche, au lieu d'un saut immédiat.
    /// </summary>
    void OpenFromSearch(string id)
    {
        RememberQuery(query);
        if (!searchView.IsShowing)
        {
            ItemActions.OpenItem(a, id);
            return;
        }
        pendingOpenId = id;
        searchView.Hide();
    }

    sealed class SearchTransition(Action<MaterialSearchView, MaterialSearchView.TransitionState?, MaterialSearchView.TransitionState?> on) : Java.Lang.Object, MaterialSearchView.ITransitionListener
    {
        public void OnStateChanged(MaterialSearchView searchView, MaterialSearchView.TransitionState previousState, MaterialSearchView.TransitionState newState)
            => on(searchView, previousState, newState);
    }

    async Task SyncAsync()
    {
        var msg = await App.Cloud.SyncNowAsync();
        if (App.Session?.TravelConflict == true)
        {
            if (!await Flows.ResolveTravelConflictAsync(a)) return;
            msg = await App.Cloud.SyncNowAsync();
        }
        Ui.Snack(View, msg ?? T("Coffre synchronisé avec {0}", Asukey.Core.Sync.CloudApps.Name(App.Settings.Cloud?.Provider ?? "")));
    }

    sealed class Spans(Func<int, int> size) : GridLayoutManager.SpanSizeLookup
    {
        public override int GetSpanSize(int position) => size(position);
    }

    sealed class ScrollShrink(ExtendedFloatingActionButton fab) : RecyclerView.OnScrollListener
    {
        public override void OnScrolled(RecyclerView recyclerView, int dx, int dy)
        {
            if (dy > 6 && fab.Extended) fab.Shrink();
            else if (dy < -6 && !fab.Extended) fab.Extend();
        }
    }

    /* ---------- Rubriques ---------- */

    /// <summary>Ouvre la liste sur une rubrique (« watch:weak » depuis la Sentinelle, par exemple).</summary>
    public void SetScope(string s, string label) => Navigate(() =>
    {
        scope = s; // la catégorie reste (0.4.2), sauf si la nouvelle rubrique n'en contient pas (Refresh)
        scopeChip.Text = label;
        scopeChip.SetCloseIconResource(s == "all" ? Resource.Drawable.ms_arrow_drop_down : Resource.Drawable.ms_close);
        scopeChip.CloseIconContentDescription = s == "all" ? T("Afficher") : T("Afficher tous les éléments");
    });

    /// <summary>
    /// Changement de rubrique ou de catégorie : tout le contenu change, donc « fondu enchaîné » de Material 3
    /// (l'ancienne liste s'efface en 90 ms, la nouvelle apparaît en 210 ms en grandissant de 92 à 100 %)
    /// au lieu de lignes qui sautent d'une liste à l'autre.
    /// </summary>
    void Navigate(Action change)
    {
        if (Ui.ReduceMotion(a) || !list.IsAttachedToWindow) { change(); Refresh(); return; }
        list.Animate()!.Cancel();
        list.Animate()!.Alpha(0f).SetDuration(90).SetInterpolator(new Android.Views.Animations.LinearInterpolator()).WithEndAction(new Java.Lang.Runnable(() =>
        {
            change();
            Refresh();
            list.ScrollToPosition(0);
            list.ScaleX = list.ScaleY = 0.92f;
            list.Animate()!.Alpha(1f).ScaleX(1f).ScaleY(1f).SetDuration(210)
                .SetInterpolator(new AndroidX.Interpolator.View.Animation.LinearOutSlowInInterpolator()).Start();
        }))!.Start();
    }

    /// <summary>
    /// Feuille « Afficher » (0.4.2), mêmes groupes que la barre latérale de Windows : rubriques, mes coffres,
    /// partagés, épinglés, tags, puis archives et corbeille. Appui long sur un tag : l'épingler ou le retirer.
    /// </summary>
    static string SortLabel(string sort) => sort switch
    {
        "title" => T("Titre"),
        "created" => T("Date de création"),
        _ => T("Date de modification"),
    };

    async Task PickSortAsync()
    {
        string[] keys = ["title", "updated", "created"];
        var i = await Ui.ChoiceAsync(a, T("Trier"), keys.Select(SortLabel).ToList(), Array.IndexOf(keys, App.Prefs.Sort));
        if (i < 0 || keys[i] == App.Prefs.Sort) return;
        App.Prefs.Sort = keys[i];
        App.SavePrefs();
        Refresh();
    }

    async Task PickScopeAsync()
    {
        if (App.Session is not { } s) return;
        var active = s.Items.Where(i => i.IsActive).ToList();
        var options = new List<(string Key, string Label, Ui.ChoiceItem Item)>();
        void Add(string key, string label, Ui.ChoiceItem item) => options.Add((key, label, item));
        Add("all", T("Tous les éléments"), new(null, T("Tous les éléments"), Count: active.Count));
        Add("fav", T("Favoris"), new(null, T("Favoris"), Count: active.Count(i => i.Fav)));
        Add("passkeys", T("Clés d'accès"), new(null, T("Clés d'accès"), Count: active.Count(App.IsPasskeyItem)));
        foreach (var v in s.Vaults.OrderBy(v => v.Shared))
            Add("vault:" + v.Id, T("Coffre « {0} »", v.Name), new(v.Shared ? T("Partagés") : T("Mes coffres"), v.Name,
                Swatch: Ui.ParseColor(v.Color, Ui.Primary(a)), Count: active.Count(i => i.VaultId == v.Id)));
        var tags = active.SelectMany(i => i.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.Create(Culture, true)).ToList();
        var pinned = App.Prefs.PinnedTags.Where(p => tags.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var t in pinned.Concat(tags.Where(t => !pinned.Contains(t, StringComparer.OrdinalIgnoreCase))))
        {
            var tag = t;
            var isPinned = pinned.Contains(t, StringComparer.OrdinalIgnoreCase);
            Add("tag:" + t, "# " + t, new(isPinned ? T("Épinglés") : T("Tags"), "# " + t,
                Count: active.Count(i => i.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)), LongPress: () => TogglePin(tag, isPinned)));
        }
        Add("archive", T("Archives"), new("", T("Archives"), Count: s.Items.Count(i => i.DeletedAt == null && i.Archived == true)));
        Add("trash", T("Corbeille"), new("", T("Corbeille"), Count: s.Items.Count(i => i.DeletedAt != null)));
        var picked = await Ui.SectionedChoiceAsync(a, T("Afficher"), options.Select(o => o.Item).ToList(), options.FindIndex(o => o.Key == scope));
        if (picked >= 0) SetScope(options[picked].Key, options[picked].Label);
    }

    /// <summary>Épingle un tag en tête de la feuille « Afficher », ou le retire (appui long).</summary>
    void TogglePin(string tag, bool pinned)
    {
        var list = App.Prefs.PinnedTags;
        list.RemoveAll(p => string.Equals(p, tag, StringComparison.OrdinalIgnoreCase));
        if (!pinned) list.Add(tag);
        App.SavePrefs();
        Ui.Snack(View, pinned ? T("« {0} » retiré des épinglés", tag) : T("« {0} » épinglé", tag), T("Afficher"), () => _ = PickScopeAsync());
    }

    IEnumerable<VaultItem> Scoped(IEnumerable<VaultItem> items)
    {
        var report = scope.StartsWith("watch:", StringComparison.Ordinal) ? App.Report() : null;
        return scope switch
        {
            "trash" => items.Where(i => i.DeletedAt != null),
            "archive" => items.Where(i => i.DeletedAt == null && i.Archived == true),
            "fav" => items.Where(i => i.IsActive && i.Fav),
            "passkeys" => items.Where(i => i.IsActive && App.IsPasskeyItem(i)),
            _ when scope.StartsWith("vault:", StringComparison.Ordinal) => items.Where(i => i.IsActive && i.VaultId == scope[6..]),
            _ when scope.StartsWith("tag:", StringComparison.Ordinal) => items.Where(i => i.IsActive && i.Tags.Contains(scope[4..], StringComparer.OrdinalIgnoreCase)),
            _ when report != null => items.Where(i => i.IsActive && WatchtowerPage.ListFor(report, scope[6..]).Contains(i.Id)),
            _ => items.Where(i => i.IsActive),
        };
    }

    void ShowAccountMenu(View anchor)
    {
        var name = App.Session?.Data.Profile?.FullName is { Length: > 0 } n
            ? n
            : App.Settings.Accounts.FirstOrDefault()?.Name is { Length: > 0 } acc ? acc : T("Ton profil");
        var popup = new AndroidX.AppCompat.Widget.PopupMenu(a, anchor);
        popup.Menu.Add(0, 1, 0, name);
        popup.Menu.FindItem(1)!.SetEnabled(false);
        popup.Menu.Add(0, 2, 1, T("Réglages…"));
        popup.Menu.Add(0, 3, 2, T("Verrouiller"));
        popup.MenuItemClick += (_, e) =>
        {
            if (e.Item!.ItemId == 2) a.ShowPage(2);
            else if (e.Item.ItemId == 3) App.Lock();
        };
        popup.Show();
    }

    void RefreshAutofillBanner()
    {
        autofillBannerHost.RemoveAllViews();
        if (Flows.IsAutofillService(a) || App.Prefs.AutofillBannerDismissed) return;
        var c = a;
        // Conseil, pas une erreur : teinte principale, icône et titre sur une ligne, boutons courts (le libellé long
        // écrasait le second bouton en français).
        var tint = Ui.Primary(c);
        var title = Ui.Text(c, T("Active le remplissage automatique"), Resource.Attribute.textAppearanceTitleSmallEmphasized);
        title.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var head = Ui.H(c, 12,
            Ui.TintedCircle(c, Resource.Drawable.ms_keyboard, tint, 36, 20),
            title,
            Ui.IconButton(c, Resource.Drawable.ms_close, T("Masquer"), () =>
            {
                App.Prefs.AutofillBannerDismissed = true;
                App.SavePrefs();
                RefreshAutofillBanner();
            }));
        var sub = Ui.Small(c, T("asukey proposera tes identifiants dans Chrome et les apps — le geste le plus utile sur téléphone."));
        var actions = Ui.H(c, 8,
            Ui.Button(c, T("Activer"), ButtonKind.Filled, click: () => Flows.OpenAutofillSettings(a)),
            Build.VERSION.SdkInt >= BuildVersionCodes.UpsideDownCake
                ? Ui.Button(c, T("Clés d'accès"), ButtonKind.Tonal, Resource.Drawable.ms_passkey, () => Flows.OpenCredentialSettings(a))
                : null);
        var card = Ui.Card(c, Ui.Pad(Ui.V(c, 8, head, Ui.Pad(Ui.V(c, 12, sub, actions), 48, 0, 8, 0)), 16, 12, 8, 16), Ui.Pastel(c, tint), 28);
        autofillBannerHost.AddView(Ui.Margins(card, c, 16, 0, 16, 8));
    }

    /* ---------- Contenu ---------- */
    public void Refresh()
    {
        if (App.Session is not { } s) return;
        RefreshAutofillBanner();
        var scoped = Scoped(s.Items).ToList();

        // Puces de catégories présentes dans la rubrique (icônes teintées).
        var cats = Categories.All.Where(cat => scoped.Any(i => i.Category == cat)).ToList();
        if (category != null && !cats.Contains(category)) category = null;
        while (chips.ChildCount > 2) chips.RemoveViewAt(2);
        sortChip.Text = SortLabel(App.Prefs.Sort);
        sortChip.ContentDescription = T("Trier") + " : " + sortChip.Text;
        sortChip.Visibility = scope == "trash" ? ViewStates.Gone : ViewStates.Visible;
        // Accueil du coffre : la grille des catégories suffit, pas de puces en double au-dessus.
        var home = scope == "all" && category == null && query.Length == 0;
        foreach (var cat in home ? [] : cats)
        {
            var chip = new Chip(a, null, Resource.Attribute.chipStyle) { Text = Ui.CategoryLabel(cat), Checkable = true, Checked = cat == category };
            chip.SetChipIconResource(Ui.CategoryIcon(cat));
            chip.ChipIconVisible = true;
            chip.CheckedIconVisible = false;
            chip.ChipIconTint = Android.Content.Res.ColorStateList.ValueOf(Ui.C(Ui.CategoryColor(cat)));
            var k = cat;
            chip.Click += (_, _) => Navigate(() => category = category == k ? null : k);
            chips.AddView(chip);
        }

        var shown = scoped.Where(i => category == null || i.Category == category).Where(i => Search.Matches(i, query)).ToList();
        shownItems = shown;
        if (selection != null)
        {
            selection.IntersectWith(shown.Select(i => i.Id));
            if (selection.Count == 0) EndSelection(); else UpdateSelectionBar();
        }
        var cmp = StringComparer.Create(Culture, ignoreCase: true);
        var entries = new List<Entry>();
        void Section(string? title, IEnumerable<VaultItem> items, int icon = 0, int tint = 0)
        {
            var l = items.ToList();
            if (l.Count == 0) return;
            if (title != null) entries.Add(new Entry(title, null, 0, icon, tint));
            for (var i = 0; i < l.Count; i++)
                entries.Add(new Entry(null, l[i], (i == 0 ? 1 : 0) | (i == l.Count - 1 ? 2 : 0)));
        }

        // « En un coup d'œil » (Google Health) : score, éléments à réparer et synchro, en tête de l'accueil du coffre.
        if (scope == "all" && category == null && query.Length == 0 && selection == null && App.Report() is { Total: > 0 } glance)
            entries.Add(new Entry(null, null, 0, Glance: $"{glance.Score}|{glance.Alerts}|{App.Settings.Cloud?.LastSync:O}|{App.Settings.Cloud?.LastError}|{App.Cloud.Busy}"));

        // « Pour bien commencer » : les choix du démarrage, jusqu'à ce que la carte soit masquée.
        if (scope == "all" && category == null && query.Length == 0 && selection == null && StartGuide.Signature(a) is { } start)
            entries.Add(new Entry(null, null, 0, Start: start));

        // Hub « Catégories » (coffre local) quand on parcourt tout sans filtre.
        if (scope == "all" && category == null && query.Length == 0 && cats.Count > 0)
        {
            entries.Add(new Entry(T("Catégories"), null, 0, Resource.Drawable.ms_apps_fill, Ui.Primary(a)));
            for (var i = 0; i < cats.Count; i++)
            {
                var cat = cats[i];
                var count = scoped.Count(x => x.Category == cat);
                entries.Add(new Entry(null, null, i % 2,
                    Ui.CategoryIcon(cat), Ui.CategoryColor(cat), browseCat: cat, browseLabel: Ui.CategoryLabel(cat), browseCount: count));
            }
        }

        var sort = App.Prefs.Sort;
        IEnumerable<VaultItem> Sorted(IEnumerable<VaultItem> items) => sort switch
        {
            "title" => items.OrderBy(i => i.Title, cmp),
            "created" => items.OrderByDescending(i => i.Created),
            _ => items.OrderByDescending(i => i.Updated),
        };
        // Tri par date : un groupe par mois (« décembre 2026 »), comme sur Windows.
        void ByMonth(IEnumerable<VaultItem> items)
        {
            foreach (var g in Sorted(items).GroupBy(i => DateTimeOffset.FromUnixTimeMilliseconds(sort == "created" && i.Created > 0 ? i.Created : i.Updated).ToLocalTime().ToString("MMMM yyyy", Culture)))
                Section(Culture.TextInfo.ToTitleCase(g.Key), g, Resource.Drawable.ms_schedule_fill, Ui.Muted(a));
        }
        if (scope == "trash") Section(T("Corbeille"), shown.OrderByDescending(i => i.DeletedAt), Resource.Drawable.ms_delete_fill, Ui.Muted(a));
        else if (query.Length > 0) Section(T("{0} résultats", shown.Count), Sorted(shown).OrderByDescending(i => i.Fav), Resource.Drawable.ms_search_fill, Ui.Primary(a));
        else if (scope == "all" && category == null)
        {
            Section(T("Favoris"), Sorted(shown.Where(i => i.Fav)), Resource.Drawable.ms_star_fill, Ui.StepTwoFactor(a));
            if (sort == "title") Section(T("Tous les éléments"), Sorted(shown), Resource.Drawable.ms_lock_fill, Ui.Primary(a));
            else ByMonth(shown);
        }
        else if (sort == "title") Section(null, Sorted(shown));
        else ByMonth(shown);
        adapter.Set(entries);
        if (!App.Prefs.SwipeHintShown && shown.Any(i => i.Field("password").Length > 0))
        {
            // Une seule fois : faire découvrir le geste.
            App.Prefs.SwipeHintShown = true;
            App.SavePrefs();
            View.PostDelayed(() => Ui.Snack(View, T("Astuce : glisse une ligne vers la droite pour copier le mot de passe, vers la gauche pour l'identifiant.")), 600);
            hintShownThisRun = true;
        }
        else if (!App.Prefs.NavHintShown && !hintShownThisRun && query.Length == 0)
        {
            // Une seule fois, jamais juste après l'astuce du glissement (0.4.2) : la feuille « Afficher » et ses épinglés.
            App.Prefs.NavHintShown = true;
            App.SavePrefs();
            hintShownThisRun = true;
            View.PostDelayed(() => Ui.Snack(View, T("Astuce : touche la puce en haut de la liste pour choisir un coffre. Appui long sur un tag pour l'épingler."),
                T("Voir"), () => _ = PickScopeAsync()), 600);
        }

        empty.RemoveAllViews();
        empty.Visibility = shown.Count == 0 ? ViewStates.Visible : ViewStates.Gone;
        list.Visibility = shown.Count == 0 ? ViewStates.Gone : ViewStates.Visible;
        if (shown.Count == 0) FillEmpty(s, query, scoped.Count);
    }

    void FillEmpty(Asukey.Core.Vault.VaultSession s, string query, int scopedCount)
    {
        var nothing = s.Items.All(i => !i.IsActive);
        var watch = scope.StartsWith("watch:", StringComparison.Ordinal);

        int icon;
        string title, subtitle;
        if (query.Length > 0)
        {
            icon = Resource.Drawable.ms_search_fill;
            title = T("Aucun résultat");
            subtitle = T("Aucun élément ne correspond à « {0} ». Essaie un autre mot, ou efface la recherche.", query);
        }
        else if (nothing)
        {
            icon = Resource.Drawable.ms_lock_fill;
            title = T("Ton coffre est vide");
            subtitle = T("Ajoute ton premier identifiant, ou importe ceux de ton navigateur ou d'un autre gestionnaire.");
        }
        else if (category != null)
        {
            icon = Ui.CategoryIcon(category);
            title = T("Aucun « {0} » ici", Ui.CategoryLabel(category));
            subtitle = T("Change de catégorie, ou affiche tous les éléments du coffre.");
        }
        else if (scope == "trash")
        {
            icon = Resource.Drawable.ms_delete_fill;
            title = T("La corbeille est vide");
            subtitle = T("Les éléments supprimés apparaissent ici pendant un temps, puis disparaissent.");
        }
        else if (scope == "archive")
        {
            icon = Resource.Drawable.ms_inventory_2_fill;
            title = T("Aucun élément archivé");
            subtitle = T("Archive un élément depuis sa fiche pour le ranger sans le supprimer.");
        }
        else if (scope == "fav")
        {
            icon = Resource.Drawable.ms_star_fill;
            title = T("Aucun favori");
            subtitle = T("Marque d'une étoile les éléments que tu ouvres souvent.");
        }
        else if (scope == "passkeys")
        {
            icon = Resource.Drawable.ms_passkey_fill;
            title = T("Aucune clé d'accès");
            subtitle = T("Les clés d'accès créées sur tes sites s'afficheront ici.");
        }
        else if (watch)
        {
            icon = Resource.Drawable.ms_verified_user_fill;
            title = T("Rien à corriger ici");
            subtitle = T("Cette alerte de la Sentinelle est vide. Tu peux tout afficher, ou lancer une réparation.");
        }
        else if (scopedCount == 0)
        {
            icon = Resource.Drawable.ms_lock_fill;
            title = T("Rien ici");
            subtitle = T("Ce filtre ne contient aucun élément pour le moment.");
        }
        else
        {
            icon = Resource.Drawable.ms_lock_fill;
            title = T("Rien ici");
            subtitle = T("Aucun élément dans cette vue.");
        }

        empty.AddView(Ui.TintedCircle(a, icon, Ui.Primary(a), 72, 36));
        var titleTv = Ui.Headline(a, title);
        titleTv.Gravity = GravityFlags.CenterHorizontal;
        empty.AddView(titleTv);
        var sub = Ui.Body(a, subtitle, muted: true);
        sub.Gravity = GravityFlags.CenterHorizontal;
        empty.AddView(sub);

        if (query.Length > 0)
        {
            empty.AddView(Ui.Button(a, T("Effacer la recherche"), ButtonKind.Filled, Resource.Drawable.ms_close, ClearQuery));
            if (scope != "all" || category != null)
                empty.AddView(Ui.Button(a, scope.StartsWith("vault:", StringComparison.Ordinal) ? T("Chercher dans tous les coffres") : T("Tout afficher"), ButtonKind.Tonal,
                    click: () => { category = null; SetScope("all", T("Tous les éléments")); }));
        }
        else if (nothing)
        {
            empty.AddView(Ui.Button(a, T("Nouvel élément"), ButtonKind.Filled, Resource.Drawable.ms_add, () => NewItemSheet.Show(a)));
            empty.AddView(Ui.Button(a, T("Importer"), ButtonKind.Tonal, Resource.Drawable.ms_upload_file, () => _ = Flows.ImportAsync(a)));
        }
        else if (category != null)
        {
            empty.AddView(Ui.Button(a, T("Tout afficher"), ButtonKind.Filled, click: () => Navigate(() => category = null)));
            empty.AddView(Ui.Button(a, T("Nouvel élément"), ButtonKind.Tonal, Resource.Drawable.ms_add, () => NewItemSheet.Show(a)));
        }
        else if (watch)
        {
            empty.AddView(Ui.Button(a, T("Réparer"), ButtonKind.Filled, Resource.Drawable.ms_restart_alt, () => a.ShowPage(1)));
            empty.AddView(Ui.Button(a, T("Tout afficher"), ButtonKind.Tonal, click: () => SetScope("all", T("Tous les éléments"))));
        }
        else if (scope is "trash" or "archive" or "fav" or "passkeys" || scope.StartsWith("vault:", StringComparison.Ordinal) || scope.StartsWith("tag:", StringComparison.Ordinal))
        {
            empty.AddView(Ui.Button(a, T("Tout afficher"), ButtonKind.Filled, click: () => SetScope("all", T("Tous les éléments"))));
            if (scope is not ("trash" or "archive"))
                empty.AddView(Ui.Button(a, T("Nouvel élément"), ButtonKind.Tonal, Resource.Drawable.ms_add, () => NewItemSheet.Show(a)));
        }
        else
        {
            empty.AddView(Ui.Button(a, T("Nouvel élément"), ButtonKind.Filled, Resource.Drawable.ms_add, () => NewItemSheet.Show(a)));
        }
    }

    /* ---------- Adaptateur ---------- */
    sealed record Entry(
        string? Header, VaultItem? Item, int Edges,
        int Icon = 0, int Tint = 0,
        string? browseCat = null, string? browseLabel = null, int browseCount = 0,
        string? Glance = null, string? Start = null);

    sealed class Holder(FrameLayout v) : RecyclerView.ViewHolder(v)
    {
        public FrameLayout Box { get; } = v;
    }

    sealed class Adapter(ItemsPage page) : RecyclerView.Adapter
    {
        List<Entry> entries = [];
        /// <summary>Remplace la liste en animant seulement ce qui change (ajouts, suppressions, déplacements).</summary>
        public void Set(List<Entry> e)
        {
            var old = entries;
            entries = e;
            DiffUtil.CalculateDiff(new Diff(old, e), detectMoves: true).DispatchUpdatesTo(this);
        }

        public Entry At(int position) => entries[position];
        public override int ItemCount => entries.Count;
        public override int GetItemViewType(int position)
        {
            var e = entries[position];
            if (e.Header != null) return 0;
            if (e.browseCat != null) return 2;
            if (e.Glance != null) return 3;
            if (e.Start != null) return 4;
            return 1;
        }

        public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType)
        {
            var f = new FrameLayout(parent.Context!) { LayoutParameters = new RecyclerView.LayoutParams(Ui.Match, Ui.Wrap) };
            return new Holder(f);
        }

        public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
        {
            var box = ((Holder)holder).Box;
            box.RemoveAllViews();
            var e = entries[position];
            var c = box.Context!;
            if (e.Header != null)
            {
                box.AddView(e.Icon != 0
                    ? Ui.SectionHeader(c, e.Header, e.Icon, e.Tint != 0 ? e.Tint : Ui.Primary(c))
                    : Ui.SectionTitle(c, e.Header));
                return;
            }
            if (e.Glance != null)
            {
                box.AddView(page.GlanceRow());
                return;
            }
            if (e.Start != null)
            {
                box.AddView(StartGuide.Card(page.a, page.Refresh));
                return;
            }
            if (e.browseCat != null)
            {
                box.AddView(page.CategoryRow(e.browseCat, e.browseLabel!, e.browseCount, e.Icon, e.Tint, e.Edges));
                return;
            }
            box.AddView(page.RowFor(e.Item!, e.Edges));
        }
    }

    sealed class Diff(List<Entry> before, List<Entry> after) : DiffUtil.Callback
    {
        public override int OldListSize => before.Count;
        public override int NewListSize => after.Count;
        public override bool AreItemsTheSame(int o, int n) => before[o].Header != null ? before[o].Header == after[n].Header
            : before[o].Glance != null ? after[n].Glance != null
            : before[o].Start != null ? after[n].Start != null
            : before[o].browseCat != null ? before[o].browseCat == after[n].browseCat
            : after[n].Item != null && after[n].Item!.Id == before[o].Item?.Id;
        public override bool AreContentsTheSame(int o, int n)
        {
            var (a, b) = (before[o], after[n]);
            return a.Header == b.Header && a.Glance == b.Glance && a.Start == b.Start && a.Edges == b.Edges && a.browseCat == b.browseCat && a.browseCount == b.browseCount && a.Item?.Updated == b.Item?.Updated && a.Item?.Fav == b.Item?.Fav
                && a.Item?.Title == b.Item?.Title
                && (a.Item == null || Search.Subtitle(a.Item) == Search.Subtitle(b.Item!));
        }
    }

    /* ---------- Glisser pour copier ---------- */

    /// <summary>
    /// Glisser une ligne : vers la droite, copie du mot de passe (fond bleu) ; vers la gauche, copie de l'identifiant
    /// ou de l'adresse e-mail (fond tertiaire). La ligne revient aussitôt en place, avec une vibration de confirmation.
    /// </summary>
    sealed class SwipeToCopy(ItemsPage page) : ItemTouchHelper.SimpleCallback(0, ItemTouchHelper.Left | ItemTouchHelper.Right)
    {
        readonly Paint paint = new() { AntiAlias = true };
        bool armed;

        static string User(VaultItem it) => it.Field("username") is { Length: > 0 } u ? u : it.Field("email");

        public override int GetSwipeDirs(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder)
        {
            var pos = viewHolder.BindingAdapterPosition;
            if (pos < 0 || page.scope == "trash" || page.selection != null || page.adapter.At(pos).Item is not { } it) return 0;
            return (it.Field("password").Length > 0 ? ItemTouchHelper.Right : 0) | (User(it).Length > 0 ? ItemTouchHelper.Left : 0);
        }

        public override bool OnMove(RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder, RecyclerView.ViewHolder target) => false;

        public override float GetSwipeThreshold(RecyclerView.ViewHolder viewHolder) => 0.3f;

        public override void OnSwiped(RecyclerView.ViewHolder viewHolder, int direction)
        {
            var pos = viewHolder.BindingAdapterPosition;
            if (pos < 0) return;
            page.adapter.NotifyItemChanged(pos);
            if (page.adapter.At(pos).Item is not { } it) return;
            var anchor = page.View;
            if (direction == ItemTouchHelper.Right) ItemActions.Copy(anchor, it, T("Mot de passe"), it.Field("password"), true);
            else ItemActions.Copy(anchor, it, it.Field("username").Length > 0 ? T("Identifiant") : T("Adresse e-mail"), User(it), false);
        }

        public override void OnChildDraw(Canvas c, RecyclerView recyclerView, RecyclerView.ViewHolder viewHolder, float dX, float dY, int actionState, bool isCurrentlyActive)
        {
            var v = viewHolder.ItemView;
            var ctx = v.Context!;
            if (dX != 0 && v is ViewGroup g && g.ChildCount > 0 && g.GetChildAt(0) is { } row)
            {
                var right = dX > 0;
                var reached = Math.Abs(dX) >= v.Width * 0.3f;
                // Vibration légère au passage du seuil, comme les listes d'Android 16.
                if (reached != armed && isCurrentlyActive)
                {
                    armed = reached;
                    if (reached) v.PerformHapticFeedback(OperatingSystem.IsAndroidVersionAtLeast(34) ? FeedbackConstants.GestureThresholdActivate : FeedbackConstants.ClockTick);
                }
                var bg = Ui.Attr(ctx, right ? Resource.Attribute.colorPrimaryContainer : Resource.Attribute.colorTertiaryContainer);
                var fg = Ui.Attr(ctx, right ? Resource.Attribute.colorOnPrimaryContainer : Resource.Attribute.colorOnTertiaryContainer);
                float l = v.Left + row.Left, t = v.Top + row.Top, r = v.Left + row.Right, b = v.Top + row.Bottom;
                paint.Color = Ui.C(reached ? bg : Ui.WithAlpha(bg, 0xB0));
                var radius = Ui.Dp(ctx, 20);
                c.DrawRoundRect(l, t, r, b, radius, radius, paint);
                var icon = ctx.GetDrawable(right ? Resource.Drawable.ms_password : Resource.Drawable.ms_person)!.Mutate()!;
                icon.SetTint(fg);
                var size = Ui.Dp(ctx, reached ? 28 : 24);
                var cy = (int)((t + b) / 2);
                var x = right ? (int)l + Ui.Dp(ctx, 24) : (int)r - Ui.Dp(ctx, 24) - size;
                icon.SetBounds(x, cy - size / 2, x + size, cy + size / 2);
                icon.Draw(c);
            }
            base.OnChildDraw(c, recyclerView, viewHolder, dX, dY, actionState, isCurrentlyActive);
        }
    }

    /// <summary>Le score ne compte depuis 0 qu'une fois par lancement (pas à chaque rafraîchissement de la liste).</summary>
    static bool glanceCounted;

    /// <summary>
    /// Bandeau « En un coup d'œil » : trois tuiles (score de la Sentinelle et son écart, éléments à réparer, synchro).
    /// Les deux premières ouvrent la Sentinelle ; la troisième synchronise (ou ouvre les Réglages sans coffre en ligne).
    /// </summary>
    View GlanceRow()
    {
        var c = a;
        var r = App.Report()!;
        View Tile(string label, View value, string sub, int subTint, string description, Action click)
        {
            var subView = Ui.Text(c, sub, Resource.Attribute.textAppearanceBodySmall, subTint);
            subView.SetMaxLines(1);
            subView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
            var inner = Ui.V(c, 2, Ui.Text(c, label, Resource.Attribute.textAppearanceLabelMedium, Ui.Muted(c)), value, subView);
            var card = Ui.Card(c, Ui.Pad(inner, 12, 10, 12, 12), Ui.Raised(c), 20);
            card.LayoutParameters = Ui.Lp(0, Ui.Match, 1);
            card.Clickable = true;
            card.Focusable = true;
            card.Click += (_, _) => click();
            Ui.AsButton(card, description);
            Ui.PressScale(card, 0.96f);
            return card;
        }
        var scoreTint = r.Score >= 75 ? Ui.Good(c) : r.Score >= 55 ? Ui.StepTwoFactor(c) : r.Score >= 35 ? Ui.Warn(c) : Ui.Error(c);
        var scoreText = Ui.Text(c, r.Score.ToString(Culture), Resource.Attribute.textAppearanceHeadlineSmallEmphasized, scoreTint);
        if (!glanceCounted) { glanceCounted = true; Motion.CountUp(scoreText, r.Score); }
        var delta = WatchtowerPage.ScoreDelta(r.Score);
        var score = Tile(T("Sentinelle"), scoreText, delta?.Text ?? T(r.Verdict), delta is { Diff: < 0 } ? Ui.Error(c) : delta != null ? Ui.Good(c) : Ui.Muted(c),
            T("Score de sécurité : {0} sur 100, {1}", r.Score, T(r.Verdict)), () => a.ShowPage(1));

        var fixTint = r.Alerts == 0 ? Ui.Good(c) : r.Breached.Count > 0 ? Ui.Error(c) : Ui.Warn(c);
        var fixText = Ui.Text(c, r.Alerts.ToString(Culture), Resource.Attribute.textAppearanceHeadlineSmallEmphasized, r.Alerts == 0 ? Ui.OnSurface(c) : fixTint);
        var fixSub = r.Breached.Count > 0 ? T("{0} compromis", r.Breached.Count)
            : r.Reused.Count > 0 ? T("{0} réutilisé(s)", r.Reused.Count)
            : r.Weak.Count > 0 ? T("{0} faible(s)", r.Weak.Count) : T("Rien à réparer");
        var fix = Tile(T("À réparer"), fixText, fixSub, Ui.Muted(c), $"{T("À réparer")} : {r.Alerts}. {fixSub}", () => a.ShowPage(1));

        View sync;
        if (App.Settings.Cloud is { } link)
        {
            var failed = link.LastError is { Length: > 0 };
            var icon = Ui.Icon(c, failed ? Resource.Drawable.ms_cloud_off : Resource.Drawable.ms_sync, 28, failed ? Ui.Error(c) : Ui.Primary(c));
            var iconBox = new FrameLayout(c);
            iconBox.AddView(icon, new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.CenterVertical));
            iconBox.SetMinimumHeight(Ui.Dp(c, 32));
            var when = App.Cloud.Busy ? T("Synchronisation…") : failed ? T("Échec, toucher pour réessayer") : L10n.Ago(link.LastSync);
            sync = Tile(T("Synchro"), iconBox, when, failed ? Ui.Error(c) : Ui.Muted(c), $"{T("Synchroniser")}. {when}", () => _ = SyncAsync());
        }
        else
        {
            var iconBox = new FrameLayout(c);
            iconBox.AddView(Ui.Icon(c, Resource.Drawable.ms_cloud_off, 28, Ui.Muted(c)), new FrameLayout.LayoutParams(Ui.Wrap, Ui.Wrap, GravityFlags.CenterVertical));
            iconBox.SetMinimumHeight(Ui.Dp(c, 32));
            sync = Tile(T("Synchro"), iconBox, T("Sur ce téléphone"), Ui.Muted(c), T("Synchro désactivée : coffre sur ce téléphone. Ouvrir les Réglages"), () => a.ShowPage(2));
        }
        var row = Ui.H(c, 8, score, fix, sync);
        Ui.Pad(row, 16, 4, 16, 8);
        return row;
    }

    /// <summary>Tuile de catégorie (grille de deux colonnes) : pastille teintée, nom et nombre d'éléments.</summary>
    View CategoryRow(string cat, string label, int count, int icon, int tint, int column)
    {
        var c = a;
        var countText = count == 1 ? T("1 élément") : T("{0} éléments", count);
        var title = Ui.OneLine(Ui.Text(c, label, Resource.Attribute.textAppearanceTitleSmallEmphasized));
        var sub = Ui.OneLine(Ui.Text(c, countText, Resource.Attribute.textAppearanceBodySmall, Ui.Muted(c)));
        var text = Ui.V(c, 2, title, sub);
        text.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var tile = Ui.H(c, 12, Ui.TintedCircle(c, icon, tint, 36, 20), text);
        tile.SetMinimumHeight(Ui.Dp(c, 64));
        Ui.Pad(tile, 12, 10, 12, 10);
        tile.Background = Ui.Pressable(c, Ui.Round(c, Ui.Raised(c), 20));
        tile.ClipToOutline = true;
        Ui.PressScale(tile);
        Ui.AsButton(tile, $"{label}, {countText}");
        title.ImportantForAccessibility = ImportantForAccessibility.No;
        sub.ImportantForAccessibility = ImportantForAccessibility.No;
        tile.Click += (_, _) => Navigate(() => category = cat);
        var lp = new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap);
        lp.SetMargins(Ui.Dp(c, column == 0 ? 16 : 4), Ui.Dp(c, 4), Ui.Dp(c, column == 0 ? 4 : 16), Ui.Dp(c, 4));
        tile.LayoutParameters = lp;
        return tile;
    }

    View RowFor(VaultItem it, int edges)
    {
        var c = a;
        var title = Ui.OneLine(Ui.Text(c, it.Title, Resource.Attribute.textAppearanceTitleMediumEmphasized));
        var sub = Ui.OneLine(Ui.Small(c, scope == "trash" ? T("Supprimé le {0}", Date(it.DeletedAt ?? 0)) : Search.Subtitle(it)));
        var text = Ui.V(c, 2, title, sub);
        text.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var trailing = Ui.H(c, 6);
        var alert = App.Report() is { } r && (r.Breached.Contains(it.Id) || r.Weak.Contains(it.Id) || r.Reused.Contains(it.Id));
        if (alert)
        {
            var dot = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 10), Ui.Dp(c, 10)), ImportantForAccessibility = ImportantForAccessibility.No };
            dot.Background = Ui.Round(c, Ui.Error(c), 5);
            trailing.AddView(dot);
        }
        if (it.Fav) trailing.AddView(Ui.Icon(c, Resource.Drawable.ms_star_fill, 20, Ui.StepTwoFactor(c)));
        var selected = selection?.Contains(it.Id) == true;
        var leading = selected ? Ui.TintedCircle(c, Resource.Drawable.ms_check, Ui.Primary(c), 44, 24) : Ui.Avatar(c, it, 44);
        var row = Ui.H(c, 16, leading, text, trailing);
        row.SetMinimumHeight(Ui.Dp(c, 72));
        Ui.Pad(row, 16, 12, 16, 12);
        Ui.PressScale(row);
        var top = (edges & 1) != 0 ? 20f : 4f; var bottom = (edges & 2) != 0 ? 20f : 4f;
        row.Background = Ui.Pressable(c, Ui.Shape(c, selected ? Ui.Attr(c, Resource.Attribute.colorSecondaryContainer) : Ui.Raised(c), top, top, bottom, bottom));
        row.ClipToOutline = true;
        var id = it.Id;
        row.Click += (_, _) => { if (selection != null) ToggleSelection(id); else ItemActions.OpenItem(c, id); };
        // Appui long : sélection multiple, comme Ctrl+clic sur Windows (les actions rapides d'un élément restent dans « ⋮ »).
        row.LongClick += (_, _) => { row.PerformHapticFeedback(FeedbackConstants.LongPress); ToggleSelection(id); };
        var desc = scope == "trash" ? $"{it.Title}, {T("Supprimé le {0}", Date(it.DeletedAt ?? 0))}" : $"{it.Title}, {Search.Subtitle(it)}";
        if (alert) desc += $", {T("Alerte de la Sentinelle")}";
        if (selected) desc += $", {T("Sélectionnée")}";
        Ui.AsButton(row, desc);
        title.ImportantForAccessibility = ImportantForAccessibility.No;
        sub.ImportantForAccessibility = ImportantForAccessibility.No;
        var lp = new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap);
        lp.SetMargins(Ui.Dp(c, 16), (edges & 1) != 0 ? 0 : Ui.Dp(c, 2), Ui.Dp(c, 16), 0);
        row.LayoutParameters = lp;
        return row;
    }

    /* ---------- Sélection multiple ---------- */

    void ToggleSelection(string id)
    {
        selection ??= [];
        if (!selection.Remove(id)) selection.Add(id);
        if (selection.Count == 0) { EndSelection(); return; }
        fab.Visibility = ViewStates.Gone;
        UpdateSelectionBar();
        adapter.NotifyDataSetChanged();
    }

    void EndSelection()
    {
        selection = null;
        selectionBar.Visibility = ViewStates.Gone;
        fab.Visibility = ViewStates.Visible;
        adapter.NotifyDataSetChanged();
    }

    List<VaultItem> Selected() => App.Session is { } s && selection != null
        ? [.. selection.Select(s.Get).OfType<VaultItem>()] : [];

    /// <summary>Éléments modifiables de la sélection ; les autres (coffre partagé en lecture seule) sont signalés.</summary>
    List<VaultItem> Editable()
    {
        var all = Selected();
        var editable = all.Where(i => App.Session!.CanEdit(i.VaultId)).ToList();
        if (editable.Count < all.Count)
            Ui.Snack(View, T("{0} élément(s) en lecture seule (coffre partagé) ne seront pas modifiés.", all.Count - editable.Count));
        return editable;
    }

    void UpdateSelectionBar()
    {
        var c = a;
        var n = selection?.Count ?? 0;
        var count = Ui.OneLine(Ui.Text(c, n == 1 ? T("1 élément sélectionné") : T("{0} éléments sélectionnés", n), Resource.Attribute.textAppearanceTitleSmallEmphasized));
        count.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var row = Ui.H(c, 0, Ui.IconButton(c, Resource.Drawable.ms_close, T("Tout désélectionner"), EndSelection), count);
        if (scope == "trash")
        {
            row.AddView(Ui.IconButton(c, Resource.Drawable.ms_restore_from_trash, T("Restaurer"), () => Bulk(items =>
            {
                foreach (var i in items) App.Session!.Restore(i.Id);
                return T("{0} éléments restaurés.", items.Count);
            })));
            row.AddView(Ui.IconButton(c, Resource.Drawable.ms_delete_forever, T("Supprimer définitivement"), () => _ = PurgeSelectionAsync()));
        }
        else
        {
            var sel = Selected();
            var allFav = sel.Count > 0 && sel.All(i => i.Fav);
            row.AddView(Ui.IconButton(c, allFav ? Resource.Drawable.ms_star_fill : Resource.Drawable.ms_star, allFav ? T("Retirer des favoris") : T("Ajouter aux favoris"), () => Bulk(items =>
            {
                foreach (var i in items) App.Session!.SetFavorite(i.Id, !allFav);
                return null;
            })));
            row.AddView(Ui.IconButton(c, Resource.Drawable.ms_label, T("Ajouter un tag"), () => _ = TagSelectionAsync()));
            row.AddView(Ui.IconButton(c, Resource.Drawable.ms_drive_file_move, T("Déplacer vers un autre coffre"), () => _ = MoveSelectionAsync()));
            row.AddView(Ui.IconButton(c, Resource.Drawable.ms_delete, T("Mettre à la corbeille"), TrashSelection));
            View? more = null;
            more = Ui.IconButton(c, Resource.Drawable.ms_more_vert, T("Plus d'actions"), () => SelectionMenu(more!));
            row.AddView(more);
        }
        Ui.Pad(row, 4, 4, 4, 4);
        selectionBar.RemoveAllViews();
        selectionBar.AddView(row);
        selectionBar.Visibility = ViewStates.Visible;
    }

    /// <summary>« ⋮ » : tout sélectionner, archiver ; pour un seul élément, ses actions rapides habituelles.</summary>
    void SelectionMenu(View anchor)
    {
        var sel = Selected();
        var allArchived = sel.Count > 0 && sel.All(i => i.Archived == true);
        var popup = new AndroidX.AppCompat.Widget.PopupMenu(a, anchor);
        popup.Menu.Add(0, 1, 0, T("Tout sélectionner"));
        popup.Menu.Add(0, 2, 1, allArchived ? T("Désarchiver") : T("Archiver"));
        if (sel.Count == 1) popup.Menu.Add(0, 3, 2, T("Plus d'actions"));
        popup.MenuItemClick += (_, e) =>
        {
            switch (e.Item!.ItemId)
            {
                case 1:
                    selection = [.. shownItems.Select(i => i.Id)];
                    UpdateSelectionBar();
                    adapter.NotifyDataSetChanged();
                    break;
                case 2:
                    Bulk(items =>
                    {
                        foreach (var i in items) App.Session!.Archive(i.Id, !allArchived);
                        return null;
                    });
                    break;
                case 3:
                    var it = sel[0];
                    EndSelection();
                    ItemActions.QuickSheet(a, it);
                    break;
            }
        };
        popup.Show();
    }

    /// <summary>Applique une action aux éléments modifiables, puis quitte la sélection et affiche le message éventuel.</summary>
    void Bulk(Func<List<VaultItem>, string?> act)
    {
        var items = Editable();
        if (items.Count == 0) return;
        string? message;
        try { message = act(items); }
        catch (Asukey.Core.Vault.VaultException e) { message = e.Message; }
        EndSelection();
        if (message != null) Ui.Snack(View, message);
    }

    void TrashSelection()
    {
        var items = Editable();
        if (items.Count == 0) return;
        var ids = items.Select(i => i.Id).ToList();
        foreach (var id in ids) App.Session!.Trash(id);
        EndSelection();
        Ui.Snack(View, ids.Count == 1 ? T("« {0} » mis à la corbeille", items[0].Title) : T("{0} éléments dans la corbeille.", ids.Count), Asukey.Core.L10n.Strings.Undo, () =>
        {
            if (App.Session is { } s) foreach (var id in ids) s.Restore(id);
        });
    }

    async Task TagSelectionAsync()
    {
        var items = Editable();
        if (items.Count == 0) return;
        var tag = (await Ui.PromptAsync(a, T("Ajouter un tag"), T("Tag"), ok: T("Ajouter")))?.Trim();
        if (string.IsNullOrEmpty(tag)) return;
        foreach (var i in items.Where(i => !i.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)))
        {
            var copy = i.Clone();
            copy.Tags.Add(tag);
            App.Session!.Upsert(copy);
        }
        EndSelection();
        Ui.Snack(View, T("Tag « {0} » ajouté à {1} éléments.", tag, items.Count));
    }

    async Task MoveSelectionAsync()
    {
        var items = Editable();
        if (items.Count == 0 || App.Session is not { } s) return;
        var sources = items.Select(i => i.VaultId).Distinct().ToList();
        if (await Flows.PickVaultAsync(a, sources.Count == 1 ? sources[0] : null) is not { } target) return;
        var vault = s.Vaults.FirstOrDefault(v => v.Id == target);
        var moving = items.Where(i => i.VaultId != target).ToList();
        if (moving.Count == 0) { EndSelection(); return; }
        if (vault?.Shared == true && !await Ui.ConfirmAsync(a, T("Déplacer vers « {0} » ?", vault.Name),
                T("Les membres de ce coffre partagé pourront voir ces {0} éléments.", moving.Count), T("Déplacer"))) return;
        foreach (var i in moving)
        {
            var copy = i.Clone();
            copy.VaultId = target;
            s.Upsert(copy);
        }
        EndSelection();
        Ui.Snack(View, T("{0} éléments déplacés vers {1}.", moving.Count, App.VaultName(target)));
    }

    async Task PurgeSelectionAsync()
    {
        var items = Editable();
        if (items.Count == 0) return;
        if (!await Ui.ConfirmAsync(a, T("Supprimer {0} éléments définitivement ?", items.Count),
                T("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible."), T("Supprimer"), destructive: true)) return;
        Bulk(list =>
        {
            foreach (var i in list) App.Session!.Purge(i.Id);
            return T("{0} éléments supprimés.", list.Count);
        });
    }

    public bool HandleBack()
    {
        if (selection != null) { EndSelection(); return true; }
        if (searchView.IsShowing) { searchView.Hide(); return true; }
        if (detail != null)
        {
            // Une colonne : rouvrir la liste ; deux colonnes : vider la fiche.
            if (pane is { IsSlideable: true } p && !p.IsOpen) p.OpenPane();
            CloseDetail();
            return true;
        }
        if (query.Length > 0) { ClearQuery(); return true; }
        if (scope != "all" || category != null) { SetScope("all", T("Tous les éléments")); return true; }
        return false;
    }
}
