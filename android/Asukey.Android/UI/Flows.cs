using System.Text;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.Autofill;
using Android.Widget;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Sync;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Asukey.Droid.Security;
using Asukey.Droid.Vault;
using Google.Android.Material.Dialog;
using Google.Android.Material.LoadingIndicator;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>Actions communes à plusieurs écrans : compte, synchro, import et export, kit d'urgence, coffres.</summary>
static class Flows
{
    /* ---------- Fenêtre d'attente ---------- */
    sealed class Waiting : IDisposable
    {
        readonly AndroidX.AppCompat.App.AlertDialog dialog;
        public Waiting(Context c, string text)
        {
            var box = Ui.H(c, 20, new LoadingIndicator(c), Ui.Body(c, text));
            Ui.Pad(box, 24, 24, 24, 24);
            dialog = new MaterialAlertDialogBuilder(c).SetView(box)!.SetCancelable(false)!.Show()!;
        }
        public void Dispose() { try { dialog.Dismiss(); } catch (Java.Lang.Exception) { } }
    }

    public static IDisposable Wait(Context c, string text) => new Waiting(c, text);

    /* ---------- Mot de passe maître ---------- */
    public static async Task ChangeMasterPasswordAsync(BaseActivity a, bool afterRecovery = false)
    {
        if (App.Session is not { } s) return;
        var c = a;
        var current = Ui.Field(c, T("Mot de passe actuel"), out var curEdit, secret: true);
        if (afterRecovery || s.MustChangePassword) current.Visibility = ViewStates.Gone;
        var next = Ui.Field(c, T("Nouveau mot de passe maître"), out var nextEdit, secret: true);
        var confirm = Ui.Field(c, T("Confirme-le"), out var confEdit, secret: true);
        var meter = new StrengthMeter(c);
        nextEdit.TextChanged += (_, _) => { meter.Update(nextEdit.Text ?? ""); next.Error = null; };
        var box = Ui.V(c, 12, afterRecovery ? Ui.Body(c, T("Choisis un nouveau mot de passe maître pour finir la récupération."), muted: true) : null, current, next, meter.View, confirm);
        Ui.Pad(box, 24, 8, 24, 0);
        var tcs = new TaskCompletionSource<bool>();
        var d = new MaterialAlertDialogBuilder(c).SetTitle(T("Changer le mot de passe maître"))!.SetView(box)!
            .SetPositiveButton(T("Changer"), (IDialogInterfaceOnClickListener?)null)!
            .SetNegativeButton(T("Annuler"), (_, _) => tcs.TrySetResult(false))!.Create();
        if (afterRecovery) d.SetCancelable(false);
        d.Show();
        if (afterRecovery) d.GetButton((int)DialogButtonType.Negative)!.Visibility = ViewStates.Gone;
        d.GetButton((int)DialogButtonType.Positive)!.Click += async (_, _) =>
        {
            if (nextEdit.Text != confEdit.Text) { confirm.Error = T("Les deux mots de passe ne sont pas identiques"); return; }
            try
            {
                using (Wait(c, T("Chiffrement du coffre…")))
                    await s.ChangePasswordAsync(afterRecovery || s.MustChangePassword ? null : curEdit.Text, nextEdit.Text ?? "");
                d.Dismiss();
                tcs.TrySetResult(true);
            }
            catch (VaultException e) when (e.Code == "PASSWORD") { current.Error = T("Mot de passe incorrect"); }
            catch (VaultException e) { next.Error = e.Message; }
            catch (Exception e) when (SaveErrors.IsFileProblem(e)) { next.Error = SaveErrors.Explain(e); }
        };
        if (await tcs.Task)
        {
            // La clé des données ne change pas : la biométrie et les autres appareils continuent de fonctionner.
            Ui.Snack(a.Window!.DecorView.FindViewById(Android.Resource.Id.Content)!, T("Mot de passe maître changé"));
        }
    }

    /// <summary>Demande et vérifie le mot de passe maître avant une action sensible (export, clé secrète…).</summary>
    public static async Task<string?> ConfirmMasterPasswordAsync(Context c, string why)
    {
        if (App.Session is not { } s) return null;
        while (true)
        {
            var pw = await Ui.PromptAsync(c, T("Confirme ton identité"), T("Mot de passe maître"), secret: true, message: why);
            if (pw == null) return null;
            bool ok;
            try
            {
                using (Wait(c, T("Vérification…"))) ok = await s.VerifyPasswordAsync(pw);
            }
            catch (VaultException e) { await Ui.InfoAsync(c, T("Erreur"), e.Message); return null; }
            if (ok) return pw;
            await Ui.InfoAsync(c, T("Mot de passe incorrect"), T("Réessaie."));
        }
    }

    /* ---------- Kit d'urgence ---------- */
    public static async Task SaveEmergencyKitAsync(BaseActivity a, string recoveryCode)
    {
        if (App.Session is not { } s) return;
        var uri = await a.CreateFileAsync("Kit d'urgence asukey.pdf", "application/pdf");
        if (uri == null) return;
        try
        {
            var pdf = EmergencyKit.Pdf(s.Data.Profile?.FullName ?? "", T("Téléphone Android") + " · " + VaultSession.DefaultDevice, recoveryCode, DateTime.Now, s.SecretKeyForKit);
            a.WriteAll(uri, pdf);
            Ui.Snack(a.Window!.DecorView.FindViewById(Android.Resource.Id.Content)!, T("Kit d'urgence enregistré"));
        }
        catch (IOException e) { await Ui.InfoAsync(a, T("Erreur"), e.Message); }
    }

    /// <summary>Nouveau code de récupération (l'ancien ne fonctionne plus) et kit d'urgence à jour.</summary>
    public static async Task NewRecoveryCodeAsync(BaseActivity a)
    {
        if (App.Session is not { } s) return;
        if (await ConfirmMasterPasswordAsync(a, T("Une nouvelle clé de récupération remplacera l'ancienne.")) == null) return;
        var code = s.SetupRecovery();
        var tv = Ui.Text(a, code, Resource.Attribute.textAppearanceTitleLargeEmphasized);
        Ui.UseMono(tv);
        tv.SetTextIsSelectable(true);
        var box = Ui.V(a, 12, Ui.Body(a, T("Note cette clé ou enregistre le kit d'urgence : elle ne sera plus affichée."), muted: true), tv);
        Ui.Pad(box, 24, 8, 24, 0);
        new MaterialAlertDialogBuilder(a).SetTitle(T("Nouvelle clé de récupération"))!.SetView(box)!
            .SetPositiveButton(T("Enregistrer le kit (PDF)"), (_, _) => _ = SaveEmergencyKitAsync(a, code))!
            .SetNegativeButton(T("Fermer"), (_, _) => { })!.Show();
    }

    /* ---------- Clé secrète ---------- */
    public static async Task ToggleSecretKeyAsync(BaseActivity a)
    {
        if (App.Session is not { } s) return;
        if (s.HasSecretKey)
        {
            if (!await Ui.ConfirmAsync(a, T("Retirer la clé secrète ?"), T("Ton coffre ne sera plus protégé que par ton mot de passe maître."), T("Retirer"), destructive: true)) return;
            var pw = await ConfirmMasterPasswordAsync(a, T("Pour retirer la clé secrète."));
            if (pw == null) return;
            using (Wait(a, T("Chiffrement du coffre…"))) await s.DisableSecretKeyAsync(pw);
            return;
        }
        if (!await Ui.ConfirmAsync(a, T("Ajouter une clé secrète ?"),
                T("Une clé de 128 bits s'ajoute à ton mot de passe maître : même deviné, il ne suffit plus. Chaque nouvel appareil te la demandera une fois, depuis ton kit d'urgence."),
                T("Ajouter"))) return;
        var pw2 = await ConfirmMasterPasswordAsync(a, T("Pour ajouter la clé secrète."));
        if (pw2 == null) return;
        string key;
        using (Wait(a, T("Chiffrement du coffre…"))) key = await s.EnableSecretKeyAsync(pw2);
        var tv = Ui.Text(a, key, Resource.Attribute.textAppearanceTitleMediumEmphasized);
        Ui.UseMono(tv);
        tv.SetTextIsSelectable(true);
        var box = Ui.V(a, 12, Ui.Body(a, T("Garde-la avec ton kit d'urgence : refais le kit maintenant pour qu'il la contienne."), muted: true), tv);
        Ui.Pad(box, 24, 8, 24, 0);
        new MaterialAlertDialogBuilder(a).SetTitle(T("Ta clé secrète"))!.SetView(box)!
            .SetPositiveButton(T("Refaire le kit d'urgence"), (_, _) => _ = NewRecoveryCodeAsync(a))!
            .SetNegativeButton(T("Fermer"), (_, _) => { })!.Show();
    }

    /* ---------- Synchronisation ---------- */

    /// <summary>Mode voyage changé sur un autre appareil : l'utilisateur choisit l'état à garder. Vrai si un choix a été appliqué.</summary>
    public static async Task<bool> ResolveTravelConflictAsync(Context c)
    {
        if (App.Session is not { TravelConflict: true } s) return false;
        App.Cloud.ConflictAsked = s;
        var pick = await Ui.ChoiceAsync(c, T("Le Mode voyage a changé ailleurs"), [T("Reprendre l'autre appareil"), T("Garder cet appareil"), T("Plus tard")]);
        if (pick is not (0 or 1) || !ReferenceEquals(App.Session, s)) return false;
        try
        {
            await Task.Run(() => { if (pick == 0) s.AdoptDisk(); else s.KeepOverTravelConflict(); });
            return true;
        }
        catch (Exception e) when (e is VaultException || SaveErrors.IsFileProblem(e)) { await Ui.InfoAsync(c, T("Le Mode voyage a changé ailleurs"), SaveErrors.Explain(e)); }
        catch (ObjectDisposedException) { }
        return false;
    }


    /// <summary>
    /// Connexion à un service cloud. <paramref name="linkCurrent"/> : le coffre ouvert ici est envoyé (ou relié au coffre
    /// déjà présent) ; sinon, on choisit un coffre existant qui remplace celui de ce téléphone.
    /// </summary>
    public static async Task ConnectCloudAsync(BaseActivity a, string provider, bool linkCurrent, Action done)
    {
        if (!CloudApps.Configured(provider))
        {
            await Ui.InfoAsync(a, CloudApps.Name(provider), T("Ce service n'est pas encore activé dans cette version d'asukey."));
            return;
        }
        try
        {
            ICloudStore store; CloudToken token;
            if (provider == "webdav")
            {
                var form = await WebDavFormAsync(a);
                if (form is not { } f) return;
                using (Wait(a, T("Connexion à {0}…", "WebDAV"))) (store, token) = await CloudService.ConnectWebDavAsync(f.Url, f.User, f.Password, CancellationToken.None);
            }
            else (store, token) = await CloudService.ConnectOAuthAsync(provider, a, CancellationToken.None);

            if (linkCurrent)
            {
                using (Wait(a, T("Envoi de ton coffre chiffré…"))) await App.Cloud.LinkCurrentVaultAsync(provider, store, token, CancellationToken.None);
                done();
                return;
            }
            List<CloudCandidate> found;
            using (Wait(a, T("Recherche de ton coffre…"))) found = await CloudService.FindVaultsAsync(store, CancellationToken.None);
            if (found.Count == 0)
            {
                await Ui.InfoAsync(a, T("Aucun coffre trouvé"), provider == "gdrive"
                    ? T("Sur Google Drive, asukey ne voit que les fichiers qu'il y a envoyés lui-même, pas ceux copiés par l'app Google Drive de ton ordinateur. Sur ton ordinateur, ouvre asukey › Réglages › Synchronisation et connecte Google Drive : il y enverra ton coffre, et ce téléphone le retrouvera.")
                    : T("Aucun fichier .vault sur ce compte. Active d'abord la synchronisation sur ton ordinateur (Réglages › Synchronisation)."));
                return;
            }
            var pick = found.Count == 1 ? 0 : await Ui.ChoiceAsync(a, T("Quel coffre ?"), found.Select(f => $"{f.Item.Name} · {f.FolderPath} · {f.Item.Modified.ToLocalTime():d MMM yyyy}").ToList());
            if (pick < 0) return;
            using (Wait(a, T("Téléchargement de ton coffre…"))) await App.Cloud.UseRemoteVaultAsync(provider, store, token, found[pick], CancellationToken.None);
            done();
        }
        catch (Exception e) when (e is CloudException or HttpRequestException or TaskCanceledException or OperationCanceledException or VaultException or IOException or FormatException)
        {
            await Ui.InfoAsync(a, T("Connexion impossible"), e is OperationCanceledException or TaskCanceledException ? T("La connexion a pris trop de temps. Réessaie.") : e.Message);
        }
    }

    static async Task<(string Url, string User, string Password)?> WebDavFormAsync(Context c)
    {
        var url = Ui.Field(c, T("Adresse du serveur (https://…)"), out var urlEdit, input: InputTypes.ClassText | InputTypes.TextVariationUri);
        var user = Ui.Field(c, T("Identifiant"), out var userEdit, input: InputTypes.ClassText | InputTypes.TextFlagNoSuggestions);
        var pass = Ui.Field(c, T("Mot de passe d'application"), out var passEdit, secret: true);
        var box = Ui.V(c, 12, Ui.Small(c, T("Exemple Nextcloud : https://cloud.exemple.fr/remote.php/dav/files/prenom/")), url, user, pass);
        Ui.Pad(box, 24, 8, 24, 0);
        var tcs = new TaskCompletionSource<(string, string, string)?>();
        new MaterialAlertDialogBuilder(c).SetTitle("WebDAV")!.SetView(box)!
            .SetPositiveButton(T("Se connecter"), (_, _) => tcs.TrySetResult((urlEdit.Text ?? "", userEdit.Text ?? "", passEdit.Text ?? "")))!
            .SetNegativeButton(T("Annuler"), (_, _) => tcs.TrySetResult(null))!.Show();
        return await tcs.Task;
    }

    /* ---------- Remplissage automatique ---------- */
    public static bool IsAutofillService(Context c)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O) return false;
        // Réglage système : « package/classe » du service actif — plus fiable que HasEnabledAutofillServices.
        var active = Android.Provider.Settings.Secure.GetString(c.ContentResolver, "autofill_service");
        return !string.IsNullOrEmpty(active) && active.StartsWith(c.PackageName!, StringComparison.Ordinal);
    }

    public static void OpenAutofillSettings(Activity a)
    {
        try
        {
            var i = new Intent(Android.Provider.Settings.ActionRequestSetAutofillService);
            i.SetData(Android.Net.Uri.Parse("package:" + a.PackageName));
            a.StartActivity(i);
        }
        catch (ActivityNotFoundException) { a.StartActivity(new Intent(Android.Provider.Settings.ActionSettings)); }
    }

    /// <summary>Android 14+ : réglage « Mots de passe, clés d'accès et comptes » (fournisseur de clés d'accès).</summary>
    public static void OpenCredentialSettings(Activity a)
    {
        try
        {
            var i = new Intent("android.settings.CREDENTIAL_PROVIDER");
            i.SetData(Android.Net.Uri.Parse("package:" + a.PackageName));
            a.StartActivity(i);
        }
        catch (ActivityNotFoundException) { OpenAutofillSettings(a); }
    }

    /* ---------- Import ---------- */
    public static (string Format, string Label)[] ImportFormats =>
        [("asukey", T("asukey (export chiffré)")), ("1pux", "1Password (.1pux)"), ("bitwarden", "Bitwarden (JSON)"), ("keepass", "KeePass (.kdbx)"),
         ("protonpass", "Proton Pass (.zip)"), ("cxf", T("Format d'échange CXF (.json)")), ("csv", T("Chrome, Edge, Firefox, LastPass… (CSV)"))];

    public static async Task ImportAsync(BaseActivity a)
    {
        if (App.Session is not { } s) return;
        var formats = ImportFormats;
        var pick = await Ui.ChoiceAsync(a, T("Importer depuis…"), formats.Select(f => f.Label).ToList());
        if (pick < 0) return;
        var format = formats[pick].Format;
        var uri = await a.PickFileAsync("*/*");
        if (uri == null) return;
        try
        {
            var bytes = a.ReadAll(uri);
            ImportResult r;
            if (format is "asukey" or "keepass")
            {
                var pw = await Ui.PromptAsync(a, format == "asukey" ? T("Export asukey") : T("Base KeePass"), format == "asukey" ? T("Mot de passe de l'export") : T("Mot de passe de la base"), secret: true, ok: T("Importer"));
                if (pw == null) return;
                using (Wait(a, T("Lecture du fichier…")))
                    r = await Task.Run(() => format == "asukey" ? VaultExport.Read(bytes, pw) : Importers.KeePass(bytes, pw));
            }
            else
            {
                using (Wait(a, T("Lecture du fichier…")))
                    r = await Task.Run(() => format switch
                    {
                        "1pux" => Importers.OnePux(new MemoryStream(bytes)),
                        "protonpass" => Importers.ProtonPass(bytes),
                        "cxf" => Importers.Cxf(Encoding.UTF8.GetString(bytes)),
                        "bitwarden" => Importers.Bitwarden(Encoding.UTF8.GetString(bytes)),
                        _ => Importers.Csv(Encoding.UTF8.GetString(bytes)),
                    });
            }
            var vault = s.NewItem(Categories.Login).VaultId;
            foreach (var it in r.Items) { it.VaultId = vault; s.Upsert(it); }
            s.Log("import", null, $"{r.Source} : {r.Items.Count}");
            await Ui.InfoAsync(a, T("Import terminé"), T("{0} éléments importés depuis {1}.", r.Items.Count, r.Source)
                + (r.Warnings.Count > 0 ? "\n\n" + string.Join("\n", r.Warnings) : "")
                + "\n\n" + T("Supprime le fichier exporté : il contient tes mots de passe en clair."));
        }
        catch (Exception e) when (e is ImportException or IOException or System.Text.Json.JsonException or InvalidDataException or VaultException or FormatException)
        {
            await Ui.InfoAsync(a, T("Import impossible"), e.Message);
        }
    }

    /* ---------- Export ---------- */
    public static async Task ExportAsync(BaseActivity a)
    {
        if (App.Session is not { } s) return;
        var kinds = new[] { T("asukey (export chiffré)"), T("KeePass (.kdbx, chiffré)"), T("Format d'échange CXF (.json, en clair)"), T("CSV (en clair)") };
        var pick = await Ui.ChoiceAsync(a, T("Exporter le coffre"), kinds);
        if (pick < 0) return;
        if (await ConfirmMasterPasswordAsync(a, T("L'export contient tous tes mots de passe.")) == null) return;
        var items = s.Items.Where(i => i.IsActive).ToList();
        var name = s.Data.Profile?.FullName is { Length: > 0 } n ? n : "asukey";
        try
        {
            byte[] bytes; string file, mime;
            if (pick is 0 or 1)
            {
                var pw = await Ui.PromptAsync(a, T("Mot de passe de l'export"), T("Au moins 10 caractères"), secret: true,
                    message: T("Ce mot de passe protège le fichier. Il te sera demandé à l'import."));
                if (pw == null) return;
                using (Wait(a, T("Chiffrement de l'export…")))
                    bytes = await Task.Run(() => pick == 0 ? VaultExport.Create(name, items, pw) : Importers_KeePass(name, items, pw));
                file = pick == 0 ? "asukey" + VaultExport.Extension : "asukey.kdbx";
                mime = "application/octet-stream";
            }
            else
            {
                if (!await Ui.ConfirmAsync(a, T("Export en clair"), T("Ce fichier ne sera pas chiffré : n'importe qui pourra lire tes mots de passe. Supprime-le dès que possible."), T("Exporter quand même"), destructive: true)) return;
                bytes = Encoding.UTF8.GetBytes(pick == 2 ? Cxf.Export(items, name, "Personnel") : Importers.ToCsv(items));
                file = pick == 2 ? "asukey-cxf.json" : "asukey.csv";
                mime = pick == 2 ? "application/json" : "text/csv";
            }
            var uri = await a.CreateFileAsync(file, mime);
            if (uri == null) return;
            a.WriteAll(uri, bytes);
            s.Log("export", null, file);
            Ui.Snack(a.Window!.DecorView.FindViewById(Android.Resource.Id.Content)!, T("{0} éléments exportés", items.Count));
        }
        catch (Exception e) when (e is VaultException or IOException or InvalidOperationException)
        {
            await Ui.InfoAsync(a, T("Export impossible"), e.Message);
        }
    }

    static byte[] Importers_KeePass(string name, List<VaultItem> items, string pw) => KeePassExport.Create(name, items, pw).File;

    /* ---------- Coffres ---------- */
    public static async Task EditVaultAsync(BaseActivity a, string? vaultId)
    {
        if (App.Session is not { } s) return;
        var existing = vaultId == null ? null : s.Vaults.FirstOrDefault(v => v.Id == vaultId);
        var name = await Ui.PromptAsync(a, existing == null ? T("Nouveau coffre") : T("Renommer le coffre"), T("Nom du coffre"), existing?.Name ?? "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var colors = VaultLook.Colors;
        var colorPick = await Ui.ChoiceAsync(a, T("Couleur"), [T("Bleu"), T("Violet"), T("Rouge"), T("Orange"), T("Vert"), T("Turquoise"), T("Rose"), T("Gris")],
            Math.Max(0, Array.IndexOf(colors, existing?.Color ?? colors[0])));
        var color = colors[Math.Max(0, colorPick)];
        try
        {
            if (existing == null) s.AddVault(name, color);
            else s.RenameVault(existing.Id, name, color);
        }
        catch (VaultException e) { await Ui.InfoAsync(a, T("Erreur"), e.Message); }
    }

    public static async Task DeleteVaultAsync(BaseActivity a, string vaultId)
    {
        if (App.Session is not { } s) return;
        var v = s.Vaults.First(x => x.Id == vaultId);
        if (!await Ui.ConfirmAsync(a, T("Supprimer « {0} » ?", v.Name), T("Ses éléments vont dans la corbeille d'un autre coffre."), T("Supprimer"), destructive: true)) return;
        try { s.DeleteVault(vaultId); }
        catch (VaultException e) { await Ui.InfoAsync(a, T("Erreur"), e.Message); }
    }

    /// <summary>Coffre où ranger un élément (coffres modifiables seulement).</summary>
    public static async Task<string?> PickVaultAsync(Context c, string? current)
    {
        if (App.Session is not { } s) return null;
        var vaults = s.Vaults.Where(v => s.CanEdit(v.Id)).ToList();
        if (vaults.Count == 0) return null;
        var i = await Ui.ChoiceAsync(c, T("Coffre"), vaults.Select(v => v.Name).ToList(), Math.Max(0, vaults.FindIndex(v => v.Id == current)));
        return i < 0 ? null : vaults[i].Id;
    }

    /* ---------- Alias e-mail ---------- */
    public static async Task<string?> CreateAliasAsync(Context c, string? site)
    {
        var st = App.Settings;
        if (st.AliasService.Length == 0)
        {
            if (st.AliasEmail.Contains('@', StringComparison.Ordinal))
                return UsernameGenerator.Generate(UsernameGenerator.EmailAlias, email: st.AliasEmail, site: site);
            await Ui.InfoAsync(c, T("Alias e-mail"), T("Choisis un service d'alias (SimpleLogin, addy.io, Fastmail) ou ton adresse de base dans Réglages › Générateur."));
            return null;
        }
        try
        {
            var token = DeviceProtector.Unprotect(st.AliasToken) ?? "";
            using (Wait(c, T("Création de l'alias…")))
                return await EmailAliases.CreateAsync(App.Http, st.AliasService, token, site, st.AliasDomain.Length > 0 ? st.AliasDomain : null, st.AliasServer.Length > 0 ? st.AliasServer : null);
        }
        catch (AliasException e) { await Ui.InfoAsync(c, T("Alias e-mail"), e.Message); return null; }
    }

    /* ---------- Ouverture de liens ---------- */
    public static void OpenUrl(Context c, string url)
    {
        if (!url.Contains("://", StringComparison.Ordinal)) url = "https://" + url;
        try { c.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url)).AddFlags(ActivityFlags.NewTask)); }
        catch (ActivityNotFoundException) { }
    }
}
