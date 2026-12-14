using Asukey.Core.Tools;

namespace Asukey.Tests;

/// <summary>0.1.2 : mises à jour (version.json, comparaison des versions).</summary>
public static class V012Tests
{
    [Test("Mises à jour : version.json, comparaison des versions, adresses HTTPS uniquement")]
    public static void UpdateManifest()
    {
        Assert.True(UpdateInfo.IsNewer("0.1.2", "0.1.1"), "0.1.2 > 0.1.1");
        Assert.True(UpdateInfo.IsNewer("0.1.10", "0.1.9"), "comparaison numérique");
        Assert.True(UpdateInfo.IsNewer("1.0", "0.9.9"), "deux chiffres");
        Assert.False(UpdateInfo.IsNewer("0.1.1", "0.1.1"), "même version");
        Assert.False(UpdateInfo.IsNewer("0.1.0", "0.1.1"), "plus ancienne");
        Assert.True(UpdateInfo.IsNewer("v0.2.0", "0.1.9"), "préfixe v");
        Assert.False(UpdateInfo.IsNewer("abc", "0.1.0"), "numéro invalide");

        var i = UpdateInfo.Parse("""{"version":"0.1.3","date":"2026-11-20","notes":["Un","","Deux"],"appinstaller":"http://evil.example/x.appinstaller","download":"https://github.com/sierrda-dev/asukey/releases/latest","minimum":"0.1.2"}""");
        Assert.Equal("0.1.3", i.Version, "version");
        Assert.Equal(2, i.Notes.Count, "notes vides ignorées");
        Assert.Equal(UpdateInfo.BaseUrl + "/Coffre.appinstaller", i.AppInstaller, "adresse HTTP refusée, adresse du site par défaut");
        Assert.Equal("0.1.2", i.MinimumVersion, "version minimale");
        Assert.Throws<FormatException>(() => UpdateInfo.Parse("""{"date":"x"}"""), "version absente");
        Assert.Throws<FormatException>(() => UpdateInfo.Parse("pas du json"), "JSON invalide");
    }
}
