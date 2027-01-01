import Darwin
import Foundation
import Network

/// Connexion TCP de Network.framework, lue et écrite avec async/await. Fermée d'office après `deadline`.
@MainActor
final class NetworkWire: DirectWire {
    private let connection: NWConnection
    private var timer: Task<Void, Never>?

    init(_ connection: NWConnection) { self.connection = connection }

    /// IPv4 du réseau local seulement, comme l'app Windows.
    nonisolated static var parameters: NWParameters {
        let tcp = NWProtocolTCP.Options()
        tcp.noDelay = true
        let p = NWParameters(tls: nil, tcp: tcp)
        (p.defaultProtocolStack.internetProtocol as? NWProtocolIP.Options)?.version = .v4
        return p
    }

    func open(within seconds: Double) async throws {
        deadline(seconds)
        let once = Once()
        let c = connection
        try await withCheckedThrowingContinuation { (k: CheckedContinuation<Void, Error>) in
            c.stateUpdateHandler = { state in
                switch state {
                case .ready: if once.first() { k.resume() }
                case .failed, .cancelled: if once.first() { k.resume(throwing: DirectError("CLOSED")) }
                case .waiting: c.cancel() // injoignable : on n'attend pas que le réseau change
                default: break
                }
            }
            c.start(queue: .global(qos: .utility))
        }
    }

    func deadline(_ seconds: Double) {
        timer?.cancel()
        let c = connection
        timer = Task { try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000)); if !Task.isCancelled { c.cancel() } }
    }

    func write(_ data: Data) async throws {
        let c = connection
        try await withCheckedThrowingContinuation { (k: CheckedContinuation<Void, Error>) in
            c.send(content: data, completion: .contentProcessed { e in
                if e == nil { k.resume() } else { k.resume(throwing: DirectError("CLOSED")) }
            })
        }
    }

    func read(_ count: Int) async throws -> Data {
        var all = Data(capacity: count)
        let c = connection
        while all.count < count {
            let left = count - all.count
            let part: Data = try await withCheckedThrowingContinuation { k in
                c.receive(minimumIncompleteLength: 1, maximumLength: left) { data, _, _, _ in
                    if let data, !data.isEmpty { k.resume(returning: data) } else { k.resume(throwing: DirectError("CLOSED")) }
                }
            }
            all.append(part)
        }
        return all
    }

    func close() { timer?.cancel(); connection.cancel() }

    private final class Once: @unchecked Sendable {
        private let lock = NSLock()
        private var done = false
        func first() -> Bool { lock.lock(); defer { lock.unlock() }; if done { return false }; done = true; return true }
    }
}

/// Synchronisation directe d'un coffre ouvert (portage de DirectService.cs) : écoute, s'annonce par Bonjour, cherche les autres
/// appareils asukey du réseau local et échange avec ceux qui ont le même coffre ouvert.
@MainActor
public final class DirectService {
    public static let pairLifetime: TimeInterval = 300
    private static let preferredPort: UInt16 = 47923, bonjour = "_asukey._tcp"

    private let vault: Vault
    private let device: String
    private let discover: Bool
    /// Tiré au hasard à chaque ouverture : ne dit ni à qui est l'appareil, ni son modèle.
    private let instance = "asukey-" + Bytes.hex(Bytes.random(5))
    private let key: Data
    private var listener: NWListener?
    private var browser: NWBrowser?
    private var peers: [NWEndpoint] = []
    private var loop: Task<Void, Never>?
    private var wires: [ObjectIdentifier: NetworkWire] = [:]
    private var serving = 0
    private var stopped = false
    private var waking = false
    private var pairing: (key: Data, until: Date)?
    private var lastDigest = ""

    public var onSynced: ((DirectResult) -> Void)?
    public var onJoined: ((String) -> Void)?
    public var onFailed: ((Error) -> Void)?
    /// Appareils synchronisés depuis l'ouverture du coffre, et quand.
    public private(set) var devices: [String: Date] = [:]
    public private(set) var port = 0
    /// Adresses essayées en plus de la recherche (tests).
    var extra: [NWEndpoint] = []

    public init(vault: Vault, device: String, discover: Bool = true) {
        self.vault = vault; self.device = device; self.discover = discover
        key = vault.directKey
        listen(on: discover ? Self.preferredPort : 0)
        if discover { browse() }
        loop = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                await self.round()
                // Une modification faite ici part dans les deux secondes ; sinon, un tour toutes les trente.
                for _ in 0..<15 {
                    try? await Task.sleep(nanoseconds: 2_000_000_000)
                    if Task.isCancelled || self.waking || self.vault.directDigest() != self.lastDigest { break }
                }
                self.waking = false
            }
        }
    }

    /// Synchronise sans attendre le prochain tour.
    public func wake() { waking = true }

    public func stop() {
        stopped = true
        loop?.cancel(); listener?.cancel(); browser?.cancel()
        for w in wires.values { w.close() }
        wires = [:]; pairing = nil
        onSynced = nil; onJoined = nil; onFailed = nil
    }

    // MARK: Association d'un nouvel appareil

    /// Code à montrer à l'écran ; remplace le précédent. nil si cet appareil ne peut pas écouter.
    public func beginPairing() -> PairInvite? {
        guard port > 0 else { return nil }
        let code = PairInvite.newCode()
        pairing = (DirectChannel.pairKey(code), Date().addingTimeInterval(Self.pairLifetime))
        return PairInvite(code: code, port: port, addresses: Self.localAddresses())
    }

    public func endPairing() { pairing = nil }

    /// Nouvel appareil : rejoint celui qui montre ce code, aux adresses du QR code puis à celles trouvées par Bonjour, et
    /// reçoit le coffre dans `folder`. Lance NOT_FOUND si personne ne répond.
    public static func join(_ invite: PairInvite, folder: URL, device: String, discover: Bool = true) async throws -> (url: URL, device: String) {
        let key = DirectChannel.pairKey(invite.code)
        func attempt(_ at: NWEndpoint) async throws -> (url: URL, device: String)? {
            let wire = NetworkWire(NWConnection(to: at, using: NetworkWire.parameters))
            defer { wire.close() }
            let ch: DirectChannel
            do { try await wire.open(within: 10); ch = try await DirectChannel.connect(wire, .pair, key: key) } catch is DirectError { return nil }
            wire.deadline(600)
            return try await DirectSync.receiveVault(ch, folder: folder, device: device)
        }
        for a in invite.addresses {
            guard let p = NWEndpoint.Port(rawValue: UInt16(invite.port)) else { continue }
            if let got = try await attempt(.hostPort(host: .init(a), port: p)) { return got }
        }
        guard discover else { throw DirectError("NOT_FOUND") }
        let found = Found()
        let browser = NWBrowser(for: .bonjour(type: bonjour, domain: nil), using: NWParameters())
        browser.browseResultsChangedHandler = { results, _ in let e = results.map(\.endpoint); Task { @MainActor in found.endpoints = e } }
        browser.start(queue: .main)
        defer { browser.cancel() }
        var tried = Set<NWEndpoint>()
        for _ in 0..<8 {
            try await Task.sleep(nanoseconds: 1_000_000_000)
            for e in found.endpoints where tried.insert(e).inserted { if let got = try await attempt(e) { return got } }
        }
        throw DirectError("NOT_FOUND")
    }

    @MainActor private final class Found { var endpoints: [NWEndpoint] = [] }

    // MARK: Réseau

    private func listen(on port: UInt16) {
        guard let l = try? NWListener(using: NetworkWire.parameters, on: NWEndpoint.Port(rawValue: port) ?? .any) else { return }
        if discover { l.service = NWListener.Service(name: instance, type: Self.bonjour) }
        l.newConnectionHandler = { [weak self] c in Task { @MainActor [weak self] in self?.serve(c) } }
        l.stateUpdateHandler = { [weak self, weak l] state in
            Task { @MainActor [weak self, weak l] in
                guard let self, let l, self.listener === l else { return }
                switch state {
                case .ready: self.port = Int(l.port?.rawValue ?? 0)
                case .failed:
                    // Port pris par une autre session : un port libre suffit.
                    l.cancel(); self.listener = nil; self.port = 0
                    if port != 0, !self.stopped { self.listen(on: 0) }
                default: break
                }
            }
        }
        listener = l
        l.start(queue: .main)
    }

    private func browse() {
        let b = NWBrowser(for: .bonjour(type: Self.bonjour, domain: nil), using: NWParameters())
        let mine = instance
        b.browseResultsChangedHandler = { [weak self] results, _ in
            let found = results.map(\.endpoint).filter { if case .service(let name, _, _, _) = $0 { return name != mine }; return false }
            Task { @MainActor [weak self] in
                guard let self else { return }
                if Set(found).subtracting(self.peers).isEmpty == false { self.waking = true }
                self.peers = found
            }
        }
        browser = b
        b.start(queue: .main)
    }

    /// Réseau privé seulement : rien ne doit venir d'Internet, même si le routeur laisse passer.
    nonisolated static func isLocal(_ b: [UInt8]) -> Bool {
        b.count == 4 && (b[0] == 127 || b[0] == 10 || (b[0] == 172 && (16..<32).contains(b[1])) || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && (64..<128).contains(b[1])))
    }

    private func serve(_ c: NWConnection) {
        guard !stopped, serving < 8, case .hostPort(.ipv4(let from), _) = c.endpoint, Self.isLocal([UInt8](from.rawValue)) else { c.cancel(); return }
        serving += 1
        Task {
            await exchange(c) { wire in
                let ch = try await DirectChannel.accept(wire) { mode in
                    if mode == .sync { return self.key }
                    guard let p = self.pairing, p.until > Date() else { return nil }
                    return p.key
                }
                wire.deadline(600)
                if ch.mode == .pair {
                    self.endPairing() // un code ne sert qu'une fois
                    let who = try await DirectSync.giveVault(ch, self.vault, device: self.device)
                    self.onJoined?(who)
                } else {
                    self.done(try await DirectSync.sync(ch, client: false, self.vault, device: self.device))
                }
            }
            serving -= 1
        }
    }

    private func round() async {
        for at in peers + extra where !stopped {
            await exchange(NWConnection(to: at, using: NetworkWire.parameters)) { wire in
                let ch = try await DirectChannel.connect(wire, .sync, key: self.key)
                wire.deadline(600)
                self.done(try await DirectSync.sync(ch, client: true, self.vault, device: self.device))
            }
        }
        lastDigest = vault.directDigest()
    }

    private func exchange(_ c: NWConnection, _ work: @MainActor (NetworkWire) async throws -> Void) async {
        let wire = NetworkWire(c), id = ObjectIdentifier(wire)
        wires[id] = wire
        defer { wire.close(); wires[id] = nil }
        do { try await wire.open(within: 10); try await work(wire) }
        catch let e as DirectError where e.code == "HANDSHAKE" || e.code == "CLOSED" {} // un autre coffre, ou un appareil parti
        catch { if !stopped { onFailed?(error) } }
    }

    private func done(_ r: DirectResult) {
        guard !stopped else { return }
        devices[r.device] = Date()
        onSynced?(r)
    }

    /// Adresses IPv4 de cet appareil sur ses réseaux locaux.
    nonisolated static func localAddresses() -> [String] {
        var first: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&first) == 0 else { return [] }
        defer { freeifaddrs(first) }
        var out: [String] = []
        var at = first
        while let p = at {
            defer { at = p.pointee.ifa_next }
            let flags = Int32(p.pointee.ifa_flags)
            guard flags & IFF_UP != 0, flags & IFF_LOOPBACK == 0, flags & IFF_POINTOPOINT == 0, let a = p.pointee.ifa_addr, a.pointee.sa_family == UInt8(AF_INET) else { continue }
            var host = [CChar](repeating: 0, count: Int(NI_MAXHOST))
            guard getnameinfo(a, socklen_t(a.pointee.sa_len), &host, socklen_t(host.count), nil, 0, NI_NUMERICHOST) == 0 else { continue }
            let text = String(decoding: host.prefix { $0 != 0 }.map { UInt8(bitPattern: $0) }, as: UTF8.self)
            if !text.hasPrefix("169.254."), !out.contains(text) { out.append(text) }
        }
        return Array(out.prefix(6))
    }
}
