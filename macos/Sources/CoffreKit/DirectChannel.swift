import CryptoKit
import Foundation

public struct DirectError: LocalizedError, Equatable {
    public let code: String
    public init(_ code: String) { self.code = code }

    public var errorDescription: String? {
        switch code {
        case "NOT_FOUND": return L("Aucun appareil ne répond à ce code. Vérifie que les deux sont sur le même réseau et que le code est toujours affiché.")
        case "HANDSHAKE": return L("L'autre appareil a refusé la connexion.")
        case "CLOSED": return L("L'autre appareil a fermé la connexion avant la fin.")
        default: return L("L'échange avec l'autre appareil s'est mal passé. Réessaie.")
        }
    }
}

/// À quoi sert la connexion : synchroniser deux exemplaires du même coffre, ou donner le coffre à un nouvel appareil.
public enum DirectMode: UInt8, Sendable { case sync = 1, pair = 2 }

/// Octets échangés avec l'autre appareil.
@MainActor
public protocol DirectWire: AnyObject {
    func write(_ data: Data) async throws
    /// Exactement `count` octets, ou une erreur CLOSED.
    func read(_ count: Int) async throws -> Data
    func close()
}

/// Liaison chiffrée entre deux appareils du réseau local (1.0.2, portage de DirectChannel.cs, protocole dans
/// docs/SYNCHRO-DIRECTE.md). Les deux côtés prouvent qu'ils ont la même clé (tirée de la clé du coffre, ou du code affiché
/// pour un nouvel appareil), puis chiffrent avec des clés X25519 jetables. Ce qui passe dedans est le fichier du coffre, déjà
/// chiffré.
@MainActor
public final class DirectChannel {
    private nonisolated static let proto = "asukey-direct-1"
    static let clientHello = 82, serverHello = 80, maxFrame = 1 << 20
    private static let maxMessage = 4 << 20

    private let wire: DirectWire
    private let sendKey: SymmetricKey, receiveKey: SymmetricKey
    private var sent: UInt64 = 0, received: UInt64 = 0
    public let mode: DirectMode

    private init(_ wire: DirectWire, _ mode: DirectMode, send: SymmetricKey, receive: SymmetricKey) {
        self.wire = wire; self.mode = mode; sendKey = send; receiveKey = receive
    }

    // MARK: Clés

    /// Clé de la synchronisation, la même pour tous les appareils qui ont ce coffre ouvert.
    nonisolated static func syncKey(_ dataKey: [UInt8]) -> Data { derive(Data(dataKey), " sync") }
    /// Clé d'un code d'association affiché à l'écran.
    nonisolated static func pairKey(_ code: String) -> Data { derive(Data(code.utf8), " pair") }

    private nonisolated static func derive(_ secret: Data, _ use: String) -> Data {
        bytes(HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: secret), salt: Data(), info: Data((proto + use).utf8), outputByteCount: 32))
    }

    private nonisolated static func bytes(_ key: SymmetricKey) -> Data { key.withUnsafeBytes { Data($0) } }

    private nonisolated static func mac(_ key: Data, _ side: String, _ data: Data) -> Data {
        Data(HMAC<SHA256>.authenticationCode(for: Data(side.utf8) + data, using: SymmetricKey(data: key)))
    }

    private nonisolated static func matches(_ tag: Data, _ key: Data, _ side: String, _ data: Data) -> Bool {
        HMAC<SHA256>.isValidAuthenticationCode(tag, authenticating: Data(side.utf8) + data, using: SymmetricKey(data: key))
    }

    private nonisolated static func keys(_ key: Data, _ mine: Curve25519.KeyAgreement.PrivateKey, _ peer: Data, client: Data, server: Data) throws -> (toServer: SymmetricKey, toClient: SymmetricKey) {
        // CryptoKit refuse lui-même une clé publique qui donnerait un secret nul.
        guard let other = try? Curve25519.KeyAgreement.PublicKey(rawRepresentation: peer),
              let secret = try? mine.sharedSecretFromKeyAgreement(with: other) else { throw DirectError("HANDSHAKE") }
        let info = Data((proto + " keys").utf8) + Data(SHA256.hash(data: client + server))
        let both = bytes(secret.hkdfDerivedSymmetricKey(using: SHA256.self, salt: key, sharedInfo: info, outputByteCount: 64))
        return (SymmetricKey(data: Data(both.prefix(32))), SymmetricKey(data: Data(both.suffix(32))))
    }

    nonisolated static func buildClientHello(_ key: Data, _ mode: DirectMode, _ priv: Curve25519.KeyAgreement.PrivateKey, _ nonce: Data) -> Data {
        let head = Data([1, mode.rawValue]) + priv.publicKey.rawRepresentation + nonce
        return head + mac(key, "C", head)
    }

    nonisolated static func buildServerHello(_ key: Data, _ priv: Curve25519.KeyAgreement.PrivateKey, _ nonce: Data, client: Data) -> Data {
        let head = priv.publicKey.rawRepresentation + nonce
        return head + mac(key, "S", head + client)
    }

    // MARK: Ouverture

    /// Ouvre la liaison. Lance HANDSHAKE si l'autre côté n'a pas la même clé.
    public static func connect(_ wire: DirectWire, _ mode: DirectMode, key: Data) async throws -> DirectChannel {
        let priv = Curve25519.KeyAgreement.PrivateKey()
        let hello = buildClientHello(key, mode, priv, Data(Bytes.random(16)))
        try await wire.write(hello)
        let reply: Data
        do { reply = try await wire.read(serverHello) } catch let e as DirectError where e.code == "CLOSED" { throw DirectError("HANDSHAKE") }
        guard matches(Data(reply.dropFirst(48)), key, "S", Data(reply.prefix(48)) + hello) else { throw DirectError("HANDSHAKE") }
        let k = try keys(key, priv, Data(reply.prefix(32)), client: hello, server: reply)
        return DirectChannel(wire, mode, send: k.toServer, receive: k.toClient)
    }

    /// Répond à un appareil. `keyFor` donne la clé attendue, nil si ce mode n'est pas accepté en ce moment.
    public static func accept(_ wire: DirectWire, keyFor: (DirectMode) -> Data?) async throws -> DirectChannel {
        let hello: Data
        do { hello = try await wire.read(clientHello) } catch let e as DirectError where e.code == "CLOSED" { throw DirectError("HANDSHAKE") }
        let b = [UInt8](hello)
        guard b[0] == 1, let mode = DirectMode(rawValue: b[1]), let key = keyFor(mode), matches(Data(b[50...]), key, "C", Data(b[..<50])) else { throw DirectError("HANDSHAKE") }
        let priv = Curve25519.KeyAgreement.PrivateKey()
        let reply = buildServerHello(key, priv, Data(Bytes.random(16)), client: hello)
        let k = try keys(key, priv, Data(b[2..<34]), client: hello, server: reply)
        try await wire.write(reply)
        return DirectChannel(wire, mode, send: k.toClient, receive: k.toServer)
    }

    // MARK: Blocs

    private static func nonce(_ n: UInt64) throws -> AES.GCM.Nonce {
        try AES.GCM.Nonce(data: Data(count: 4) + withUnsafeBytes(of: n.bigEndian) { Data($0) })
    }

    /// Un bloc : longueur, puis AES-256-GCM avec un compteur ; un bloc retiré, rejoué ou déplacé est refusé.
    private func sendFrame(_ data: Data) async throws {
        let box = try AES.GCM.seal(data, using: sendKey, nonce: Self.nonce(sent))
        sent += 1
        let size = withUnsafeBytes(of: UInt32(data.count + 16).bigEndian) { Data($0) }
        try await wire.write(size + box.ciphertext + box.tag)
    }

    private func receiveFrame(max: Int) async throws -> Data {
        let n = try await wire.read(4).reduce(0) { $0 << 8 | Int($1) }
        guard n >= 16, n <= max + 16 else { throw DirectError("PROTOCOL") }
        let all = try await wire.read(n)
        guard let box = try? AES.GCM.SealedBox(nonce: Self.nonce(received), ciphertext: all.prefix(n - 16), tag: all.suffix(16)),
              let plain = try? AES.GCM.open(box, using: receiveKey) else { throw DirectError("PROTOCOL") }
        received += 1
        return plain
    }

    func send(_ message: [String: JSON]) async throws { try await sendFrame(Data(JSON.object(message).serialized().utf8)) }

    func receive(_ op: String? = nil) async throws -> JSON {
        let frame = try await receiveFrame(max: Self.maxMessage)
        guard let o = try? JSON.parse(frame), o.object != nil, op == nil || o["op"]?.string == op else { throw DirectError("PROTOCOL") }
        return o
    }

    /// Contenu annoncé par un message qui porte sa taille, envoyé par blocs d'un mégaoctet au plus. `next` donne la suite.
    func sendBlob(size: Int, _ next: (Int) throws -> Data) async throws {
        var left = size
        while left > 0 {
            let part = try next(min(left, Self.maxFrame))
            guard !part.isEmpty, part.count <= left else { throw DirectError("PROTOCOL") }
            try await sendFrame(part)
            left -= part.count
        }
    }

    func receiveBlob(size: Int, max: Int, _ take: (Data) throws -> Void) async throws {
        guard size >= 0, size <= max else { throw DirectError("PROTOCOL") }
        var left = size
        while left > 0 {
            let part = try await receiveFrame(max: Self.maxFrame)
            guard !part.isEmpty, part.count <= left else { throw DirectError("PROTOCOL") }
            try take(part)
            left -= part.count
        }
    }

    public func close() { wire.close() }
}
