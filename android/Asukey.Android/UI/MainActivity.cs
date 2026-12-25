using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.Transitions;
using Google.Android.Material.BottomNavigation;
using Google.Android.Material.Navigation;
using Google.Android.Material.NavigationRail;
using Google.Android.Material.Transition;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Écran principal : Coffre, Sentinelle, Réglages. Barre du bas sur téléphone, rail sur tablette / pliable
/// (≥ 600 dp). Le générateur n'est plus un onglet : sheet depuis Réglages ou l'éditeur (parcours mobile).
/// </summary>
[Activity(Name = "dev.sierrda.asukey.MainActivity", Label = "@string/app_name", Exported = false, LaunchMode = LaunchMode.SingleTop,
    Theme = "@style/Theme.Asukey", WindowSoftInputMode = SoftInput.AdjustResize, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Orientation)]
public sealed class MainActivity : BaseActivity
{
    ItemsPage items = null!;
    WatchtowerPage watchtower = null!;
    SettingsPage settings = null!;
    FrameLayout content = null!;
    NavigationBarView nav = null!;
    readonly View[] pages = new View[3];
    int page;
    bool built;
    bool wide;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (!App.IsUnlocked) return;
        items = new ItemsPage(this);
        watchtower = new WatchtowerPage(this);
        settings = new SettingsPage(this);
        pages[0] = items.View; pages[1] = watchtower.View; pages[2] = settings.View;

        content = new FrameLayout(this);
        foreach (var p in pages) { p.Visibility = ViewStates.Gone; content.AddView(p, new FrameLayout.LayoutParams(Ui.Match, Ui.Match)); }

        wide = Resources!.Configuration!.ScreenWidthDp >= 600;
        nav = wide ? new NavigationRailView(this) : new BottomNavigationView(this);
        // Pilule Material 3 sur l'onglet actif + libellés toujours visibles.
        nav.LabelVisibilityMode = NavigationBarView.LabelVisibilityLabeled;
        // Sélecteurs outlined → filled (état sélectionné), Material 3.
        void Item(int id, string title, int icon) => nav.Menu.Add(0, id, id, title)!.SetIcon(icon);
        Item(0, T("Coffre"), Resource.Drawable.nav_coffre);
        Item(1, T("Sentinelle"), Resource.Drawable.nav_sentinelle);
        Item(2, T("Réglages"), Resource.Drawable.nav_reglages);
        nav.ItemSelected += (_, e) => { Show(e.Item.ItemId); e.Handled = true; };

        View root;
        if (wide)
        {
            var row = Ui.H(this, 0, nav, content);
            nav.LayoutParameters = new LinearLayout.LayoutParams(Ui.Wrap, Ui.Match);
            content.LayoutParameters = Ui.Lp(0, Ui.Match, 1);
            row.SetGravity(GravityFlags.Top);
            // Tablette : rail + contenu ; bas = barres + gestes.
            Ui.Insets(nav, top: true, bottom: true);
            Ui.Insets(content, top: true, bottom: true, ime: true, sides: false);
            var shell = new FrameLayout(this);
            shell.AddView(row, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
            shell.AddView(Ui.StatusBarProtection(this), new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap, GravityFlags.Top));
            root = shell;
        }
        else
        {
            var col = Ui.V(this, 0, content, nav);
            content.LayoutParameters = Ui.Lp(Ui.Match, 0, 1);
            // Contenu sous la barre d'état (protection surface) ; nav hors zone de geste.
            Ui.Insets(content, top: true, bottom: false, ime: true);
            Ui.Insets(nav, top: false, bottom: true, sides: false);
            var shell = new FrameLayout(this);
            shell.AddView(col, new FrameLayout.LayoutParams(Ui.Match, Ui.Match));
            shell.AddView(Ui.StatusBarProtection(this), new FrameLayout.LayoutParams(Ui.Match, Ui.Wrap, GravityFlags.Top));
            root = shell;
        }
        root.SetBackgroundColor(Ui.C(Ui.Page(this)));
        SetContentView(root);
        built = true;

        App.Changed += Refresh;
        OnBack(() =>
        {
            if (page == 0 && items.HandleBack()) return;
            if (page == 1 && watchtower.HandleBack()) return;
            if (page == 2 && settings.HandleBack()) return;
            if (page != 0) { ShowPage(0); return; }
            MoveTaskToBack(true);
        },
        // Retour prédictif : une section des réglages suit le geste avant de revenir au hub.
        progress: (p, left) => { if (page == 2) settings.BackProgress(p, left); },
        cancelled: () => { if (page == 2) settings.BackCancelled(); });
        // Après une bascule téléphone ↔ tablette (voir OnConfigurationChanged) : même onglet, même fiche.
        var restoredPage = savedInstanceState?.GetInt("page", -1) ?? -1;
        settings.Restore(savedInstanceState);
        ShowPage((restoredPage is >= 0 and <= 2) ? restoredPage : PageFor(Intent));
        Refresh();
        OpenFromIntent(Intent);
        if (savedInstanceState?.GetString("detail") is { Length: > 0 } detailId && restoredPage == 0)
            OpenItemDetail(detailId);
        RequestNotifications();
    }

    static int PageFor(Intent? i) => i?.GetStringExtra("page") switch { "watchtower" => 1, "settings" => 2, _ => 0 };

    /// <summary>Ouvre une fiche (« item ») ou une feuille (« sheet ») demandée par l'intent : liens internes et captures.</summary>
    void OpenFromIntent(Intent? i)
    {
        if (i?.GetStringExtra("item") is { Length: > 0 } id && App.Session?.Get(id) != null)
            OpenItemDetail(id);
        // « Changer » depuis une fiche ouverte hors du coffre (ItemActivity).
        if (i?.GetStringExtra("change") is { Length: > 0 } change)
        {
            i.RemoveExtra("change");
            ChangePassword(change);
        }
        // Raccourci « Rechercher » de l'icône (0.4.15) : le coffre s'ouvre sur la recherche, clavier sorti.
        if (i?.GetStringExtra("action") == "search")
        {
            i.RemoveExtra("action");
            ShowPage(0);
            items.OpenSearch();
        }
        switch (i?.GetStringExtra("sheet"))
        {
            case "new-sheet": NewItemSheet.Show(this); break;
            case "generator": GeneratorSheet.Show(this); break;
        }
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        if (!built) return;
        outState.PutInt("page", page);
        settings.Save(outState);
        if (items.OpenDetailId is { } id) outState.PutString("detail", id);
    }

    /// <summary>
    /// L'activité gère elle-même la rotation (pas de reconstruction). Mais si la largeur franchit 600 dp
    /// (pliable déplié ou replié, fenêtre redimensionnée), barre du bas ↔ rail et liste seule ↔ liste + fiche :
    /// on reconstruit l'écran, en gardant l'onglet et la fiche ouverte.
    /// </summary>
    public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if (built && (newConfig.ScreenWidthDp >= 600) != wide) Recreate();
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (!built || intent == null) return;
        if (intent.GetStringExtra("page") != null) ShowPage(PageFor(intent));
        OpenFromIntent(intent);
    }

    protected override void OnDestroy()
    {
        if (built) { App.Changed -= Refresh; items.Detach(); }
        base.OnDestroy();
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (built && App.IsUnlocked) { items.OnHostResume(); Refresh(); }
    }

    protected override void OnPause()
    {
        if (built) items.OnHostPause();
        base.OnPause();
    }

    public void ShowPage(int p) => nav.SelectedItemId = p;

    /// <summary>Changement de mot de passe pas à pas, sur l'onglet Sentinelle.</summary>
    public void ChangePassword(string id)
    {
        ShowPage(1);
        watchtower.StartRepairFor(id);
    }

    /// <summary>Fiche dans le shell du Coffre (volet tablette ou overlay téléphone). False hors coffre prêt.</summary>
    public bool OpenItemDetail(string id)
    {
        if (!items.ShowDetail(id)) return false;
        ShowPage(0);
        return true;
    }

    void Show(int p)
    {
        var changing = p != page;
        if (changing && built && pages[p].Visibility != ViewStates.Visible && !Ui.ReduceMotion(this))
        {
            // Limiter le FadeThrough aux coquilles d'onglet : sinon TransitionManager capture aussi le
            // rebuild de la Sentinelle (RemoveAllViews + Stagger/CountUp) et plante en changeant d'onglet.
            var t = new MaterialFadeThrough();
            t.SetDuration(180);
            t.AddTarget(pages[page]);
            t.AddTarget(pages[p]);
            TransitionManager.BeginDelayedTransition(content, t);
        }
        page = p;
        for (var i = 0; i < pages.Length; i++) pages[i].Visibility = i == p ? ViewStates.Visible : ViewStates.Gone;
        if (p == 1) { if (changing) watchtower.OnShown(); watchtower.Refresh(); }
        if (p == 2) settings.Refresh();
    }

    /// <summary>Liste filtrée (depuis la Sentinelle).</summary>
    /// <summary>Index des réglages pour la recherche du coffre.</summary>
    public List<(string Key, string SectionTitle, string Title, string? Sub, int Icon, int Tint)> SettingsIndex() => settings.BuildIndex();

    /// <summary>Ouvre un réglage trouvé depuis la recherche du coffre.</summary>
    public void OpenSetting(string key, string? title)
    {
        ShowPage(2);
        settings.OpenFound(key, title);
    }

    public void ShowList(string scope, string label)
    {
        items.SetScope(scope, label);
        ShowPage(0);
    }

    void Refresh()
    {
        if (!App.IsUnlocked) return;
        items.Refresh();
        if (page == 1) watchtower.Refresh();
        if (page == 2) settings.Refresh();
        var alerts = App.Report()?.Alerts ?? 0;
        var badge = nav.GetOrCreateBadge(1);
        badge.Number = alerts;
        badge.SetVisible(alerts > 0);
    }

    void RequestNotifications()
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu && App.Settings.ExpiryNotifications
            && CheckSelfPermission("android.permission.POST_NOTIFICATIONS") != Permission.Granted && !App.Prefs.NotificationsAsked)
        {
            App.Prefs.NotificationsAsked = true;
            App.SavePrefs();
            RequestPermissions(["android.permission.POST_NOTIFICATIONS"], 1);
        }
    }
}
