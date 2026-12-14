using System.Diagnostics;
using System.Text;
using Asukey.Core.Model;
using Asukey.Core.Ssh;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.0.9 « Développeurs et confort » : signatures SSH pour Git, références de secrets, .env, analyse de code.</summary>
public static class V009Tests
{
    private static string? SshKeygen()
    {
        foreach (var p in new[] { "/usr/bin/ssh-keygen", @"C:\Windows\System32\OpenSSH\ssh-keygen.exe" }) if (File.Exists(p)) return p;
        return null;
    }

    private static (int Code, string Out) Run(string exe, string args, string? stdin = null)
    {
        var psi = new ProcessStartInfo(exe, args) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var p = Process.Start(psi)!;
        if (stdin != null) p.StandardInput.Write(stdin);
        p.StandardInput.Close();
        var o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, o);
    }

    [Test("code de partage : collé dans un message, coupé en lignes, ou invalide")]
    public static void ShareCodePaste()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, new Profile { FirstName = "Marie", LastName = "Dupont" });
        var code = Asukey.Core.Sharing.ShareCrypto.ShareCode(s.Data.Identity!);
        var wrapped = "Salut, voici mon code :\r\n" + string.Join("\r\n", code.Chunk(40).Select(c => new string(c))) + "\r\nÀ plus !";
        var p = Asukey.Core.Sharing.ShareCrypto.ParseShareCode(wrapped);
        Assert.Equal(s.Data.Identity!.Id, p.Id, "même personne malgré les retours à la ligne");
        Assert.True(p.Name.Contains("Marie", StringComparison.Ordinal), "nom");
        Assert.Equal("CODE", Assert.Throws<Asukey.Core.Sharing.ShareException>(() => Asukey.Core.Sharing.ShareCrypto.ParseShareCode("")).Code, "vide (presse-papiers effacé)");
        Assert.Equal("CODE", Assert.Throws<Asukey.Core.Sharing.ShareException>(() => Asukey.Core.Sharing.ShareCrypto.ParseShareCode(code[..(code.Length / 2)])).Code, "tronqué");
    }

    [Test("profil : identité et carte par défaut, conservées quand le profil change")]
    public static void ProfileDefaults()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, new Profile { FirstName = "Eric" });
        Assert.True(s.DefaultFill(Categories.Card) == null, "aucune carte");
        var a = s.NewItem(Categories.Card); a.Title = "Visa"; s.Upsert(a);
        var b = s.NewItem(Categories.Card); b.Title = "Mastercard"; s.Upsert(b);
        Assert.True(s.DefaultFill(Categories.Card) != null, "une carte proposée même sans choix");
        s.SetDefaultFill(Categories.Card, a.Id);
        Assert.Equal(a.Id, s.DefaultFill(Categories.Card)!.Id);
        s.UpdateProfile(new Profile { FirstName = "Eric", LastName = "R." });
        Assert.Equal(a.Id, s.DefaultFill(Categories.Card)!.Id, "choix conservé après modification du profil");
        Assert.Throws<VaultException>(() => s.SetDefaultFill(Categories.Identity, a.Id), "une carte n'est pas une identité");
        s.Trash(a.Id);
        Assert.Equal(b.Id, s.DefaultFill(Categories.Card)!.Id, "carte supprimée : la suivante est proposée");
    }
}
