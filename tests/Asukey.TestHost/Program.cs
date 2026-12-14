using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.TestHost;

/// <summary>
/// Hôte de test (0.2.0), jamais livré : de quoi tester l'extension de navigateur sans l'application WinUI, et créer le
/// coffre de démonstration des captures d'écran. Mot de passe lu sur l'entrée standard, jamais en argument.
///
///   init --vault f [--first-name X]          crée un coffre
///   add &lt;catégorie&gt; &lt;titre&gt; --field k=v …     ajoute un élément
///   list | get &lt;élément&gt; [--field nom]        lit le coffre
///   serve --vault f                          pont du navigateur (127.0.0.1), comme l'application ouverte
///   demo [fichier]                           coffre de démonstration (Microsoft Store)
/// </summary>
internal static class Program
{
    private static readonly List<string> Args = [], Fields = [];
    private static readonly Dictionary<string, string?> Opts = [];
    private static readonly AppSettings Settings = AppSettings.Load();

    private static async Task<int> Main(string[] argv)
    {
        for (var i = 0; i < argv.Length; i++)
        {
            if (!argv[i].StartsWith("--", StringComparison.Ordinal)) { Args.Add(argv[i]); continue; }
            var key = argv[i][2..];
            var val = key is "vault" or "field" or "first-name" && i + 1 < argv.Length ? argv[++i] : null;
            if (key == "field" && val != null) Fields.Add(val); else Opts[key] = val;
        }
        try { return await Run(Args.Count > 0 ? Args[0] : "help"); }
        catch (Exception e) when (e is VaultException or BridgeException or IOException or FormatException) { Console.Error.WriteLine("asukey-test : " + e.Message); return 1; }
    }

    private static string VaultPath => Opts.GetValueOrDefault("vault") ?? throw new FormatException("--vault manquant");
    private static string Password() => Console.In.ReadLine() ?? throw new FormatException("mot de passe attendu sur l'entrée standard");

    private static async Task<int> Run(string cmd)
    {
        switch (cmd)
        {
            case "demo":
                {
                    var path = Args.Count > 1 ? Args[1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "asukey-demo.vault");
                    if (File.Exists(path)) throw new IOException("Ce fichier existe déjà : " + path);
                    using var demo = DemoVault.Create(path);
                    Console.WriteLine($"Coffre de démonstration : {demo.FilePath} (mot de passe : {DemoVault.DefaultPassword})");
                    Console.WriteLine("Dans asukey : écran de verrouillage › « Ouvrir un autre coffre… », puis ce fichier.");
                    return 0;
                }
            case "init":
                {
                    using var s = VaultSession.Create(VaultPath, Password(), new Profile { FirstName = Opts.GetValueOrDefault("first-name") ?? "Test" });
                    Console.WriteLine("Coffre créé : " + s.FilePath);
                    return 0;
                }
            case "help":
                Console.WriteLine("asukey-test init|add|list|get|serve|demo (voir Program.cs)");
                return 0;
        }

        using var session = await VaultSession.OpenAsync(VaultPath, Password());
        switch (cmd)
        {
            case "add":
                {
                    var it = session.NewItem(Args[1]);
                    it.Title = Args[2];
                    foreach (var kv in Fields) { var i = kv.IndexOf('=', StringComparison.Ordinal); if (i > 0) it.Fields[kv[..i]] = kv[(i + 1)..]; }
                    session.Upsert(it);
                    Console.WriteLine(it.Id);
                    return 0;
                }
            case "list":
                foreach (var i in session.Items.Where(i => i.IsActive)) Console.WriteLine($"{i.Id}  {i.Category,-9} {i.Title}{(i.Field("username") is { Length: > 0 } u ? "  · " + u : "")}");
                return 0;
            case "get":
                {
                    var q = Args[1];
                    var it = session.Items.First(i => i.IsActive && (i.Title.Equals(q, StringComparison.OrdinalIgnoreCase) || Watchtower.HostOf(i.Field("url")).Contains(q, StringComparison.OrdinalIgnoreCase)));
                    var f = Opts.GetValueOrDefault("field") ?? Fields.FirstOrDefault() ?? "password";
                    Console.Write(f == "totp" ? Totp.Generate(it.Field("totp")).Code : it.Field(f));
                    return 0;
                }
            case "serve":
                {
                    var port = int.TryParse(Environment.GetEnvironmentVariable("COFFRE_BRIDGE_PORT"), out var p) ? p : BridgeServer.DefaultPort;
                    using var bridge = new BridgeServer(new Host(session), port);
                    bridge.Start();
                    if (!bridge.Listening) throw new IOException("Le pont n'a pas pu démarrer : " + bridge.Error);
                    var (code, exp) = bridge.NewPairingCode();
                    Console.WriteLine($"Pont du navigateur : http://127.0.0.1:{port}");
                    Console.WriteLine($"Code d'association : {code} (valable jusqu'à {exp.ToLocalTime():HH:mm})");
                    Console.Out.Flush();
                    await Task.Delay(Timeout.Infinite);
                    return 0;
                }
            default:
                throw new FormatException("Commande inconnue : " + cmd);
        }
    }

    private sealed class Host(VaultSession session) : IBridgeHost
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        public VaultSession? Session => session;
        public AppSettings Settings => Program.Settings;
        public void SaveSettings() { }
        public void ShowWindow() => Console.Error.WriteLine("[pont] l'extension demande d'ouvrir asukey");
        public void Notify(string message) => Console.Error.WriteLine("[pont] " + message);
        public async Task<T> RunAsync<T>(Func<T> work)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try { return work(); } finally { _gate.Release(); }
        }
    }
}
