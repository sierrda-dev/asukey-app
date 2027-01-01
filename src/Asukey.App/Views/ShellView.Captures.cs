#if CAPTURES
using System.Runtime.InteropServices.WindowsRuntime;
using Asukey.App.Services;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Captures des écrans avec le coffre d'exemple (données inventées), pour voir l'interface avant de fusionner un changement :
/// workflow « Captures Windows ». Ce mode n'existe que dans une compilation avec -p:Captures=true, jamais dans l'app
/// distribuée. Dossier de sortie : ASUKEY_CAPTURES.
/// </summary>
public sealed partial class ShellView
{
    private static string _out = "";

    public static async void Capture(AppHost host, MainWindow window)
    {
        var code = 0;
        try
        {
            _out = Environment.GetEnvironmentVariable("ASUKEY_CAPTURES")!;
            Directory.CreateDirectory(_out);
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
            var path = Path.Combine(Path.GetTempPath(), "asukey-demo-" + Environment.ProcessId + ".vault");
            host.Opened(DemoVault.Create(path), viaPassword: true);
            await Task.Delay(2500);
            await window.Shell!.CaptureAllAsync(window);
            await window.Shell!.CapturePillAsync(window);
            await CaptureOutsideAsync(host, window, path);
        }
        catch (Exception e)
        {
            code = 1;
            await File.WriteAllTextAsync(Path.Combine(_out, "erreur.txt"), e.ToString());
        }
        Environment.Exit(code);
    }

    private async Task CaptureAllAsync(MainWindow window)
    {
        Task Shot(string name) => ShotAsync(window, name);
        string Id(string title) => S.Items.First(i => i.Title == title).Id;
        async Task Menu(Button b, string name)
        {
            b.Flyout.ShowAt(b);
            if (b.Flyout is Flyout) await ScreenAsync(window, name); // pilule flottante, avec son mouvement
            await Shot(name); b.Flyout.Hide(); await Task.Delay(300);
        }

        // Accueil : au premier jour, puis avec des champs épinglés et des éléments ouverts.
        _host.Settings.BrowserBridge = true; Navigate("home"); // le conseil « Connecte ton navigateur » ; aucune liaison n'est ouverte
        await Shot("accueil-neuf");
        var home = _host.Settings.Home;
        foreach (var (title, times) in new[] { ("Mutuelle Azur", 1), ("Voyages Alizé", 3), ("Marché Vert", 2), ("Nébula Mail", 5) }) for (var i = 0; i < times; i++) home.Viewed(Id(title));
        home.TogglePin(Id("Nébula Mail"), "password");
        if (S.Items.FirstOrDefault(i => i.IsActive && i.Field("totp").Length > 0) is { } coded) home.TogglePin(coded.Id, "totp");
        if (S.Items.FirstOrDefault(i => i.IsActive && i.Category == Categories.Card) is { } card) home.TogglePin(card.Id, "number");
        if (S.Items.FirstOrDefault(i => i.IsActive && i.Field("username").Length > 0) is { } named) home.TogglePin(named.Id, "username");
        home.CloseBrowserTip(); Navigate("home"); await Task.Delay(400); Find<ScrollViewer>(_main.Child)!.ChangeView(null, 4000, null, true); await Shot("accueil-conseil-ferme");
        _host.Settings.Home = home = System.Text.Json.JsonSerializer.Deserialize<HomeLayout>(System.Text.Json.JsonSerializer.Serialize(home))!; // comme au démarrage suivant
        Navigate("home"); await Shot("accueil"); await ScreenAsync(window, "accueil", 1200);
        Navigate("all"); await Task.Delay(500); Motion.Force = true; HomeShown = false; Navigate("home"); await ScreenAsync(window, "accueil-entree", 140, 260, 420, 1400); Motion.Force = false;
        // Confort (1.0.1) : ranger en glissant, copier, trier, le score qui roule.
        Navigate("home"); await Task.Delay(500); Motion.Force = true;
        DragSort.Pins.CaptureHold(0, 330, 22); await ScreenAsync(window, "glisser", 60, 500); DragSort.Pins.CaptureDrop(); await ScreenAsync(window, "glisser-pose", 80, 600);
        DragSort.Rows.CaptureHold(0, 340, 40); await ScreenAsync(window, "glisser-favori", 500); DragSort.Rows.CaptureDrop(); await Task.Delay(600);
        Press(_main.Child, T("Code 2FA")); await ScreenAsync(window, "copie-accueil", 80, 3000, 9000);
        Navigate("all"); Select(Id("Nébula Mail")); await Task.Delay(400); Press(_detail, T("Mot de passe")); await ScreenAsync(window, "copie-fiche", 80, 3000);
        ShowEmptyDetail(); _selected = null; var sort = _sort; _sort = "title"; RefreshList(); await ScreenAsync(window, "tri", 40, 110, 900); _sort = sort; RefreshList(); await Task.Delay(400);
        SafeShown = 0; Navigate("watchtower"); await ScreenAsync(window, "score", 330, 1000, 1070, 1140, 1210, 1280, 1900); Motion.Force = false; Navigate("home"); await Task.Delay(400);
        Find<ScrollViewer>(_main.Child)!.ChangeView(null, 4000, null, true); await Shot("accueil-bas");
        Navigate("home"); await Task.Delay(700); await Menu(_newItem, "accueil-nouvel-element"); await ScreenAsync(window, "accueil-menu-ferme", 600);
        await Dialog(((HomeView)_main.Child).CaptureCustomizeAsync, "accueil-personnaliser");
        home.Hidden.Remove("created"); home.Folded.Add("recent"); Navigate("home"); await Shot("accueil-replie"); home.Hidden.Add("created"); home.Folded.Clear();
        foreach (var (w, name) in new[] { (900, "moyen"), (560, "etroit"), (1900, "large") })
        {
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(w, 860)); await Task.Delay(300); Navigate("home"); await Shot("accueil-" + name);
        }
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
        await CaptureResizeAsync(window);
        // Un changement de mot de passe commencé.
        await _host.VaultAsync(() => S.SetPendingPassword(Id("Marché Vert"), "Nouveau-mot-de-passe-1"));
        Navigate("home"); await Shot("accueil-changement"); Navigate("all"); Select(Id("Marché Vert")); await Shot("fiche-changement");
        await Menu(_newItem, "accueil-nouvel-element"); Navigate("watchtower"); await Menu(_newItem, "sentinelle-nouvel-element"); Navigate("home");
        await _host.VaultAsync(() => S.SetPendingPassword(Id("Marché Vert"), null));
        _host.Settings.BrowserBridge = false;
        ShowEmptyDetail(); _selected = null; Navigate("all"); await Shot("liste");
        _rowsScroll.ChangeView(null, 90, null, true); await Shot("liste-defilee"); _rowsScroll.ChangeView(null, 0, null, true);
        Select(Id("Voyages Alizé")); SetListActive(true); await Shot("fiche-liste-active");
        Select(Id("Nébula Mail")); await Shot("fiche");
        ((ItemDetail)_detail.Content).ToggleOptions!(); await ScreenAsync(window, "fiche-options"); await Shot("fiche-options"); ((ItemDetail)_detail.Content).ToggleOptions!();
        Select(Id("Marché Vert")); SetListActive(false); await Shot("fiche-alerte");
        ((ItemDetail)_detail.Content).ToggleOptions!(); await ScreenAsync(window, "fiche-alerte-options"); await Shot("fiche-alerte-options"); ((ItemDetail)_detail.Content).ToggleOptions!();
        await Menu(_newItem, "fiche-alerte-nouvel-element");
        Select(Id("Voyages Alizé"));
        _host.Breaches = new Dictionary<string, int> { [S.Get(Id("Mutuelle Azur"))!.Field("password")] = 12 };
        InvalidateReport(); CurrentReport(); Select(Id("Mutuelle Azur")); await Shot("fiche-fuite");
        window.Suki.Say(T("Mot de passe copié")); await Shot("message-copie"); await Task.Delay(2500);
        _host.Breaches = null; InvalidateReport(); CurrentReport(); Select(Id("Marché Vert"));
        Select(S.Items.First(i => i.Category == "card").Id); await Shot("fiche-carte");
        await Menu(_filterButton, "filtrer"); await Menu(_sortButton, "trier");
        _only = "twofa"; UpdateFilterButton(); RefreshList(); await Shot("filtre-2fa"); _only = null; UpdateFilterButton();
        (_sort, _reversed) = ("frequent", false); RefreshList(); await Shot("tri-frequent"); (_sort, _reversed) = ("updated", false); RefreshList();
        // Une clé d'accès sur une fiche : son dégradé, et la carte des connexions au niveau maximal.
        var keyed = S.Get(Id("Nébula Mail"))!.Clone(); keyed.Passkeys = [new PasskeyRecord { Id = "cap", RpId = "nebula.example", UserName = "camille", Created = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeMilliseconds() }];
        await _host.VaultAsync(() => S.Upsert(keyed)); Select(keyed.Id); await Shot("fiche-cle-acces");
        var plain = keyed.Clone(); plain.Passkeys = null; await _host.VaultAsync(() => S.Upsert(plain)); Select(plain.Id);
        // Fiche modifiée sur deux appareils : la saisie part d'une version que l'autre a déjà remplacée.
        var stale = S.Get(Id("Voyages Alizé"))!.Clone(); var meanwhile = stale.Clone();
        meanwhile.Fields["password"] = "Autre-Version-2027!"; meanwhile.Notes = "Dossier de juillet";
        stale.Fields["username"] = "camille.voyages";
        await _host.VaultAsync(() => { S.Upsert(meanwhile); S.Upsert(stale); }); Select(stale.Id); await Shot("fiche-deux-versions");
        var compare = ConflictDialog.ShowAsync(_host, stale.Id); await Task.Delay(700); await ScreenAsync(window, "comparer-versions");
        await _host.VaultAsync(() => S.KeepCurrentVersion(stale.Id, S.Get(stale.Id)!.Conflicts![0].T));
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)) if (popup.Child is ContentDialog dialog) dialog.Hide();
        await compare; Select(stale.Id);
        var pair = PairDialog.ShowAsync(_host, new Asukey.Core.Sync.PairInvite("ABCDEFGHJKLMNPQR", 47923, ["192.168.1.20"])); await Task.Delay(700); await ScreenAsync(window, "associer");
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)) if (popup.Child is ContentDialog dialog) dialog.Hide();
        await pair;
        _filterButton.Flyout.ShowAt(_filterButton);
        if ((_filterButton.Flyout as Flyout)?.Content is ActionList filters && filters.TryPress(T("Autres catégories"))) await ScreenAsync(window, "filtrer-autres");
        _filterButton.Flyout.Hide(); await Task.Delay(300);
        ShowEmptyDetail(); await Shot("fiche-vide");
        await Menu(_newItem, "nouvel-element-pilule");
        foreach (var t in new[] { "Voyages Alizé", "Marché Vert", "Codes de l'alarme" }) TogglePick(Id(t));
        await Shot("selection"); EndBulk();
        await Menu(_sideBottom.Children.OfType<Button>().Last(), "menu-profil");
        Navigate("vault:" + S.Vaults[1].Id); await Shot("coffre");
        Navigate("tag:" + AllTags()[0]); await Shot("tag");
        Navigate("all"); Search.Text = "ma"; UpdateSuggestions(); await Shot("recherche"); HideSuggestions(); Search.Text = ""; FocusSearch(); await Task.Delay(300); await ScreenAsync(window, "recherche-bleue", 400); _side.Children.OfType<Button>().FirstOrDefault()?.Focus(FocusState.Programmatic); await ScreenAsync(window, "recherche-apres", 400); Search.Text = "";
        // Recherche sans résultat, puis corrigée : le panneau de droite suit la liste.
        Navigate("all"); Search.Text = "zzz"; await Shot("recherche-vide"); Search.Text = "ma"; await Shot("recherche-corrigee"); HideSuggestions(); Search.Text = ""; await Task.Delay(400);
        Navigate("archived"); await Shot("archives");
        Navigate("watchtower"); await Shot("sentinelle"); await Menu(_newItem, "sentinelle-nouvel-element");
        ((WatchtowerView)_main.Child).CaptureList(); await Shot("sentinelle-sujet");
        ChangePasswordGuided(Id("Marché Vert")); await Shot("changer");
        await ((WatchtowerView)_main.Child).CaptureStepAsync(2); await Shot("changer-site");
        await ((WatchtowerView)_main.Child).CaptureStepAsync(3); await Shot("changer-confirmer");
        foreach (var (section, _) in SettingsView.Sections())
        {
            ShowSettings(section); await Shot("reglages-" + string.Concat(section.Normalize(System.Text.NormalizationForm.FormD).Where(char.IsAsciiLetter)).ToLowerInvariant());
        }
        Go("sharing"); await Shot("partage");
        Go("profile"); await Shot("profil");
        await Dialog(() => NewItemDialog.PickAsync(), "nouvel-element");
        await Dialog(() => ItemEditor.EditAsync(_host, S.Get(Id("Nébula Mail"))!.Clone(), isNew: false), "modifier");
        await Dialog(() => ItemEditor.EditAsync(_host, S.NewItem(Categories.Card), isNew: true), "nouvelle-carte");
        // Fenêtre basse : l'éditeur garde ses champs, même avec beaucoup de lignes ou une longue note.
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 600)); await Task.Delay(400);
        await Dialog(() => ItemEditor.EditAsync(_host, S.NewItem(Categories.Identity), isNew: true), "editeur-bas-identite");
        var longNote = S.NewItem(Categories.Note); longNote.Title = "Note"; longNote.Notes = string.Join('\n', Enumerable.Range(1, 40).Select(i => "Ligne " + i));
        await Dialog(() => ItemEditor.EditAsync(_host, longNote, isNew: false), "editeur-bas-note");
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860)); await Task.Delay(400);
        await CaptureQrAsync(window, Id("Nébula Mail"));
        // Raccourcis de la fiche ouverte : même copie que le clic, et la page qui les liste.
        Navigate("all"); Select(Id("Nébula Mail")); await Task.Delay(400);
        var copies = _host.CopyCount;
        CopyOpen("", ["username", "email"]); CopyOpen("", ["password"]); await ScreenAsync(window, "raccourci-copie", 300);
        await File.AppendAllTextAsync(Path.Combine(_out, "controles.txt"), $"copies au clavier : {_host.CopyCount - copies} sur 2\n");
        await Dialog(() => ShortcutsDialog.ShowAsync(_host), "raccourcis");
        await Dialog(() => AccountDialogs.ManageAsync(_host, this), "compte");
        await Dialog(() => AccountDialogs.OtherDeviceAsync(_host), "autre-appareil");
        await Dialog(() => ExtensionsDialog.ShowAsync(_host), "extension");
        await Dialog(() => ShareFlows.CreateAsync(_host, this), "nouveau-coffre-partage");
        var (looked, before) = (S.Vaults[1].Id, S.Vaults[1].Color);
        await Dialog(() => VaultDialogs.LookAsync(_host, looked), "couleur-coffre");
        foreach (var key in new[] { "chart", "wifi", "pet", "health" }) // la grille s'ouvre sur l'icône choisie : chaque thème y passe
        {
            await _host.VaultAsync(() => S.SetVaultLook(looked, before, key)); await Dialog(() => VaultDialogs.LookAsync(_host, looked), "couleur-coffre-" + key);
        }
        await _host.VaultAsync(() => S.SetVaultLook(looked, before, "pet"));
        Navigate("all"); Select(Id("Nébula Mail"));
        SetSidebarCollapsed(true); await Shot("sans-barre"); SetSidebarCollapsed(false); await Task.Delay(400);
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(900, 760)); await Shot("fenetre-moyenne");
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(600, 760)); await Shot("fenetre-etroite");
        await Menu(_paneTools.Children.OfType<Button>().First(), "fenetre-etroite-compte");
        TogglePick(Id("Voyages Alizé")); await Shot("fenetre-etroite-selection"); EndBulk();
        ShowNarrowDetail(); await Shot("fenetre-etroite-fiche");
        await Task.Delay(400); ((ItemDetail)_detail.Content).ToggleOptions!(); await ScreenAsync(window, "fenetre-etroite-options", 600); await Shot("fenetre-etroite-options"); ((ItemDetail)_detail.Content).ToggleOptions!();
        Navigate("watchtower"); await Shot("fenetre-etroite-sentinelle");
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1600, 860)); Navigate("all"); Select(Id("Nébula Mail"));
        await Task.Delay(900); ((ItemDetail)_detail.Content).ToggleOptions!(); await ScreenAsync(window, "fenetre-large-options", 600); await Shot("fenetre-large-options"); ((ItemDetail)_detail.Content).ToggleOptions!();
        await ((ItemDetail)_detail.Content).CaptureArchiveAsync(); await Shot("message-annuler");
        // Réglages : la capsule glisse, les lignes arrivent l'une après l'autre, dans les deux sens ; la pastille d'un choix aussi.
        await Task.Delay(10500); // « Annuler » est passé
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860)); await Task.Delay(600);
        ShowSettings(T("Sécurité")); await Task.Delay(700); Motion.Force = true;
        var settings = (SettingsView)_main.Child;
        settings.CaptureSection(T("Navigateur")); await ScreenAsync(window, "reglages-descendre", 40, 110, 200, 800);
        settings.CaptureSection(T("Confidentialité")); await ScreenAsync(window, "reglages-monter", 40, 110, 200, 800);
        settings.CaptureSection(T("Apparence")); await Task.Delay(700);
        Press(_main.Child, T("Compact"), whole: true); await ScreenAsync(window, "reglages-choix", 40, 110, 200, 800);
        var shell = window.Shell!; Press(shell._main.Child, T("Confortable"), whole: true); await Task.Delay(800);
        window.Shell!.Navigate("all");
        Motion.Force = false;
    }

    /// <summary>
    /// La même page à plusieurs largeurs, sans la rouvrir : elle doit rester centrée. D'abord comme avant, sans grille
    /// dans la zone qui défile, pour vérifier que la mesure voit le défaut ; puis telle qu'elle est.
    /// </summary>
    private async Task CaptureResizeAsync(MainWindow window)
    {
        async Task Log(string line) => await File.AppendAllTextAsync(Path.Combine(_out, "controles.txt"), line + "\n");
        foreach (var bare in new[] { true, false })
        {
            Navigate("home"); var page = (HomeView)_main.Child; if (bare) page.CaptureBare();
            // La largeur est donnée à la page : l'écran de la machine peut être plus petit que celui d'Eric.
            page.HorizontalAlignment = HorizontalAlignment.Left;
            foreach (var w in new[] { 1604, 1303, 1100, 1604, 1000, 780 })
            {
                page.Width = w; await Task.Delay(500);
                var (at, right) = page.CaptureEdges();
                await Log($"accueil {(bare ? "sans" : "avec")} grille, {w} : marges {at:0} et {w - right:0}{(Math.Abs(at - (w - right)) > 2 ? " DÉCALÉ" : "")}");
            }
        }
        window.AppWindow.Resize(new(1900, 860)); await Task.Delay(300); Navigate("home"); await Task.Delay(600);
        foreach (var (w, folded) in new[] { (1900, false), (1300, false), (1300, true), (1900, true), (1320, false) })
        {
            window.AppWindow.Resize(new(w, 860)); SetSidebarCollapsed(folded); await Task.Delay(700);
            var page = (HomeView)_main.Child; var (at, right) = page.CaptureEdges();
            await Log($"fenêtre {w}, page {page.ActualWidth:0} : marges {at:0} et {page.ActualWidth - right:0}");
            await ShotAsync(window, $"accueil-retreci-{w}-{(folded ? "sans-barre" : "barre")}");
        }
    }

    /// <summary>
    /// Le QR code d'un faux site, dans une fenêtre cachée derrière asukey : le bouton de l'éditeur doit le lire quand même.
    /// D'abord sans rien à l'écran, pour le message.
    /// </summary>
    private async Task CaptureQrAsync(MainWindow window, string id)
    {
        var item = S.Get(id)!.Clone(); item.Fields["totp"] = "JBSWY3DPEHPK3PXP";
        async Task Scan(string name)
        {
            await Dialog(async () =>
            {
                var shown = ItemEditor.EditAsync(_host, item.Clone(), isNew: false);
                await Task.Delay(700);
                foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)) if (popup.Child is { } child) Press(child, T("Lire le QR code affiché à l'écran"), whole: true);
                await shown;
            }, name, 2500);
            // QR code lu : l'éditeur demande avant d'abandonner la saisie.
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)) if (popup.Child is { } child) Press(child, T("Abandonner"), whole: true);
            await Task.Delay(600);
        }
        await Scan("qr-absent");
        const string Uri = "otpauth://totp/N%C3%A9bula:lea%40exemple.fr?secret=JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP&issuer=N%C3%A9bula";
        var m = new ZXing.QrCode.QRCodeWriter().encode(Uri, ZXing.BarcodeFormat.QR_CODE, 260, 260);
        var bmp = new WriteableBitmap(m.Width, m.Height);
        using (var px = bmp.PixelBuffer.AsStream())
            for (var y = 0; y < m.Height; y++) for (var x = 0; x < m.Width; x++) { var v = m[x, y] ? (byte)0 : (byte)255; px.Write([v, v, v, 255]); }
        var site = new Window { Content = new Grid { Background = Theme.White, Children = { new Image { Source = bmp, Width = 260, Height = 260 } } } };
        var (p, s) = (window.AppWindow.Position, window.AppWindow.Size);
        site.AppWindow.MoveAndResize(new(p.X + s.Width / 2 - 250, p.Y + s.Height / 2 - 250, 500, 500));
        site.Activate(); await Task.Delay(800); window.Activate(); await Task.Delay(500);
        var (result, uri, _) = await OtpScan.FindAsync(_host, window);
        await File.AppendAllTextAsync(Path.Combine(_out, "controles.txt"), $"QR code derrière la fenêtre : {result}, {(uri == Uri ? "bon lien" : "lien différent")}\n");
        await Scan("qr-lu");
        site.Close(); await Task.Delay(400);
        // Plus rien à l'écran, mais une image copiée : annoncée, jamais remplie d'office.
        var png = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)m.Width, (uint)m.Height, 96, 96, bmp.PixelBuffer.ToArray());
        await encoder.FlushAsync();
        var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(png));
        Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        var copy = await OtpScan.FindAsync(_host, window);
        await File.AppendAllTextAsync(Path.Combine(_out, "controles.txt"), $"QR code copié : {copy.Result}, à confirmer : {copy.Copied}\n");
        await Scan("qr-copie");
        Windows.ApplicationModel.DataTransfer.Clipboard.Clear();
    }

    /// <summary>Suki partout : la pilule au-dessus du bureau, page par page.</summary>
    private async Task CapturePillAsync(MainWindow window)
    {
        var pill = window.Pill;
        Navigate("all");
        foreach (var (name, text) in new[] { ("demande", ""), ("code", "code banque"), ("neuf", "mot de passe solide"), ("changer", "changer marché vert"), ("chercher", "voy"), ("expire", "qu'est-ce qui expire bientôt ?"), ("ajouter", "ajoute une carte"), ("rien", "zzzz") })
        {
            await pill.CaptureAskAsync(text); await PillShotAsync(window, "pilule-" + name);
        }
        pill.Dismiss();
        pill.CopyNew(); await PillShotAsync(window, "pilule-copiee"); pill.Dismiss();
        var id = S.Items.First(i => i.Title == "Marché Vert").Id;
        pill.CaptureMission(id); await PillShotAsync(window, "pilule-changement");
        await pill.CaptureMissionCopyAsync(old: true); await PillShotAsync(window, "pilule-changement-ancien");
        await pill.CaptureMissionCopyAsync(old: false); await PillShotAsync(window, "pilule-changement-nouveau");
        await pill.CaptureMissionDoneAsync(); await PillShotAsync(window, "pilule-changement-fini");
        pill.Dismiss();
        pill.Clicked(null); await PillShotAsync(window, "pilule-depuis-l-icone"); pill.Dismiss();
        // Rouvrir encore et encore, mémoire nettoyée entre deux : un panneau gardé d'une fois à l'autre plantait par moments.
        for (var i = 0; i < 20; i++)
        {
            pill.Call(null); await Task.Delay(40); pill.Dismiss();
            GC.Collect(); GC.WaitForPendingFinalizers(); await Task.Delay(20);
        }
        // L'icône près de l'heure, si cette machine a une barre des tâches.
        var all = Microsoft.UI.Windowing.DisplayArea.Primary.OuterBounds;
        await SavePixelsAsync("ecran-barre-des-taches", new(all.X, all.Y + all.Height - 160, all.Width, 160));
    }

    private static async Task PillShotAsync(MainWindow window, string name)
    {
        await Task.Delay(900);
        await File.AppendAllTextAsync(Path.Combine(_out, "pilule.txt"), $"{name} : {window.Pill.CaptureState}\n");
        var r = window.Pill.CaptureBounds;
        await SavePixelsAsync($"{++_shots:00}-{name}", new(r.X - 40, r.Y - 40, r.Width + 80, r.Height + 80));
    }

    private static Task SavePixelsAsync(string file, Windows.Graphics.RectInt32 r) => WritePngAsync(file, Native.ScreenPixels(r.X, r.Y, r.Width, r.Height), r.Width, r.Height);

    private static async Task WritePngAsync(string file, byte[] pixels, int width, int height)
    {
        using var f = File.Create(Path.Combine(_out, file + ".png"));
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, f.AsRandomAccessStream());
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, pixels);
        await enc.FlushAsync();
    }

    /// <summary>Hors du coffre ouvert : écran de verrouillage, puis chaque étape du premier démarrage.</summary>
    private static async Task CaptureOutsideAsync(AppHost host, MainWindow window, string path)
    {
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
        var session = host.Session!;
        host.Settings.VaultPath = path; // l'écran de verrouillage demande un coffre existant
        host.Lock();
        await Task.Delay(600);
        window.ShowLockScreen(); await ShotAsync(window, "verrouillage");
        window.Pill.Call(null); await PillShotAsync(window, "pilule-verrouillee"); window.Pill.Dismiss();
        host.Settings.LockPhoto = "data:image/png;base64," + Portrait;
        window.ShowLockScreen(); await ShotAsync(window, "verrouillage-photo");
        Motion.Force = true; // la vague
        Find<PasswordBox>(window.Root)!.Password = "saisie"; await ScreenAsync(window, "verrouillage-saisie", 60, 120, 200, 1000, 3000);
        await ShotAsync(window, "verrouillage-saisie");
        _ = Find<LockView>(window.Root)!.CaptureUnlockAsync(); await ScreenAsync(window, "verrouillage-erreur", 700, 900, 1100, 1400, 1800, 4500);
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(560, 540)); await ShotAsync(window, "verrouillage-fenetre-basse");
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
        // Le vrai déverrouillage, jusqu'à l'accueil.
        window.ShowLockScreen(); await Task.Delay(900);
        Find<PasswordBox>(window.Root)!.Password = DemoVault.DefaultPassword;
        _ = Find<LockView>(window.Root)!.CaptureUnlockAsync();
        await ScreenAsync(window, "reveil", [.. Enumerable.Range(1, 12).Select(i => i * 200), 4500]);
        Motion.Force = false;
        host.Settings.LockPhoto = null;
        host.Lock();
        await Task.Delay(600);
        Motion.Force = true;
        window.ShowOnboarding(); await ScreenAsync(window, "demarrage-reveil", 500, 1300, 1550, 1650, 1750, 1900, 3000);
        Motion.Force = false;
        await ShotAsync(window, "demarrage-accueil");
        var view = Find<OnboardingView>(window.Root)!;
        var steps = view.CaptureSteps(session).ToList();
        foreach (var (name, show) in steps) { show(); await ShotAsync(window, "demarrage-" + name); }
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(560, 700));
        steps.First(s => s.Name == "import").Show(); await ShotAsync(window, "demarrage-etroit-import");
        steps.First(s => s.Name == "bilan").Show(); await ShotAsync(window, "demarrage-etroit-bilan");
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1320, 860));
        await Task.Delay(500);
        var again = DemoVault.Create(path + "2"); // le coffre d'exemple a été fermé par le verrouillage
        Motion.Force = true;
        view.CaptureOpen(again); await ScreenAsync(window, "demarrage-ouverture", 60, 150, 250, 350, 450, 550, 1500);
        Motion.Force = false;
        await ShotAsync(window, "demarrage-coffre");
    }

    /// <summary>Portrait inventé, pour la photo du profil.</summary>
    private const string Portrait = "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";

    private static int _shots;

    private static async Task ShotAsync(MainWindow window, string name)
    {
        await Task.Delay(900); // fondus terminés
        await SaveAsync(window.Root, $"{++_shots:00}-{name}");
        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.Root.XamlRoot);
        for (var i = 0; i < popups.Count; i++)
            if (popups[i].Child is FrameworkElement { ActualWidth: > 8 } child) await SaveAsync(child, $"{_shots:00}-{name}-menu{i}");
    }

    /// <summary>Ouvre une boîte de dialogue, la capture, puis la ferme.</summary>
    private async Task Dialog(Func<Task> open, string name, int wait = 0)
    {
        var shown = open();
        await Task.Delay(wait);
        await ShotAsync(App.Window, name);
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot))
            if (popup.Child is { } child && Find<ContentDialog>(child) is { } dialog) dialog.Hide();
        await Task.WhenAny(shown, Task.Delay(1500));
    }

    private static T? Find<T>(DependencyObject root) where T : class
    {
        if (root is T hit) return hit;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    /// <summary>L'écran lui-même, avec Mica, les fenêtres flottantes et le mouvement : pendant l'animation, puis une fois finie.</summary>
    /// <summary>Appuie sur le premier bouton « Copier » de ce champ.</summary>
    private static void Press(DependencyObject root, string field, bool whole = false)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b && (whole ? new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(b).GetName() == field : AutomationProperties.GetName(b).StartsWith(T("Copier {0}", field), StringComparison.Ordinal)))
            {
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(b)).Invoke();
                return;
            }
            Press(child, field, whole);
        }
    }

    private static async Task ScreenAsync(MainWindow window, string name, params int[] times)
    {
        var (p, s) = (window.AppWindow.Position, window.AppWindow.Size);
        var shots = new List<(string Name, byte[] Pixels)>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        if (times.Length == 0) times = [60, 120, 200, 1000];
        foreach (var at in times)
        {
            await Task.Delay((int)Math.Max(1, at - clock.ElapsedMilliseconds));
            var ms = clock.ElapsedMilliseconds;
            shots.Add(($"ecran-{name}-{(at == times[^1] ? "fin" : ms.ToString("0000", System.Globalization.CultureInfo.InvariantCulture))}", Native.ScreenPixels(p.X, p.Y, s.Width, s.Height)));
        }
        foreach (var (file, pixels) in shots) await WritePngAsync(file, pixels, s.Width, s.Height);
    }

    private static async Task SaveAsync(FrameworkElement e, string name)
    {
        var bmp = new RenderTargetBitmap();
        await bmp.RenderAsync(e);
        if (bmp.PixelWidth == 0 || bmp.PixelHeight == 0)
        {
            await File.AppendAllTextAsync(Path.Combine(_out, "journal.txt"), $"{name} : image vide, {e.GetType().Name} {e.ActualWidth}x{e.ActualHeight}\n");
            return;
        }
        var pixels = (await bmp.GetPixelsAsync()).ToArray();
        // Mica n'est pas dans l'image : on met la teinte moyenne que Windows donnerait derrière les zones transparentes.
        var (r, g, b) = Theme.Dark ? (0x1D, 0x20, 0x28) : (0xEB, 0xF1, 0xFA);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var rest = 255 - pixels[i + 3]; // alpha prémultiplié
            pixels[i] = (byte)(pixels[i] + b * rest / 255);
            pixels[i + 1] = (byte)(pixels[i + 1] + g * rest / 255);
            pixels[i + 2] = (byte)(pixels[i + 2] + r * rest / 255);
            pixels[i + 3] = 255;
        }
        using var file = File.Create(Path.Combine(_out, name + ".png"));
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)bmp.PixelWidth, (uint)bmp.PixelHeight, 96, 96, pixels);
        await enc.FlushAsync();
    }
}

internal sealed partial class Suki
{
    /// <summary>Comme un clic sur Suki au repos.</summary>
    internal void CaptureAsk() { _open = Ask?.Invoke(); Refresh(); }

    /// <summary>Écart entre la fin du mot « Options » et le bord droit de sa tête.</summary>
    internal async Task CaptureAlignAsync(DependencyObject detail, string to)
    {
        static TextBlock? Find(DependencyObject at)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = VisualTreeHelper.GetChild(at, i);
                if (child is TextBlock t && t.Text == T("Options")) return t;
                if (Find(child) is { } found) return found;
            }
            return null;
        }
        if (Find(detail) is not { } word || _coin.Content is not SukiFace face) return;
        var end = word.TransformToVisual(null).TransformPoint(new(word.ActualWidth, 0)).X;
        var head = face.TransformToVisual(null).TransformPoint(new(face.ActualWidth * 32 / 34, 0)).X;
        await File.AppendAllTextAsync(Path.Combine(to, "controles.txt"), $"fin d'Options : {end:0.0}, tête de Suki : {head:0.0} ({_coin.Visibility})\n");
    }
}

public sealed partial class LockView
{
    internal Task CaptureUnlockAsync() => UnlockAsync();
}

public sealed partial class OnboardingView
{
    /// <summary>Chaque question, sur un PC qui les permet toutes. Rien n'est enregistré ni ouvert.</summary>
    internal IEnumerable<(string Name, Action Show)> CaptureSteps(VaultSession s)
    {
        _hello = _passkeys = true; _session = s;
        T1 Find<T1>() where T1 : DependencyObject => Search<T1>(this)!;
        void Press(string label) => Click(Buttons(this).First(b => AutomationProperties.GetName(b) == label || b.Content as string == label || (b.Content as TextBlock)?.Text == label));
        return
        [
            ("ailleurs", Join), ("code", AskCode), ("prenom", () => { _profile.FirstName = "Camille"; AskName(); }), ("prenom-vide", () => { Find<TextBox>().Text = ""; Press(T("C'est moi")); }),
            ("mot-de-passe", AskPassword), ("mot-de-passe-saisi", () => Find<PasswordBox>().Password = "violon marée cactus"), ("mot-de-passe-idee", () => Press(T("Une idée ?"))),
            ("mot-de-passe-faible", () => Find<PasswordBox>().Password = "soleil"), ("mot-de-passe-refuse", () => Press(T("Continuer"))), ("mot-de-passe-encore", () => AskAgain("a")),
            ("mot-de-passe-different", () => { Find<PasswordBox>().Password = "b"; Press(T("Créer mon coffre")); }),
            ("kit", () => AskKit(s)), ("hello", () => AskHello(s)), ("import", () => AskImport(s)),
            ("import-fini", () => Did(Topic.Import, T("{0} éléments", 42), Mood.Happy, T("Import depuis {0} terminé : {1}.", "Chrome", T("{0} éléments", 42)), T("Supprime le fichier exporté : il contient tes mots de passe en clair."))),
            ("navigateur", () => AskBrowser(all: true)), ("logos", AskLogos), ("cles-acces", AskPasskeys),
            ("bilan", () => { _done[Topic.Kit] = T("Enregistré"); _done[Topic.Hello] = T("Activé"); Finish(); }),
        ];
    }

    internal void CaptureOpen(VaultSession s) { _session = s; Open(); }

    private static void Click(Button b) => ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(b)).Invoke();

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b) yield return b;
            foreach (var inner in Buttons(child)) yield return inner;
        }
    }

    private static T1? Search<T1>(DependencyObject root) where T1 : DependencyObject
    {
        if (root is T1 hit) return hit;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Search<T1>(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
}

public sealed partial class SettingsView
{
    internal void CaptureSection(string name) => ShowSection(name);
}

public sealed partial class WatchtowerView
{
    /// <summary>Étape 2 (copié) ou 3 (site ouvert), sans ouvrir de navigateur ni toucher au presse-papiers.</summary>
    internal async Task CaptureStepAsync(int stage)
    {
        var id = _repairQueue![_repairIndex].Id;
        await WriteAsync(s => s.SetPendingPassword(id, _proposed));
        _siteOpened = stage == 3;
        Build();
    }

    internal void CaptureList() => ShowList(new[] { "twofa", "old", "insecure", "duplicate", "expiring" }.First(k => IdsFor(_report, k)!.Count > 0));
}
#endif
