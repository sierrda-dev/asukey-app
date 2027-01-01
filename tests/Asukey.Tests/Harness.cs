using System.Diagnostics;
using System.Reflection;

namespace Asukey.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute(string name) : Attribute { public string Name { get; } = name; }

public sealed class AssertException(string message) : Exception(message);

/// <summary>Assertions minimales (le projet de tests n'a aucune dépendance externe).</summary>
public static class Assert
{
    public static void True(bool cond, string what = "condition") { if (!cond) throw new AssertException("Attendu vrai : " + what); }
    public static void False(bool cond, string what = "condition") { if (cond) throw new AssertException("Attendu faux : " + what); }
    public static void Equal<T>(T expected, T actual, string what = "valeur")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new AssertException($"{what} : attendu « {expected} », obtenu « {actual} »");
    }
    public static void Bytes(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual, string what = "octets")
    {
        if (!expected.SequenceEqual(actual)) throw new AssertException($"{what} : attendu {Convert.ToHexString(expected)}, obtenu {Convert.ToHexString(actual)}");
    }
    public static TEx Throws<TEx>(Action a, string what = "action") where TEx : Exception
    {
        try { a(); }
        catch (TEx e) { return e; }
        catch (Exception e) { throw new AssertException($"{what} : {typeof(TEx).Name} attendue, {e.GetType().Name} levée ({e.Message})"); }
        throw new AssertException($"{what} : {typeof(TEx).Name} attendue, aucune exception");
    }
    public static async Task<TEx> ThrowsAsync<TEx>(Func<Task> a, string what = "action") where TEx : Exception
    {
        try { await a(); }
        catch (TEx e) { return e; }
        catch (Exception e) { throw new AssertException($"{what} : {typeof(TEx).Name} attendue, {e.GetType().Name} levée ({e.Message})"); }
        throw new AssertException($"{what} : {typeof(TEx).Name} attendue, aucune exception");
    }
}

public static class Runner
{
    public static async Task<int> Main(string[] args)
    {
        var filter = args.FirstOrDefault();
        Asukey.Core.L10n.Strings.Language = "fr"; // textes attendus par les tests, quelle que soit la langue de la machine
        // Dérivations au réglage de base (64 Mio) : sinon chaque coffre de test coûterait jusqu'à 256 Mio (0.1.5).
        Asukey.Core.Vault.Kdf.TargetOverride = Asukey.Core.Vault.Kdf.Default;
        var tests = typeof(Runner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Select(m => (m, a: m.GetCustomAttribute<TestAttribute>()))
            .Where(x => x.a != null && (filter == null || x.m.DeclaringType!.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || x.a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(x => x.m.DeclaringType!.Name).ToList();
        int pass = 0, fail = 0;
        var total = Stopwatch.StartNew();
        foreach (var (m, a) in tests)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var r = m.Invoke(null, null);
                if (r is Task t) await t;
                pass++;
                Console.WriteLine($"ok   {m.DeclaringType!.Name} › {a!.Name} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (Exception e)
            {
                fail++;
                var inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                Console.WriteLine($"ÉCHEC {m.DeclaringType!.Name} › {a!.Name}\n      {inner.GetType().Name}: {inner.Message}\n{inner.StackTrace?.Split('\n').FirstOrDefault()}");
            }
        }
        Console.WriteLine($"\n{pass} réussi(s), {fail} échec(s) en {total.Elapsed.TotalSeconds:0.0} s");
        return fail == 0 ? 0 : 1;
    }
}
