using System.Security.Cryptography;
using System.Text;

namespace Asukey.Core.Security;

/// <summary>
/// Empreinte SHA-256 du dernier secret copié : permet de vérifier si le presse-papiers contient encore
/// le secret avant de l'effacer, sans conserver le mot de passe en clair en mémoire managée.
/// </summary>
public static class ClipboardDigest
{
    public static byte[] Compute(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        try { return SHA256.HashData(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static bool Matches(byte[]? expectedDigest, string? candidateText)
    {
        if (expectedDigest == null || expectedDigest.Length != 32 || candidateText == null) return false;
        var bytes = Encoding.UTF8.GetBytes(candidateText);
        var actual = Array.Empty<byte>();
        try
        {
            actual = SHA256.HashData(bytes);
            return CryptographicOperations.FixedTimeEquals(expectedDigest, actual);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            if (actual.Length > 0) CryptographicOperations.ZeroMemory(actual);
        }
    }

    public static void Clear(ref byte[]? digest)
    {
        if (digest == null) return;
        CryptographicOperations.ZeroMemory(digest);
        digest = null;
    }
}
