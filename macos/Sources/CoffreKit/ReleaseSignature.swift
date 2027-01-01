import CryptoKit
import Foundation

/// Vérification des versions publiées (0.1.5.1). Séparé de ReleaseKey.swift, qui ne contient plus que la clé publique
/// (ce fichier-là t'appartient et n'est jamais remplacé par les mises à jour).
public enum ReleaseSignature {
    /// Faux dans une version compilée sans clé (développement) : la signature n'est alors pas exigée.
    public static var configured: Bool { !ReleaseKey.publicKey.isEmpty }

    /// Vérifie la signature des octets exacts d'un fichier.
    public static func verify(_ data: Data, signatureB64: String, publicKey: String = ReleaseKey.publicKey) -> Bool {
        guard let raw = Data(base64Encoded: publicKey), raw.count == 65, raw.first == 4,
              let sig = Data(base64Encoded: signatureB64.trimmingCharacters(in: .whitespacesAndNewlines)), sig.count == 64,
              let key = try? P256.Signing.PublicKey(x963Representation: raw),
              let signature = try? P256.Signing.ECDSASignature(rawRepresentation: sig) else { return false }
        return key.isValidSignature(signature, for: data)
    }

    /// Empreinte SHA-256 en hexadécimal minuscule.
    public static func sha256(_ data: Data) -> String { Bytes.hex(Array(SHA256.hash(data: data))) }

    /// Empreinte SHA-256 d'un fichier, lu par morceaux (un dmg de plusieurs dizaines de Mo).
    public static func sha256(fileAt url: URL) throws -> String {
        let h = try FileHandle(forReadingFrom: url)
        defer { try? h.close() }
        var hasher = SHA256()
        while let chunk = try h.read(upToCount: 1 << 20), !chunk.isEmpty { hasher.update(data: chunk) }
        return Bytes.hex(Array(hasher.finalize()))
    }
}

/// Annonce de version (version.json) dont la signature a été vérifiée.
public struct ReleaseManifest: Sendable {
    public let version: String
    /// Nouveautés pour le Mac : « macNotes » quand l'annonce en a (1.0.1), sinon « notes ».
    public let notes: [String]
    /// Lien https du dmg de la version Mac ; nil si cette version n'en a pas.
    public let mac: URL?
    /// Empreintes SHA-256 par nom de fichier.
    public let sha256: [String: String]
    public let signed: Bool

    /// Vérifie la signature (si une clé est intégrée, ou fournie pour les tests) puis lit le contenu.
    public static func verified(_ data: Data, signature: String?, publicKey: String = ReleaseKey.publicKey) throws -> ReleaseManifest {
        var signed = false
        if !publicKey.isEmpty {
            guard let signature, !signature.isEmpty else { throw VaultError("UPDATE_SIGNATURE", L("version.json n'est pas signé")) }
            // Octets exacts, ou mêmes octets aux fins de ligne près (conversion par Git) : la signature reste exigée.
            let lf = Data(String(decoding: data, as: UTF8.self).replacingOccurrences(of: "\r\n", with: "\n").utf8)
            let crlf = Data(String(decoding: lf, as: UTF8.self).replacingOccurrences(of: "\n", with: "\r\n").utf8)
            guard ReleaseSignature.verify(data, signatureB64: signature, publicKey: publicKey)
                    || ReleaseSignature.verify(lf, signatureB64: signature, publicKey: publicKey)
                    || ReleaseSignature.verify(crlf, signatureB64: signature, publicKey: publicKey) else {
                throw VaultError("UPDATE_SIGNATURE", L("La signature de version.json ne correspond pas à l'éditeur d'asukey"))
            }
            signed = true
        }
        guard let o = try JSONSerialization.jsonObject(with: data) as? [String: Any], let v = o["version"] as? String else {
            throw VaultError("FORMAT", L("version.json illisible"))
        }
        func list(_ key: String) -> [String] { (o[key] as? [String] ?? []).filter { !$0.isEmpty } }
        let macNotes = list("macNotes")
        let notes = macNotes.isEmpty ? list("notes") : macNotes
        var mac: URL?
        if let m = o["mac"] as? String, let u = URL(string: m), u.scheme == "https" { mac = u }
        var sums: [String: String] = [:]
        for (k, v) in o["sha256"] as? [String: Any] ?? [:] { if let s = v as? String, s.count == 64 { sums[k] = s.lowercased() } }
        return ReleaseManifest(version: v, notes: Array(notes.prefix(12)), mac: mac, sha256: sums, signed: signed)
    }

    /// Empreinte attendue du dmg Mac.
    public var macSha256: String? { mac.flatMap { sha256[$0.lastPathComponent] } }
}
