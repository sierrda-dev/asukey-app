using System.Text;
using Asukey.App.Services;
using Asukey.Core.Import;
using Asukey.Core.Vault;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Clic droit sur un coffre › Exporter (0.1.8) : copie chiffrée par un mot de passe d'export, ou CSV en clair.</summary>
internal static class VaultExportFlow
{
    private static string SafeName(string name)
    {
        var s = new string([.. name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)]).Trim();
        return s.Length == 0 ? "coffre" : s;
    }

    /// <summary>Export chiffré : mot de passe maître (vérification), puis mot de passe propre à ce fichier.</summary>
    public static async Task EncryptedAsync(AppHost host, string vaultId)
    {
        if (host.Session is not { } s) return;
        var vault = s.Vaults.FirstOrDefault(v => v.Id == vaultId);
        if (vault == null) return;
        var items = s.Items.Where(i => i.VaultId == vaultId && i.DeletedAt == null).ToList();
        var password = await AskPasswordAsync(s, T("Exporter « {0} »", vault.Name),
            T("{0} éléments, chiffrés dans un fichier à importer dans un autre asukey (Réglages › Importer › asukey). Les pièces jointes ne sont pas incluses.", items.Count));
        if (password == null) return;

        var file = await Ui.PickSaveAsync($"{SafeName(vault.Name)}-{DateTime.Now:yyyy-MM-dd}", T("Export asukey"), VaultExport.Extension);
        if (file == null) return;
        try
        {
            var name = vault.Name;
            var bytes = await Task.Run(() => VaultExport.Create(name, items, password));
            await File.WriteAllBytesAsync(file, bytes);
            s.Log("export", null, $"chiffré : {name} ({items.Count})");
            await s.SaveAsync();
            host.Notify(T("Coffre « {0} » exporté : {1}", name, Path.GetFileName(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException) { await Dialogs.ErrorAsync(e.Message); }
    }

    /// <summary>
    /// Base KeePass (0.4.0) : fichier .kdbx chiffré par un mot de passe choisi ici, lisible par KeePassXC et les autres
    /// applications KeePass, passkeys comprises.
    /// </summary>
    public static async Task KeePassAsync(AppHost host, string vaultId)
    {
        if (host.Session is not { } s) return;
        var vault = s.Vaults.FirstOrDefault(v => v.Id == vaultId);
        if (vault == null) return;
        var items = s.Items.Where(i => i.VaultId == vaultId && i.IsActive).ToList();
        var password = await AskPasswordAsync(s, T("Exporter « {0} » pour KeePass", vault.Name),
            T("{0} éléments, clés d'accès et codes 2FA compris, dans une base KeePass (.kdbx) que KeePassXC, KeePass ou Strongbox savent ouvrir. Les pièces jointes ne sont pas incluses.", items.Count));
        if (password == null) return;
        var file = await Ui.PickSaveAsync($"{SafeName(vault.Name)}-{DateTime.Now:yyyy-MM-dd}", T("Base KeePass"), KeePassExport.Extension);
        if (file == null) return;
        try
        {
            var name = vault.Name;
            var r = await Task.Run(() => KeePassExport.Create(name, items, password));
            await File.WriteAllBytesAsync(file, r.File);
            s.Log("export", null, $"keepass : {name} ({items.Count})");
            await s.SaveAsync();
            await Dialogs.InfoAsync(T("Export terminé"), T("{0} entrées et {1} clés d'accès exportées dans {2}.", r.Entries, r.Passkeys, Path.GetFileName(file))
                + (r.SkippedAttachments > 0 ? "\n\n" + T("{0} pièces jointes ne sont pas incluses : enregistre-les à part si tu en as besoin.", r.SkippedAttachments) : ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ImportException) { await Dialogs.ErrorAsync(e.Message); }
    }

    /// <summary>
    /// Format d'échange CXF (0.4.0) : fichier JSON non chiffré que d'autres gestionnaires importent, passkeys comprises.
    /// Seulement si la stratégie autorise les exports en clair, après le mot de passe maître.
    /// </summary>
    public static async Task CxfAsync(AppHost host, string vaultId)
    {
        if (host.Session is not { } s || !s.Policy.AllowPlainExport) return;
        var vault = s.Vaults.FirstOrDefault(v => v.Id == vaultId);
        if (vault == null) return;
        var pw = await Dialogs.PromptAsync(T("Exporter au format CXF"), T("Confirme ton mot de passe maître"), secret: true, action: "Continuer");
        if (pw == null) return;
        if (!await s.VerifyPasswordAsync(pw)) { await Dialogs.ErrorAsync(T("Mot de passe incorrect.")); return; }
        var f = await Ui.PickSaveAsync($"{SafeName(vault.Name)}-{DateTime.Now:yyyy-MM-dd}-cxf", "CXF (JSON)", Cxf.Extension);
        if (f == null) return;
        var items = s.Items.Where(i => i.VaultId == vaultId && i.IsActive).ToList();
        try
        {
            await File.WriteAllTextAsync(f, Cxf.Export(items, s.Data.Profile?.FullName ?? "", vault.Name), new UTF8Encoding(false));
            s.Log("export", null, $"cxf : {vault.Name} ({items.Count})"); await s.SaveAsync();
            await Dialogs.InfoAsync(T("Export terminé"), T("{0} éléments exportés au format CXF, clés d'accès comprises. Ce fichier n'est pas chiffré : importe-le, puis supprime-le.", items.Count));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Dialogs.ErrorAsync(e.Message); }
    }

    /// <summary>Format d'échange CXF chiffré par mot de passe d'export (.asukey-cxf).</summary>
    public static async Task CxfEncryptedAsync(AppHost host, string vaultId)
    {
        if (host.Session is not { } s) return;
        var vault = s.Vaults.FirstOrDefault(v => v.Id == vaultId);
        if (vault == null) return;
        var items = s.Items.Where(i => i.VaultId == vaultId && i.IsActive).ToList();
        var password = await AskPasswordAsync(s, T("Exporter « {0} » (CXF chiffré)", vault.Name),
            T("{0} éléments, clés d'accès et codes 2FA compris, dans une enveloppe CXF chiffrée par mot de passe.", items.Count));
        if (password == null) return;
        var f = await Ui.PickSaveAsync($"{SafeName(vault.Name)}-{DateTime.Now:yyyy-MM-dd}", "CXF", Cxf.EncryptedExtension);
        if (f == null) return;
        try
        {
            var profileName = s.Data.Profile?.FullName ?? "";
            var vaultName = vault.Name;
            var payload = await Task.Run(() => Cxf.ExportEncrypted(items, profileName, vaultName, password));
            await File.WriteAllTextAsync(f, payload, new UTF8Encoding(false));
            s.Log("export", null, $"cxf-chiffré : {vaultName} ({items.Count})"); await s.SaveAsync();
            host.Notify(T("Coffre « {0} » exporté : {1}", vaultName, Path.GetFileName(f)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException) { await Dialogs.ErrorAsync(e.Message); }
    }

    /// <summary>Mot de passe maître (vérifié), puis mot de passe du fichier saisi deux fois. Annulé : null.</summary>
    private static async Task<string?> AskPasswordAsync(VaultSession s, string title, string intro)
    {
        var master = new PasswordBox { Header = T("Mot de passe maître") };
        var pw = new PasswordBox { Header = T("Mot de passe de l'export ({0} caractères minimum)", VaultExport.MinPasswordLength) };
        var pw2 = new PasswordBox { Header = T("Confirme le mot de passe de l'export") };
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = false };
        var d = new ContentDialog
        {
            Title = title,
            Content = Ui.V(12,
                Ui.Text(intro, 13, muted: true),
                master, pw, pw2,
                Ui.Text(T("Sans ce mot de passe, le fichier est illisible. Il ne peut pas être récupéré."), 12, muted: true),
                error),
            PrimaryButtonText = T("Exporter…"), CloseButtonText = T("Annuler"), DefaultButton = ContentDialogButton.Primary,
        };
        string? password = null;
        d.PrimaryButtonClick += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                error.IsOpen = false;
                if (pw.Password.Length < VaultExport.MinPasswordLength) { error.Message = T("Mot de passe de l'export trop court ({0} caractères minimum).", VaultExport.MinPasswordLength); error.IsOpen = true; e.Cancel = true; return; }
                if (pw.Password != pw2.Password) { error.Message = T("Les deux mots de passe ne correspondent pas."); error.IsOpen = true; e.Cancel = true; return; }
                if (pw.Password == master.Password) { error.Message = T("Choisis un mot de passe différent de ton mot de passe maître."); error.IsOpen = true; e.Cancel = true; return; }
                if (!await s.VerifyPasswordAsync(master.Password)) { error.Message = T("Mot de passe maître incorrect."); error.IsOpen = true; e.Cancel = true; return; }
                password = pw.Password;
            }
            finally { deferral.Complete(); }
        };
        var ok = await Dialogs.ShowAsync(d) == ContentDialogResult.Primary;
        master.Password = pw.Password = pw2.Password = "";
        return ok ? password : null;
    }

    /// <summary>CSV en clair d'un seul coffre (si la stratégie l'autorise), après le mot de passe maître.</summary>
    public static async Task CsvAsync(AppHost host, string vaultId)
    {
        if (host.Session is not { } s || !s.Policy.AllowPlainExport) return;
        var vault = s.Vaults.FirstOrDefault(v => v.Id == vaultId);
        if (vault == null) return;
        var pw = await Dialogs.PromptAsync(T("Exporter en clair"), T("Confirme ton mot de passe maître"), secret: true, action: "Continuer");
        if (pw == null) return;
        if (!await s.VerifyPasswordAsync(pw)) { await Dialogs.ErrorAsync(T("Mot de passe incorrect.")); return; }
        var f = await Ui.PickSaveAsync($"{SafeName(vault.Name)}-{DateTime.Now:yyyy-MM-dd}", "CSV", ".csv");
        if (f == null) return;
        var items = s.Items.Where(i => i.VaultId == vaultId && i.IsActive).ToList();
        try
        {
            await File.WriteAllTextAsync(f, Importers.ToCsv(items), new UTF8Encoding(true));
            s.Log("export", null, $"csv : {vault.Name} ({items.Count})"); await s.SaveAsync();
            await Dialogs.InfoAsync(T("Export terminé"), T("{0} éléments exportés. Ce fichier n'est pas chiffré : supprime-le après usage.", items.Count));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Dialogs.ErrorAsync(e.Message); }
    }
}
