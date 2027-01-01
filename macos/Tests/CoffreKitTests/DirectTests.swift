import CryptoKit
import Network
import XCTest
@testable import CoffreKit

/// 1.0.2 : synchronisation directe (mêmes cas que V102DirectTests.cs).
@MainActor
final class DirectTests: XCTestCase {
    private var folder: URL!
    private static let password = "Un-mot-de-passe-solide-1"

    override func setUp() async throws {
        Kdf.targetOverride = .default
        Vault.seenStore = nil
        Vault.sharedLocations = nil
        Vault.keepsUnsaved = false
        folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() async throws { try? FileManager.default.removeItem(at: folder) }

    private func note(_ v: Vault, _ title: String) throws -> Item {
        var it = Item.new(category: .note, vaultId: v.defaultVaultId, by: "")
        it.title = title
        try v.upsert(it)
        return try XCTUnwrap(v.item(it.id))
    }

    private func endpoint(_ s: DirectService) async throws -> NWEndpoint {
        for _ in 0..<100 where s.port == 0 { try await Task.sleep(nanoseconds: 50_000_000) }
        return .hostPort(host: "127.0.0.1", port: try XCTUnwrap(NWEndpoint.Port(rawValue: UInt16(s.port))))
    }

    /// Les octets calculés par l'app Windows (tests/Asukey.Tests/Vectors/direct.txt).
    func testVectorsSharedWithWindows() throws {
        let file = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../../tests/Asukey.Tests/Vectors/direct.txt").standardizedFileURL
        let lines = try String(contentsOf: file, encoding: .utf8).split(whereSeparator: \.isNewline).map(String.init)
        func priv(_ b: UInt8) throws -> Curve25519.KeyAgreement.PrivateKey { try .init(rawRepresentation: Data(repeating: b, count: 32)) }
        let key = DirectChannel.pairKey("ABCDEFGHJKLMNPQR")
        let hello = DirectChannel.buildClientHello(key, .pair, try priv(1), Data(repeating: 2, count: 16))
        let reply = DirectChannel.buildServerHello(key, try priv(3), Data(repeating: 4, count: 16), client: hello)
        let mine = [key, DirectChannel.syncKey([UInt8](repeating: 5, count: 32)), hello, reply].map { Bytes.hex([UInt8]($0)) }
        XCTAssertEqual(lines, mine)
    }

    func testPairThenFollow() async throws {
        let a = try await Vault.create(url: folder.appendingPathComponent("Mon coffre.vault"), password: Self.password, firstName: "essai")
        let first = try note(a, "Premier")
        let att = try a.addAttachment(itemId: first.id, name: "x.txt", content: Data("abc".utf8))
        let service = DirectService(vault: a, device: "PC", discover: false)
        defer { service.stop() }
        let at = try await endpoint(service)
        let into = folder.appendingPathComponent("autre")
        func join(_ code: String) async throws -> (url: URL, device: String) {
            try await DirectService.join(PairInvite(code: code, port: service.port, addresses: ["127.0.0.1"]), folder: into, device: "Mac", discover: false)
        }
        func refused(_ code: String, _ why: String) async {
            do { _ = try await join(code); XCTFail(why) } catch { XCTAssertEqual(error as? DirectError, DirectError("NOT_FOUND"), why) }
        }
        await refused(PairInvite.newCode(), "aucune association ouverte")
        let invite = try XCTUnwrap(service.beginPairing())
        await refused(PairInvite.newCode(), "mauvais code")
        let got = try await join(invite.code)
        XCTAssertEqual(got.url.lastPathComponent, "Mon coffre.vault")
        XCTAssertEqual(got.device, "PC")
        await refused(invite.code, "code déjà utilisé")

        let b = try await Vault.open(url: got.url, password: Self.password)
        XCTAssertEqual(b.item(first.id)?.title, "Premier")
        XCTAssertTrue(FileManager.default.fileExists(atPath: b.attachmentDir(for: b.defaultVaultId).appendingPathComponent(att.id + ".bin").path), "pièce jointe reçue")
        _ = try note(a, "Ajouté sur le PC")
        _ = try note(b, "Ajouté sur le Mac")
        let other = DirectService(vault: b, device: "Mac", discover: false)
        defer { other.stop() }
        other.extra = [at]
        other.wake()
        for _ in 0..<400 where other.devices["PC"] == nil || a.directDigest() != b.directDigest() { try await Task.sleep(nanoseconds: 50_000_000) }
        XCTAssertNotNil(other.devices["PC"])
        XCTAssertEqual(Set(a.items.map(\.title)), ["Premier", "Ajouté sur le PC", "Ajouté sur le Mac"])
        XCTAssertEqual(Set(b.items.map(\.title)), Set(a.items.map(\.title)))
        XCTAssertEqual(a.directDigest(), b.directDigest(), "plus rien à échanger")
    }

    func testAnotherVaultIsIgnored() async throws {
        let a = try await Vault.create(url: folder.appendingPathComponent("a.vault"), password: Self.password, firstName: "a")
        let b = try await Vault.create(url: folder.appendingPathComponent("b.vault"), password: Self.password, firstName: "b")
        let one = DirectService(vault: a, device: "A", discover: false), two = DirectService(vault: b, device: "B", discover: false)
        defer { one.stop(); two.stop() }
        two.extra = [try await endpoint(one)]
        two.wake()
        try await Task.sleep(nanoseconds: 4_000_000_000)
        XCTAssertTrue(one.devices.isEmpty && two.devices.isEmpty)
    }

    func testCodesAndAddresses() {
        let i = PairInvite(code: PairInvite.newCode(), port: 47923, addresses: ["192.168.1.20", "10.0.0.4"])
        XCTAssertEqual(PairInvite.parse(i.uri), i)
        XCTAssertEqual(PairInvite.normalize(" " + i.display.lowercased() + " "), i.code)
        for bad in ["", "https://exemple.fr", "asukey://pair?c=ABC&p=1", "asukey://pair?c=\(i.code)&p=99999"] { XCTAssertNil(PairInvite.parse(bad), bad) }
        XCTAssertEqual(PairInvite.parse("asukey://pair?c=\(i.code)&p=80&a=exemple.fr")?.addresses, [])
        XCTAssertTrue(DirectService.isLocal([192, 168, 0, 9]) && DirectService.isLocal([172, 20, 0, 1]))
        XCTAssertFalse(DirectService.isLocal([8, 8, 8, 8]) || DirectService.isLocal([172, 32, 0, 1]))
        XCTAssertEqual(DirectSync.safeStem("../../etc/mon coffre.vault"), "mon coffre")
        XCTAssertEqual(DirectSync.safeStem("..\\"), "asukey")
    }
}
