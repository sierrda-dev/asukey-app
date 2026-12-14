using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Asukey.Core.Settings;
using Asukey.Core.Vault;

namespace Asukey.App.Services;

/// <summary>
/// Clés secrètes rangées sur cet appareil (0.0.7), chiffrées par DPAPI pour le compte Windows courant
/// (%LOCALAPPDATA%\asukey\secret-keys.dat). Un fichier de coffre copié sur un autre PC ne s'ouvre donc
/// qu'avec le mot de passe ET la clé secrète du kit d'urgence.
/// </summary>
internal sealed partial class DpapiSecretKeyStore : ISecretKeyStore
{
    // Dans le dossier des données (%LOCALAPPDATA%\asukey depuis la 0.2.0) ; l'ancien fichier de %LOCALAPPDATA%\Coffre
    // sert de secours s'il manque (il n'est jamais effacé).
    private static string FilePath => Path.Combine(AppSettings.Folder, "secret-keys.dat");
    private static string LegacyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppSettings.LegacyFolderName, "secret-keys.dat");
    private static readonly byte[] Entropy = "coffre-secret-keys-v1"u8.ToArray();
    private readonly Lock _lock = new();

    public string? Get(string id) { lock (_lock) return Load().GetValueOrDefault(id); }

    public void Put(string id, string secretKey) { lock (_lock) { var d = Load(); d[id] = secretKey; Store(d); } }

    public void Remove(string id) { lock (_lock) { var d = Load(); if (d.Remove(id)) Store(d); } }

    private static Dictionary<string, string> Load()
    {
        try
        {
            var path = File.Exists(FilePath) ? FilePath : LegacyPath;
            if (!File.Exists(path)) return [];
            var plain = Unprotect(File.ReadAllBytes(path));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain) ?? [];
        }
        catch (Exception e) when (e is IOException or JsonException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            Diagnostics.Log("Clés secrètes : " + e.Message);
            return [];
        }
    }

    private static void Store(Dictionary<string, string> d)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var data = Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(d)));
        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, FilePath, overwrite: true);
    }

    /* ---- DPAPI (CryptProtectData), sans dépendance NuGet ---- */
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public nint Data; }

    [LibraryImport("crypt32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref Blob input, string? description, ref Blob entropy, nint reserved, nint prompt, int flags, ref Blob output);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref Blob input, nint description, ref Blob entropy, nint reserved, nint prompt, int flags, ref Blob output);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint mem);

    private const int UiForbidden = 0x1;

    /// <summary>Chiffrement par Windows pour l'utilisateur (jetons des services cloud, 0.1.5.1).</summary>
    internal static string ProtectText(string text) => Convert.ToBase64String(Run(System.Text.Encoding.UTF8.GetBytes(text), true));
    internal static string UnprotectText(string b64) => System.Text.Encoding.UTF8.GetString(Run(Convert.FromBase64String(b64), false));

    private static byte[] Protect(byte[] data) => Run(data, true);
    private static byte[] Unprotect(byte[] data) => Run(data, false);

    private static unsafe byte[] Run(byte[] data, bool protect)
    {
        fixed (byte* p = data) fixed (byte* e = Entropy)
        {
            var input = new Blob { Size = data.Length, Data = (nint)p };
            var ent = new Blob { Size = Entropy.Length, Data = (nint)e };
            var output = new Blob();
            var ok = protect
                ? CryptProtectData(ref input, "Coffre", ref ent, 0, 0, UiForbidden, ref output)
                : CryptUnprotectData(ref input, 0, ref ent, 0, 0, UiForbidden, ref output);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            try
            {
                var r = new byte[output.Size];
                Marshal.Copy(output.Data, r, 0, output.Size);
                return r;
            }
            finally { LocalFree(output.Data); }
        }
    }
}
