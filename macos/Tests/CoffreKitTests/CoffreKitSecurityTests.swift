import CryptoKit
import XCTest
@testable import CoffreKit

/// 0.1.5 : signature des versions, retour en arrière, Argon2id réglé selon l'appareil, fuites, robustesse.
final class CoffreKitSecurityTests: XCTestCase {
    private let cheap = Kdf(name: "argon2id", memory: 19456, passes: 2, parallelism: 1)
    private let password = "Tortue-Volcan-Phare-Mistral-42"

    override func setUp() { Kdf.targetOverride = .default; Vault.seenStore = nil }
    override func tearDown() { Kdf.targetOverride = .default; Vault.seenStore = nil }

    private func tempURL() throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir.appendingPathComponent("Coffre.vault")
    }
    private func header(_ url: URL) throws -> JSON { try JSON.parse(try Data(contentsOf: url)) }

    // MARK: Signature des versions

    /// Même vecteur que V015SecurityTests.cs (clé, message, signature r‖s).
    func testSharedSignatureVector() {
        let pub = "BHQIK0t/viO/jQ7jugMPXPhW5aIOZs6BcDeQ/U7hKv3nSkGviQdEB6am9AvwNFu36L6Dd7FZ8VFkPZEK16Mhar8="
        let sig = "Z+knQoESAg6vw9u+flr0s7gwEfiiNdkBrj6JuU+0Z+AU70QrQjR5weMuDoOsUD+LsNx1F+vgmlNXA1nz6Q8AKg=="
        XCTAssertTrue(ReleaseSignature.verify(Data("coffre-release-test".utf8), signatureB64: sig, publicKey: pub))
        XCTAssertFalse(ReleaseSignature.verify(Data("coffre-release-tesT".utf8), signatureB64: sig, publicKey: pub))
    }

    func testSignedManifest() throws {
        let key = P256.Signing.PrivateKey()
        let pub = key.publicKey.x963Representation.base64EncodedString()
        let json = Data(#"{"version":"0.1.6","notes":["Sécurité"],"mac":"https://github.com/sierrda-dev/asukey/releases/download/v0.1.6/Coffre-0.1.6-mac.dmg","sha256":{"Coffre-0.1.6-mac.dmg":"\#(String(repeating: "b", count: 64))"}}"#.utf8)
        let sig = try key.signature(for: json).rawRepresentation.base64EncodedString()
        let m = try ReleaseManifest.verified(json, signature: sig, publicKey: pub)
        XCTAssertTrue(m.signed)
        XCTAssertEqual(m.version, "0.1.6")
        XCTAssertEqual(m.notes, ["Sécurité"])
        XCTAssertEqual(m.macSha256, String(repeating: "b", count: 64))

        var tampered = json; tampered[14] ^= 1
        XCTAssertThrowsError(try ReleaseManifest.verified(tampered, signature: sig, publicKey: pub))
        XCTAssertThrowsError(try ReleaseManifest.verified(json, signature: nil, publicKey: pub))
        let other = P256.Signing.PrivateKey().publicKey.x963Representation.base64EncodedString()
        XCTAssertThrowsError(try ReleaseManifest.verified(json, signature: sig, publicKey: other))
        XCTAssertEqual(ReleaseSignature.sha256(Data("abc".utf8)), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")
    }

    /// 1.0.1 : « macNotes », facultatif et couvert par la signature, remplace « notes » sur Mac.
    func testMacNotes() throws {
        let key = P256.Signing.PrivateKey()
        let pub = key.publicKey.x963Representation.base64EncodedString()
        func read(_ text: String) throws -> ReleaseManifest {
            let json = Data(text.utf8)
            return try ReleaseManifest.verified(json, signature: try key.signature(for: json).rawRepresentation.base64EncodedString(), publicKey: pub)
        }
        XCTAssertEqual(try read(#"{"version":"1.0.1","notes":["Windows"],"macNotes":["Mac",""]}"#).notes, ["Mac"])
        XCTAssertEqual(try read(#"{"version":"1.0.1","notes":["Windows"],"macNotes":[]}"#).notes, ["Windows"])
        XCTAssertEqual(try read(#"{"version":"1.0.1","notes":["Windows"],"macNotes":"x"}"#).notes, ["Windows"])
        let many = (1...15).map { "\"n\($0)\"" }.joined(separator: ",")
        XCTAssertEqual(try read(#"{"version":"1.0.1","notes":[],"macNotes":[\#(many)]}"#).notes.count, 12)

        let signed = Data(#"{"version":"1.0.1","notes":["Windows"],"macNotes":["Mac"]}"#.utf8)
        let sig = try key.signature(for: signed).rawRepresentation.base64EncodedString()
        let changed = Data(#"{"version":"1.0.1","notes":["Windows"],"macNotes":["Autre"]}"#.utf8)
        XCTAssertThrowsError(try ReleaseManifest.verified(changed, signature: sig, publicKey: pub))
    }

    // MARK: Argon2id réglé selon l'appareil

    func testCalibratedKdf() {
        Kdf.targetOverride = nil
        let k = Kdf.target
        XCTAssertTrue(Kdf.ladder.contains(k))
        XCTAssertGreaterThanOrEqual(k.memory, 65536)
        XCTAssertTrue(Kdf.default.isWeaker(than: Kdf.ladder[0]))
        XCTAssertFalse(Kdf.default.isWeaker(than: .default))
    }

    func testKdfUpgradeOnUnlock() async throws {
        let url = try tempURL()
        Kdf.targetOverride = cheap
        let created = try await Vault.create(url: url, password: password, firstName: "A")
        var it = Item.new(category: .login, vaultId: created.defaultVaultId, by: "")
        it.title = "Banque"; it.setField("password", "x-Y-z-123!")
        try created.upsert(it)
        let dek = created.dataKeyForKeychain
        XCTAssertEqual(try header(url)["kdf"]?["memory"]?.int, 19456)

        Kdf.targetOverride = .default
        _ = try await Vault.open(url: url, password: password)
        XCTAssertEqual(try header(url)["kdf"]?["memory"]?.int, 65536)
        let again = try await Vault.open(url: url, password: password)
        XCTAssertEqual(again.activeItems.map { $0.title }, ["Banque"])
        XCTAssertNoThrow(try Vault.open(url: url, dataKey: dek)) // clé des données inchangée (Touch ID)
    }

    // MARK: Retour en arrière

    func testRollbackDetected() async throws {
        Vault.seenStore = MemorySeenStore()
        let url = try tempURL()
        let old = url.deletingLastPathComponent().appendingPathComponent("ancien.vault")
        let v = try await Vault.create(url: url, password: password)
        try FileManager.default.copyItem(at: url, to: old)
        try await Task.sleep(nanoseconds: 5_000_000)
        try v.upsert(Item.new(category: .note, vaultId: v.defaultVaultId, by: ""))
        _ = try await Vault.open(url: url, password: password)

        try FileManager.default.removeItem(at: url)
        try FileManager.default.copyItem(at: old, to: url)
        do {
            _ = try await Vault.open(url: url, password: password)
            XCTFail("ancienne copie ouverte sans confirmation")
        } catch let e as VaultRollbackError { XCTAssertLessThan(e.fileUpdated, e.lastSeen) }
        let accepted = try await Vault.open(url: url, password: password, allowOlder: true)
        XCTAssertEqual(accepted.activeItems.count, 0)
    }

    // MARK: Fuites (Have I Been Pwned)

    func testPwnedParsing() {
        XCTAssertEqual(Pwned.sha1("password"), "5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8")
        let r = Pwned.parse("1E4C9B93F3F0682250B6CF8331B7EE68FD8:3861493\r\n0018A45C4D1DEF81644B54AB7F969B88D65:0\nXYZ\n")
        XCTAssertEqual(r["1E4C9B93F3F0682250B6CF8331B7EE68FD8"], 3861493)
        XCTAssertNil(r["0018A45C4D1DEF81644B54AB7F969B88D65"]) // remplissage
        XCTAssertEqual(r.count, 1)
    }

    // MARK: Robustesse

    private func mutate(_ src: [UInt8], _ rng: inout SystemRandomNumberGenerator) -> [UInt8] {
        var b = src
        for _ in 0..<Int.random(in: 1...5, using: &rng) where !b.isEmpty {
            let at = Int.random(in: 0..<b.count, using: &rng)
            switch Int.random(in: 0..<5, using: &rng) {
            case 0: b[at] ^= UInt8(1 << Int.random(in: 0..<8, using: &rng))
            case 1: b.removeSubrange(at..<min(b.count, at + Int.random(in: 1...40, using: &rng)))
            case 2: b.insert(Array("{}[]\",:0-e.n\\".utf8).randomElement(using: &rng)!, at: at)
            case 3: b[at] = UInt8.random(in: 0...255, using: &rng)
            default: b.removeSubrange(at...)
            }
        }
        return b
    }

    /// Fichiers corrompus ou piégés : toujours une erreur propre (VaultError), jamais un plantage.
    func testFuzzVaultFiles() async throws {
        let url = try tempURL()
        let v = try await Vault.create(url: url, password: password, firstName: "É")
        try v.upsert(Item.new(category: .login, vaultId: v.defaultVaultId, by: ""))
        let dek = v.dataKeyForKeychain
        let valid = Array(try Data(contentsOf: url))
        let probe = url.deletingLastPathComponent().appendingPathComponent("essai.vault")
        var rng = SystemRandomNumberGenerator()
        for _ in 0..<1500 {
            let data = Data(mutate(valid, &rng))
            do { _ = try VaultFile.parse(data) } catch is VaultError {} catch { XCTFail("parse : \(error)") }
            try data.write(to: probe)
            do { _ = try Vault.open(url: probe, dataKey: dek) } catch is VaultError {} catch { XCTFail("ouverture : \(error)") }
        }
        for evil in [#"{"format":"coffre-vault","version":3,"kdf":{"name":"argon2id","memory":2147483647,"passes":3,"parallelism":4,"salt":"AAAAAAAAAAA="},"wrap":{},"iv":"","tag":"","data":""}"#,
                     #"{"format":"coffre-vault","version":3,"kdf":[],"wrap":1,"iv":2,"tag":3,"data":4}"#, "[]", "null", "", String(repeating: "[", count: 100_000)] {
            do { _ = try VaultFile.parse(Data(evil.utf8)) } catch is VaultError {} catch { XCTFail("cas piégé : \(error)") }
        }
    }

    /// Contenu déchiffré malformé (bonne clé) : erreur propre, ou coffre utilisable.
    func testFuzzDecryptedContent() async throws {
        let url = try tempURL()
        let v = try await Vault.create(url: url, password: password)
        let dek = v.dataKeyForKeychain
        let file = try VaultFile.parse(try Data(contentsOf: url))
        let plain = Array(try file.decrypt(dataKey: dek))
        var rng = SystemRandomNumberGenerator()
        var samples = (0..<800).map { _ in mutate(plain, &rng) }
        samples += [#"{}"#, #"[]"#, #"{"items":[null,1,"x"],"vaults":[null],"audit":"x"}"#, #"{"items":{},"updated":1e400}"#].map { Array($0.utf8) }
        let probe = url.deletingLastPathComponent().appendingPathComponent("essai.vault")
        for pt in samples {
            let data = try VaultFile.encrypt(Data(pt), dek: dek, kdf: file.raw["kdf"]!, wrap: file.wrap, recovery: nil)
            try data.write(to: probe)
            do {
                let o = try Vault.open(url: probe, dataKey: dek)
                _ = o.activeItems.count; _ = o.vaults.count; _ = Sentinel.analyse(o.items)
            } catch is VaultError {} catch { XCTFail("contenu : \(error)") }
        }
    }
}
