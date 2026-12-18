@testable import CoffreKit
import Foundation
import XCTest

/// Fonctions ajoutées pour l'iPhone 0.3.0 : zip sans « ditto », catalogue, Sentinelle complète, échéances.
final class MobileTests: XCTestCase {
    private func tempDir() throws -> URL {
        let d = FileManager.default.temporaryDirectory.appendingPathComponent("asukey-test-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }

    func testZipLiteRoundTrip() throws {
        let src = try tempDir(), out = try tempDir()
        defer { try? FileManager.default.removeItem(at: src); try? FileManager.default.removeItem(at: out) }
        try Data("coffre".utf8).write(to: src.appendingPathComponent("Coffre.vault"))
        try FileManager.default.createDirectory(at: src.appendingPathComponent("asukey.vault.pj"), withIntermediateDirectories: true)
        let bin = Data((0..<5000).map { UInt8($0 % 251) })
        try bin.write(to: src.appendingPathComponent("asukey.vault.pj/abc.bin"))
        let zip = out.appendingPathComponent("a.zip")
        try ZipLite.create(from: src, to: zip)
        let dst = try tempDir()
        defer { try? FileManager.default.removeItem(at: dst) }
        try ZipLite.extract(zip, to: dst)
        XCTAssertEqual(try Data(contentsOf: dst.appendingPathComponent("Coffre.vault")), Data("coffre".utf8))
        XCTAssertEqual(try Data(contentsOf: dst.appendingPathComponent("asukey.vault.pj/abc.bin")), bin)
    }

    #if os(macOS)
    /// Une archive compressée (deflate) faite par « ditto », comme les exports .1pux et les sauvegardes Windows.
    func testZipLiteReadsDeflate() throws {
        let src = try tempDir(), out = try tempDir(), dst = try tempDir()
        defer { for d in [src, out, dst] { try? FileManager.default.removeItem(at: d) } }
        let text = String(repeating: "asukey compresse bien les répétitions. ", count: 400)
        try Data(text.utf8).write(to: src.appendingPathComponent("export.data"))
        let zip = out.appendingPathComponent("b.zip")
        try Zip.create(from: src, to: zip)
        try ZipLite.extract(zip, to: dst)
        XCTAssertEqual(try String(contentsOf: dst.appendingPathComponent("export.data"), encoding: .utf8), text)
    }
    #endif

    func testCrc32() throws {
        XCTAssertEqual(ZipLite.crc32(Data("123456789".utf8)), 0xCBF4_3926)
    }

    func testCatalog() {
        XCTAssertEqual(ServiceCatalog.search("credit agri").first?.name, "Crédit Agricole")
        XCTAssertEqual(ServiceCatalog.forURL("https://accounts.google.com/signin")?.name, "Google")
        XCTAssertEqual(ServiceCatalog.title(for: "https://compte.exemple.co.uk/login"), "Exemple")
        XCTAssertNotNil(ServiceCatalog.fromAddress("exemple.fr"))
        XCTAssertNil(ServiceCatalog.fromAddress("bonjour"))
    }

    func testSentinelExtended() {
        let old = Double(Bytes.nowMs() - 400 * 86_400_000)
        var a = Item.new(category: .login, vaultId: "v", by: "t")
        a.title = "GitHub"; a.setField("url", "https://github.com"); a.setField("password", "Tr0ub4dor&3-long-enough-x")
        a.json["pwChanged"] = .number(old); a.json["created"] = .number(old)
        var b = Item.new(category: .login, vaultId: "v", by: "t")
        b.title = "Vieux site"; b.setField("url", "http://exemple.fr"); b.setField("password", "Zq8!vN2#pL5@wR9x")
        var c = Item.new(category: .card, vaultId: "v", by: "t")
        c.title = "Carte"
        let f = DateFormatter(); f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "MM/yy"
        c.setField("expiry", f.string(from: Date()))
        let r = Sentinel.analyse([a, b, c])
        XCTAssertTrue(r.old.contains { $0.id == a.id })
        XCTAssertTrue(r.twoFactor.contains { $0.id == a.id })
        XCTAssertTrue(r.insecure.contains { $0.id == b.id })
        XCTAssertTrue(r.expiring.contains { $0.id == c.id })

        a.json["ignore"] = .array([.string("twofa")])
        let r2 = Sentinel.analyse([a, b, c])
        XCTAssertFalse(r2.twoFactor.contains { $0.id == a.id })
        XCTAssertTrue(r2.ignored.contains { $0.item.id == a.id && $0.kind == "twofa" })
    }
}
