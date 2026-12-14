using System.Text.Json.Nodes;
using Asukey.Core.Vault;
using Asukey.Droid.Security;

namespace Asukey.Droid.Vault;

/// <summary>Clés secrètes des coffres sur cet appareil, chiffrées par le Keystore (DPAPI sous Windows).</summary>
sealed class AndroidSecretKeyStore(string path) : ISecretKeyStore
{
    readonly object gate = new();

    public string? Get(string id)
    {
        lock (gate) return DeviceProtector.Unprotect(Load()[id]?.GetValue<string>());
    }

    public void Put(string id, string secretKey)
    {
        lock (gate) { var o = Load(); o[id] = DeviceProtector.Protect(secretKey); Save(o); }
    }

    public void Remove(string id)
    {
        lock (gate) { var o = Load(); if (o.Remove(id)) Save(o); }
    }

    JsonObject Load()
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : []; }
        catch (Exception) { return []; }
    }

    void Save(JsonObject o) => VaultFile.WriteAtomic(path, o.ToJsonString(), backup: false);
}

/// <summary>Dernière version vue de chaque coffre (protection contre le retour à une ancienne copie).</summary>
sealed class FileSeenStore(string path) : IVaultSeenStore
{
    readonly object gate = new();

    public long Get(string vaultKey)
    {
        lock (gate) return Load()[vaultKey]?.GetValue<long>() ?? 0;
    }

    public void Put(string vaultKey, long updated)
    {
        lock (gate)
        {
            var o = Load();
            if (updated <= (o[vaultKey]?.GetValue<long>() ?? 0)) return;
            o[vaultKey] = updated;
            VaultFile.WriteAtomic(path, o.ToJsonString(), backup: false);
        }
    }

    JsonObject Load()
    {
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [] : []; }
        catch (Exception) { return []; }
    }
}
