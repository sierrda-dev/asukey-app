import XCTest
@testable import CoffreKit

/// Tests du cœur Mac. Les coffres de Fixtures/ ont été créés par la version Windows (0.1.5) :
/// les ouvrir ici prouve la compatibilité du format. Lancer : swift test (dans le dossier macos).
final class CoffreKitTests: XCTestCase {
    override func setUp() { Kdf.targetOverride = .default } // pas de ré-enveloppement des coffres de test
    private func fixture(_ name: String) -> URL {
        Bundle.module.url(forResource: name, withExtension: nil, subdirectory: "Fixtures")!
    }
    private func text(_ name: String) throws -> String {
        try String(contentsOf: fixture(name), encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines)
    }
    private func copy(_ name: String) throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let dest = dir.appendingPathComponent(name)
        try FileManager.default.copyItem(at: fixture(name), to: dest)
        return dest
    }

    func testBlake2bVectors() {
        XCTAssertEqual(Bytes.hex(Blake2b.hash(64, Array("abc".utf8))),
                       "ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d17d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923")
        XCTAssertEqual(Bytes.hex(Blake2b.hash(32, [])), "0e5751c026e543b2e8ab2eb06099daa1d1e5df47778f7787faab45cdf12fe3a8")
        XCTAssertEqual(Bytes.hex(Blake2b.hash(64, (0..<200).map { UInt8($0) })),
                       "fb3c1f0f56a56f8e316fdf5d853c8c872c39635d083634c3904fc3ac07d1b578e85ff0e480e92d44ade33b62e893ee32343e79ddf6ef292e89b582d312502314")
    }

    func testArgon2idVectors() {
        // Vecteurs produits par l'implémentation de référence (argon2-cffi).
        XCTAssertEqual(Bytes.hex(Argon2.hashId(password: Array("password".utf8), salt: Array("somesalt".utf8), memoryKiB: 256, iterations: 2, parallelism: 2)),
                       "6d093c501fd5999645e0ea3bf620d7b8be7fd2db59c20d9fff9539da2bf57037")
        XCTAssertEqual(Bytes.hex(Argon2.hashId(password: Array("Correct-Horse".utf8), salt: Array("0123456789abcdef".utf8), memoryKiB: 1024, iterations: 3, parallelism: 4)),
                       "073b5f2edb79f2ed885cfca818dc7c506ba3993d713642cee19f09a3bb0a40e5")
        XCTAssertEqual(Bytes.hex(Argon2.hashId(password: Array("password".utf8), salt: Array("somesalt".utf8), memoryKiB: 64, iterations: 1, parallelism: 1, tagLength: 64)),
                       "5c6bf55c8656e969fc02abfef931c6a52e6c34e83d1cd32d6da544b30daa3ef2ec357847e038df39ddf38526b8300cca72bdf872dd6ac1ae6fd6c0b59b836eba")
    }

    func testOpensWindowsVault() async throws {
        let v = try await Vault.open(url: fixture("simple.vault"), password: try text("password.txt"))
        XCTAssertEqual(Set(v.activeItems.map { $0.title }), ["GitHub", "Note « accentuée »", "Visa"])
        let gh = v.activeItems.first { $0.title == "GitHub" }!
        XCTAssertEqual(gh.field("username"), "sierrda")
        XCTAssertEqual(gh.custom.first?.value, "1234")
        XCTAssertTrue(gh.fav)
        XCTAssertEqual(v.profileName, "Éric Test")
    }

    func testWrongPassword() async {
        do {
            _ = try await Vault.open(url: fixture("simple.vault"), password: "mauvais mot de passe")
            XCTFail("ouvert avec un mauvais mot de passe")
        } catch let e as VaultError { XCTAssertEqual(e.code, "PASSWORD") }
        catch { XCTFail("\(error)") }
    }

    func testSecretKeyVault() async throws {
        let url = fixture("secretkey.vault")
        XCTAssertNotNil(Vault.secretKeyId(of: url))
        do {
            _ = try await Vault.open(url: url, password: try text("password.txt"))
            XCTFail("clé secrète non demandée")
        } catch let e as VaultError { XCTAssertEqual(e.code, "SECRET_KEY") }
        let v = try await Vault.open(url: url, password: try text("password.txt"), secretKey: try text("secretkey.txt").lowercased())
        XCTAssertEqual(v.activeItems.map { $0.title }, ["Banque"])
    }

    func testSaveReopenAndKeepUnknownFields() async throws {
        let url = try copy("simple.vault")
        let pw = try text("password.txt")
        let v = try await Vault.open(url: url, password: pw)
        var gh = v.activeItems.first { $0.title == "GitHub" }!
        gh.json["champFutur"] = .string("conservé")
        gh.setField("password", "Nouveau-Secret-2026!")
        try v.upsert(gh)
        var n = Item.new(category: .login, vaultId: v.defaultVaultId, by: "test")
        n.title = "Créé sur Mac"; n.setField("password", "abc-def-ghi-1")
        try v.upsert(n)
        try v.moveToTrash(v.activeItems.first { $0.title == "Visa" }!.id)

        let again = try await Vault.open(url: url, password: pw)
        let gh2 = again.items.first { $0.id == gh.id }!
        XCTAssertEqual(gh2.field("password"), "Nouveau-Secret-2026!")
        XCTAssertEqual(gh2.json["champFutur"]?.string, "conservé")
        XCTAssertEqual(gh2.json["history"]?.array?.last?["v"]?.string, "Tr3s-Secret!")
        XCTAssertEqual(gh2.json["versions"]?.array?.count, 1)
        XCTAssertTrue(again.activeItems.contains { $0.title == "Créé sur Mac" })
        XCTAssertEqual(again.trash.map { $0.title }, ["Visa"])
        XCTAssertNotNil(again.data["identity"], "les clés de partage créées sous Windows sont conservées")
    }

    func testTwoDevicesMerge() async throws {
        let url = try copy("simple.vault")
        let pw = try text("password.txt")
        let a = try await Vault.open(url: url, password: pw)
        let b = try await Vault.open(url: url, password: pw)
        var ia = Item.new(category: .note, vaultId: a.defaultVaultId, by: "A"); ia.title = "Depuis A"
        try a.upsert(ia)
        try await Task.sleep(nanoseconds: 1_100_000_000) // dates de fichier : résolution d'une seconde sur certains disques
        var ib = Item.new(category: .note, vaultId: b.defaultVaultId, by: "B"); ib.title = "Depuis B"
        try b.upsert(ib)
        XCTAssertNotNil(b.item(ia.id), "B a fusionné l'ajout de A avant d'écrire")
        try await Task.sleep(nanoseconds: 1_100_000_000)
        XCTAssertTrue(try a.syncFromDisk())
        XCTAssertNotNil(a.item(ib.id))
        try a.purge(ia.id)
        try await Task.sleep(nanoseconds: 1_100_000_000)
        try b.syncFromDisk()
        XCTAssertNil(b.item(ia.id), "suppression définitive propagée")
    }

    func testCreateVault() async throws {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".vault")
        let v = try await Vault.create(url: url, password: "Un-mot-de-passe-solide-1", firstName: "Mac")
        var it = Item.new(category: .login, vaultId: v.defaultVaultId, by: "Mac"); it.title = "Test"
        try v.upsert(it)
        let again = try await Vault.open(url: url, password: "Un-mot-de-passe-solide-1")
        XCTAssertEqual(again.activeItems.map { $0.title }, ["Test"])
    }

    func testUpdateProfile() async throws {
        let url = try copy("simple.vault")
        let pw = try text("password.txt")
        let v = try await Vault.open(url: url, password: pw)
        XCTAssertEqual(v.profileName, "Éric Test")
        try v.updateProfile(firstName: "Camille", lastName: "Martin", photo: "data:image/png;base64,aaa")
        XCTAssertEqual(v.profileFirstName, "Camille")
        XCTAssertEqual(v.profileLastName, "Martin")
        XCTAssertEqual(v.profileName, "Camille Martin")
        XCTAssertEqual(v.profilePhoto, "data:image/png;base64,aaa")
        try v.updateProfile(firstName: "Camille", lastName: "Martin", photo: "")
        XCTAssertNil(v.profilePhoto)
        let again = try await Vault.open(url: url, password: pw)
        XCTAssertEqual(again.profileName, "Camille Martin")
        XCTAssertNil(again.profilePhoto)
    }

    func testCanonicalJson() {
        let j: JSON = .object(["b": .number(1), "a": .object(["z": .string("é\"\n"), "y": .bool(true)]), "c": .number(65536)])
        XCTAssertEqual(j.canonical(), #"{"a":{"y":true,"z":"é\"\n"},"b":1,"c":65536}"#)
    }

    func testTotp() throws {
        // RFC 6238, clé « 12345678901234567890 » en base32, 8 chiffres.
        let raw = "otpauth://totp/Test:moi?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ&digits=8"
        XCTAssertEqual(try Totp.code(raw, at: Date(timeIntervalSince1970: 59)).code, "94287082")
        XCTAssertEqual(try Totp.code(raw, at: Date(timeIntervalSince1970: 1_111_111_109)).code, "07081804")
        XCTAssertEqual(try Totp.parse(raw).issuer, "Test")
    }

    func testGeneratorAndStrength() {
        var o = GeneratorOptions(); o.length = 24
        let p = Generator.generate(o)
        XCTAssertEqual(p.count, 24)
        XCTAssertGreaterThanOrEqual(Strength.evaluate(p).score, 3)
        XCTAssertEqual(Strength.evaluate("azerty123").score, 0)
        o.mode = "memorable"; o.words = 4
        XCTAssertEqual(Generator.generate(o).split(separator: "-").count, 4)
        o.mode = "pin"; o.pinLength = 6
        XCTAssertEqual(Generator.generate(o).count, 6)
    }

    func testSecretKeyFormat() throws {
        XCTAssertEqual(try SecretKey.normalize("c7-yzgj39-m3war-nb9ve-fygsm-k52vz"), "C7YZGJ39M3WARNB9VEFYGSMK52VZ")
        XCTAssertThrowsError(try SecretKey.normalize("C7-111111"))
    }
}
