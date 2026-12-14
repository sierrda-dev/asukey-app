using System.Security.Cryptography;

namespace Asukey.Core.Tools;

/// <summary>
/// Signature des versions publiées (0.1.5). tools\release.ps1 signe version.json (version.sig) avec la clé privée
/// ECDSA P-256 gardée sur le PC de publication ; version.json contient l'empreinte SHA-256 de chaque fichier
/// publié. Coffre refuse toute mise à jour dont la signature ne correspond pas à la clé publique ci-dessous : un
/// compte GitHub piraté ne suffit pas pour diffuser un faux Coffre. Même clé dans la version Mac (ReleaseKey.swift).
/// </summary>
public static class ReleaseKey
{
    /// <summary>Clé publique (point P-256 non compressé 04‖X‖Y, en base64), écrite par tools\signing-key.ps1 -New.</summary>
    public const string PublicKey = "BDfUqSQzTINGaqesPr6OlenLruAHWWtLA0reIC/LY5nXXuJsRc/cFdU2D6fEcp/BvXu3ASCJrLSlN6br2cXpaag=";

    /// <summary>Faux dans une version compilée à la main sans clé (développement) : la signature n'est alors pas exigée.</summary>
    public static bool Configured => PublicKey.Length > 0;

    /// <summary>Vérifie une signature ECDSA P-256 / SHA-256 (format r‖s de 64 octets) des octets exacts du fichier.</summary>
    public static bool Verify(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, string? publicKey = null)
    {
        var raw = Convert.FromBase64String(publicKey ?? PublicKey);
        if (raw.Length != 65 || raw[0] != 4 || signature.Length != 64) return false;
        try
        {
            using var ec = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = raw[1..33], Y = raw[33..] } });
            return ec.VerifyData(data, signature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException) { return false; }
    }

    /// <summary>Empreinte SHA-256 d'un fichier téléchargé, en hexadécimal minuscule.</summary>
    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));
}

/// <summary>version.json ou un fichier téléchargé ne porte pas une signature valide de l'éditeur de Coffre.</summary>
public sealed class UpdateSignatureException(string message) : FormatException(message);
