import CryptoKit
import Foundation

/// Code d'association : 16 caractères tirés au hasard (80 bits), valables une fois et quelques minutes (PairInvite, DirectSync.cs).
public struct PairInvite: Equatable, Sendable {
    public let code: String
    public let port: Int
    public let addresses: [String]

    private static let alphabet = Array("ABCDEFGHJKLMNPQRSTUVWXYZ23456789") // sans I, O, 0 ni 1
    private static let prefix = "asukey://pair?"

    public init(code: String, port: Int, addresses: [String]) { self.code = code; self.port = port; self.addresses = addresses }

    public static func newCode() -> String { String((0..<16).map { _ in alphabet[Bytes.randomInt(alphabet.count)] }) }

    /// « ABCD-EFGH-JKLM-NPQR », pour l'afficher et le recopier.
    public var display: String {
        let c = Array(code)
        return stride(from: 0, to: c.count, by: 4).map { String(c[$0..<min($0 + 4, c.count)]) }.joined(separator: "-")
    }

    /// Code tel que tapé (minuscules, espaces, tirets), ou nil s'il n'est pas complet.
    public static func normalize(_ typed: String) -> String? {
        let c = typed.uppercased().filter { $0 != "-" && !$0.isWhitespace }
        return c.count == 16 && c.allSatisfy { alphabet.contains($0) } ? c : nil
    }

    /// Contenu du QR code : le code et où joindre cet appareil.
    public var uri: String { "\(Self.prefix)c=\(code)&p=\(port)&a=\(addresses.joined(separator: ","))" }

    public static func parse(_ text: String) -> PairInvite? {
        guard text.lowercased().hasPrefix(prefix) else { return nil }
        var q: [String: String] = [:]
        for part in text.dropFirst(prefix.count).split(separator: "&") {
            let kv = part.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
            if kv.count == 2, q[String(kv[0])] == nil { q[String(kv[0])] = String(kv[1]) }
        }
        guard let code = normalize(q["c"] ?? ""), let port = Int(q["p"] ?? ""), (1...65535).contains(port) else { return nil }
        let ips = (q["a"] ?? "").split(separator: ",").map(String.init).filter(isIPv4)
        return PairInvite(code: code, port: port, addresses: Array(ips.prefix(8)))
    }

    static func isIPv4(_ s: String) -> Bool {
        let p = s.split(separator: ".", omittingEmptySubsequences: false)
        return p.count == 4 && p.allSatisfy { !$0.isEmpty && $0.count <= 3 && $0.allSatisfy { $0.isASCII && $0.isNumber } && Int($0)! <= 255 }
    }
}

/// Résultat d'une synchronisation directe.
public struct DirectResult: Equatable, Sendable {
    public let device: String
    public let changed: Bool
    public let files: Int
}

/// Échange entre deux appareils une fois la liaison ouverte (portage de DirectSync.cs). Chacun parle à son tour, le client
/// d'abord.
@MainActor
public enum DirectSync {
    private static let maxVault = 256 << 20, maxFile = 1 << 30

    public static func sync(_ ch: DirectChannel, client: Bool, _ v: Vault, device: String) async throws -> DirectResult {
        // Notre état part tel qu'il était au début : chacun fusionne l'autre, et les deux arrivent au même résultat.
        let (mine, digest) = try v.directSnapshot()
        let state: [String: JSON] = ["op": .string("state"), "device": .string(device), "digest": .string(digest), "size": .number(Double(mine.count))]
        let other = try await turn(client, { try await ch.send(state) }, { try await ch.receive("state") })
        var changed = false
        if other["digest"]?.string != digest {
            let theirs = try await turn(client, { try await sendData(ch, mine) }, { try await receiveData(ch, other["size"]?.int ?? -1) })
            changed = try v.mergeDirect(theirs)
        }
        let want: [String: JSON] = ["op": .string("want"), "files": .array(v.missingAttachments().map { .string($0) })]
        let asked = try await turn(client, { try await ch.send(want) }, { try await ch.receive("want") })
        var seen = Set<String>()
        let ids = (asked["files"]?.array ?? []).compactMap(\.string).filter { Vault.isAttachmentId($0) && seen.insert($0).inserted }
        let dir = v.url.appendingPathExtension("pj")
        let files = try await turn(client, { try await sendFiles(ch, dir, ids) }, { try await receiveFiles(ch, dir) })
        return DirectResult(device: name(other), changed: changed, files: files)
    }

    private static func name(_ o: JSON) -> String { String((o["device"]?.string ?? "").trimmingCharacters(in: .whitespacesAndNewlines).prefix(60)) }

    private static func turn<T>(_ first: Bool, _ send: @MainActor () async throws -> Void, _ receive: @MainActor () async throws -> T) async throws -> T {
        if first { try await send(); return try await receive() }
        let r = try await receive()
        try await send()
        return r
    }

    private static func sendData(_ ch: DirectChannel, _ data: Data) async throws {
        var at = data.startIndex
        try await ch.sendBlob(size: data.count) { n in
            defer { at += n }
            return Data(data[at..<at + n])
        }
    }

    private static func receiveData(_ ch: DirectChannel, _ size: Int) async throws -> Data {
        var all = Data()
        try await ch.receiveBlob(size: size, max: maxVault) { all.append($0) }
        return all
    }

    private static func sendFiles(_ ch: DirectChannel, _ dir: URL, _ ids: [String]) async throws {
        for id in ids {
            let file = dir.appendingPathComponent(id + ".bin")
            guard let size = (try? FileManager.default.attributesOfItem(atPath: file.path))?[.size] as? NSNumber, size.intValue <= maxFile,
                  let h = try? FileHandle(forReadingFrom: file) else { continue }
            defer { try? h.close() }
            try await ch.send(["op": .string("file"), "id": .string(id), "size": .number(size.doubleValue)])
            try await ch.sendBlob(size: size.intValue) { try h.read(upToCount: $0) ?? Data() }
        }
        try await ch.send(["op": .string("end")])
    }

    private static func receiveFiles(_ ch: DirectChannel, _ dir: URL) async throws -> Int {
        let fm = FileManager.default
        var n = 0
        while true {
            let o = try await ch.receive()
            if o["op"]?.string == "end" { return n }
            guard o["op"]?.string == "file", let id = o["id"]?.string, Vault.isAttachmentId(id) else { throw DirectError("PROTOCOL") }
            try fm.createDirectory(at: dir, withIntermediateDirectories: true)
            let target = dir.appendingPathComponent(id + ".bin")
            let part = dir.appendingPathComponent("\(id).bin.\(Bytes.newId()).part")
            defer { try? fm.removeItem(at: part) }
            guard fm.createFile(atPath: part.path, contents: nil), let h = try? FileHandle(forWritingTo: part) else { throw DirectError("IO") }
            do { try await ch.receiveBlob(size: o["size"]?.int ?? -1, max: maxFile) { try h.write(contentsOf: $0) } } catch { try? h.close(); throw error }
            try h.close()
            if !fm.fileExists(atPath: target.path) { try fm.moveItem(at: part, to: target) } // déjà arrivé autrement : on ne l'écrase pas
            n += 1
        }
    }

    /// Donne le coffre chiffré et ses pièces jointes à un nouvel appareil. Le mot de passe maître n'est jamais envoyé.
    public static func giveVault(_ ch: DirectChannel, _ v: Vault, device: String) async throws -> String {
        let hello = try await ch.receive("join")
        let (mine, _) = try v.directSnapshot()
        try await ch.send(["op": .string("vault"), "device": .string(device), "name": .string(v.url.lastPathComponent), "size": .number(Double(mine.count))])
        try await sendData(ch, mine)
        try await sendFiles(ch, v.url.appendingPathExtension("pj"), v.personalAttachments())
        _ = try await ch.receive("done")
        return name(hello)
    }

    /// Reçoit le coffre d'un autre appareil dans `folder`, sans remplacer un fichier présent. Il s'ouvre avec le mot de passe
    /// maître habituel.
    public static func receiveVault(_ ch: DirectChannel, folder: URL, device: String) async throws -> (url: URL, device: String) {
        try await ch.send(["op": .string("join"), "device": .string(device)])
        let o = try await ch.receive("vault")
        let data = try await receiveData(ch, o["size"]?.int ?? -1)
        _ = try VaultFile.parse(data)
        let fm = FileManager.default
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let url = freeURL(folder, safeStem(o["name"]?.string ?? ""))
        let files = url.appendingPathExtension("pj")
        do {
            _ = try await receiveFiles(ch, files)
            try data.write(to: url, options: .withoutOverwriting)
        } catch {
            // Transfert interrompu : ce dossier vient d'être créé ici, rien d'autre ne s'y trouve.
            if !fm.fileExists(atPath: url.path) { try? fm.removeItem(at: files) }
            throw error
        }
        try await ch.send(["op": .string("done")])
        return (url, name(o))
    }

    private static func freeURL(_ folder: URL, _ stem: String) -> URL {
        func taken(_ u: URL) -> Bool { FileManager.default.fileExists(atPath: u.path) || FileManager.default.fileExists(atPath: u.appendingPathExtension("pj").path) }
        var url = folder.appendingPathComponent(stem + ".vault"), n = 2
        while taken(url) { url = folder.appendingPathComponent("\(stem) \(n).vault"); n += 1 }
        return url
    }

    static func safeStem(_ name: String) -> String {
        let last = name.replacingOccurrences(of: "\\", with: "/").split(separator: "/").last.map(String.init) ?? ""
        let stem = (last as NSString).deletingPathExtension
        let kept = String(stem.filter { $0.isLetter || $0.isNumber || " -_".contains($0) }.prefix(60)).trimmingCharacters(in: .whitespaces)
        return kept.isEmpty ? "asukey" : kept
    }
}

extension Vault {
    /// Pièces jointes des coffres personnels ; celles d'un coffre partagé restent à côté de son propre fichier.
    func personalAttachments() -> [String] {
        var seen = Set<String>()
        return (data["items"]?.array ?? []).flatMap { $0["attachments"]?.array ?? [] }.compactMap { $0["id"]?.string }
            .filter { Vault.isAttachmentId($0) && seen.insert($0).inserted }
    }

    func missingAttachments() -> [String] {
        let dir = url.appendingPathExtension("pj")
        return personalAttachments().filter { !FileManager.default.fileExists(atPath: dir.appendingPathComponent($0 + ".bin").path) }
    }

    /// Empreinte des dates du coffre, la même que sous Windows : deux appareils qui ont la même n'ont rien à s'envoyer.
    func directDigest() -> String {
        var lines = ["u|\(data["updated"]?.int64 ?? 0)"]
        for i in data["items"]?.array ?? [] {
            let conflicts = (i["conflicts"]?.array ?? []).map { String($0["t"]?.int64 ?? 0) }.joined(separator: ",")
            lines.append("i|\(i["id"]?.string ?? "")|\(i["updated"]?.int64 ?? 0)|\(conflicts)")
        }
        for (id, t) in data["tombs"]?.object ?? [:] { lines.append("t|\(id)|\(t.int64 ?? 0)") }
        for v in data["vaults"]?.array ?? [] { lines.append("v|\(v["id"]?.string ?? "")") }
        lines.sort(by: JSON.ordinalLess)
        return Bytes.hex([UInt8](SHA256.hash(data: Data(lines.joined(separator: "\n").utf8))))
    }
}
