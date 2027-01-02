using System.Diagnostics;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Ssh;

namespace Asukey.Tests;

/// <summary>Relecture des PR 140 à 145 (1.0.2).</summary>
public static class V102RelectureTests
{
    private static VaultItem Login(string title, string category = Categories.Login) => new() { Id = title, Category = category, Title = title, Fields = { ["username"] = "camille", ["password"] = "Vache-Lune-99!" } };

    [Test("Relecture : un titre de fenêtre ne suffit pas à proposer un mot de passe")]
    public static void WindowTitleIsNotProof()
    {
        var bank = Login("Banque Horizon");
        Assert.False(AppMatch.Matches(bank, "librewolf", "Banque Horizon — connexion"), "navigateur absent de la liste");
        Assert.False(AppMatch.Matches(bank, "discord", "Banque Horizon | Discord"), "salon de discussion");
        Assert.False(AppMatch.Matches(bank, "notepad", "Banque Horizon.txt - Bloc-notes"), "fichier ouvert");
        Assert.True(AppMatch.Matches(Login("Serveur Prod"), "mstsc", "Serveur Prod - Connexion Bureau à distance"), "bureau à distance : le titre est le serveur");
    }

    [Test("Relecture : mots courants et fiches sans mot de passe ne correspondent pas à une application")]
    public static void CommonWordsAreNotApps()
    {
        Assert.False(AppMatch.Matches(Login("Code de la porte"), "Code", "asukey - Visual Studio Code"));
        Assert.False(AppMatch.Matches(Login("Steam codes de secours", Categories.Note), "steam"));
        Assert.True(AppMatch.Matches(Login("Steam"), "steam"));
        var chosen = Login("Éditeur"); chosen.Fields["url"] = "app://Code.exe";
        Assert.True(AppMatch.Matches(chosen, "Code"), "adresse app:// choisie par la personne");
    }

    [Test("Relecture : agent SSH, « 10 min » jamais retenu pour un programme inconnu, rien de signé après un verrouillage")]
    public static async Task SshUnknownAndLocked()
    {
        var key = SshKey.Generate("ed25519", "clef-test"); var prompts = 0;
        using var locked = new CancellationTokenSource();
        var agent = new SshAgent(() => [key], (_, _) => { prompts++; if (prompts == 3) locked.Cancel(); return Task.FromResult(SshApproval.AllowTemporary); });
        var w = new SshWriter(); w.Byte(13); w.String(key.PublicBlob); w.String("x"u8.ToArray()); w.UInt32(0);
        var body = w.ToArray(); var size = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(size, (uint)body.Length);
        async Task<long> Ask(string client, CancellationToken ct)
        {
            var m = new MemoryStream(); m.Write(size); m.Write(body); var sent = m.Length; m.Position = 0;
            try { await agent.HandleAsync(m, client, ct); } catch (OperationCanceledException) { }
            return m.Length - sent;
        }
        await Ask(SshAgent.Unknown, default); await Ask(SshAgent.Unknown, default);
        Assert.Equal(2, prompts, "programme inconnu : redemandé à chaque fois");
        Assert.Equal(0L, await Ask("git.exe", locked.Token), "aucune signature après le verrouillage");
    }

    [Test("Relecture : mots de passe similaires, 1 000 fiches dans la fenêtre de l'extension")]
    public static void SimilarIsFast()
    {
        var items = Enumerable.Range(0, 1000).Select(i => new VaultItem { Id = "i" + i, Category = Categories.Login, Title = "Site " + i, Fields = { ["password"] = Generator.Generate(new GeneratorOptions()) } }).ToList();
        items[3].Fields["password"] = "Tortue-Lac2024!"; items[700].Fields["password"] = "Tortue-Lac2025!"; items[701].Fields["password"] = "Tortue-Lac2025!";
        var t = Stopwatch.StartNew();
        var ids = Watchtower.SimilarIds(items);
        Assert.True(t.ElapsedMilliseconds < 300, $"{t.ElapsedMilliseconds} ms");
        Assert.Equal("i3,i700,i701", string.Join(',', ids.Order(StringComparer.Ordinal)));
        foreach (var it in items.Where((_, n) => n is < 20 or > 690 and < 710)) Assert.Equal(Watchtower.SimilarPasswords(items, it).Count > 0, ids.Contains(it.Id), it.Id);
    }
}
