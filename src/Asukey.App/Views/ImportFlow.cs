using System.Text;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Import depuis un autre gestionnaire ou un navigateur : Réglages et premier lancement (0.1.8).</summary>
internal static class ImportFlow
{
    public static (string Format, string Label)[] Formats =>
        [("asukey", T("asukey (export chiffré)")), ("1pux", "1Password (.1pux)"), ("bitwarden", "Bitwarden (JSON)"), ("keepass", "KeePass (.kdbx)"),
         ("protonpass", "Proton Pass (.zip)"), ("cxf", T("Format d'échange CXF (.json)")), ("csv", T("Chrome, Edge, Firefox, LastPass… (CSV)"))];

    /// <summary>Menu « Importer depuis… » ; <paramref name="done"/> reçoit le nombre d'éléments importés.</summary>
    public static MenuFlyout Menu(Func<VaultSession?> session, Action<int>? done = null)
    {
        var menu = new MenuFlyout();
        foreach (var (fmt, label) in Formats)
        {
            var mi = new MenuFlyoutItem { Text = label }; var f = fmt;
            mi.Click += async (_, _) =>
            {
                if (session() is not { } s) return;
                var n = await RunAsync(s, f);
                if (n > 0) done?.Invoke(n);
            };
            menu.Items.Add(mi);
        }
        return menu;
    }

    /// <summary>Choix du fichier, lecture, ajout au coffre personnel. Renvoie le nombre d'éléments importés (0 si annulé).
    /// <paramref name="quiet"/> : l'appelant annonce le résultat, seuls les avertissements s'affichent.</summary>
    public static async Task<int> RunAsync(VaultSession s, string format, bool quiet = false, Action<string>? failed = null)
    {
        var ext = format switch { "asukey" => Asukey.Core.Vault.VaultExport.Extension, "1pux" => ".1pux", "bitwarden" => ".json", "keepass" => ".kdbx", "protonpass" => ".zip", _ => ".csv" };
        var f = format == "protonpass" ? await Ui.PickOpenAsync(".zip", ".json")
            : format == "cxf" ? await Ui.PickOpenAsync(Cxf.EncryptedExtension, ".json")
            : await Ui.PickOpenAsync(ext);
        if (f == null) return 0;
        var encrypted = false;
        try
        {
            ImportResult r;
            if (format == "asukey")
            {
                var pw = await Dialogs.PromptAsync(T("Export asukey"), T("Mot de passe de l'export"), secret: true, action: "Importer");
                if (pw == null) return 0;
                var bytes = await File.ReadAllBytesAsync(f);
                encrypted = true;
                r = await Task.Run(() => Asukey.Core.Vault.VaultExport.Read(bytes, pw));
            }
            else if (format == "keepass")
            {
                var pw = await Dialogs.PromptAsync(T("Base KeePass"), T("Mot de passe de la base"), secret: true, action: "Importer");
                if (pw == null) return 0;
                var bytes = await File.ReadAllBytesAsync(f);
                encrypted = true;
                r = await Task.Run(() => Importers.KeePass(bytes, pw));
            }
            else if (format == "1pux") { await using var stream = File.OpenRead(f); r = Importers.OnePux(stream); }
            else if (format == "protonpass") { var bytes = await File.ReadAllBytesAsync(f); r = await Task.Run(() => Importers.ProtonPass(bytes)); }
            else if (format == "cxf")
            {
                var text = await File.ReadAllTextAsync(f, Encoding.UTF8);
                if (Cxf.IsEncrypted(text))
                {
                    var pw = await Dialogs.PromptAsync(T("Format d'échange CXF (.json)"), T("Mot de passe de l'export"), secret: true, action: "Importer");
                    if (pw == null) return 0;
                    encrypted = true;
                    r = await Task.Run(() => Cxf.ImportEncrypted(text, pw));
                }
                else
                {
                    r = Importers.Cxf(text);
                }
            }
            else { var text = await File.ReadAllTextAsync(f, Encoding.UTF8); r = format == "bitwarden" ? Importers.Bitwarden(text) : Importers.Csv(text); }
            if (failed != null && r.Items.Count == 0) { failed(T("Aucun élément trouvé dans ce fichier.")); return 0; }
            var vault = s.NewItem(Categories.Login).VaultId;
            await Task.Run(() =>
            {
                foreach (var it in r.Items) { it.VaultId = vault; s.Upsert(it); }
                s.Log("import", null, $"{r.Source} : {r.Items.Count}");
            });
            if (!quiet || r.Warnings.Count > 0)
                await Dialogs.InfoAsync(T("Import terminé"), T("{0} éléments importés depuis {1}.", r.Items.Count, r.Source)
                + (r.Warnings.Count > 0 ? "\n\n" + string.Join("\n", r.Warnings) : "")
                + (encrypted ? "" : "\n\n" + T("Supprime le fichier exporté : il contient tes mots de passe en clair.")));
            return r.Items.Count;
        }
        catch (Exception e) when (e is ImportException or IOException or System.Text.Json.JsonException or InvalidDataException)
        {
            if (failed != null) failed(e.Message); else await Dialogs.ErrorAsync(e.Message);
            return 0;
        }
    }
}
