namespace Asukey.Droid.Autofill;

/// <summary>
/// Mémoire process pour l'enregistrement autofill : le mot de passe ne passe jamais par les extras
/// Intent / PendingIntent (lisibles via dumpsys / bugreports).
/// </summary>
static class AutofillSaveStore
{
    static int next;
    static readonly Dictionary<int, Entry> pending = [];
    static readonly object gate = new();

    internal sealed record Entry(string User, string Password, string? Domain, string Scheme, string Package, bool SignUp);

    internal static int Put(Entry entry)
    {
        var id = Interlocked.Increment(ref next) & 0x7FFFFFFF;
        if (id == 0) id = Interlocked.Increment(ref next) & 0x7FFFFFFF;
        lock (gate) pending[id] = entry;
        return id;
    }

    internal static Entry? Take(int id)
    {
        lock (gate) return pending.Remove(id, out var e) ? e : null;
    }
}
