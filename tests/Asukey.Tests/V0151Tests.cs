using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.5.1 : numéro de correctif à quatre chiffres, réglages d'apparence.</summary>
public static class V0151Tests
{
    [Test("Version de correctif : 0.1.5.1 est plus récente que 0.1.5, et la version en cours ne se propose pas elle-même")]
    public static void PatchVersion()
    {
        Assert.False(UpdateInfo.IsNewer(UpdateInfo.Current, UpdateInfo.Current), "la version en cours (" + UpdateInfo.Current + ") ne se propose pas elle-même");
        Assert.True(UpdateInfo.IsNewer(UpdateInfo.Current, "0.1.5.2"), "version en cours plus récente que 0.1.5.2 : " + UpdateInfo.Current);
        Assert.True(UpdateInfo.IsNewer("0.1.5.2", "0.1.5.1"), "0.1.5.2 > 0.1.5.1");
        Assert.True(UpdateInfo.IsNewer("0.1.5.1", "0.1.5"), "0.1.5.1 > 0.1.5");
        Assert.False(UpdateInfo.IsNewer("0.1.5.1", "0.1.5.1"), "pas de mise à jour vers soi-même");
        Assert.True(UpdateInfo.IsNewer("0.1.6", "0.1.5.1"), "0.1.6 > 0.1.5.1");
    }

    [Test("Transparence : toujours Mica (0.3.0), même après le mode sans échec ou une ancienne valeur")]
    public static void TransparencyDefault()
    {
        var path = Path.Combine(Tmp.Dir(), "settings.json");
        File.WriteAllText(path, """{"vaultPath":"C:\\x.vault"}""");
        var st = AppSettings.Load(path);
        Assert.Equal("mica", st.Backdrop, "Mica par défaut pour un ancien fichier de réglages");
        st.ResetAppearance();
        Assert.Equal("mica", st.Backdrop, "mode sans échec : Mica gardé");
        foreach (var old in new[] { "verre", "acrylic", "none" })
        {
            File.WriteAllText(path, $$"""{"vaultPath":"C:\x.vault","backdrop":"{{old}}"}""");
            Assert.Equal("mica", AppSettings.Load(path).Backdrop, old + " → Mica");
        }
    }

    [Test("Apparence : valeurs par défaut et réglages anciens relus sans perte")]
    public static void AppearanceDefaults()
    {
        var path = Path.Combine(Tmp.Dir(), "settings.json");
        File.WriteAllText(path, """{"vaultPath":"C:\\x.vault","theme":"dark"}""");
        var st = AppSettings.Load(path);
        Assert.Equal("dark", st.Theme, "thème conservé");
        Assert.Equal("comfortable", st.Density, "densité par défaut");
        Assert.Equal(100, st.Zoom, "taille par défaut");
        Assert.True(st.SidebarTags && !st.SidebarCategories && !st.SidebarCounts, "barre latérale par défaut");
        Assert.Equal("", st.SidebarColor + st.AccentColor, "couleurs d'origine");
        st.Density = "compact"; st.Zoom = 120; st.SidebarColor = "#2B3240"; st.Save();
        var again = AppSettings.Load(path);
        Assert.Equal("compact", again.Density, "densité enregistrée");
        Assert.Equal(120, again.Zoom, "taille enregistrée");
        Assert.Equal("#2B3240", again.SidebarColor, "couleur enregistrée");
    }

    [Test("Signature des versions : version.json signé avec des fins de ligne CRLF, servi en LF par Git, reste accepté")]
    public static void SignatureSurvivesLineEndings()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = ec.ExportParameters(false);
        var pub = Convert.ToBase64String([4, .. p.Q.X!, .. p.Q.Y!]);
        var crlf = Encoding.UTF8.GetBytes("{\r\n    \"version\":  \"0.1.5.1\",\r\n    \"notes\":  [\"a\"]\r\n}");
        var sig = Convert.ToBase64String(ec.SignData(crlf, HashAlgorithmName.SHA256));
        var lf = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(crlf).Replace("\r\n", "\n"));
        Assert.Equal("0.1.5.1", UpdateInfo.FromSigned(lf, sig, pub).Version, "servi en LF");
        Assert.Equal("0.1.5.1", UpdateInfo.FromSigned(crlf, sig, pub).Version, "octets exacts");
        var tampered = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(lf).Replace("0.1.5.1", "0.1.5.2"));
        Assert.Throws<UpdateSignatureException>(() => UpdateInfo.FromSigned(tampered, sig, pub), "contenu modifié toujours refusé");
    }

    [Test("Réglages d'apparence invalides ramenés aux valeurs par défaut (ne bloquent plus le démarrage)")]
    public static void AppearanceSanitized()
    {
        var path = Path.Combine(Tmp.Dir(), "settings.json");
        File.WriteAllText(path, """{"theme":"bleu","zoom":9999,"accentColor":"rouge","sidebarColor":"#12","density":"x"}""");
        var s = AppSettings.Load(path);
        Assert.Equal("system", s.Theme, "thème");
        Assert.Equal(150, s.Zoom, "zoom plafonné");
        Assert.Equal("", s.AccentColor, "accent");
        Assert.Equal("", s.SidebarColor, "barre latérale");
        Assert.Equal("comfortable", s.Density, "densité");
        File.WriteAllText(path, """{"accentColor":"#7C3AED","sidebarColor":null}""");
        s = AppSettings.Load(path);
        Assert.Equal("#7C3AED", s.AccentColor, "couleur valide gardée");
        Assert.Equal("", s.SidebarColor, "null → défaut");
        s.ResetAppearance();
        Assert.Equal("", s.AccentColor, "mode sans échec");
        var old = Environment.GetEnvironmentVariable("ASUKEY_SETTINGS");
        Environment.SetEnvironmentVariable("ASUKEY_SETTINGS", path);
        try { Assert.Equal(path, AppSettings.DefaultPath, "réglages de contrôle (release.ps1)"); }
        finally { Environment.SetEnvironmentVariable("ASUKEY_SETTINGS", old); }
    }
}
